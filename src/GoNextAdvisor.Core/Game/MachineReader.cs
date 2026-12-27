using System.Text.RegularExpressions;

namespace GoNextAdvisor.Core.Game;

/// <summary>Reads the two machines that make items: the mixer ("Loot Smoothie") and the phone booth ("Inter Dimensional Forge").</summary>
public sealed partial class GameReader
{
    private Offer? Mixer()
    {
        var machine = Window("SmoothieMachineUI") is not 0 and var window && Flag(window, "SmoothieMachineUI", "open") ? Link(window, "SmoothieMachineUI", "machine")
            : Window("SmoothieFloatUI") is not 0 and var panel ? Link(panel, "SmoothieFloatUI", "_machine") : 0;
        if (machine == 0 || IsDestroyed(machine) || Int(machine, "LootSmoothie", "UsesLeft") is not (> 0 and <= 100 and var uses)) return null;
        var price = Int(machine, "LootSmoothie", "costPerUse");
        if (price is < 0 or > 1_000_000) throw new UnreadableException("found an impossible price");
        var pairs = Items().Where(i => i.Count >= 2).Select(i => new OfferedCard(i.Name, "", i.Tier, CardKind.Pair, new Dictionary<string, double>()) { Price = price }).ToList();
        return new Offer(pairs, 0, 0) { Kind = ChoiceKind.Mixer, Uses = uses, Results = Drops() };
    }

