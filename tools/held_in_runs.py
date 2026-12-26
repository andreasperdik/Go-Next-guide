"""Sum up which weapons and items strong runs held at their end, from the file that leaderboard_runs.py writes.

    python tools/held_in_runs.py <runs file>

Writes src/GoNextAdvisor.Core/Data/held-in-runs.json. A strong run is defined in leaderboard_builds.py. "Others" are
runs of 25 minutes or more that were not strong, because short runs hold few items of any kind. This shows what good
players end up with. It doesn't prove that a part makes a run strong.
"""
import collections, json, pathlib, sys
from leaderboard_builds import DATA

OTHERS_FROM, LONG_FROM = 25, 50   # minutes


def main(source):
    runs = json.loads(pathlib.Path(source).read_text(encoding="utf-8"))
    strong = [r for r in runs if r["strong"]]
    others = [r for r in runs if not r["strong"] and r["minutes"] >= OTHERS_FROM]
    held = lambda part: {n: [sum(n in r[part] for r in strong), sum(n in r[part] for r in others)]
                         for n in sorted({n for r in strong + others for n in r[part]})}
    characters = {c: {"strong": sum(r["character"] == c for r in strong),
                      "weapons": dict(collections.Counter(w for r in strong if r["character"] == c for w in r["weapons"]).most_common())}
                  for c in sorted({r["character"] for r in strong})}
    long = [r for r in runs if r["minutes"] >= LONG_FROM]
    counts = {str(n): [sum(r["strong"] for r in g), len(g)] for n in range(1, 5) if (g := [r for r in long if len(r["weapons"]) == n])}
    out = {"strong": len(strong), "others": len(others), "weapons": held("weapons"), "items": held("items"), "characters": characters, "longRunsByWeapons": counts}
    (DATA / "held-in-runs.json").write_text(json.dumps(out, ensure_ascii=False, separators=(",", ":")).replace('},"', '},\n"') + "\n", encoding="utf-8")
    print(out["strong"], out["others"], counts)


if __name__ == "__main__":
    main(sys.argv[1])
