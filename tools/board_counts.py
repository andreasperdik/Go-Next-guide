"""Refresh, in every written build, how many of the character's strong runs held each part.

    python tools/board_counts.py <runs file>

A weapon counts as held also when a run held a variant of it.
"""
import json, pathlib, sys
from leaderboard_builds import DATA


def main(source):
    runs = json.loads(pathlib.Path(source).read_text(encoding="utf-8"))
    original = {w["name"]: w["variantOf"] for w in json.loads((DATA / "weapons.json").read_text(encoding="utf-8")) if w.get("variantOf")}
    names = {w["type"]: w["name"] for w in json.loads((DATA / "weapons.json").read_text(encoding="utf-8"))}
    original = {k: names.get(v, v) for k, v in original.items()}
    path = DATA / "character-builds.json"
    builds = json.loads(path.read_text(encoding="utf-8"))
    for b in builds:
        strong = [r for r in runs if r["strong"] and r["character"] == b["character"]]
        held = [set(r["weapons"]) | {original[w] for w in r["weapons"] if w in original} | set(r["items"]) for r in strong]
        b["board"] = {"strongRuns": len(strong), "held": {p: sum(p in h for h in held) for p in b["weapons"] + b["items"] + b["rare"]},
                      "allWeapons": sum(all(w in h for w in b["weapons"]) for h in held)}
    path.write_text(json.dumps(builds, ensure_ascii=False, indent=1), encoding="utf-8")
    print(len(builds), "builds")


if __name__ == "__main__":
    main(sys.argv[1])
