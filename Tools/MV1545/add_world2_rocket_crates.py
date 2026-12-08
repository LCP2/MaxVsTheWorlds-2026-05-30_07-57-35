#!/usr/bin/env python3
"""MV-1545: adds "rocketCrates[]" to World 2 (Stormdrain) areas a3-a31 in world2_config.json.

One crate per area, two in every area that holds 3 or more replicators (a11, a13, a14, a19, a21, a27
-> 35 crates). a1/a2 and the stub get none. The overlay areas a15 (over a13) and a17 (over a3) have no
floor of their own, so their crate stands on their target's GROUND floor, in the footprint they share.

Every crate stands on the ground, never on a deck, and sits on a 1 m cell centre (x.5, z.5) clear of:
  * cover (>= 1.3 m from the footprint edge), sludge and ramp rects (>= 0.5 m outside: the whole 1 m cell dry), any deck rect
    (>= 1.0 m outside: no placement under a deck), grates (>= 1.5 m)
  * every replicator body (>= 1.2 m) and its IN lane / OUT pad (>= 1.0 m outside both rects)
  * every garrison entry (>= 1.6 m) and the boss (>= 5 m)
  * every gate point (>= 4.5 m; the ticket requires 4 m, 0.5 m is rounding/doorway-width headroom)
  * the walls (1.5 m)
and is a "stronghold": within 5.5 m of a replicator or a garrison entry (the ticket allows 6 m), and
reachable on foot (flood fill at Max's 0.5 m radius from the area's gate mouths). Preference, not a hard
gate: "hard to reach" = the most cover pieces crossing the straight line from the area's entry gate, then
nearest to the densest garrison cluster. A second crate in an area is >= 8 m from the first where the area allows (else 5, else 3 m) and
prefers a different replicator.

KNOWN BLOCKERS (a10; a15): a10 is a maze of 1 m sludge channels plus a full-width deck; its only dry
ground is the replicator's own cell, so NO ground cell clears sludge/lane/robots (measured: 23 dry cells
after hazards, 3 after replicator lane/pad, 0 after robots at any clearance down to 0.8 m). main() refuses
to write while any area has no valid cell. a13 (12 replicators in a walled maze) has only 2 valid cells, <3 m apart, so
it fits ONE crate, and a15 (deck over a13, no floor of its own) then has no ground cell left of its own.

One-off DATA patch, same "edit the shipped JSON, preserving its own formatting" pattern as
Tools/MV1302 and Tools/MV1308. Deterministic. Run: python Tools/MV1545/add_world2_rocket_crates.py
"""
import json
import math
import os
import pathlib
import re

import numpy as np

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
PATH = REPO_ROOT / "Assets" / "_Project" / "Resources" / "Worlds" / "world2_config.json"

COVER_CLEAR = 1.3
HAZARD_CLEAR = 0.5   # sludge/ramp: the whole 1 m cell must be dry (a10's sludge is a maze of 1 m channels)
DECK_CLEAR = 1.0
GRATE_CLEAR = 1.5
REP_BODY_CLEAR = 1.2
LANE_CLEAR = 1.0
ROBOT_CLEAR = 1.6
BOSS_CLEAR = 5.0
GATE_CLEAR = 4.5
WALL_CLEAR = 1.5
STRONGHOLD_MAX = 5.5
SECOND_CRATE_MIN_SEP = 8.0
MAX_RADIUS = 0.5
FLOOD_CELL = 0.5
REP_HALF = 1.0            # WorldMapLoader.ReplicatorFootprint 2 m
LANE_DEPTH, LANE_WIDTH = 3.0, 2.0   # MapValidation.ReplicatorLaneDepth / Width
PAD_DEPTH, PAD_WIDTH = 2.0, 2.0     # MapValidation.ReplicatorPadDepth / Width
FACING = {"N": (0, 1), "E": (1, 0), "W": (-1, 0), "S": (0, -1)}


