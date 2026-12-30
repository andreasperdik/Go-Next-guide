using GoNextAdvisor.Core.Advice;
namespace GoNextAdvisor.Core.Game;

public enum ReadState { NoRun, Run, NotReady }

/// <param name="Message">Why there is no snapshot, in words for the player.</param>
public sealed record ReadResult(ReadState State, Snapshot? Snapshot, string Message);

public sealed record CatalogItem(string Name, int Tier, string Description, int MaxCopies);
public sealed record CatalogWeapon(string Type, string Name, string Description);
public sealed record Catalog(IReadOnlyList<CatalogItem> Items, IReadOnlyList<CatalogWeapon> Weapons);

/// <summary>Turns the game's memory into a <see cref="Snapshot"/>. Finds every object again on each read.</summary>
public sealed partial class GameReader(IMemorySource source, ulong gameAssembly, GameLayout layout)
{
    private const int BaseMaxLevel = 50;
    private const int MaxItems = 5000;
    // For about the first second of a map the game is still giving the player's stats and items back.
    private const double StatsReturn = 2;

    private readonly GameMemory _memory = new(source);
    private readonly Dictionary<string, ulong> _classes = [];
    private (ulong Inventory, int Version, IReadOnlyList<HeldItem> Items)? _items;

    /// <summary>Reads the current build. A failed check gives <see cref="ReadState.NotReady"/>, never a partial build.</summary>
    public ReadResult Read()
    {
        try
        {
            if (Bool("MainMenuScreen", "s_inMenu")) return NoRun();
            var stats = Instance("PlayerStats");
            return stats == 0 ? NoRun() : new ReadResult(ReadState.Run, ReadRun(stats), "Run loaded");
        }
        catch (NotReadyException e)
        {
            // PlayerStats is first used when a run loads, so an unused class simply means no run yet.
            return new ReadResult(ReadState.NoRun, null, $"No run loaded ({e.Message})");
        }
        catch (UnreadableException e)
        {
            return new ReadResult(ReadState.NotReady, null, $"Can't read the build right now: {e.Message}");
        }
    }

    /// <summary>All items and weapons the game knows, with their texts. Null until the game has built its lists.</summary>
    public Catalog? ReadCatalog()
    {
        try
        {
            var items = _memory.ObjectList(_memory.Pointer(Static("ItemCatalog", "All")), 1000).Select(i => new CatalogItem(
                RequiredText(i, "ItemDef", "Name"), Int(i, "ItemDef", "Tier"), GameText.Plain(Text(i, "ItemDef", "Description")), Int(i, "ItemDef", "MaxDropCopies"))).ToList();
            var weapons = _memory.ObjectList(_memory.Pointer(Static("PowerUpCatalog", "Weapons")), 500).Select(w => new CatalogWeapon(
                WeaponType(Int(w, "WeaponDef", "Type")), RequiredText(w, "WeaponDef", "Name"), GameText.Plain(Text(w, "WeaponDef", "Description")))).ToList();
            return items.Count == 0 || weapons.Count == 0 ? null : new Catalog(items, weapons);
        }
        catch (Exception e) when (e is UnreadableException or NotReadyException) { return null; }
    }

    private ReadResult NoRun()
    {
        _items = null;
        return new ReadResult(ReadState.NoRun, null, "No run loaded");
    }

