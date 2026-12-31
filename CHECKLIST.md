# Test checklist

Use a solo run with "Upload score to Leaderboards" turned off. Results marked "live" are from a first solo run on 2026-12-26, with an earlier version.

| # | Step | Expected | Result |
|---|---|---|---|
| 1 | Start the app at the main menu | "No run loaded", and the game keeps running normally | Not run |
| 2 | Check the rights the app has on the game's process | Read and query only | Not run |
| 3 | Start a run with one character, then with another | The right character both times | Not run |
| 4 | Compare all stats with the game's panel | Equal after rounding, or the difference is explained | Live: equal, except max HP and crit damage. Both are corrected since, not seen again |
| 5 | Pick up an item, then a second copy | It appears within a second, then shows x2 | Not run |
| 6 | Take a new weapon, then level it | Right slot, name and level | Not run |
| 7 | Open a level-up choice, then reroll | The same cards as on screen, both times | Live: three offers matched. Not checked after a reroll |
| 8 | Pick a card | The pick panel closes and shows no old cards | Not run |
| 9 | Go to the next map | Everything is still right | Not run |
| 10 | Die or quit to the menu | "No run loaded", with no old values | Not run |
| 11 | Close the game while the app is open, then start it again | The app stays open and reconnects | Not run |
| 12 | Hold Goblin Glue, then compare Brittle with a plain damage item | The reason names Goblin Glue | Automatic test passes |
| 13 | The same without any slow | Brittle ranks low | Automatic test passes |
| 14 | Open Builds with 3 or more items held | Entire builds that keep your character and weapons, with steps that match the item texts | Automatic test passes, texts not reviewed by a player |
| 15 | Hold Group Chat and Double It with nothing that causes poison or burn | No poison or burn chain is claimed | Automatic test passes |
| 16 | Start a run and open Characters | Your character is selected, with the right passive, active and start weapon | Not run |
| 17 | Equip a weapon variant, such as Circular Saw, and start a run | Build shows the variant's own name, not the original's | Live: failed. Corrected since, not seen again |
| 18 | Change the known hashes in `GameFiles.cs` | "Unknown game version", and no live data | Not run |
| 19 | Open Unlocks and compare the counts with the game's Unlocks screen | The same weapons, items, variants, characters and Astronomy modifiers | Not run |
| 20 | Unlock something in the game while the app is open | It leaves the list after the game saves | Not run |
| 21 | Play a 30-minute run with the app open | No stutter, no crash, no growing memory use | Not run |
| 22 | Claim an altar or totem blessing | The same three cards by number, both bonuses of each, and one named pick | Read correctly in a live run on 2026-12-26. The picks changed after it: check them again |
| 23 | Open a merchant | The same items and prices, and a pick you can pay, or what to save up for | Read correctly in a live run on 2026-12-26. The picks changed after it: check them again |
| 24 | Open a vault, then reroll it with E | Three free items, new ones after the reroll, and one named pick | Three items read correctly in a live run on 2026-12-26, reroll not run. The picks changed after it |
| 25 | Close each of these windows, with and without taking something | The pick panel closes within a second | Not run |
| 26 | Choose a build, close the app and open it again | The build is still chosen, and the Build page shows the setup for it | Not run |
| 27 | Do what the setup says in the game's Unlocks | Each line leaves the list after the game saves, and the game refuses none of the switches | Not run |
| 28 | Start a run with that character | The build's name stands beside the character, and picks name it in their reasons | Not run |
| 29 | Choose a build whose main part is still locked | The Build page says what to unlock first and which build to play until then | Not run |
| 30 | Start a ranked solo run | The picks show, with a warning above them that the run is ranked | Not run |
| 31 | Press "Hide for this run" on the ranked warning, then start another ranked run | The warning stays away until the next ranked run | Not run |
| 32 | Play the first ten minutes of a map with boss skulls and street lamps | Two answers stand above the page, on boss skulls and on difficulty, and give way to a choice. The time they expect for the next bosses is about right | Not run |
| 33 | Hold Gluttony or Stockholm Syndrome, pause, and compare Damage, Attack speed and Thorns with the game's Stats panel | All three match. Speeding Ticket and Yeet Energy may add more in the game's panel | Not run |
| 34 | Pick up Rage, and compare Damage and Attack speed with the game's Stats panel while it lasts | They match, and the advice stays the same as before Rage | Not run |
| 35 | Open Unlocks, and compare the balance and the price of the best buy with the game | Both match. The Singularity shows the same price and step, and the upgrade tree the same dark matter price | Not run |
| 36 | Buy what the card says | After the game saves, the card names the next purchase and the new balance | Not run |
| 37 | Walk up to the mixer (Loot Smoothie) with two of the same item, then blend | One pair is named to mix, or the advice is not to mix. Uses left and the price match the game. The advice changes after each blend | Partly, 2026-12-27: uses left, the 120 gold and the result one rarity higher match. The pick itself was not seen |
| 38 | Open the phone booth on a map you are on, and go through its tabs | The advice names what to forge. Costs, resources, bonuses and passives match the game's sheet for each item, and a world you haven't visited gives no advice | Not run |
| 39 | Forge what the advice says, then open the booth again | The item counts as owned, its parts are gone, and the price of a second copy is 1.5 times as high | Partly, 2026-12-27: owned counts and the prices of three copies match, rounded up. The pick itself was not seen |
| 40 | Follow the "Where" line of one weapon, one variant, one Astronomy modifier and one Singularity step | Each leads to the right place in the game, and the branch and what comes before it match the tree | Not run |
| 41 | Choose a build, then compare the best buy with and without it | With a build, the card may name an Astronomy modifier and says which build it is for. The last line says how sure the pick is | Not run |
| 51 | Note the Stats panel, mix two Snowballs, Bootleg Excaliburs or full Stockholm Syndromes, and compare | What they built up stays. Only what a copy gave at once is gone | Partly, 2026-12-27: what two Pocket Lints gave stayed. The other three not run |
| 52 | Beat the superboss, then open the phone booth before and after unlocking a second world | The price matches the game's button. The advice only names the second world while an item from it can be paid, and not any more once it is unlocked | Not run |
| 61 | Open Challenges and compare the numbers at the top with the game and with Steam's achievement page | The same characters and achievements | Not run |
| 62 | Compare the counters, such as XP crystals or props, with the game's Unlocks screen | The same numbers | Not run |
| 63 | Earn an achievement or unlock a character while the app is open | It leaves the list after Steam or the game saves, and the page names the next one | Not run |
| 64 | Follow "Do this next" in a run | The steps can be done as written, and the places and times are right. Correct them in `challenges.json` | Not run |
| 71 | On game version 9E60576E-2625F87E, press "Check this version", play a solo run and repeat rows on stats, level-up cards, weapons and items | Everything matches the game. Then its hashes can go into `GameFiles.cs` | Passed in a live ranked solo run on 2026-12-27: stats, weapons, items, altar blessings and a level-up with two cards. A level-up with three cards wasn't compared |
| 72 | Set Weapons per run to 3, choose a build of 4 weapons, and take three weapons | Nothing asks for a fourth weapon any more, and the Build page says that the last one can't join this run | Not run |
| 73 | At a level-up, when the advice says to banish a card, press the banish button and that card | The card leaves, the others stay, and one banish less shows. The card is not offered again in this run | Not run |
| 74 | When the advice says Skip, press it | No card is taken, one skip less shows, and the next level-up shows | Not run |
| 75 | Compare "Banishes left" with the game on the first map and on a later map | The same number on both | Not run |
| 76 | Note your HP while a weapon hits and you hold only Lifesteal, no regeneration | It rises by 1 now and then, about Lifesteal times the number of hits, whatever damage the hits do | Not run |
| 77 | Look at an altar or armor card with Difficulty on it | The advice says what the harder monsters cost you, and it only wins when the rest of the card is worth more | Not run |
| 78 | With every weapon slot full, watch the level-up advice for a few minutes | Reroll shows only for clearly poor cards, a skip or the face-down card only when the open cards are weak, and a banish only for a weapon that does little | Not run |
