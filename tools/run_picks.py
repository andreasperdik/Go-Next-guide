"""What runs held early, and whether those that held it went further than others like them.

    python tools/run_picks.py <folder of run logs> <output folder>

Reads the file of tools/run_logs.py. A run counts as strong at 50 minutes and 100,000 kills. Every comparison is made
inside one character, one third of armor levels (how far the player is in the game, because unlocked items go with
experience) and one third of "how much was held by then". What is left is still not proof: skill, unlocks and luck are mixed in, and with some 200
things compared, a few stand out by chance. So only differences of 3 standard errors or more are listed.
"""
import collections, json, math, pathlib, statistics, sys

MIN_MINUTES, MIN_KILLS = 50, 100_000
EARLY = 600          # seconds: what was picked in the first ten minutes
ENOUGH = 40          # runs that must have held a thing before it is compared
ITEM_NAMES = {"Buy Now  Pay Later": "Buy Now, Pay Later", "Day-One DLC  The Dash": "Day-One DLC: The Dash"}


def read(path):
    runs = []
    for line in (line for part in sorted(path.glob("part-*.jsonl")) for line in part.open(encoding="utf-8")):
        try:
            r = json.loads(line)
        except ValueError:
            continue   # the last line while the file is still being written
        s = r["stats"]
        names = [ITEM_NAMES.get(n, n) for n in s.get("ilog.names", "").split("/")]
        events, t = [], 0.0
        try:
            for entry in filter(None, s.get("ilog", "").split("/")):
                gap, rest = entry.rsplit(".", 1)
                t += float(gap)
                events.append((t, names[int(rest[:-1])], rest[-1]))
        except (ValueError, IndexError):
            events = []
        maps = []
        try:
            for part in s["ilog.maps"].split("/"):
                maps.append({names[int(i)]: int(n or 1) for i, _, n in (x.partition("*") for x in part.split(":", 1)[1].split("+"))})
            worn = [dict((k, int(v)) for k, v in (x.rsplit(":", 1) for x in part.split("+"))) for part in s["ilog.mapw"].split("/")]
        except (KeyError, IndexError, ValueError):
            maps, worn = [], []
        r.update(events=events, maps=maps, worn=worn, strong=r["minutes"] >= MIN_MINUTES and r["kills"] >= MIN_KILLS)
        runs.append(r)
    return runs


