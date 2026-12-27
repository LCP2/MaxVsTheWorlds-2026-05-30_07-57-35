#!/usr/bin/env python3
"""MV-1684: writes <workbook>_PYLONS.xlsx copies (never touches Lee's workbook) with one cell per pylon on its area tab.

Mark: the City legend's own glyph, 'PYn' on fill 00B8D4 (white bold, centred), n = the device's number in its area, with a
cell comment 'feeds <deviceId>'. Worlds whose legend lacks the glyph get one legend row. A moved City pylon's old cell is cleared.
Requires openpyxl (pip install openpyxl). Covers World 1, City and Reef (grid tabs with 'column header = world X, row label = world Z').
World 2's tabs label local coordinates and the Mothership design workbook has no per-area grid: those two are CSV-only (see the ticket).
"""
import json, math, re, subprocess, sys, pathlib
import openpyxl
from openpyxl.comments import Comment
from openpyxl.styles import PatternFill, Font, Alignment

REPO = pathlib.Path(__file__).resolve().parents[2]
WORLDS = REPO / "Assets/_Project/Resources/Worlds"
GAMES = pathlib.Path(r"C:\Users\lee\OneDrive - +61432418785\Documents 1\Claude\Projects\Games")
JOBS = {
    "world1": GAMES / "MVW_World1_Level_Design_V15.xlsx",
    "city": pathlib.Path(r"C:\Dev\Worlds\World3\Design\MVW_World3_City_Level_Map_V18.xlsx"),
    "reef": pathlib.Path(r"C:\Dev\Worlds\World4\Design\MVW_World4_Reef_Level_Map_V3.xlsx"),
}
FILL = PatternFill("solid", fgColor="FF00B8D4")
FONT = Font(color="FFFFFFFF", bold=True)
CENTER = Alignment(horizontal="center", vertical="center")


def load(world, rev=None):
    if rev:
        txt = subprocess.check_output(["git", "show", f"{rev}:Assets/_Project/Resources/Worlds/{world}_config.json"], cwd=REPO)
        return json.loads(txt.decode("utf-8"))
    return json.load(open(WORLDS / f"{world}_config.json", encoding="utf-8"))


def device_numbers(cfg):
    out = {}
    for a in cfg["areas"]:
        sh = a.get("sheds") or ([a["shed"]] if a.get("shed") else [])
        ids = []
        if a.get("hasShed"):
            n = len(sh)
            ids += [f"{a['id']}_shed" if n <= 1 else f"{a['id']}_shed{i+1}" for i in range(n)]
        ids += [d["id"] for d in a.get("replicators", [])]
        ids += [d["id"] for d in a.get("cradles", [])]
        for i, d in enumerate(ids):
            m = re.search(r"(\d+)$", d)
            out[d] = int(m.group(1)) if m and ("_rep" in d or "_shed" in d or "cradle" in d) else i + 1
    return out


def axes(ws):
    """(x_of_col, z_of_row) from the numeric headers / labels, asserting every header agrees (1 cell = 1 m, north up)."""
    cols = [(c.column, int(c.value)) for c in ws[3] if isinstance(c.value, (int, float)) or (isinstance(c.value, str) and c.value.strip().isdigit())]
    rows = [(r, int(ws.cell(r, 1).value)) for r in range(4, ws.max_row + 1)
            if isinstance(ws.cell(r, 1).value, (int, float)) or (isinstance(ws.cell(r, 1).value, str) and ws.cell(r, 1).value.strip().isdigit())]
    c0, x0 = cols[0]
    r0, z0 = rows[0]
    for c, x in cols: assert x == x0 + (c - c0), (ws.title, "column header off", c, x)
    for r, z in rows: assert z == z0 - (r - r0), (ws.title, "row label off", r, z)
    return (lambda x: c0 + (x - x0)), (lambda z: r0 + (z0 - z))


def main():
    for world, src in JOBS.items():
        new = load(world)
        old = load(world, "HEAD") if world == "city" else None
        num = device_numbers(new)
        wb = openpyxl.load_workbook(src)
        report = []
        oldpos = {}
        if old:
            for a in old["areas"]:
                for p in a.get("pylons", []): oldpos[p["id"]] = (a["id"], p["x"], p["z"])
        for a in new["areas"]:
            if a["id"] not in wb.sheetnames: continue
            ws = wb[a["id"]]
            col_of, row_of = axes(ws)
            pyl = [p for p in a.get("pylons", []) if p["feeds"] in num]
            # clear the old cell of every moved City pylon standing in this area
            for p in a.get("pylons", []):
                o = oldpos.get(p["id"])
                if o and o[0] == a["id"] and (o[1], o[2]) != (p["x"], p["z"]):
                    cell = ws.cell(row_of(math.floor(o[2])), col_of(math.floor(o[1])))
                    if isinstance(cell.value, str) and cell.value.startswith("PY"):
                        cell.value = None; cell.comment = None
                        floor = next((n for n in (ws.cell(cell.row, cell.column + d) for d in (1, -1, 2, -2))
                                      if n.value is None and n.fill.fill_type), None)
                        if floor is not None:
                            cell.fill = PatternFill("solid", fgColor=floor.fill.fgColor.rgb)
                            cell.font = Font(); cell.alignment = Alignment()
            if not pyl: continue
            for p in pyl:
                r0, c0 = row_of(math.floor(p["z"])), col_of(math.floor(p["x"]))
                def free(c): return c.value in (None, "") or (isinstance(c.value, str) and c.value.startswith("PY"))
                cell = ws.cell(r0, c0)
                if not free(cell):   # lane arrow / arrival band / robot digit: mark the nearest free cell of the 2.6 m footprint instead
                    for dr, dc in sorted(((i, j) for i in range(-4, 5) for j in range(-4, 5) if (i, j) != (0, 0)), key=lambda t: (t[0]**2 + t[1]**2, t)):
                        n = ws.cell(r0 + dr, c0 + dc)
                        if free(n): cell = n; break
                    else:
                        report.append(f"{world} {a['id']} {p['id']}: no free cell next to {cell.coordinate} ({cell.value!r}), left unmarked")
                        continue
                cell.value = f"PY{num[p['feeds']]}"
                cell.fill, cell.font, cell.alignment = FILL, FONT, CENTER
                cell.comment = Comment(f"feeds {p['feeds']} (pylon {p['id']} at x={p['x']}, z={p['z']})", "PylonPlacer")
            # legend row, where the sheet has no pylon glyph
            has = any(isinstance(c.value, str) and re.fullmatch(r"PYn?", c.value) for row in ws.iter_rows() for c in row)
            if world != "city" and not has:
                for row in ws.iter_rows():
                    for c in row:
                        if isinstance(c.value, str) and c.value.startswith("LEGEND"):
                            r = c.row + 1
                            while ws.cell(r, c.column).value is not None: r += 1
                            g = ws.cell(r, c.column); g.value = "PYn"; g.fill, g.font, g.alignment = FILL, FONT, CENTER
                            d = ws.cell(r, c.column + 1)
                            try: d.value = "pylon powering device n (comment names the device id)"
                            except AttributeError: g.comment = Comment("pylon powering device n (each pylon's comment names the device id)", "PylonPlacer")
                            break
                    else: continue
                    break
        out = src.with_name(src.stem + "_PYLONS.xlsx")
        wb.save(out)
        print(world, "->", out)
        for r in report: print("  ", r)


if __name__ == "__main__":
    main()
