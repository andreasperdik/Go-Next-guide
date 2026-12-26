# How synergies are tested

`GoNextSynergyTest` reads the logs that the game saves after each run and checks the synergies against them. It needs neither the game nor the internet, and it only reads the logs. Its report is `synergy-test.txt`, next to the program.

```
dotnet run --project src/GoNextAdvisor.SynergyTest -- <folder with run_*.txt> [evidence.json to update] [leaderboard-runs.json]
```

After a double click it looks in `Documents\GoNext-SaveBackups`. With a second argument it updates the results that the app shows. Results read from the game's code (`"source": "code"`) are always kept.

## The four tests, best first

| Test | Question | Strength | Runs needed |
|---|---|---|---|
| Exact check | The log holds both sides of a formula. Do they match? | Strong, or medium if a step is only inferred | 1 |
| Before and after | Does something jump when the item is picked up, more than around other pickups? | Strong | 1 |
| Needs | Did an item deal damage although the thing it "needs" was missing? | Strong against a need, medium for a pair | 1 |
| With and without | Does an item or weapon deal a bigger share of the damage in runs with its partner? | Weak at best | 6 with and 6 without |

The last one compares different runs, so it can show that two things go together, but not that one causes the other. It uses a permutation test, and corrects for testing many pairs at once.

Characters are only covered by that last test and by single checks such as Verdicta's execution line. Every run with a character has both the passive and the active, so logs can't separate those two.

## Entire builds

The report also judges every build in `builds.json` and `character-builds.json`. An entry can have `character`, `weapons` and `items`.

| It asks | Because |
|---|---|
| Does every part have what it needs, and does nothing work against the rest? | One missing source can stop a whole chain |
| How many parts hang on a tested link? | A build is only as sure as its weakest link |
| Which parts are linked to nothing? | They take a place without helping the build |
| Does the build fade? | The game's wiki says that monsters resist slows from 7:00 on each map and are immune at 20:00 |
| Which open link should be checked next? | The one that a part can't work without comes first |
| Did runs with at least 75% of the build kill faster than runs of the same character with less than half, minute by minute? | Needs 6 runs of each, and is a hint at best |

`Tested` means that every part hangs on a tested link. It doesn't mean that the build is strong. To measure that, play it whole and then once without each part. $D / D_{-i}$ is what part $i$ adds, where $D_{-i}$ is the damage without it. A part with a value near 1 can be swapped.

## Top players' runs

With a third argument the program also reads `leaderboard-runs.json` (without names or ids, and not in this repository). It asks three things:

| It asks | How |
|---|---|
| Does an item or weapon deal a bigger share of the damage with its partner? | Runs are compared inside one character, with run length, copies and the size of the build taken out. A permutation test gives $p$, and Benjamini-Hochberg keeps false hits to about 1 in 10 |
| Does an item deal next to nothing without what it needs? | The middle share of runs with and without a known source. Needs that level-up cards can meet are left out |
| Do more linked pairs, or one weapon or item, go with more kills? | The same comparison, on kills. The number of items of each tier is taken out too, because lucky runs hold more rare items and every rare item would look good |

Pairs that the effects map does not link are tested as well. If linked pairs don't do better than those, the map predicts nothing on that measure.

First result (one read, 26 December 2026, 1,560 runs, 162 with damage lists):

- Linked pairs do no better than unlinked ones: 59% against 58% deal a bigger share together, and 4% against 5% have $p < 0.05$, which is what chance gives.
- One of 401 linked pairs is clear: Hot Take's own damage is close to nothing without Ignition. With Ignition it is still only 0.2% of all damage in the middle run.
- More linked pairs don't go with more kills (0.99x per doubling, $p = 0.35$). Neither did more parts of the 26 builds written before the leaderboard was read (0.99x per part, $p = 0.09$).

Second result, same read, on the 78 builds with three per character. Only the 56 with source `Own idea` count, because the others were made from this read:

- Holding one more part of the closest of them goes with 1.005x the kills (95% range 0.994 to 1.016, 1,508 runs). So the parts together are worth little on this measure, not nothing for certain.
- 32 of the 56 have at least 30 runs of their character. None is clear of chance, for better or worse. The other 24 are untested.

This doesn't show that the synergies are false. A bonus to all damage changes no share, kills are partly limited by how many monsters appear, and only top runs were seen. The authors of the 56 builds had also seen this board before they wrote them, so they are not fully independent of it. A later week is the fair test, above all for the builds made from the board.

## What logs can't settle

- Conditions, such as "does any burn count for Hot Take?". The game's code or a try in the game has to answer those.
- How much a pair adds, unless both were seen alone as well. The clean way is four short runs with the same character, map and time: neither, only A, only B, and both. With damage $D$ in each, the synergy is

$$
S = \frac{D_{AB}\, D_0}{D_A\, D_B}
$$

$S = 1$ means that the two just multiply, and more than 1 means that they help each other. One set of four runs is not enough, because runs differ by luck.
- Anything across game versions. The report says how many versions the logs come from.

Never commit run logs: they are personal, and this repository is public.
