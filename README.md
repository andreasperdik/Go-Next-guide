# Go Next! build advisor

A Windows companion for solo runs of [Go Next!](https://store.steampowered.com/app/5064170/Go_Next!/). In a ranked solo run it shows a warning, and in co-op, versus and arcade modes it gives no live advice. Keep it open beside the game: it shows your build, how its parts work together, and which level-up card to take and why.

It only reads. The app opens the game with the rights to read and to query (`PROCESS_VM_READ`, `PROCESS_QUERY_INFORMATION`), so Windows refuses any write. It opens the game's progress file and run logs, and Steam's achievement file for this game, for reading only, and takes only the date and length of each run from the logs. Runs from before 26 December 2026, 18:36:44 UTC were tests of the advisor and don't count. It works offline and sends nothing.

**Status:** the live part has not been confirmed against the running game yet. Run the reading test first and go through [CHECKLIST.md](CHECKLIST.md).

## Pages

- **Pick panel:** appears while level-up cards are shown, and puts them in order with reasons.
- **Build:** everything about your build on one page. One stat to raise, one item to look for, one weapon to level and one thing to fix, then the details: what is missing from the build you chose, which held items do nothing, what works together, weapons with their share of the damage, items and all stats. It also reviews a planned build. Before a run it lists what to switch on and off in the game for that build: items, weapons, variants, weapons per run and Astronomy modifiers. You do that in the game, the app only reads.
- **Builds:** choose one of the written builds for your character before a run. Below them stand the three best leaderboard runs with that character, and each can be copied: the run becomes your build, followed map by map with what it held at the end of each map. The choice is saved, and every pick follows it: level-ups, altars, vaults, shops, chests, anvils, the mixer and the phone booth. What other players hold is no reason for a pick. The app also invents builds, and you can choose those too. Each has a label, such as Likely or Wild idea.
- **Characters:** passive, active, start weapon, what top players of the week hold, and entire builds for all 26 characters.
- **Unlocks:** what to unlock next and why: first what your chosen builds still miss, then what other builds for your characters use. Builds use only what you have unlocked, unless you switch that off on the Builds page. Every entry says where in the game to find it, by the names on the game's screen, and what to buy before it. At the top stands the best buy with dark matter: one purchase, or what to save up for.
- **Challenges:** what to do next to open characters and weapons and to earn the achievements you still miss, with steps, who to play and what to look for. It names one to do now, and what fits into the same run.
- **Library:** all items and weapons as icons, with search and details beside them. With no run loaded, try items out to see what works together.

## Build

Needs the .NET 10 SDK or newer.

```
dotnet test tests/GoNextAdvisor.Tests
dotnet test tests/GoNextAdvisor.App.Tests
dotnet publish src/GoNextAdvisor.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
dotnet publish src/GoNextAdvisor.ReadingTest -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

Set `GONEXT_FOLDER` to the game's folder to also test against the installed game files, and `SCREENSHOTS` to a folder to keep pictures of every page. Never commit those files.

## How it works

| Part | Where | What it does |
|---|---|---|
| Layout | `Core/Game/LayoutExtractor.cs` | Finds classes, fields and offsets **by name** in the game's files on disk. Refuses the version if anything is missing or has another type. |
| Reader | `Core/Game/GameReader.cs` | Follows pointers from `GameAssembly.dll` to the build. A failed check shows nothing instead of a guess. |
| Effects map | `Core/Data/effects.txt` | What each item and weapon gives, needs, uses and works against. **Edit this file to correct the advice.** Its marks are explained at the top. |
| Characters | `Core/Data/characters.txt`, `characters.json` | The same marks for each passive and active, and the game's texts and numbers. |
| Written advice | `Core/Data/character-synergies.json`, `character-builds.json` | Pairs and entire builds with reasons, written from the game's texts. A written pair replaces a computed link. |
| Top players | `Core/Data/leaderboard-builds.json` | What strong solo runs held at their end, from the public leaderboard, without player names. Read it again with `python tools/leaderboard_builds.py <folder>`, or only the best runs and their maps with `python tools/best_runs.py`. Shown on the Characters page, and the three best runs per character on the Builds page. No pick uses it, unless you choose to copy one of the best runs. |
| Unlocks | `Core/Game/SaveFile.cs`, `Core/Advice/Unlocks.cs`, `Core/Data/unlocks.json` | Reads the game's `progress.json` and keeps only unlocks, switched-off parts and runs per character. Never put a real progress file in this repository. |
| Challenges | `Core/Advice/Challenges.cs`, `Core/Data/challenges.json`, `Core/Game/SteamAchievements.cs` | The goals are the game's. The steps, times and order are our ideas from its texts and rules. **Edit `challenges.json` to correct them.** Achievements come from the files that Steam keeps in `appcache\stats` for this game, opened for reading only. The account number in their names is never shown or stored. Never put these files in this repository. |
| Best buy with dark matter | `Core/Advice/DarkMatter.cs` | Prices, effects and the order in the upgrade tree are from the game's code, build 27672196. Every purchase is compared by strength for each 1,000 dark matter, with the price of all that must be bought before it. The strengths are our estimates: the constants at the top of the file and in `HoleOptions`. How much of each building players use, and the stats of an ordinary run, are measured on 1,846 public solo runs, never as a reason for a pick. What one blessing, item or card is worth stays a guess, so the card says how far off the estimate may be before another purchase comes first. Astronomy modifiers count only if they suit a chosen build, by the same judgment as the setup before a run. Not ranked: Portal Sweep, Wide Eyes, boss skulls, forge passives, Hubble Expansion, Lagrange Point and Solar Gravity. Parts of builds get their score from `UnlockAdvisor`, so the card and the unlock tips agree. |
| Look | `App/App.axaml`, `App/Theme/` | The colors, fonts and blocks of Andreas's trainer. `IconSlot` shows an item, weapon, variant or stat by its name. |
| Icons | `App/Theme/GameIcons.cs` | Reads the icons from the installed game at each start. They are the game maker's art, so **never commit them**. Without the game, names stand in. |
| Evidence | `Core/Data/evidence.json` | What the game's code or finished runs say about a pair. See [SYNERGY-TESTS.md](SYNERGY-TESTS.md). |
| Combo finder | `Core/Advice/SynergyEngine.cs` | Links effects into synergies and finds conflicts and unmet needs. |
| Build planner | `Core/Advice/BuildPlanner.cs` | Invents entire builds, also around what you hold. |
| Build review | `Core/Advice/BuildReview.cs` | What is missing, what does nothing and which stats to raise. It ranks with the advisor below, so the page and the live picks agree. |
| Advisor | `Core/Advice/Advisor.cs` | Puts picks in order. The value of stats is an estimate, because the game's damage formula is unknown. |

## When the game updates

An unknown version shows no live data until you press **Check this version**. The app then looks for the same classes and fields in the new files. It also compares the game's texts with its own and lists what changed. After the checklist passes, add the new hashes to `Core/Game/GameFiles.cs`.

Settings, your verdicts on ideas and a copy of each version's texts are in `%LOCALAPPDATA%\GoNextAdvisor`.
