# MV-1684 throwaway check (AC3/AC4): per-world pylon counts per device from the shipped JSON, and every CSV row's walkingM >= 10.
import csv, json, re, pathlib
W = pathlib.Path(__file__).resolve().parents[2] / "Assets/_Project/Resources/Worlds"
CSV = pathlib.Path(r"C:\Dev\MaxVsTheWorlds-Images\pylons")
def need(world, aid):
    n = int(re.search(r"\d+", aid).group())
    return {"world1": 1, "world2": 2 if n >= 15 else 1, "reef": 2, "mothership": 3 if n >= 16 else 2}.get(world)
for world in ["world1", "world2", "reef", "mothership"]:
    cfg = json.load(open(W / f"{world}_config.json", encoding="utf-8"))
    feeds = {}
    for a in cfg["areas"]:
        for p in a.get("pylons", []): feeds[p["feeds"]] = feeds.get(p["feeds"], 0) + 1
    devs = []
    for a in cfg["areas"]:
        sh = a.get("sheds") or ([a["shed"]] if a.get("shed") else [])
        if a.get("hasShed"):
            devs += [(f"{a['id']}_shed" if len(sh) <= 1 else f"{a['id']}_shed{i+1}", a["id"]) for i in range(len(sh))]
        devs += [(d["id"], a["id"]) for d in a.get("replicators", [])] + [(d["id"], a["id"]) for d in a.get("cradles", [])]
    ok = [d for d, a in devs if feeds.get(d, 0) == need(world, a)]
    bad = [(d, feeds.get(d, 0), need(world, a)) for d, a in devs if feeds.get(d, 0) != need(world, a)]
    print(f"{world}: devices={len(devs)} with required count={len(ok)} short/other={len(bad)} {bad}")
for f in sorted(CSV.glob("*_pylons.csv")):
    rows = list(csv.DictReader(open(f, encoding="utf-8")))
    placed = [r for r in rows if r["pylonId"] != "NEEDS HAND PLACEMENT"]
    hand = [r["feeds"] for r in rows if r["pylonId"] == "NEEDS HAND PLACEMENT"]
    low = [r["pylonId"] for r in placed if float(r["walkingM"]) < 10]
    print(f"{f.name}: rows={len(placed)} walkingM<10: {low} hand={hand} moved={sum(r['moved']=='1' for r in placed)} minWalking={min(float(r['walkingM']) for r in placed)}")