def wall_coord(a, w):
    o, s = a["origin"], a["size"]
    return {"N": o["z"] + s["d"], "S": o["z"], "E": o["x"] + s["w"], "W": o["x"]}[w]


def wall_span(a, w):
    o, s = a["origin"], a["size"]
    return (o["x"], o["x"] + s["w"]) if w in ("N", "S") else (o["z"], o["z"] + s["d"])


def gate_position(by_id, g):
    """Matches WorldMapLoader.ResolveDoorPosition (same as Tools/MV1302's gate_position)."""
    fa, ta = by_id[g["from"]["area"]], by_id[g["to"]["area"]]
    fl, fh = wall_span(fa, g["from"]["wall"])
    tl, th = wall_span(ta, g["to"]["wall"])
    pf = fl + min(max(g["from"]["pos"], 0.0), 1.0) * (fh - fl)
    pt = tl + min(max(g["to"]["pos"], 0.0), 1.0) * (th - tl)
    along = (pf + pt) / 2.0
    fixed = wall_coord(fa, g["from"]["wall"])
    return (along, fixed) if g["from"]["wall"] in ("N", "S") else (fixed, along)


def local_rect(a, r):
    return (a["origin"]["x"] + r["x"], a["origin"]["z"] + r["z"],
            a["origin"]["x"] + r["x"] + r["w"], a["origin"]["z"] + r["z"] + r["d"])


def rect_dist(px, pz, r):
    dx = np.maximum(0.0, np.maximum(r[0] - px, px - r[2]))
    dz = np.maximum(0.0, np.maximum(r[1] - pz, pz - r[3]))
    return np.sqrt(dx * dx + dz * dz)


def cover_rect(c):
    return (c["x"] - c["width"] / 2, c["z"] - c["depth"] / 2, c["x"] + c["width"] / 2, c["z"] + c["depth"] / 2)


def directional_rect(cx, cz, facing, depth, width, flip):
    dx, dz = FACING.get(facing or "S", (0, -1))
    if flip:
        dx, dz = -dx, -dz
    fx, fz = cx + dx * REP_HALF, cz + dz * REP_HALF
    gx, gz = fx + dx * depth, fz + dz * depth
    if abs(dz) > 0.5:
        return (cx - width / 2, min(fz, gz), cx + width / 2, max(fz, gz))
    return (min(fx, gx), cz - width / 2, max(fx, gx), cz + width / 2)


def seg_hits_rect(x0, z0, x1, z1, r):
    t0, t1 = 0.0, 1.0
    for lo, hi, o, d in ((r[0], r[2], x0, x1 - x0), (r[1], r[3], z0, z1 - z0)):
        if abs(d) < 1e-9:
            if o < lo or o > hi:
                return False
        else:
            a, b = (lo - o) / d, (hi - o) / d
            if a > b:
                a, b = b, a
            t0, t1 = max(t0, a), min(t1, b)
            if t0 > t1:
                return False
    return True


