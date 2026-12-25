# How synergies are tested

`GoNextSynergyTest` reads the logs that the game saves after each run and checks the synergies against them. It needs neither the game nor the internet, and it only reads the logs. Its report is `synergy-test.txt`, next to the program.

```
dotnet run --project src/GoNextAdvisor.SynergyTest -- <folder with run_*.txt> [evidence.json to update]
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

## What logs can't settle

- Conditions, such as "does any burn count for Hot Take?". The game's code or a try in the game has to answer those.
- How much a pair adds, unless both were seen alone as well. The clean way is four short runs with the same character, map and time: neither, only A, only B, and both. With damage $D$ in each, the synergy is

$$
S = \frac{D_{AB}\, D_0}{D_A\, D_B}
$$

$S = 1$ means that the two just multiply, and more than 1 means that they help each other. One set of four runs is not enough, because runs differ by luck.
- Anything across game versions. The report says how many versions the logs come from.

Never commit run logs: they are personal, and this repository is public.
