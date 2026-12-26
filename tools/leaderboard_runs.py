"""Save one row per solo run on gonextgame.com, without anything that points to a player, for the synergy tests.

    python tools/leaderboard_runs.py <new file> [earlier file ...]

Damage lists cost one request each, so they are fetched for a spread of runs per character, best to worst.
Runs already in an earlier file are marked "seenBefore": the board keeps each player's best run for the whole week,
so two reads in one week overlap. Kills are rounded to 3 digits and the order is shuffled.
"""
import collections, concurrent.futures, json, pathlib, random, sys
from leaderboard_builds import APP, BOARD, DATA, ITEM_NAMES, MIN_KILLS, MIN_SECONDS, get, pairs

PER_CHARACTER = 12
WANTED = {"Agent Bald": 24, "Verdicta": 24, "Zeus": 18, "Frogita": 18, "Cluckson": 18}
KINDS = {"0": "weapon", "1": "item", "2": "named", "3": "armourPassive", "4": "astronomy"}


def spread(rows, n):
    """n rows evenly spaced from the first to the last."""
    if len(rows) <= n:
        return rows
    return [rows[round(i * (len(rows) - 1) / (n - 1))] for i in range(n)]


def key(run):
    return json.dumps([run["character"], run["kills"], run["minutes"], run["weapons"], run["items"]], sort_keys=True)


def main(out, earlier):
    if out.exists():
        sys.exit(f"{out} exists already. Give the new read its own name.")
    seen = {key(r) for f in earlier for r in json.loads(f.read_text(encoding="utf-8"))}
    catalog = get("/catalog.json")
    game = {w["type"]: w["name"] for w in json.loads((DATA / "weapons.json").read_text(encoding="utf-8"))}
    weapon = lambda k: game.get(k) or catalog["weapons"].get(k, {}).get("name", k)
    page = lambda o: get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset={o}")
    first = page(0)
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        pages = [first, *pool.map(page, range(100, first["total"], 100))]
    rows = sorted({r["steamId"]: r for p in pages for r in p["rows"] if r.get("weapons")}.values(), key=lambda r: -r["kills"])
    by = collections.defaultdict(list)
    for r in rows:
        by[r["character"]].append(r)
    chosen = [r for name, runs in by.items() for r in spread(runs, WANTED.get(name, PER_CHARACTER))]

    def damage(row):
        try:
            d = get(f"/v1/boards/{BOARD}/players/{row['steamId']}?appId={APP}").get("row") or {}
        except OSError:
            return None
        return d.get("damage") if d.get("kills") == row["kills"] else None
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        for row, text in zip(chosen, pool.map(damage, chosen)):
            row["dealt"] = text

    def source(kind, k):
        if kind == "0": return weapon(k)
        if kind == "1": return ITEM_NAMES.get(k, k)
        if kind == "4": return catalog["astronomy"].get(k.lower(), {}).get("name", k)
        if kind == "3": return catalog["passives"].get(k, {}).get("name", k)
        return k
    modifiers = [a["name"] for a in catalog["astronomy"].values()]
    result = []
    for r in rows:
        run = {"character": r["character"], "kills": int(float(f"{r['kills']:.3g}")), "minutes": round(r["timeSec"] / 60), "map": r["map"],
            "version": None if r["version"] == "steam-import" else r["version"], "strong": r["timeSec"] >= MIN_SECONDS and r["kills"] >= MIN_KILLS,
            "weapons": {weapon(k): int(v) for k, v in pairs(r["weapons"]).items()},
            "items": {ITEM_NAMES.get(k, k): int(v) for k, v in pairs(r["items"]).items()},
            "astronomy": [n for bit, n in enumerate(modifiers) if int(r.get("astronomy") or 0) >> bit & 1],
            "damage": [{"kind": KINDS.get(k[0], k[0]), "name": source(k[0], k[1:]), "damage": v} for k, v in pairs(r.get("dealt")).items()] or None}
        run["seenBefore"] = key(run) in seen
        result.append(run)
    random.shuffle(result)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(result, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"{len(result)} runs, {sum(bool(r['damage']) for r in result)} with damage lists, {sum(r['seenBefore'] for r in result)} seen before")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]), [pathlib.Path(a) for a in sys.argv[2:]])
