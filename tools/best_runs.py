"""Read the best three runs per character again, with what they held after each map, and change nothing else.

    python tools/best_runs.py

Rewrites "bestRuns" and "bestRead" in Data/leaderboard-builds.json. Player names and Steam ids are never written.
"""
import concurrent.futures, datetime, json
from leaderboard_builds import APP, BOARD, DATA, ITEM_NAMES, NAMES, best_runs, get, pairs


def main():
    path = DATA / "leaderboard-builds.json"
    data = json.loads(path.read_text(encoding="utf-8"))
    catalog = get("/catalog.json")
    weapon = lambda k: NAMES.get(k) or catalog["weapons"].get(k, {}).get("name", k)
    modifiers = [a["name"] for a in catalog["astronomy"].values()]
    lit = lambda r: [n for bit, n in enumerate(modifiers) if int(r.get("astronomy") or 0) >> bit & 1]
    page = lambda o: get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset={o}")
    first = page(0)
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        pages = [first, *pool.map(page, range(100, first["total"], 100))]
    rows = list({r["steamId"]: r for p in pages for r in p["rows"] if r.get("weapons")}.values())
    for r in rows:
        r["w"] = {weapon(k): int(v) for k, v in pairs(r["weapons"]).items()}
        r["i"] = {ITEM_NAMES.get(k, k): int(v) for k, v in pairs(r["items"]).items()}
    for name, entry in data["characters"].items():
        # A character that nobody has played yet this week keeps the older runs.
        if found := best_runs(rows, name, weapon, lit):
            entry["bestRuns"] = found
    data["bestRead"] = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%d %H:%M UTC")
    path.write_text(json.dumps(data, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    runs = [r for c in data["characters"].values() for r in c.get("bestRuns", [])]
    print(f"{len(rows)} players, {len(runs)} best runs, {sum(bool(r.get('maps')) for r in runs)} with maps")


if __name__ == "__main__":
    main()
