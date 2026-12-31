"""Save the run logs that come with leaderboard scores, without anything that points to a player.

    python tools/run_logs.py <output folder> <progress file, kept outside the project>

Writes part-001.jsonl, part-002.jsonl and so on, each closed when full, so that others can read them at once.
One line per run: what the board shows plus weapon fields, player stats, item events and the minute timeline.
Runs of 10 minutes or more, in an order that covers every character from weak to strong early on.
Reads one run at a time with a pause, and can be stopped and started again. The progress file holds Steam ids,
so it must stay on the machine that reads and never go into the repository or the project's files.
"""
import collections, json, pathlib, random, re, sys, time
from leaderboard_builds import APP, BOARD, DATA, ITEM_NAMES, NAMES, get, pairs

MIN_SECONDS = 600
PART = 200
KEEP = re.compile(r"^(w\d\.|s\.|d\.|perk\.|ilog|cred\.)|^arm\.\w+\.lv$|^(lv|hpMax|taken|hits|dealt|depth|tMap|map|endless|sandbox|team)$")


def split(extra):
    head, _, tail = (extra or "").partition("#")
    stats = dict(p.split("=", 1) for p in tail.replace("\n", ",").split(",") if "=" in p)
    return head, {k: v for k, v in stats.items() if KEEP.match(k)}


def main(out, progress):
    catalog = get("/catalog.json")
    weapon = lambda k: NAMES.get(k) or catalog["weapons"].get(k, {}).get("name", k)
    modifiers = [a["name"] for a in catalog["astronomy"].values()]
    first = get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset=0")
    rows = {}
    for offset in range(0, first["total"], 100):
        for r in get(f"/v1/boards/{BOARD}/top?appId={APP}&count=100&offset={offset}")["rows"]:
            if r.get("weapons") and r["timeSec"] >= MIN_SECONDS and r.get("version") != "steam-import":
                rows[r["steamId"]] = r
        time.sleep(0.3)
    by = collections.defaultdict(list)
    for r in rows.values():
        by[r["character"]].append(r)
    for runs in by.values():
        random.shuffle(runs)
    order = [runs[i] for i in range(max(map(len, by.values()))) for runs in by.values() if i < len(runs)]
    done = set(progress.read_text().split()) if progress.exists() else set()
    out.mkdir(parents=True, exist_ok=True)
    print(f"{len(order)} runs to read, {len(done)} read before", flush=True)
    lines, ids, kept = [], [], 0

    def save():
        nonlocal lines, ids
        if lines:
            part = len(list(out.glob("part-*.jsonl"))) + 1
            (out / f"part-{part:03}.jsonl").write_text("".join(lines), encoding="utf-8")
        # Only now: a run counts as read once its line is safe.
        with progress.open("a") as seen:
            seen.write("".join(i + "\n" for i in ids))
        lines, ids = [], []

    for row in order:
        if row["steamId"] in done:
            continue
        try:
            full = get(f"/v1/boards/{BOARD}/players/{row['steamId']}?appId={APP}").get("row") or {}
        except OSError:
            time.sleep(30)
            continue
        head, stats = split(full.get("extra"))
        if stats and full.get("kills") == row["kills"]:
            run = {"character": full["character"], "kills": full["kills"], "minutes": round(full["timeSec"] / 60, 1), "map": full["map"], "level": full.get("level"),
                "version": full.get("version"), "weapons": {weapon(k): int(v) for k, v in pairs(full["weapons"]).items()},
                "items": {ITEM_NAMES.get(k, k): int(v) for k, v in pairs(full["items"]).items()},
                "astronomy": [m for bit, m in enumerate(modifiers) if int(full.get("astronomy") or 0) >> bit & 1],
                "damage": full.get("damage"), "timeline": head, "stats": stats}
            lines.append(json.dumps(run, ensure_ascii=False, separators=(",", ":")) + "\n")
            kept += 1
        ids.append(row["steamId"])
        if len(lines) >= PART:
            save()
            print(f"{kept} kept", flush=True)
        time.sleep(0.35)
    save()
    print(f"finished, {kept} kept", flush=True)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]))