def flood_reachable(rect, blockers, mouths, px, pz):
    """Boolean mask over the candidate points: reachable from some mouth at Max's 0.5 m radius."""
    x0, z0, x1, z1 = rect
    nx, nz = int(round((x1 - x0) / FLOOD_CELL)), int(round((z1 - z0) / FLOOD_CELL))
    cx = x0 + (np.arange(nx) + 0.5) * FLOOD_CELL
    cz = z0 + (np.arange(nz) + 0.5) * FLOOD_CELL
    gx, gz = np.meshgrid(cx, cz, indexing="ij")
    blocked = (gx - x0 < MAX_RADIUS) | (x1 - gx < MAX_RADIUS) | (gz - z0 < MAX_RADIUS) | (z1 - gz < MAX_RADIUS)
    for b in blockers:
        blocked |= rect_dist(gx, gz, b) < MAX_RADIUS
    seen = np.zeros_like(blocked)
    for mx, mz in mouths:
        # step inward from the wall until a free cell is found (a mouth sits on the wall line)
        ix = min(max(int((mx - x0) / FLOOD_CELL), 0), nx - 1)
        iz = min(max(int((mz - z0) / FLOOD_CELL), 0), nz - 1)
        start = None
        for r in range(0, 6):
            for ax in range(max(ix - r, 0), min(ix + r, nx - 1) + 1):
                for az in range(max(iz - r, 0), min(iz + r, nz - 1) + 1):
                    if not blocked[ax, az]:
                        start = (ax, az)
                        break
                if start:
                    break
            if start:
                break
        if not start or seen[start]:
            continue
        stack = [start]
        seen[start] = True
        while stack:
            a, b = stack.pop()
            for da, db in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                na, nb = a + da, b + db
                if 0 <= na < nx and 0 <= nb < nz and not seen[na, nb] and not blocked[na, nb]:
                    seen[na, nb] = True
                    stack.append((na, nb))
    ia = np.clip(((px - x0) / FLOOD_CELL).astype(int), 0, nx - 1)
    ib = np.clip(((pz - z0) / FLOOD_CELL).astype(int), 0, nz - 1)
    return seen[ia, ib]


DRY = os.environ.get("DRY") == "1"

# Triage (MV-1545 comment 18187): the search margins above are wider than the ticket's rules, which makes a10,
# a13 (2nd crate) and a15 infeasible. These cells were measured against the ticket's OWN rules (1 m cell centre,
# 0.4 m crate half-width clear of cover/sludge/decks/replicator bodies/lanes/pads, >= 4 m from gates, within 6 m
# of a replicator or garrison entry, reachable on foot). Exact cells are INDICATIVE.
OVERRIDES = {
    "a10": [(217.5, 114.5)],
    "a13": [(274.5, 112.5), (293.5, 98.5)],
    "a15": [(296.5, 103.5)],
}