    private Snapshot ReadRun(ulong stats)
    {
        var level = Instance("PlayerLevel");
        var gold = Instance("PlayerGold");
        var health = Instance("PlayerHealth");
        if (level == 0 || gold == 0 || health == 0) throw new UnreadableException("the run is still loading");

        var mapSeconds = MapSeconds();
        var offer = LevelUp(Character()) ?? OtherChoice();
        // The clock stands still while a choice is open, and the game shows none before everything is back.
        if (mapSeconds < StatsReturn && offer is null) throw new UnreadableException("the map is still loading");

        var values = Stats.All.ToDictionary(s => s.Key, s => (double)_memory.Float(stats + Field("PlayerStats", s.Field)));
        if (values["luck"] > 0) values["luck"] *= Math.Max(0, PlayerFloat(stats, "luckMult")) * Hubble();
        var character = Character();
        var maxHealth = MaxHealth(health, stats);
        var damageTaken = PlayerFloat(stats, "damageReductionMult");
        var live = new LiveBonuses(LiveBonuses.Fields.ToDictionary(f => f, f => (double)PlayerFloat(stats, f)));
        var boosts = Boosts();
        var boosted = new Dictionary<string, double>(values);
        Core.Game.Boosts.TakeOut(values, boosts);
        var added = new Dictionary<string, double> { ["damage"] = live.Damage(damageTaken, maxHealth > 0 ? (double)Int(health, "PlayerHealth", "currentHealth") / maxHealth : 1), ["attackspeed"] = live.AttackSpeed, ["thorns"] = live.Thorns(maxHealth) };
        foreach (var (stat, more) in added) (values[stat], boosted[stat]) = (values[stat] + more, boosted[stat] + more);

        return new Snapshot(
            _memory.Read<int>(Static("RunSession", "RunId")),
            _memory.Read<int>(Static("RunSession", "MapDepth")) + 1,
            _memory.Read<int>(Static("RunSession", "Kills")),
            character,
            Int(level, "PlayerLevel", "level"), Int(gold, "PlayerGold", "Gold"),
            Int(health, "PlayerHealth", "currentHealth"), maxHealth,
            values, Weapons(character), Items(), offer, NotSolo())
        {
            Boosts = boosts,
            // The game's limits: +100% damage, 100 times and 2,000 metres for each copy.
            Grown = new Dictionary<string, double>
            {
                ["Stockholm Syndrome"] = PlayerFloat(stats, "perKillDamageStack"), ["Snowball"] = Int(stats, "PlayerStats", "snowballProcs") / 100.0, ["Wanderer's Boots"] = PlayerFloat(stats, "distanceDamageBonus") / 2,
            },
            Shown = StatSheet.Shown(boosted, damageTaken, live.DamageMultiplier(boosted["movespeed"], PlayerFloat(stats, "termsHalvings"), PlayerFloat(stats, "supremePhoenixRebirths"))),
            MapSeconds = mapSeconds,
            BossSkulls = Goal("s_skullsUsed", "s_skullTotal"),
            StreetLamps = Goal("s_lampsUsed", "s_lampTotal"),
            BonusBosses = Extra<int>("WarboarBossSpawner", "s_bonusPerWave") is >= 0 and <= 100 and var bonus ? bonus : null,
            Difficulty = Extra<float>("RunDifficulty", "EnemyHealthMult") is >= 1 and < 1000 and var harder ? (harder - 1) * Hubble() : null,
            TotalDamage = Extra<double>("RunStats", "TotalDamageDealt") is >= 0 and < double.PositiveInfinity and var dealt ? dealt : null,
            Bosses = Bosses(),
            Ranked = Bool("RankedMode", "Active"),
            // The ranked mode with a random hero always has every slot, whatever "Weapons per run" says.
            WeaponSlots = TryClass("RankedRandomAll", out _) && Bool("RankedMode", "Active") && Bool("RankedRandomAll", "s_latched") ? SynergyEngine.WeaponSlots : null,
        };
    }

    private double? MapSeconds()
    {
        if (!TryClass("GameTimer", out _)) return null;
        try { return Instance("GameTimer") is not 0 and var timer && _memory.Float(timer + Field("GameTimer", "Elapsed")) is >= 0 and < 86_400 and var seconds ? seconds : null; }
        // The clock only sharpens the advice, so the build counts without it.
        catch (UnreadableException) { return null; }
    }

    /// <summary>A static value that only sharpens the advice: null if this game has none or it can't be read.</summary>
    private T? Extra<T>(string cls, string name) where T : unmanaged
    {
        try { return TryClass(cls, out _) ? _memory.Read<T>(Static(cls, name)) : null; }
        catch (UnreadableException) { return null; }
    }

    // The game counts a map's skulls and lamps shortly after it loads, and has -1 until then.
    private (int Used, int Total)? Goal(string used, string total) =>
        Extra<int>("PrestigeObjectives", used) is >= 0 and <= 1000 and var u && Extra<int>("PrestigeObjectives", total) is >= 0 and <= 1000 and var t ? (u, t) : null;

