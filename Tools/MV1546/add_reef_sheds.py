#!/usr/bin/env python3
"""MV-1546: adds 7 robot-making sheds ("hasShed" + "shed") to Reef (world3_config.json) areas that have none.

Candidate areas are tried in a fixed spread-out order; the first 7 with a valid cell win. Boss areas (a15, a26)
and the final area (a30) are never candidates. Existing sheds, gates, cover and the route are untouched.
A shed sits on a 0.5 m cell centre clear of: cover (>= 4.5 m, MapValidation SpawnRadius 3.5 + SpawnClearance
0.8 plus margin), garrison (>= 4.5), gate points (>= 4.0: shed half-width + the 2 m doorway rule), the area walls
(>= 6, the multi-shed margin, relaxed stepwise to 2.5 only where an area has no cell), every other authored point/rect, bosses (>= 8); it is reachable on
foot and placed as far from the area's entry gate as those rules allow. "produces" copies the nearest existing
Reef shed (all 13 share one value). Deterministic. Run: python Tools/MV1546/add_reef_sheds.py
"""
import json, math, pathlib, re, sys
import numpy as np

REPO = pathlib.Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "Tools" / "MV1545"))
import add_world2_rocket_crates as h  # gate_position, rect_dist, cover_rect, local_rect, flood_reachable

PATH = REPO / "Assets/_Project/Resources/Worlds/world3_config.json"
ORDER = [2, 5, 8, 12, 17, 21, 28, 10, 13, 19, 22, 24, 6, 3]
WANT = 7
MAX_MOVED = 2   # garrison entries one new shed may displace (moved the minimum distance, see relocate())
POINT_LISTS = ("partsCaches", "rocketCrates", "canisters", "vaults", "challenges", "repairBays")


def relocate(a, g, shed, cover, others):
    """Nearest 0.5 m cell (>= 4.4 m from the shed, >= 2.0 m from every cover piece, >= 1.8 m from the area's other
    robots, >= 1.5 m inside the walls, dry) to the displaced robot's own position."""
    x0, z0 = a["origin"]["x"], a["origin"]["z"]
    x1, z1 = x0 + a["size"]["w"], z0 + a["size"]["d"]
    xs = np.arange(math.floor(x0) + 0.5, x1, 0.5)
    zs = np.arange(math.floor(z0) + 0.5, z1, 0.5)
    gx, gz = np.meshgrid(xs, zs, indexing="ij")
    px, pz = gx.ravel(), gz.ravel()
    m = (px >= x0 + 1.5) & (px <= x1 - 1.5) & (pz >= z0 + 1.5) & (pz <= z1 - 1.5)
    m &= np.hypot(px - shed[0], pz - shed[1]) >= 4.4
    for r in cover:
        m &= h.rect_dist(px, pz, r) >= 2.0
    for ox, oz in others:
        m &= np.hypot(px - ox, pz - oz) >= 1.8
    for r in a.get("sludge") or []:
        m &= h.rect_dist(px, pz, h.local_rect(a, r)) >= 1.0
    idx = np.nonzero(m)[0]
    if not idx.size:
        raise RuntimeError(f"no cell to move a displaced {g['kind']} in {a['id']}")
    i = min(idx, key=lambda i: (round(math.hypot(px[i] - g["x"], pz[i] - g["z"]), 3), px[i], pz[i]))
    return float(px[i]), float(pz[i])