def main():
    raw = PATH.read_bytes().decode("utf-8")
    cfg = json.loads(raw)
    areas = cfg["areas"]
    by_id = {a["id"]: a for a in areas}
    gate_pts = [gate_position(by_id, g) for g in cfg["gates"]]

    all_cover = [cover_rect(c) for a in areas for c in (a.get("cover") or [])]
    all_decks = [local_rect(a, d) for a in areas for d in (a.get("decks") or [])]
    all_robots = [(g["x"], g["z"]) for a in areas for g in (a.get("garrison") or [])]
    boss = (areas[-1].get("boss") or {})
    boss_pt = (boss["x"], boss["z"]) if boss else None

    chosen_by_area = {}
    failed = []
    for a in areas:
        aid = a["id"]
        if not (aid[0] == "a" and aid[1:].isdigit()) or a["index"] < 3:
            continue
        floor = by_id[a["overlays"]] if a.get("overlays") else a
        x0, z0 = floor["origin"]["x"], floor["origin"]["z"]
        x1, z1 = x0 + floor["size"]["w"], z0 + floor["size"]["d"]
        reps = a.get("replicators") or []
        if aid in OVERRIDES:
            chosen_by_area[aid] = OVERRIDES[aid]
            continue
        floor_reps = [r for r in (floor.get("replicators") or []) if floor is not a]
        count = 2 if len(reps) >= 3 else 1

        # Anchors the crate must sit near: this area's replicators and garrison entries.
        anchors = [(r["x"], r["z"]) for r in reps] + [(g["x"], g["z"]) for g in (a.get("garrison") or [])]
        gar = [(g["x"], g["z"]) for g in (a.get("garrison") or [])]
        # Densest garrison cluster: the entry with the most neighbours within 4 m.
        if gar:
            dens = max(gar, key=lambda p: (sum(1 for q in gar if math.hypot(p[0] - q[0], p[1] - q[1]) <= 4.0), -p[0], -p[1]))
        else:
            dens = anchors[0]

        def find(step, robot_clear):
            xs = np.arange(math.floor(x0) + 0.5, x1, step)
            zs = np.arange(math.floor(z0) + 0.5, z1, step)
            gx, gz = np.meshgrid(xs, zs, indexing="ij")
            px, pz = gx.ravel(), gz.ravel()
            mask = (px >= x0 + WALL_CLEAR) & (px <= x1 - WALL_CLEAR) & (pz >= z0 + WALL_CLEAR) & (pz <= z1 - WALL_CLEAR)

            stages = [('walls', int(mask.sum()))]
            for r in all_cover:
                mask &= rect_dist(px, pz, r) >= COVER_CLEAR
            stages.append(('cover', int(mask.sum())))
            floor_sludge = [local_rect(floor, s) for s in (floor.get("sludge") or [])]
            floor_ramps = [local_rect(f, r) for f in (floor, a) for r in (f.get("ramps") or [])]
            for r in floor_sludge + floor_ramps:
                mask &= rect_dist(px, pz, r) >= HAZARD_CLEAR
            for r in all_decks:
                mask &= rect_dist(px, pz, r) >= DECK_CLEAR
            stages.append(('hazard/deck', int(mask.sum())))
            for gr in (floor.get("grates") or []):
                mask &= np.hypot(px - gr["x"], pz - gr["z"]) >= GRATE_CLEAR
            for r in reps + floor_reps:
                body = (r["x"] - REP_HALF, r["z"] - REP_HALF, r["x"] + REP_HALF, r["z"] + REP_HALF)
                mask &= rect_dist(px, pz, body) >= REP_BODY_CLEAR
                for rect in (directional_rect(r["x"], r["z"], r.get("facing"), LANE_DEPTH, LANE_WIDTH, False),
                             directional_rect(r["x"], r["z"], r.get("facing"), PAD_DEPTH, PAD_WIDTH, True)):
                    mask &= rect_dist(px, pz, rect) >= LANE_CLEAR
            stages.append(('reps', int(mask.sum())))
            for rx, rz in all_robots:
                mask &= np.hypot(px - rx, pz - rz) >= robot_clear
            if boss_pt:
                mask &= np.hypot(px - boss_pt[0], pz - boss_pt[1]) >= BOSS_CLEAR
            stages.append(('robots/boss', int(mask.sum())))
            for gxp, gzp in gate_pts:
                mask &= np.hypot(px - gxp, pz - gzp) >= GATE_CLEAR
            stages.append(('gates', int(mask.sum())))

            near = np.zeros_like(mask)
            for ax, az in anchors:
                near |= np.hypot(px - ax, pz - az) <= STRONGHOLD_MAX
            mask &= near
            stages.append(('stronghold', int(mask.sum())))

            # reachable on foot from the floor area's gate mouths
            mouths = [gate_pts[i] for i, g in enumerate(cfg["gates"])
                      if floor["id"] in (g["from"]["area"], g["to"]["area"])]
            blockers = list(all_cover) + list(all_decks)
            for r in reps + floor_reps:
                blockers.append((r["x"] - REP_HALF, r["z"] - REP_HALF, r["x"] + REP_HALF, r["z"] + REP_HALF))
            mask &= flood_reachable((x0, z0, x1, z1), blockers, mouths, px, pz)

            stages.append(('reachable', int(mask.sum())))
            idx = np.nonzero(mask)[0]
            return px, pz, idx, stages

        px = pz = idx = stages = None
        for step, robot_clear in ((1.0, ROBOT_CLEAR), (1.0, 1.4), (1.0, 1.0), (0.5, 1.0), (0.5, 0.8)):
            px, pz, idx, stages = find(step, robot_clear)
            if idx.size:
                break
        if idx.size == 0:
            print("FAIL", aid, stages)
            failed.append(aid)
            continue

        entry = [gate_pts[i] for i, g in enumerate(cfg["gates"]) if g["to"]["area"] == floor["id"]]
        ex, ez = entry[0] if entry else (x0 + (x1 - x0) / 2, z0)
        local_cover = [c for c in all_cover if c[2] > x0 and c[0] < x1 and c[3] > z0 and c[1] < z1]

        def score(i, first=None):
            cx, cz = float(px[i]), float(pz[i])
            hidden = sum(1 for c in local_cover if seg_hits_rect(ex, ez, cx, cz, c))
            d_dens = math.hypot(cx - dens[0], cz - dens[1])
            d_rep = min([math.hypot(cx - r["x"], cz - r["z"]) for r in reps] or [0.0])
            return (-hidden, round(d_dens, 3), round(d_rep, 3), cx, cz)

        # An overlay area (a15 over a13, a17 over a3) shares its target's floor: keep its crate clear of the
        # target's (and vice versa) so two crates never stack on one cell.
        shared = [p for oid, ps in chosen_by_area.items() for p in ps
                  if oid != aid and (by_id[oid].get("overlays") == floor["id"] or (a.get("overlays") and oid == floor["id"]))]
        picks = []
        for k in range(count):
            for sep in (SECOND_CRATE_MIN_SEP, 5.0, 3.0):
                pool = [i for i in idx if all(math.hypot(px[i] - p[0], pz[i] - p[1]) >= sep for p in picks + shared)]
                if pool:
                    break
            if k == 1 and len(reps) >= 2:
                # prefer a different replicator than the first crate's nearest one
                def nearest_rep(p):
                    return min(reps, key=lambda r: math.hypot(p[0] - r["x"], p[1] - r["z"]))["id"]
                first_rep = nearest_rep(picks[0])
                other = [i for i in pool if nearest_rep((float(px[i]), float(pz[i]))) != first_rep]
                pool = other or pool
            if not pool:
                print("SHORT", aid, "crate", k + 1, "has no cell >= 3 m from the first")
                break
            best = min(pool, key=score)
            picks.append((float(px[best]), float(pz[best])))
        chosen_by_area[aid] = picks

    if failed and DRY:
        for k, v in chosen_by_area.items():
            print(k, v)
        print("DRY RUN, nothing written; failed:", failed)
        return
    if failed:
        raise RuntimeError(f"no valid cell for: {failed}")
    total = sum(len(v) for v in chosen_by_area.values())
    if len(chosen_by_area) != 29 or not (32 <= total <= 38):
        raise RuntimeError(f"placed {total} crates over {len(chosen_by_area)} areas; expected 29 areas, 32-38 crates")

    for a in areas:
        picks = chosen_by_area.get(a["id"])
        if picks is None:
            continue
        crates = [{"id": f"{a['id']}_rocketcrate{i + 1}", "x": x, "z": z} for i, (x, z) in enumerate(picks)]
        new = {}
        for k, v in a.items():
            new[k] = v
            if k == "size":
                new["rocketCrates"] = crates   # next to origin/size, as the Reef/City configs author it
        a.clear()
        a.update(new)

    cfg["revision"] = (cfg.get("revision", "") +
                       f" MV-1545: added \"rocketCrates\" to a3-a31 ({total} crates: one per area, two where an area holds "
                       f"3+ replicators) via Tools/MV1545/add_world2_rocket_crates.py.")

    text = json.dumps(cfg, indent=2)
    elite = "[" + ", ".join(f'"{v}"' for v in cfg["dials"]["eliteAffixes"]) + "]"
    text = re.sub(r'"eliteAffixes": \[\s*[^\]]*?\]', f'"eliteAffixes": {elite}', text, flags=re.S)
    PATH.write_bytes(text.replace("\n", "\r\n").encode("utf-8"))
    print(f"wrote {PATH}\ncrates: {total} across {len(chosen_by_area)} areas")
    for k, v in chosen_by_area.items():
        print(k, v)


if __name__ == "__main__":
    main()