    private IReadOnlyList<string> Boosts()
    {
        // A buff is a type, a start, an end and what takes it back.
        const int buffSize = 24;
        try
        {
            return TryClass("PowerupManager", out _) && _memory.Pointer(Static("PowerupManager", "s_buffs")) is not 0 and var list
                ? [.. _memory.FirstNumbers(list, 50, buffSize).Select(t => Core.Game.Boosts.Names.GetValueOrDefault(t)).OfType<string>().Distinct()] : [];
        }
        catch (UnreadableException) { return []; }
    }

    private List<BossBar>? Bosses()
    {
        const string bar = "BossHealthBar.Slot";
        try
        {
            if (!layout.Classes.ContainsKey(bar) || Window("BossHealthBar") is not (not 0 and var ui) || Link(ui, "BossHealthBar", "_slots") is not (not 0 and var slots)) return null;
            double Number(ulong slot, string name) => _memory.Read<double>(slot + Field(bar, name));
            // A bar that was just claimed has -1 until its boss reports its health.
            return _memory.ObjectList(slots, 100).Where(s => s != 0 && Flag(s, bar, "inUse") && Number(s, "lastMax") > 0)
                .Select(s => new BossBar(GameText.Plain(Text(s, bar, "bossName")), Number(s, "lastCur"), Number(s, "lastMax"), Flag(s, bar, "superBoss"))).ToList();
        }
        catch (Exception e) when (e is UnreadableException or NotReadyException) { return null; }
    }

    private float PlayerFloat(ulong stats, string name) => _memory.Float(stats + Field("PlayerStats", name));

    /// <summary>Max HP the way the game's own getter works it out. The stored number leaves out the multipliers.</summary>
    private int MaxHealth(ulong health, ulong stats)
    {
        var stored = Int(health, "PlayerHealth", "maxHealth");
        var authored = Int(health, "PlayerHealth", "_authoredBase") is >= 0 and var a ? a : stored;
        var max = Math.Round(authored * Math.Max(0.01, PlayerFloat(stats, "maxHealthMult"))) + _memory.Read<int>(stats + Field("PlayerStats", "maxHealthBonus")) + stored - authored;
        if (PlayerFloat(stats, "maxHealthPoolPct") is > 0 and var pool) max = Math.Round(max * (1 + pool));
        // Terms and Conditions halves it up to 6 times, and each card from Buy Now, Pay Later takes 10%.
        var pact = Math.Pow(0.5, Math.Clamp(PlayerFloat(stats, "termsHalvings"), 0, 6)) * Math.Pow(0.9, Math.Max(0, PlayerFloat(stats, "bnplCardsBought")));
        if (pact < 1) max = Math.Max(1, Math.Round(max * pact));
        if (PlayerFloat(stats, "supremePhoenixRebirths") is > 0 and var rebirths) max = Math.Round(max * (Math.Pow(2, Math.Min(rebirths, 6)) + Math.Max(0, rebirths - 6)));
        return (int)Math.Clamp(max, 1, 1_000_000_000);
    }

    // The Astronomy modifier Hubble Expansion is the first bit.
    private double Hubble() => TryClass("AstronomyItems", out _) && (_memory.Read<int>(Static("AstronomyItems", "s_run")) & 1) != 0 ? 1.5 : 1;

    // RunBody is the body the run uses. Selected is the menu choice, for the moments when RunBody is empty.
    private string? Character()
    {
        var run = _memory.Text(_memory.Pointer(Static("CharacterSelection", "RunBody")));
        if (!string.IsNullOrEmpty(run)) return run;
        var selected = _memory.Text(_memory.Pointer(Static("CharacterSelection", "Selected")));
        return string.IsNullOrEmpty(selected) ? null : selected;
    }