    /// <summary>
    /// Every item that can still drop, the way the game's code decides it: unlocked, not switched off, not banished and below
    /// its limit. Left out: a few items have a rule of their own, or a limit per map.
    /// </summary>
    private List<MixResult> Drops()
    {
        IReadOnlyList<string>? Names(string cls, string field) => TryClass(cls, out _) && _memory.Pointer(Static(cls, field)) is not 0 and var set ? _memory.TextSet(set, 2000) : null;
        var unlocked = Names("PlayerUnlocks", "s_items");
        // A run keeps the switches it started with.
        var gone = (Names("RunContentFilter", "s_runItemsOff") ?? Names("RunContentFilter", "s_itemsOff") ?? []).Concat(Names("ChestItems", "s_banished") ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var held = Items().ToDictionary(i => i.Name, i => i.Count);
        var drops = new List<MixResult>();
        foreach (var item in _memory.ObjectList(_memory.Pointer(Static("ItemCatalog", "All")), 1000))
        {
            var (name, count) = (RequiredText(item, "ItemDef", "Name"), 0);
            count = held.GetValueOrDefault(name);
            if (unlocked?.Contains(name, StringComparer.OrdinalIgnoreCase) == false || gone.Contains(name) || Int(item, "ItemDef", "MaxDropCopies") is var most && count >= most) continue;
            var weight = (double)_memory.Float(item + Field("Drop.ItemDef", "BaseDropWeight"));
            if (count > 0) weight *= Math.Pow(Math.Max(0, _memory.Float(item + Field("Drop.ItemDef", "OwnedDropWeightMult"))), count);
            if (weight > 0) drops.Add(new MixResult(name, Int(item, "ItemDef", "Tier"), weight));
        }
        return drops;
    }

    private Offer? PhoneBooth()
    {
        var ui = Window("ForgeUI");
        if (ui == 0 || !Flag(ui, "ForgeUI", "open") || Link(ui, "ForgeUI", "_rows") is not (not 0 and var rows)) return null;
        var world = Int(ui, "ForgeUI", "world");
        // The game keeps the maps in the order of the visits. A tab of another map only shows what could be bought there.
        var visited = _memory.Pointer(Static("ForgeState", "s_visited")) is not 0 and var set ? _memory.IntSet(set, 100) : [];
        if (!visited.Contains(world)) return null;
        var shown = _memory.ObjectArray(rows, 8).Where(r => r != 0).SelectMany(r => _memory.ObjectList(r, 64)).Where(i => i != 0).Distinct().ToList();
        if (shown.Count == 0 || shown.Any(i => Int(i, "ForgeItem", "Map") != world)) return null;

        Dictionary<string, T> Table<T>(string field, Func<ulong, T> value) => _memory.Pointer(Static("ForgeState", field)) is not 0 and var t ? _memory.TextMap(t, 2000, value) : [];
        var owned = Table("s_owned", _memory.Read<int>);
        var passives = Table("s_dealt", _memory.Read<int>);
        var bosses = Table("s_bossDealt", _memory.Read<int>);
        // Each run, completed items swap their bonuses among each other.
        var linesFrom = Table("s_linesFrom", at => _memory.Text(_memory.Pointer(at)));
        var all = _memory.ObjectArray(_memory.Pointer(Static("ForgeCatalog", "s_all")), 1000).Where(i => i != 0).ToList();
        var counts = _memory.IntArray(_memory.Pointer(Static("ResourceInventory", "s_counts")), 1000);
        var roles = ResourcesOf(world);
        string Resource(int number) => layout.Names["ResourceType"].GetValueOrDefault(number) ?? throw new UnreadableException("found an unknown resource");

        var held = new Dictionary<string, int>();
        BoothItem Item(ulong item)
        {
            var id = RequiredText(item, "ForgeItem", "Id");
            var from = linesFrom.GetValueOrDefault(id) is { } other && all.FirstOrDefault(i => Text(i, "ForgeItem", "Id") == other) is not 0 and var source ? source : item;
            var costs = new Dictionary<string, int>();
            string? boss = null;
            var units = _memory.IntArray(Link(item, "ForgeItem", "RoleCost"), 7);
            for (var role = 0; role < units.Length; role++)
            {
                if (units[role] <= 0) continue;
                // The last one is the drop of a boss. The game deals it when it first shows the item.
                if (role == 6 && !bosses.ContainsKey(id)) { costs[boss = "boss drop"] = units[role]; continue; }
                var number = role == 6 ? bosses[id] : roles[role];
                if (role == 6) boss = Resource(number);
                costs[Resource(number)] = costs.GetValueOrDefault(Resource(number)) + units[role];
                held[Resource(number)] = number < counts.Length ? counts[number] : 0;
            }
            var (stats, extras) = Lines(Link(from, "ForgeItem", "Lines"));
            var parts = Link(item, "ForgeItem", "Children") is not 0 and var children ? _memory.ObjectArray(children, 8).Select(c => RequiredText(c, "ForgeItem", "Id")).ToList() : [];
            return new BoothItem(id, GameText.Plain(RequiredText(item, "ForgeItem", "Name")), Int(item, "ForgeItem", "Tier"), Int(item, "ForgeItem", "Gold"), costs, parts, stats)
            {
                Owned = owned.GetValueOrDefault(id), BossDrop = boss, Extras = extras,
                Passive = passives.TryGetValue(id, out var p) && layout.Names["ArmorPassiveId"].GetValueOrDefault(p) is { } passive ? Words(passive) : null,
            };
        }
        var items = shown.Select(Item).ToList();
        var cards = items.Select(i => new OfferedCard(i.Name, $"{i.Id} {i.Owned}", 0, CardKind.Crafted, i.Stats) { Price = i.Gold }).ToList();
        return Flag(ui, "ForgeUI", "open") && Int(ui, "ForgeUI", "world") == world ? new Offer(cards, 0, 0) { Kind = ChoiceKind.PhoneBooth, Booth = new Booth(items, held, visited[^1] != world) { SecondWorld = SecondWorld(ui, visited[^1] == world ? world : -1) } } : null;
    }

    /// <summary>What a second world costs here. The game offers it once per map, after the superboss.</summary>
    private int? SecondWorld(ulong ui, int world)
    {
        if (world < 0 || Flag(ui, "ForgeUI", "bonusView") || Extra<bool>("PrestigeObjectives", "s_superBossDown") != true) return null;
        if (_memory.Pointer(Static("ForgeState", "s_bonus")) is not 0 and var unlocked && _memory.NumberKeys(unlocked, 100).Contains(world)) return null;
        var prices = _memory.IntArray(_memory.Pointer(Static("ForgeState", "RerollPrices")), 100);
        return prices.Length == 0 ? null : prices[Math.Clamp(_memory.Read<int>(Static("RunSession", "MapDepth")), 0, prices.Length - 1)] is > 0 and var price ? price : null;
    }

    // The game writes whole numbers for percents here, and lets a few bonuses exist that aren't on its stats page.
    private (Dictionary<string, double> Stats, List<string> Extras) Lines(ulong lines)
    {
        const int size = 12;
        const ulong header = 0x10;
        var (stats, extras) = (new Dictionary<string, double>(), new List<string>());
        if (lines == 0) return (stats, extras);
        var count = _memory.Read<ulong>(lines + GameMemory.ArrayLength);
        if (count > 16) throw new UnreadableException("found a list with an impossible length");
        for (var i = 0UL; i < count; i++)
        {
            ulong At(string name) => lines + GameMemory.ArrayItems + i * size + Field("PrestigeLine", name) - header;
            var special = _memory.Read<int>(At("Special"));
            var name = special != 0 ? layout.Names["PrestigeSpecial"].GetValueOrDefault(special) : layout.Names["ArmorStatType"].GetValueOrDefault(_memory.Read<int>(At("Stat")));
            var amount = (double)_memory.Float(At("Amount"));
            // The code skips a move speed bonus of this kind.
            if (name is null || special != 0 && name == "MoveSpeed") continue;
            if (BoothStats.GetValueOrDefault(name) is { } key)
                stats[key] = stats.GetValueOrDefault(key) + (Stats.ByKey.TryGetValue(key, out var stat) && stat.Unit == StatUnit.Number ? amount : amount / 100);
            else extras.Add(name == "DashInvuln" ? $"+{amount:0.##} s safe time in a dash" : $"+{amount:0.##}% {Words(name).ToLowerInvariant()}");
        }
        return (stats, extras);
    }

    /// <summary>A share of max HP, which the game doesn't list as a stat of its own.</summary>
    internal const string MaxHealthShare = "maxhp%", DifficultyShare = "difficulty";
    private static readonly Dictionary<string, string> BoothStats = new()
    {
        ["Xp"] = "xp", ["Difficulty"] = DifficultyShare, ["MaxHp"] = "maxhp", ["Luck"] = "luck", ["Damage"] = "damage", ["CritChance"] = "critchance", ["CritDamage"] = "critdamage", ["Armor"] = "armor",
        ["Gold"] = "gold", ["Range"] = "range", ["PickupRange"] = "pickup", ["Regen"] = "regen", ["AttackSpeed"] = "attackspeed", ["ProjectileCount"] = "projectiles", ["MoveSpeed"] = "movespeed",
        ["DashDistance"] = "dashdistance", ["Evasion"] = "evasion", ["Lifesteal"] = "lifesteal", ["Thorns"] = "thorns", ["EliteDamage"] = "elitedamage", ["ProjectileSize"] = "projsize",
        ["ProjectileSpeed"] = "projspeed", ["Knockback"] = "knockback", ["ExtraJumps"] = "jumps", ["ExtraJump"] = "jumps", ["ChestDrop"] = "chestdrop", ["RewardDrop"] = "chestdrop",
        ["PowerupChance"] = "powerupchance", ["PowerupPower"] = "poweruppower", ["MaxHpMult"] = MaxHealthShare,
    };

    /// <summary>
    /// The numbers of the six resources that a map's items cost: ore, first monster drop, wood, second monster drop, special
    /// and third monster drop. This follows the game's code, build 27672196 (ArmorPrestigeCosts.Resolve).
    /// </summary>
    private int[] ResourcesOf(int map)
    {
        string[] Scenes(string field) => [.. _memory.ObjectArray(_memory.Pointer(Static("ArmorPrestigeCosts", field)), 100).Select(t => _memory.Text(t) ?? "")];
        var scenes = Scenes("kMapScenes");
        if (map < 0) throw new UnreadableException("found an impossible map");
        if (map >= scenes.Length)
        {
            var scene = Scenes("kOffRouteScenes").ElementAtOrDefault(map - scenes.Length);
            var own = _memory.ObjectArray(_memory.Pointer(Static("MapResourceTable", "LocalSets")), 100).FirstOrDefault(s => s != 0 && Text(s, "MapResourceTable.Set", "Scene") == scene);
            if (scene is null || own == 0) throw new UnreadableException("found a map without resources");
            int Of(string name) => Int(own, "MapResourceTable.Set", name);
            var drops = _memory.IntArray(Link(own, "MapResourceTable.Set", "Monsters"), 16);
            return drops.Length < 3 ? throw new UnreadableException("found a map without resources") : [Of("Ore"), drops[0], Of("Tree"), drops[1], Of("Special"), drops[2]];
        }
        if (scenes.Length != 10) throw new UnreadableException("the maps have changed");
        if (map == 0) return [4, 0, 3, 1, 21, 2];
        if (map == 9) return [82, 87, 81, 88, 83, 89];
        var byMap = _memory.Pointer(Static("ResourceDropFx", "s_monRes")) is not 0 and var table ? _memory.ObjectArray(table, 100) : [];
        var monsters = map < byMap.Length && byMap[map] != 0 ? _memory.IntArray(byMap[map], 16) : [];
        int Monster(int n) => n < monsters.Length ? monsters[n] : n;
        return [12 + map, Monster(0), 4 + map, Monster(1), 21 + map, Monster(2)];
    }

    private static string Words(string name) => CapitalInside().Replace(name, " ");

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CapitalInside();
}