def main():
    cfg = json.loads(PATH.read_bytes().decode("utf-8"))
    areas = cfg["areas"]
    by_id = {a["id"]: a for a in areas}
    gates = cfg["gates"]
    gpts = [h.gate_position(by_id, g) for g in gates]
    cover = [h.cover_rect(c) for a in areas for c in a.get("cover") or []]
    bosses = [(a["boss"]["x"], a["boss"]["z"]) for a in areas if a.get("boss")]
    robots = [(g["x"], g["z"]) for a in areas for g in a.get("garrison") or []]
    existing = [(a["shed"]["x"], a["shed"]["z"]) for a in areas if a.get("shed")]
    produces = areas[1]["shed"]["produces"]
    chosen = {}
    for n in ORDER:
        if len(chosen) == WANT:
            break
        a = by_id[f"a{n}"]
        if a.get("shed") or a.get("boss"):
            continue
        x0, z0 = a["origin"]["x"], a["origin"]["z"]
        x1, z1 = x0 + a["size"]["w"], z0 + a["size"]["d"]
        best = None
        for wall, clr, gate in ((6.0, 4.5, 4.0), (5.0, 4.5, 4.0), (4.5, 4.4, 3.5), (3.5, 4.4, 3.2), (2.5, 4.35, 3.2), (2.0, 4.35, 3.2)):
            xs = np.arange(math.floor(x0) + 0.5, x1, 0.5)
            zs = np.arange(math.floor(z0) + 0.5, z1, 0.5)
            gx, gz = np.meshgrid(xs, zs, indexing="ij")
            px, pz = gx.ravel(), gz.ravel()
            m = (px >= x0 + wall) & (px <= x1 - wall) & (pz >= z0 + wall) & (pz <= z1 - wall)
            for r in cover:
                m &= h.rect_dist(px, pz, r) >= clr
            own = [(g["x"], g["z"]) for g in a.get("garrison") or [] if g.get("level", 0) == 0]
            conflicts = np.zeros(px.shape, dtype=int)
            for rx, rz in own:
                conflicts += (np.hypot(px - rx, pz - rz) < clr).astype(int)
            for gxp, gzp in gpts:
                m &= np.hypot(px - gxp, pz - gzp) >= gate
            for bx, bz in bosses:
                m &= np.hypot(px - bx, pz - bz) >= 8.0
            for sx, sz in existing:
                m &= np.hypot(px - sx, pz - sz) >= 11.0
            for k in POINT_LISTS:
                for p in a.get(k) or []:
                    m &= np.hypot(px - p["x"], pz - p["z"]) >= 2.5
            for p in a.get("decor") or []:
                m &= np.hypot(px - p["x"], pz - p["z"]) >= 2.5 + max(p.get("w", 0), p.get("d", 0)) / 2
            for k in ("sludge", "currents"):
                for r in a.get(k) or []:
                    m &= h.rect_dist(px, pz, h.local_rect(a, r)) >= 1.5
            for d in a.get("decks") or []:
                m &= h.rect_dist(px, pz, h.local_rect(a, d)) >= 2.0
            # MV1301ReefCurrentLanesTests: every clam (shed) must sit within 4 m of one of its area's current lanes
            lanes = [h.local_rect(a, r) for r in a.get("currents") or []]
            if not lanes:
                continue
            near = np.zeros_like(m)
            for r in lanes:
                d = h.rect_dist(px, pz, r)
                near |= d <= 3.9
            m &= near
            mouths = [gpts[i] for i, g in enumerate(gates) if a["id"] in (g["from"]["area"], g["to"]["area"])]
            m &= h.flood_reachable((x0, z0, x1, z1), cover, mouths, px, pz)
            idx = np.array([], dtype=int)
            for k in range(0, MAX_MOVED + 1):
                idx = np.nonzero(m & (conflicts <= k))[0]
                if idx.size:
                    break
            if idx.size:
                entry = [gpts[i] for i, g in enumerate(gates) if g["to"]["area"] == a["id"]][0]
                i = max(idx, key=lambda i: (round(math.hypot(px[i] - entry[0], pz[i] - entry[1]), 3), -px[i], -pz[i]))
                best = (float(px[i]), float(pz[i]))
                best_clr = clr
                break
        if not best:
            print("SKIP", a["id"], "no valid cell")
            continue
        chosen[a["id"]] = best
        moved = []
        for g in a.get("garrison") or []:
            if math.hypot(g["x"] - best[0], g["z"] - best[1]) < best_clr:
                moved.append(g)
        for g in moved:
            ox, oz = g["x"], g["z"]
            nx, nz = relocate(a, g, best, cover, [(q["x"], q["z"]) for q in a["garrison"] if q is not g])
            g["x"], g["z"] = nx, nz
            print("  moved", a["id"], g["kind"], (ox, oz), "->", (nx, nz))
        existing.append(best)
    if len(chosen) != WANT:
        raise RuntimeError(f"only {len(chosen)} areas placed: {chosen}")
    for aid, (x, z) in chosen.items():
        a = by_id[aid]
        new = {}
        for k, v in a.items():
            if k == "hasShed":
                continue
            new[k] = v
            if k == "sludge" or (k == "rocketCrates" and "sludge" not in a):
                new["hasShed"] = True
                new["shed"] = {"id": f"{aid}_shed", "x": x, "z": z, "produces": produces}
        if "shed" not in new:
            raise RuntimeError(f"no insertion point in {aid}")
        a.clear(); a.update(new)
    cfg["revision"] += (f" MV-1546: added a shed to {len(chosen)} areas ({', '.join(chosen)}; 13 -> 20 sheds) "
                        "via Tools/MV1546/add_reef_sheds.py.")
    text = json.dumps(cfg, indent=1)
    PATH.write_bytes((text + chr(10)).encode("utf-8"))
    for k, v in chosen.items():
        print(k, v)


if __name__ == "__main__":
    main()