def compare(runs, things, size):
    """For each thing: how much more often runs that had it were strong, inside strata of character and size."""
    by = collections.defaultdict(list)
    for r in runs:
        by[r["character"]].append(r)
    def thirds(group, key):
        group = sorted(group, key=key)
        third = max(1, len(group) // 3)
        return [s for s in (group[:third], group[third:2 * third], group[2 * third:]) if s]

    experience = lambda r: sum(float(v) for k, v in r["stats"].items() if k.startswith("arm."))
    strata = [s for group in by.values() for level in thirds(group, experience) for s in thirds(level, size)]
    held = [[(things(r), r["strong"]) for r in s] for s in strata]
    count = collections.Counter(x for s in held for had, _ in s for x in had)
    result = []
    for x, n in count.items():
        if n < ENOUGH or n > len(runs) - ENOUGH:
            continue
        # Mantel-Haenszel: a weighted difference of the two shares, and its test.
        weight = difference = expected = observed = variance = 0.0
        for s in held:
            a = sum(strong for had, strong in s if x in had)
            with_it = sum(x in had for had, _ in s)
            without = len(s) - with_it
            total = sum(strong for _, strong in s)
            if not with_it or not without or len(s) < 2:
                continue
            w = with_it * without / len(s)
            weight += w
            difference += w * (a / with_it - (total - a) / without)
            observed += a
            expected += with_it * total / len(s)
            variance += with_it * without * total * (len(s) - total) / (len(s) ** 2 * (len(s) - 1))
        if weight and variance:
            result.append({"name": x, "had": n, "points": round(100 * difference / weight, 1), "z": round((observed - expected) / math.sqrt(variance), 1)})
    return sorted(result, key=lambda e: -e["points"])


def main(path, out):
    runs = read(path)
    mapped = [r for r in runs if r["maps"]]
    logged = [r for r in runs if r["events"]]
    at_map1 = lambda r: sum(r["maps"][0].values())
    early = lambda r: [n for t, n, source in r["events"] if t <= EARLY and source != "r"]
    result = {
        "runs": len(runs), "finishedMap1": len(mapped), "strong": sum(r["strong"] for r in runs),
        "strongShareAfterMap1": round(sum(r["strong"] for r in mapped) / max(1, len(mapped)), 3),
        "itemsAtMap1": compare(mapped, lambda r: set(r["maps"][0]), at_map1),
        "weaponsAtMap1": compare(mapped, lambda r: set(r["worn"][0]), at_map1),
        "itemsInFirstTenMinutes": compare(logged, lambda r: set(early(r)), lambda r: len(early(r))),
        "characters": {},
    }
    by = collections.defaultdict(list)
    for r in runs:
        by[r["character"]].append(r)
    for name, group in sorted(by.items()):
        strong = [r for r in group if r["strong"] and r["events"]]
        first = collections.defaultdict(list)
        for r in strong:
            seen = {}
            for t, item, source in r["events"]:
                if source != "r":
                    seen.setdefault(item, t)
            for item, t in seen.items():
                first[item].append(t / 60)
        had = [r for r in group if r["maps"]]
        entry = {"runs": len(group), "strong": sum(r["strong"] for r in group), "finishedMap1": len(had),
            # The order in which strong runs first got what at least a third of them had: description, not advice.
            "order": [{"name": i, "minute": round(statistics.median(m), 1), "share": round(len(m) / len(strong), 2)}
                      for i, m in sorted(first.items(), key=lambda x: statistics.median(x[1])) if len(m) * 3 >= len(strong) and len(strong) >= 5][:30]}
        if len(had) >= 2 * ENOUGH:
            entry["itemsAtMap1"] = [e for e in compare(had, lambda r: set(r["maps"][0]), at_map1) if abs(e["z"]) >= 2]
            entry["weaponsAtMap1"] = compare(had, lambda r: set(r["worn"][0]), at_map1)
        result["characters"][name] = entry
    out.mkdir(parents=True, exist_ok=True)
    (out / "run-picks.json").write_text(json.dumps(result, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    (out / "run-picks.md").write_text(page(result), encoding="utf-8")
    print(f"{len(runs)} runs, {len(mapped)} finished map 1, {result['strong']} strong")


def page(d):
    row = lambda e: f"| {e['name']} | {e['had']} | {e['points']:+} | {e['z']:+} |"
    table = lambda entries: ["| Held | Runs | Strong more often (points) | z |", "|---|---|---|---|"] + [row(e) for e in entries]
    L = ["# What runs held early", "", f"{d['runs']} runs of 10 minutes or more, {d['finishedMap1']} finished map 1, {d['strong']} were strong "
         f"(50 minutes and 100,000 kills). Of those that finished map 1, {round(100 * d['strongShareAfterMap1'])}% became strong.", "",
         "Each row compares runs that had the thing with runs that didn't, inside the same character, similar armor levels and a similar amount held. "
         "It is a difference between runs, not proof that the item caused it. Only rows with |z| of 3 or more are shown.", ""]
    for title, key in (("Items at the end of map 1", "itemsAtMap1"), ("Weapons at the end of map 1", "weaponsAtMap1"), ("Items picked in the first 10 minutes", "itemsInFirstTenMinutes")):
        clear = [e for e in d[key] if abs(e["z"]) >= 3]
        L += [f"## {title}", ""] + (table(clear) if clear else ["Nothing stands out."]) + [""]
    L += ["## Per character", "", "Small groups: |z| of 3 or more only."]
    for name, c in d["characters"].items():
        L += ["", f"### {name}: {c['runs']} runs, {c['strong']} strong", ""]
        clear = [e for e in c.get("itemsAtMap1", []) + c.get("weaponsAtMap1", []) if abs(e["z"]) >= 3]
        L += table(clear) if clear else ["No clear difference after map 1."]
        if c["order"]:
            L += ["", "Order in strong runs (median minute, share that got it): " + ", ".join(f"{o['name']} {o['minute']:.0f} ({round(100 * o['share'])}%)" for o in c["order"])]
    return "\n".join(L) + "\n"


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