    /// <summary>
    /// The variant that replaces a weapon in this run. The game keeps the original's name on cards and
    /// weapons, and swaps in the variant's name when it draws them.
    /// </summary>
    private (string Name, string Description)? VariantFor(int type, string? character)
    {
        if (!TryClass("WeaponVariants", out _)) return null;
        var list = _memory.Pointer(Static("WeaponVariants", "All"));
        if (list == 0) return null;
        IReadOnlyList<string> Ids(string set) => _memory.Pointer(Static("WeaponVariants", set)) is not 0 and var s ? _memory.TextSet(s, 500) : [];
        var ofType = _memory.ObjectList(list, 200).Where(v => Int(v, "Variant", "Base") == type).ToList();
        string Id(ulong v) => RequiredText(v, "Variant", "Id");
        // A hero's own variant is on unless the player switched it off, and then the hero gets no other one.
        var own = ofType.FirstOrDefault(v => Text(v, "Variant", "Hero") is { Length: > 0 } hero && hero.Equals(character, StringComparison.OrdinalIgnoreCase));
        var used = own != 0 ? Ids("s_heroOff").Contains(Id(own)) ? 0 : own
            : ofType.Count == 0 ? 0 : Ids("s_active") is var active ? ofType.FirstOrDefault(v => active.Contains(Id(v))) : 0;
        return used == 0 ? null : (GameText.Plain(RequiredText(used, "Variant", "Name")), GameText.Plain(Text(used, "Variant", "Description")));
    }

    /// <summary>Damage by weapon name, by the game's own count for its run summary.</summary>
    private Dictionary<string, double> WeaponDamage()
    {
        var damage = new Dictionary<string, double>();
        if (!TryClass("RunStats", out _) || _memory.Pointer(Static("RunStats", "s_tallies")) is not (not 0 and var list)) return damage;
        try
        {
            foreach (var t in _memory.ObjectList(list, 2000).Where(t => t != 0 && Int(t, "Tally", "Kind") == 0))
                if (_memory.Read<double>(t + Field("Tally", "Damage")) is >= 0 and < double.PositiveInfinity and var done)
                    damage[Letters(Text(t, "Tally", "Name") ?? "")] = done;
            return damage;
        }
        // The list changes during a fight. The next read gets it.
        catch (UnreadableException) { return []; }
    }

