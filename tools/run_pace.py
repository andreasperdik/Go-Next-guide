"""Work out how a usual run goes, from runs on the public leaderboard: kills and levels by minute, hits taken, max HP,
how fast damage grows, and how much of all damage some items do. Growth.cs and BossWaves.cs hold the results.

    python tools/run_pace.py [number of runs]

It reads runs from the whole board, best to worst, and prints medians only. Nothing about a player is printed or saved.
"""
import collections, concurrent.futures, math, statistics, sys
from leaderboard_builds import APP, BOARD, ITEM_NAMES, get, pairs

MINUTES = [1, 4, 7, 10, 13, 16, 19, 22, 25, 28, 31, 34, 37, 40, 50, 60]
SHARES = ["Wombo Combo", "Hot Skull", "Ice Cube Tray", "Bowling Ball", "Porcupine Panic", "Banana Phone"]
ENOUGH = 10


def timeline(text):
    """One dict for each minute. t seconds, k kills, l levels, b hits taken, h max HP gained, m map, d 100 x log10 of how often the total damage multiplied."""
    head = text.split("#")[0].split("|")   # other lists follow after a "#"
    names = head[3].split(",")
    cells = [(row.split(",") + [""] * len(names))[:len(names)] for row in head[4].strip().split(";") if row]
    return [dict(zip(names, (float(c or 0) for c in row))) for row in cells]


def main(count):
    page = lambda o: get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset={o}")
    first = page(0)
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        rows = [r for p in [first, *pool.map(page, range(100, first["total"], 100))] for r in p["rows"] if r.get("weapons") and r["timeSec"] >= 180]
    rows.sort(key=lambda r: -r["kills"])
    chosen = [rows[round(i * (len(rows) - 1) / (count - 1))] for i in range(count)] if len(rows) > count else rows

    def details(row):
        try:
            return get(f"/v1/boards/{BOARD}/players/{row['steamId']}?appId={APP}").get("row") or {}
        except OSError:
            return {}
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        full = [d for d in pool.map(details, chosen) if d]

    kills, levels, hits, health = (collections.defaultdict(list) for _ in range(4))
    chests, curves = [], []
    growth, shares, used = collections.defaultdict(list), collections.defaultdict(list), 0
    for run in full:
        items, dealt = {ITEM_NAMES.get(k, k): v for k, v in pairs(run.get("items")).items()}, pairs(run.get("damage"))
        total = sum(dealt.values())
        for name in SHARES:
            if total and items.get(name):
                shares[name].append(dealt.get("1" + name, 0) / total / items[name])
        try:
            minutes = timeline(run["extra"])
        except (KeyError, IndexError, ValueError):
            continue
        used += 1
        time, sums, done = 0, collections.Counter(), []
        curve = {"k": {}, "l": {}}
        curves.append(curve)
        for m in minutes:
            time += m["t"]
            sums.update({k: m[k] for k in "klbhd"})
            if m["t"] < 59:
                continue
            at = round(time / 60)
            for name, by in (("k", kills), ("l", levels), ("b", hits), ("h", health)):
                by[at].append(sums[name])
                if name in curve:
                    curve[name][at] = sums[name]
            done.append((at, sums["m"], 10 ** (sums["d"] / 100), m.get("m", 0)))
        # Damage in each minute, from one minute to the next on the same map.
        dealt_in = [(at, new, total - before) for (at, _, total, new), before in zip(done, [0] + [d[2] for d in done])]
        maps = 0
        for (at, _, a), (_, new, b) in zip(dealt_in, dealt_in[1:]):
            if new:
                maps += 1
            elif a > 0 and b > 0:
                growth["later maps" if maps else "to 3:00" if at < 3 else "to 6:00" if at < 6 else "after 6:00"].append(math.log(b / a))
        stats = dict(p.split("=", 1) for p in run["extra"].split("#", 1)[1].replace("\n", ",").split(",") if "=" in p)
        if float(stats.get("obj.chestTotal", 0)) > 0 and float(stats.get("tMap", 0)) >= 300:
            chests.append(float(stats["obj.chestsOpened"]) / float(stats["tMap"]) * 60)
    print(f"{used} runs with a timeline, of {len(rows)} on the board")
    for name, by in (("kills", kills), ("levels", levels), ("hits taken", hits), ("max HP gained", health)):
        print(name, {m: round(statistics.median(by[m])) for m in MINUTES if len(by[m]) >= ENOUGH})
    # Only strong runs last long, so the middle of the runs still going jumps. Here each step is the middle
    # of the growth in runs that lasted through it.
    for name, title in (("k", "kills"), ("l", "levels")):
        at, steps = 0, {}
        for a, b in zip([0] + MINUTES, MINUTES):
            both = [c[name][b] - c[name].get(a, 0) for c in curves if b in c[name] and (a == 0 or a in c[name])]
            if len(both) >= ENOUGH:
                ratio = [c[name][b] / c[name][a] for c in curves if a and b in c[name] and c[name].get(a)]
                at = at * statistics.median(ratio) if at else statistics.median(both)
                steps[b] = round(at)
        print(title, "step by step", steps)
    print("runs still going", {m: len(kills[m]) for m in MINUTES})
    print("damage in a minute against the one before", {k: (*(round(math.exp(q), 2) for q in statistics.quantiles(v, n=4)), len(v)) for k, v in growth.items()}, "(lower quarter, middle, upper quarter, minutes)")
    print("chests opened per minute", round(statistics.median(chests), 2), len(chests))
    print("share of all damage per copy", {k: (round(statistics.median(v), 5), len(v)) for k, v in shares.items()})


if __name__ == "__main__":
    main(int(sys.argv[1]) if len(sys.argv) > 1 else 240)
