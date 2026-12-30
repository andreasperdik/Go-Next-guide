"""Read this week's solo leaderboard on gonextgame.com and sum up what strong runs hold, per character.

    python tools/leaderboard_builds.py <output folder>

Writes leaderboard-builds.json and leaderboard-builds.md. Player names and Steam ids are never written.
The board resets every Friday at 19:00 UTC. A row shows the end of each player's best run. The best three also get what they held after each map, but not the order of the picks.
"""
import collections, concurrent.futures, datetime, json, pathlib, statistics, sys, time, urllib.request

SITE, APP, BOARD = "https://gonextgame.com", 5064170, "kills"
MIN_SECONDS, MIN_KILLS, ENOUGH = 3000, 100_000, 5   # a strong run; runs needed before a character's list means much
DATA = pathlib.Path(__file__).resolve().parent.parent / "src/GoNextAdvisor.Core/Data"
# The site writes two item names differently from the game's files.
ITEM_NAMES = {"Buy Now  Pay Later": "Buy Now, Pay Later", "Day-One DLC  The Dash": "Day-One DLC: The Dash"}
# A variant replaces its original. Pairs worked out from the texts, checked on the board: never held together.
WEAPONS = json.loads((DATA / "weapons.json").read_text(encoding="utf-8"))
NAMES = {w["type"]: w["name"] for w in WEAPONS}
VARIANTS = {w["name"]: NAMES[w["variantOf"]] for w in WEAPONS if w.get("variantOf")}


def get(path):
    for attempt in range(3):
        try:
            req = urllib.request.Request(SITE + path, headers={"Accept": "application/json", "User-Agent": "Mozilla/5.0"})
            with urllib.request.urlopen(req, timeout=30) as r:
                return json.load(r)
        except OSError:
            if attempt == 2:
                raise
            time.sleep(2)


def pairs(text):
    """ "Drill:126,Whip:150" -> {"Drill": 126.0, "Whip": 150.0} """
    return {k: float(v) for k, _, v in (p.rpartition(":") for p in (text or "").split(",")) if k}


def maps(extra, weapon):
    """What a run held at the end of each map it finished, from the run log that the game sends with a score.

    After the first "#" come statistics: ilog.names lists items, ilog.maps has "<next map>:<item number>*<copies>+..."
    per finished map, ilog.mapw the weapons with their levels and ilog.mapt the second at which each map ended.
    Rows copied from Steam have none of this.
    """
    stats = dict(p.split("=", 1) for p in (extra or "").partition("#")[2].replace("\n", ",").split(",") if "=" in p)
    try:
        names = stats["ilog.names"].split("/")
        held = [{names[int(i)]: int(n or 1) for i, _, n in (t.partition("*") for t in part.split(":", 1)[1].split("+"))} for part in stats["ilog.maps"].split("/")]
        worn = [{weapon(k): int(v) for k, v in (t.rsplit(":", 1) for t in part.split("+"))} for part in stats["ilog.mapw"].split("/")]
        ends = [int(float(t)) for t in stats["ilog.mapt"].split("/")]
    except (KeyError, IndexError, ValueError):
        return []
    if not len(held) == len(worn) == len(ends):
        return []
    return [{"minutes": round(t / 60), "weapons": w, "items": dict(sorted(((ITEM_NAMES.get(k, k), v) for k, v in i.items()), key=lambda x: -x[1]))}
            for t, w, i in zip(ends, worn, held)]


def best_runs(rows, character, weapon, lit):
    """The three runs with the most kills of one character, strong or not, with what they held after each map."""
    result = []
    for r in sorted((r for r in rows if r["character"] == character), key=lambda r: -r["kills"])[:3]:
        try:
            full = get(f"/v1/boards/{BOARD}/players/{r['steamId']}?appId={APP}").get("row") or {}
        except OSError:
            full = {}
        time.sleep(0.5)
        result.append({"kills": r["kills"], "minutes": round(r["timeSec"] / 60), "weapons": r["w"],
            "items": dict(sorted(r["i"].items(), key=lambda x: -x[1])), "astronomy": lit(r),
            "maps": maps(full.get("extra"), weapon) if full.get("kills") == r["kills"] else []})
    return result