    private static string Letters(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private List<HeldWeapon> Weapons(string? character)
    {
        var manager = Instance("WeaponManager");
        if (manager == 0) throw new UnreadableException("the run is still loading");
        var slots = _memory.ObjectArray(_memory.Pointer(manager + Field("WeaponManager", "slots")), 16);
        var characterBonus = _memory.Read<int>(Static("CharacterPerks", "s_weaponLevelBonus"));

        var damage = WeaponDamage();
        var weapons = new List<HeldWeapon>();
        for (var i = 0; i < slots.Length; i++)
        {
            var w = slots[i];
            if (w == 0 || IsDestroyed(w)) continue;
            var type = WeaponType(Int(w, "WeaponBase", "Type"));
            var stored = GameText.Plain(Text(w, "WeaponBase", "DisplayName"));
            var name = VariantFor(Int(w, "WeaponBase", "Type"), character)?.Name ?? stored;
            var level = Int(w, "WeaponBase", "Level");
            if (level is < 0 or > 100_000) throw new UnreadableException("found a weapon with an impossible level");
            weapons.Add(new HeldWeapon(i + 1, type, name == "" ? type : name, level,
                BaseMaxLevel + Int(w, "WeaponBase", "ForgeMaxLevelBonus") + characterBonus,
                Float(w, "FlatDamage"), Float(w, "CritChance"), Float(w, "CritDamageMult"), Float(w, "AttackSpeedMult"),
                Int(w, "WeaponBase", "ExtraProjectiles"))
            {
                Damage = new[] { name, stored, type }.Select(n => damage.GetValueOrDefault(Letters(n))).Max(),
            });
        }
        return weapons;
    }

    private IReadOnlyList<HeldItem> Items()
    {
        var inventory = Instance("ItemInventory");
        if (inventory == 0) throw new UnreadableException("the run is still loading");
        var version = Int(inventory, "ItemInventory", "_ownedVersion");
        var list = _memory.Pointer(inventory + Field("ItemInventory", "Owned"));
        if (list == 0) return [];
        // The size is compared as well, in case the game changes the list before it raises the version.
        var owned = _memory.ObjectList(list, MaxItems);
        if (_items is { } known && known.Inventory == inventory && known.Version == version && known.Items.Sum(i => i.Count) == owned.Length)
            return known.Items;

        // The list has one entry per copy, in the order they were picked up.
        var items = owned.GroupBy(i => i)
            .Select(g => (Name: RequiredText(g.Key, "ItemDef", "Name"), Tier: Int(g.Key, "ItemDef", "Tier"), Count: g.Count()))
            .GroupBy(i => i.Name)
            .Select(g => new HeldItem(g.Key, g.First().Tier, g.Sum(i => i.Count)))
            .ToList();
        if (items.Any(i => i.Tier < 0 || i.Tier >= Tiers.Items.Length)) throw new UnreadableException("found an item with an unknown rarity");
        if (Int(inventory, "ItemInventory", "_ownedVersion") != version) throw new UnreadableException("the items changed while they were read");
        _items = (inventory, version, items);
        return items;
    }

    private Offer? LevelUp(string? character)
    {
        // This class is first used at the first level-up.
        if (!TryClass("LevelUpUI", out _) || !Bool("LevelUpUI", "IsShowing")) return null;
        var ui = Instance("LevelUpUI");
        if (ui == 0) return null;
        // The mystery card is hidden by the game on purpose, so it is not read here.
        var picks = _memory.Pointer(ui + Field("LevelUpUI", "currentPicks"));
        if (picks == 0) return null;
        var doubled = _memory.Pointer(ui + Field("LevelUpUI", "glitchedSlots")) is not 0 and var set ? _memory.IntSet(set, 64) : [];
        var cards = _memory.ObjectList(picks, 16).Select((c, i) => (Card: c, Index: i)).Where(c => c.Card != 0)
            .Select(c => Card(c.Card, character) with { Position = c.Index + 1, Doubled = doubled.Contains(c.Index) }).ToList();
        if (!Bool("LevelUpUI", "IsShowing") || cards.Count == 0) return null;
        return new Offer(cards, Int(ui, "LevelUpUI", "rerollCharges"), Int(ui, "LevelUpUI", "skipCharges"))
        {
            TakeAll = Flag(ui, "LevelUpUI", "_alignmentDeal"), Banishes = Banishes(), HasMysteryCard = _memory.Pointer(ui + Field("LevelUpUI", "_mysteryPick")) != 0,
        };
    }

    /// <summary>
    /// The game's own sum: 5 on every map less those used, one per Ctrl+Z held, and one on the first map for the Singularity's
    /// Spare Banish. The lowest number stands for a map on which the game hasn't counted yet.
    /// </summary>
    private int? Banishes()
    {
        if (!TryClass("BanishCharges", out _)) return null;
        var left = _memory.Read<int>(Static("BanishCharges", "s_left"));
        var spare = TryClass("SingularityBonuses", out _) && _memory.Read<byte>(Static("SingularityBonuses", "s_enabled")) != 0
            && (_memory.Read<int>(Static("SingularityBonuses", "s_ones")) & SpareBanish) != 0 && _memory.Read<int>(Static("RunSession", "MapDepth")) == 0;
        return Math.Max(0, (left == int.MinValue ? BanishesPerMap : left) + (Items().FirstOrDefault(i => i.Name == "Ctrl+Z")?.Count ?? 0) + (spare ? 1 : 0));
    }

    private const int BanishesPerMap = 5, SpareBanish = 1 << 1;

    /// <summary>Why the last read left out a shop, altar or other window, or null. For the reading test.</summary>
    public string? ChoiceProblem { get; private set; }

    /// <summary>
    /// The choices other than a level-up. A window that can't be read is left out, because the rest of
    /// the build is still right.
    /// </summary>
    private Offer? OtherChoice()
    {
        ChoiceProblem = null;
        foreach (var read in new Func<Offer?>[] { Chest, Merchant, Vault, Altar, Statue, Anvil, Mixer, PhoneBooth })
            try
            {
                if (read() is { Cards.Count: > 0 } offer) return offer;
            }
            catch (Exception e) when (e is UnreadableException or NotReadyException) { ChoiceProblem = $"{read.Method.Name}: {e.Message}"; }
        return null;
    }

    /// <summary>The window behind a class's Instance, or 0 if this game has none or hasn't shown it yet.</summary>
    private ulong Window(string cls) => TryClass(cls, out _) ? Instance(cls) : 0;
    private bool Flag(ulong instance, string cls, string name) => _memory.Bool(instance + Field(cls, name));
    private ulong Link(ulong instance, string cls, string name) => _memory.Pointer(instance + Field(cls, name));

    private OfferedCard ItemCard(ulong item, int position, int? price = null)
    {
        var name = RequiredText(item, "ItemDef", "Name");
        return new OfferedCard(name, GameText.Plain(Text(item, "ItemDef", "Description")), Math.Clamp(Int(item, "ItemDef", "Tier"), 0, Tiers.Items.Length - 1), CardKind.Item, new Dictionary<string, double>())
        {
            Position = position, Price = price,
            AtLimit = Int(item, "ItemDef", "MaxDropCopies") is > 0 and var most && (Items().FirstOrDefault(i => i.Name == name)?.Count ?? 0) >= most,
        };
    }

    // The item is read only once the chest shows it with its buttons, so nothing is spoiled.
    private Offer? Chest()
    {
        const int final = 10;
        var ui = Window("ChestCinemaUI");
        bool Showing() => Int(ui, "ChestCinemaUI", "_phase") == final && Flag(ui, "ChestCinemaUI", "_btnReady");
        if (ui == 0 || !Showing()) return null;
        var cards = new[] { "_rolled", "_bonus" }.Select(f => Link(ui, "ChestCinemaUI", f)).Where(i => i != 0).Select((i, n) => ItemCard(i, n + 1)).ToList();
        return Showing() ? new Offer(cards, 0, 0) { Kind = ChoiceKind.Chest, Banishes = Banishes() } : null;
    }

    private Offer? Merchant()
    {
        var ui = Window("VendorShopUI");
        if (ui == 0) return null;
        // Each slot of the window keeps the price it shows, which is also what the game takes.
        var slots = Link(ui, "VendorShopUI", "slots") is not 0 and var s ? _memory.ObjectArray(s, 16) : [];
        return Stock(ui, "VendorShopUI", ChoiceKind.Merchant, (vendor, i) =>
            Flag(vendor, "VendorNPC", "IsWitch") || Flag(vendor, "VendorNPC", "IsExchange") ? 0
            : i < slots.Length && slots[i] != 0 && Int(slots[i], "Slot", "priceValue") is > 0 and var price ? price : null);
    }

    private Offer? Vault() => Window("VaultShopUI") is not 0 and var ui
        ? Stock(ui, "VaultShopUI", ChoiceKind.Vault, (_, _) => 0) is { } offer
            ? offer with { Rerolls = Window("LevelUpUI") is not 0 and var l ? Int(l, "LevelUpUI", "rerollCharges") : 0 } : null
        : null;

    // A merchant sells one thing, so after a purchase there is nothing left to choose.
    private Offer? Stock(ulong ui, string cls, ChoiceKind kind, Func<ulong, int, int?> price)
    {
        var vendor = Link(ui, cls, "activeVendor");
        if (vendor == 0 || IsDestroyed(vendor) || Flag(vendor, "VendorNPC", "hasPurchased")) return null;
        if (Link(vendor, "VendorNPC", "inventory") is not (not 0 and var stock) || Link(vendor, "VendorNPC", "sold") is not (not 0 and var gone)) return null;
        var sold = _memory.BoolArray(gone, 16);
        var cards = _memory.ObjectArray(stock, 16).Select((item, i) => (item, i)).Where(x => x.item != 0 && !(x.i < sold.Length && sold[x.i]))
            .Select(x => ItemCard(x.item, x.i + 1, price(vendor, x.i))).ToList();
        return Link(ui, cls, "activeVendor") == vendor ? new Offer(cards, 0, 0) { Kind = kind } : null;
    }

    private Offer? Altar()
    {
        var ui = Window("AltarRewardUI");
        if (ui == 0 || !Flag(ui, "AltarRewardUI", "open") || Link(ui, "AltarRewardUI", "options") is not (not 0 and var options)) return null;
        var cards = _memory.ObjectArray(options, 16).Select((c, i) => (c, i)).Where(x => x.c != 0).Select(x => Blessing(Card(x.c, null)) with { Position = x.i + 1 }).ToList();
        return Flag(ui, "AltarRewardUI", "open") ? new Offer(cards, 0, 0) { Kind = ChoiceKind.Altar } : null;
    }

    // A blessing has no name. The game writes its bonuses, one per line, where other cards have theirs.
    private static OfferedCard Blessing(OfferedCard card) => card.Description != "" ? card
        : card with { Name = card.Name.ReplaceLineEndings(", "), Description = card.Name };

    private Offer? Statue()
    {
        var ui = Window("StatueShrineUI");
        if (ui == 0 || !Flag(ui, "StatueShrineUI", "open") || Link(ui, "StatueShrineUI", "pacts") is not (not 0 and var pacts)) return null;
        // Pacts lie in the array itself, not behind pointers, so the 16 bytes of an object's header are missing.
        const ulong header = 0x10, size = 48;
        if (Field("StatuePact", "costIndex") != header + size - 4) throw new UnreadableException("a pact has a different size");
        var count = _memory.Read<ulong>(pacts + GameMemory.ArrayLength);
        if (count > 8) throw new UnreadableException("found a list with an impossible length");
        var cards = Enumerable.Range(0, (int)count).Select(i =>
        {
            string Part(string name) => GameText.Plain(_memory.Text(_memory.Pointer(pacts + GameMemory.ArrayItems + (ulong)i * size + Field("StatuePact", name) - header)));
            return new OfferedCard(Part("boostLabel"), Part("costLabel"), 0, CardKind.Pact, new Dictionary<string, double>())
                { Position = i + 1, Pact = (Stats.FromGame(Part("boostIconKey")), Stats.FromGame(Part("costIconKey"))) };
        }).Where(c => c.Name != "").ToList();
        return Flag(ui, "StatueShrineUI", "open") ? new Offer(cards, 0, 0) { Kind = ChoiceKind.Statue } : null;
    }

    private Offer? Anvil()
    {
        var ui = Window("AnvilDepositUI");
        if (ui == 0 || !Flag(ui, "AnvilDepositUI", "open") || Link(ui, "AnvilDepositUI", "weapons") is not (not 0 and var list)) return null;
        var character = Character();
        var held = Weapons(character);
        var cards = _memory.ObjectList(list, 16).Select((w, i) => (w, i)).Where(x => x.w != 0 && !IsDestroyed(x.w)).Select(x =>
        {
            var name = VariantFor(Int(x.w, "WeaponBase", "Type"), character)?.Name ?? GameText.Plain(Text(x.w, "WeaponBase", "DisplayName"));
            return new OfferedCard(name, $"Level {Int(x.w, "WeaponBase", "Level")}", 0, CardKind.HeldWeapon, new Dictionary<string, double>()) { Position = x.i + 1 };
        }).ToList();
        return Flag(ui, "AnvilDepositUI", "open") ? new Offer(cards, 0, 0) { Kind = ChoiceKind.Anvil } : null;
    }

    private OfferedCard Card(ulong card, string? character)
    {
        bool Flag(string name) => _memory.Bool(card + Field("PowerUp", name));
        var kind = Flag("IsWeapon") ? CardKind.Weapon : Flag("IsArmor") ? CardKind.Armor : Flag("IsPassive") ? CardKind.Passive : CardKind.Stat;

        var amounts = new Dictionary<string, double>();
        var array = _memory.Pointer(card + Field("PowerUp", "AutoPickAmounts"));
        // On weapon cards the same numbers describe the weapon, not the player.
        if (kind != CardKind.Weapon && array != 0)
        {
            var bits = Int(card, "PowerUp", "AutoPickStats");
            var values = _memory.FloatArray(array, 64);
            foreach (var stat in Stats.All)
                if ((bits >> stat.CardIndex & 1) != 0 && stat.CardIndex < values.Length && float.IsFinite(values[stat.CardIndex]))
                    amounts[stat.Key] = values[stat.CardIndex];
        }
        var (name, text) = (GameText.Plain(RequiredText(card, "PowerUp", "Name")), GameText.Plain(Text(card, "PowerUp", "Description")));
        if (kind == CardKind.Weapon && WeaponNumber(name) is { } type && VariantFor(type, character) is { } variant)
            // An upgrade card lists numbers, which are right for the variant too. Only a new weapon's text is replaced.
            (name, text) = (variant.Name, text.Contains('→') ? text : variant.Description);
        return new OfferedCard(name, text,
            Tiers.FromCard(Int(card, "PowerUp", "Tier")), kind, amounts);
    }

    /// <summary>
    /// The advisor is for solo runs, ranked ones too. Returns why this run doesn't count as one, or null if it is solo.
    /// Anything that can't be read counts as "not solo".
    /// </summary>
    private string? NotSolo()
    {
        try
        {
            if (Bool("RankedMode", "Coop") || Bool("RankedMode", "Duel")) return "this is a ranked co-op run or a duel";
            if (_memory.Read<int>(Static("CoopRunMode", "Mode")) is not (0 or 1)) return "this is a co-op or versus mode";
            if (_memory.Read<int>(Static("ArcadeMode", "Current")) != 0) return "this is an arcade mode";
            if (Bool("NetworkServer", "active")) return "the game is hosting other players";
            if (_memory.Read<int>(Static("NetworkClient", "connectState")) is not (0 or 4)) return "the game is connected to other players";
            return null;
        }
        catch (Exception e) when (e is NotReadyException or UnreadableException)
        {
            return $"the advisor can't tell if this is a solo run ({e.Message})";
        }
    }

    /// <summary>The type number of a weapon by its name on a card, or null.</summary>
    private int? WeaponNumber(string name)
    {
        if (!TryClass("PowerUpCatalog", out _)) return null;
        foreach (var w in _memory.ObjectList(_memory.Pointer(Static("PowerUpCatalog", "Weapons")), 500))
            if (Text(w, "WeaponDef", "Name") == name) return Int(w, "WeaponDef", "Type");
        return null;
    }

    private string WeaponType(int type) => layout.WeaponTypes.GetValueOrDefault(type) ?? throw new UnreadableException($"found unknown weapon type {type}");

    /// <summary>The object behind a class's Instance. 0 if there is none, or if the game has destroyed it.</summary>
    private ulong Instance(string cls)
    {
        var instance = _memory.Pointer(Static(cls, "Instance"));
        if (instance == 0 || IsDestroyed(instance)) return 0;
        if (_memory.ClassNameOf(instance) != cls) throw new UnreadableException($"{cls} points to something else");
        return instance;
    }

    // Unity keeps the object but clears this pointer.
    private bool IsDestroyed(ulong instance) => _memory.Read<ulong>(instance + Field("Object", "m_CachedPtr")) == 0;

    private ulong Field(string cls, string name) => (ulong)layout.Classes[cls].Fields[name].Offset;
    private int Int(ulong instance, string cls, string name) => _memory.Read<int>(instance + Field(cls, name));
    private float Float(ulong weapon, string name) => _memory.Float(weapon + Field("WeaponBase", name));
    private string? Text(ulong instance, string cls, string name) => _memory.Text(_memory.Pointer(instance + Field(cls, name)));
    private bool Bool(string cls, string name) => _memory.Bool(Static(cls, name));

    private string RequiredText(ulong instance, string cls, string name) =>
        Text(instance, cls, name) is { Length: > 0 } text ? text : throw new UnreadableException($"{cls} has no {name.ToLowerInvariant()}");

    /// <summary>Address of a static field.</summary>
    private ulong Static(string cls, string name)
    {
        var data = _memory.Pointer(Class(cls) + (ulong)layout.StaticFieldsOffset);
        return data != 0 ? data + Field(cls, name) : throw new NotReadyException($"the game has not used {cls} yet");
    }

    private ulong Class(string name) => TryClass(name, out var cls) ? cls : throw new NotReadyException($"the game has not used {name} yet");

    private bool TryClass(string name, out ulong cls)
    {
        if (_classes.TryGetValue(name, out cls)) return true;
        if (!layout.Classes.TryGetValue(name, out var wanted)) return false;
        var value = _memory.Read<ulong>(gameAssembly + wanted.Slot);
        // An odd number is the class's number, not its address: the game has not needed the class yet.
        if (value == 0 || (value & 1) != 0) return false;
        if (_memory.ClassNameAt(value) != name || _memory.NamespaceAt(value) != wanted.Namespace)
            throw new UnreadableException($"the place for {name} holds something else");
        _classes[name] = cls = value;
        return true;
    }

    private sealed class NotReadyException(string message) : Exception(message);
}
