# Combat rules of Go Next!, read from the code

Game build 27707576. Addresses are methods in `GameAssembly.dll`. "Code" means read from the method. "Game guide" means the game's own current wiki text, which we did not trace in code.

## Damage of one hit

1. A weapon prices its hit (`WeaponBase.PreCritDamage` 0x182093880): `(base damage + the weapon's flat damage + Exo Mech's flat damage) x Damage%`, then the multipliers of the weapon: turned-over attack speed and projectiles, ascension, Scepter of Annihilation, armor passives.
2. The crit roll multiplies it (`WeaponBase.ScaledDamage` 0x182095080).
3. The monster applies what depends on it (`EnemyRobot.TakeDamage` 0x18306d830):
   - One additive bucket on top of Damage%: the factor is `(Damage% + bonuses) / Damage%`. In it: Damage vs Elites, the bonuses against slowed, marked, cursed and poisoned monsters, airborne player or monster, first hit on a monster at full health, distance, move speed, rage from lost HP, stacks per kill, essay, boss music, Plot Armor, Block Party, Gluttony, run damage.
   - Then true multipliers, one after the other: Weakness (+20% per stack), Vivitch's void curse, the hero passive's true damage, Terms and Conditions, Hyperdrive, Supreme Phoenix, Sick Combo, thorn marks, armor passives.
   - Then the special rolls: Fresh Meat Detector adds a part of max HP, Manifesting Damage does x100, a jackpot from the Void Exchange, Hot Take, a megacrit (x2), Gambling (x3 or nothing), Giggles' doubling, the map and shrine modifiers.

So a "+X% damage against ..." item is worth less the more Damage% the build has. A hero passive's bonus is not.

## Crits

- A crit does `2 + (your Crit Damage - 100%) + the weapon's own crit damage + armor bonus + crit chance above 100%` times the damage (`CritMath.MultiplierFor` 0x182084470, `CritMath.Roll` 0x182084760).
- Crit chance from 100% on always crits. Blessed RNG rolls a failed roll once more (`CosmicItems.Proc` 0x182d71080). Luck does not change proc chances in that method.
- Item damage sent without its own flag takes the crit flag of the last weapon roll (`EnemyRobot.TakeDamage(double)` 0x183072070).
- Hot Take: a hit on a burning monster becomes a crit, and every crit sets a 3 s burn. From 100% crit chance such a crit is a megacrit (0x18306d830).

## What counts as a hit for on-hit items

A hit runs the on-hit items and the on-hit statuses (Sticky Note, Stinky Sock, Ignition, Curse on hit) only if it is not damage over time and not itself caused by an on-hit item (`EnemyRobot.TakeDamage` 0x18306d830, `ItemInventory.NotifyHit` 0x180c10f60).

- **Hits:** weapon hits, including the ticks of auras, zones, towers and orbiting weapons. Minions of the Goblin Catapult, dragon whelps, Phantom Blades and turret bullets hit too.
- **Not hits** (they travel as damage over time): poison, burn, bleed, curse, spike ticks, Radioactive Dust (`RadioactiveDustWeapon.Trigger` 0x1820c8d50), the bites of Fallout (`FalloutWeapon.Bite` 0x180807a70), Ice Cube Tray's shatter (0x180bdb8c0), Smite's splash (0x180bedfd0), Ten Thousand Bees' stings, executes, most cosmic item bursts. These also get none of the multipliers of step 3 at the time they land, can't crit, and Hot Take ignores them.
- **No chains:** damage that an on-hit item deals doesn't run on-hit items again. Damage that goes through `TakeDamageNested` (0x18306d530: thorns bursts, shockwaves, banana strikes, mirror shields, Static Sweater, Hot Skull) doesn't either.
- Kills count from every source, damage over time included (`EnemyRobot.Die` calls `ItemInventory.NotifyKill`).
- Lifesteal works on hits (0x18306d830). The game guide says damage over time heals too.

## Proc coefficient and cooldowns

- Each hit carries a proc coefficient that multiplies the chance of Smite, Shockwave and the on-hit statuses (`EnemyRobot.NextHitProcCoefficient`).
- 1 for most hits. 0.8 for Katana, Whip and static cones. 0.5 for Aura, Pulse Aura, poison clouds, web and dust zones, explosions of impact splashes and the Circular Saw's cleave.
- Spike Protein, Refrigerator and Banana Phone don't use it.
- Item chances stack as `p / (1 + p)` (`ItemCatalog.RollHyperbolic` 0x180bedea0).
- One roll per hit for each item, however many copies. Cooldowns between procs: Smite 0.15 s, Shockwave and Banana Phone 0.25 s (0x180bf5b20, 0x180c0e940, 0x180c0e070).

## Crowd control and bosses

- Bosses ignore slow, stun, nausea, gravity slow, knockback and pulls (`EnemyRobot.ApplySlow` 0x1830559f0, `ApplyStun` 0x183055d10, `ApplyNauseate` 0x183055380, `ApplyKnockbackResolved` 0x183055070, `ApplyGravitySlow` 0x183054df0). So does any monster flagged immune.
- Other monsters resist more from 7:00 on the map clock: strength and time shrink by `(minutes - 7) / 13`, to nothing at 20:00. In the Void it is `(minutes - 7) / 8`, nothing at 15:00 (`EnemyRobot.CcScaled` 0x183057b70).
- Marks, curse, weakness, poison, burn and bleed work on bosses. Curse takes 8% of max HP a second, 3% from a boss (game guide).

## Damage over time

Ticks are run by `EnemyRobot.TickDots` (0x183072f20). From the game guide: poison has no stack limit and ticks every 0.5 s, bleed stacks to 5, burn ticks every second.

## Caps

- Armor cuts `99.5% x a / (a + 0.8)` of damage, evasion dodges `99.5% x e / (e + 1)` (`StatCaps.ArmorDamageMult` 0x181d759d0, `DodgeChance` 0x181d75a90).
- Move speed and dash distance stop at 4 times the base (game guide).
- Attack speed has a shortest interval (`StatCaps.ClampAttackInterval` 0x181d75a40). What is above it becomes damage (`WeaponBase.ComputeCadenceOverflow` 0x18208f8b0).
- A shot holds at most 32 projectiles, fewer when 2000 are in flight. The rest becomes damage (`WeaponBase.CapShotCountOwn` 0x18208f620).