def main(out):
    catalog = get("/catalog.json")
    weapon = lambda k: NAMES.get(k) or catalog["weapons"].get(k, {}).get("name", k)   # the site has no name for Phantom Blades
    first = get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset=0")
    offsets = range(100, first["total"], 100)
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        pages = [first, *pool.map(lambda o: get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset={o}"), offsets)]
    rows = {r["steamId"]: r for p in pages for r in p["rows"] if r.get("weapons")}
    strong = sorted((r for r in rows.values() if r["timeSec"] >= MIN_SECONDS and r["kills"] >= MIN_KILLS), key=lambda r: -r["kills"])
    if not strong:
        sys.exit("No strong run on the board yet. It resets every Friday at 19:00 UTC, so try again later.")

    def damage(row):
        d = get(f"/v1/boards/{BOARD}/players/{row['steamId']}?appId={APP}").get("row") or {}
        return pairs(d.get("damage")) if d.get("kills") == row["kills"] else {}
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for row, dealt in zip(strong, pool.map(damage, strong)):
            row["dealt"] = dealt
    for r in rows.values():
        r["w"] = {weapon(k): int(v) for k, v in pairs(r["weapons"]).items()}
        r["i"] = {ITEM_NAMES.get(k, k): int(v) for k, v in pairs(r["items"]).items()}
    others = [set(ITEM_NAMES.get(k, k) for k in pairs(r["items"])) for r in rows.values() if r["kills"] < MIN_KILLS and r["timeSec"] >= 1500]

    modifiers = [a["name"] for a in catalog["astronomy"].values()]
    lit = lambda r: [n for bit, n in enumerate(modifiers) if int(r.get("astronomy") or 0) >> bit & 1]

    def source(k):
        kind, k = k[0], k[1:]
        if kind == "0": return weapon(k)
        if kind == "4": return catalog["astronomy"].get(k.lower(), {}).get("name", k) + " (Astronomy)"
        if kind == "3": return catalog["passives"].get(k, {}).get("name", k)
        if k == "CharacterPassive": return "Character passive"
        return ITEM_NAMES.get(k, catalog["rows"].get(k, {}).get("name", k.lstrip("@")))

    def top(counter, n, total):
        return [{"name": k, "runs": c, "of": total} for k, c in counter.most_common(n)]

    def summary(runs):
        shares = collections.Counter()
        known = [r for r in runs if r["dealt"]]
        for r in known:
            whole = sum(r["dealt"].values())
            for k, v in r["dealt"].items():
                shares[source(k)] += v / whole / len(known)
        copies = collections.Counter()
        for r in runs:
            for k, v in r["i"].items():
                copies[k] += v / sum(r["i"].values()) / len(runs)
        return {"runs": len(runs), "medianKills": int(statistics.median(r["kills"] for r in runs)),
            "medianMinutes": round(statistics.median(r["timeSec"] for r in runs) / 60),
            "weapons": top(collections.Counter(w for r in runs for w in r["w"]), 8, len(runs)),
            "weaponsHeld": dict(sorted(collections.Counter(len(r["w"]) for r in runs).items())),
            "mostCopied": [{"name": k, "shareOfCopies": round(v, 3), "runs": sum(k in r["i"] for r in runs)} for k, v in copies.most_common(10)],
            "damageShare": [{"name": k, "share": round(v, 3)} for k, v in shares.most_common(6)]}

    by = collections.defaultdict(list)
    for r in strong:
        by[r["character"]].append(r)
    held = lambda n: (sum(n in r["i"] for r in strong) / len(strong), sum(n in o for o in others) / max(1, len(others)))
    names = {n for r in strong for n in r["i"]}
    marks = sorted(({"name": n, "strong": round(held(n)[0], 2), "others": round(held(n)[1], 2)} for n in names), key=lambda x: x["others"] - x["strong"])[:15]
    written = {b["character"]: b for b in json.loads((DATA / "character-builds.json").read_text(encoding="utf-8"))}
    characters = {}
    for name, b in written.items():
        runs = by.get(name, [])
        entry = summary(runs) if runs else {"runs": 0}
        entry["enoughRuns"] = len(runs) >= ENOUGH
        entry["bestRuns"] = best_runs(rows.values(), name, weapon, lit)
        entry["writtenWeapons"] = {w: sum(w in {VARIANTS.get(x, x) for x in r["w"]} for r in runs) for w in b["weapons"]}
        characters[name] = entry
    result = {"source": SITE, "read": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d %H:%M UTC"), "board": "solo, full game, this week",
        "playersOnBoard": len(rows), "strongRun": f"at least {MIN_SECONDS // 60} minutes and {MIN_KILLS:,} kills", "variants": VARIANTS,
        "overall": summary(strong) | {"characters": top(collections.Counter(r["character"] for r in strong), 10, len(strong)),
            "astronomy": top(collections.Counter(m for r in strong for m in lit(r)), 9, len(strong)), "itemsThatSetThemApart": marks}, "characters": characters}
    out.mkdir(parents=True, exist_ok=True)
    (out / "leaderboard-builds.json").write_text(json.dumps(result, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    (out / "leaderboard-builds.md").write_text(page(result), encoding="utf-8")
    print(f"{len(rows)} players, {len(strong)} strong runs, {sum(bool(r['dealt']) for r in strong)} with full damage")


def page(d):
    o, pc = d["overall"], lambda x: f"{round(100 * x)}%"
    runs = lambda l: ", ".join(f"{x['name']} {x['runs']}/{x['of']}" for x in l)
    L = ["# What the top solo players hold", "", f"Read from {d['source']} on {d['read']}: {d['board']}, {d['playersOnBoard']} players. "
         f"A **strong run** here lasted {d['strongRun']}. There are {o['runs']}.", "",
         "**How far to trust this:** a row shows what a player held at the END of a long run. Rare items are common there partly because the run lasted. "
         "It doesn't show the order of the picks, and it can't separate a good build from a good player.", "",
         "## All strong runs", "", f"- **Characters:** {runs(o['characters'])}", f"- **Weapons:** {runs(o['weapons'])}",
         "- **Number of weapons held:** " + ", ".join(f"{k} in {v} runs" for k, v in o["weaponsHeld"].items()),
         f"- **Astronomy modifiers on:** {runs(o['astronomy'])}",
         "- **Biggest damage sources (average share):** " + ", ".join(f"{x['name']} {pc(x['share'])}" for x in o["damageShare"]), "",
         "### Items that set strong runs apart", "", "Compared with runs of 25 minutes or more that stayed under the kill limit.", "", "| Item | Strong runs | Other runs |", "|---|---|---|"]
    L += [f"| {x['name']} | {pc(x['strong'])} | {pc(x['others'])} |" for x in o["itemsThatSetThemApart"]]
    L += ["", "## Per character"]
    for name, c in sorted(d["characters"].items(), key=lambda x: -x[1]["runs"]):
        L += ["", f"### {name}: {c['runs']} strong run{'' if c['runs'] == 1 else 's'}", ""]
        if not c["runs"]:
            L.append("Nobody has a strong run with this character yet, so the board says nothing about the written build.")
            L += [f"  - {r['kills']:,} kills in {r['minutes']} min: " + ", ".join(r["weapons"]) for r in c["bestRuns"]]; continue
        if not c["enoughRuns"]:
            L += ["**Too few runs to call a pattern.** Read it as examples.", ""]
        L += [f"- **Weapons:** {runs(c['weapons'])}", "- **Most copies of:** " + ", ".join(x["name"] for x in c["mostCopied"][:8]),
              "- **Damage came from:** " + ", ".join(f"{x['name']} {pc(x['share'])}" for x in c["damageShare"]),
              "- **Our written weapons, variants counted:** " + ", ".join(f"{w} {n}/{c['runs']}" for w, n in c["writtenWeapons"].items()), "- **Best runs:**"]
        L += [f"  - {r['kills']:,} kills in {r['minutes']} min: " + ", ".join(f"{w} (level {v})" for w, v in r["weapons"].items()) for r in c["bestRuns"]]
    return "\n".join(L) + "\n"


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]))
