namespace GoNextAdvisor.Core.Game;

/// <summary>
/// Works out a <see cref="GameLayout"/> from the two game files on disk. Nothing in the running game
/// is touched. Every wanted field must exist with the expected type, or the whole layout is refused.
/// A missing optional class only switches off the feature that needs it.
/// </summary>
public static class LayoutExtractor
{
    // Class, namespace, and the fields to read with the type each must have.
    // "@Name" stands for the auto-property field "<Name>k__BackingField".
    // "Outer.Name" is a class called Name. The part before the dot only tells it from others with that name.
    internal static readonly (string Class, string Namespace, string Fields)[] Wanted =
    [
        ("Object", "UnityEngine", "m_CachedPtr:nint"),
        ("MainMenuScreen", "", "s_inMenu:bool"),
        ("RunSession", "", "@RunId:int @MapDepth:int @Kills:int"),
        ("CharacterSelection", "", "@Selected:string @RunBody:string"),
        ("PlayerStats", "", "@Instance:PlayerStats luckMult:float damageReductionMult:float maxHealthMult:float maxHealthBonus:int " +
                            "maxHealthPoolPct:float termsHalvings:float bnplCardsBought:float supremePhoenixRebirths:float snowballProcs:int " + string.Join(' ', LiveBonuses.Fields.Select(f => f + ":float")) + " " + string.Join(' ', Stats.All.Select(s => s.Field + ":float"))),
        ("PlayerLevel", "", "@Instance:PlayerLevel level:int"),
        ("PlayerGold", "", "@Instance:PlayerGold @Gold:int"),
        ("PlayerHealth", "", "@Instance:PlayerHealth currentHealth:int maxHealth:int _authoredBase:int"),
        ("ItemInventory", "", "@Instance:ItemInventory @Owned:List`1<ItemDef> _ownedVersion:int"),
        ("ItemDef", "", "Name:string Description:string Tier:ItemTier MaxDropCopies:int"),
        ("ItemCatalog", "", "All:List`1<ItemDef>"),
        ("WeaponManager", "", "@Instance:WeaponManager slots:WeaponBase[]"),
        ("WeaponBase", "", "@Type:WeaponType @DisplayName:string @Level:int @ForgeMaxLevelBonus:int @FlatDamage:float " +
                           "@CritChance:float @CritDamageMult:float @AttackSpeedMult:float @ExtraProjectiles:int"),
        ("CharacterPerks", "", "s_weaponLevelBonus:int"),
        ("PowerUpCatalog", "", "Weapons:List`1<WeaponDef>"),
        ("WeaponDef", "", "Type:WeaponType Name:string Description:string"),
        ("LevelUpUI", "", "@Instance:LevelUpUI @IsShowing:bool currentPicks:List`1<PowerUp> rerollCharges:int skipCharges:int " +
                         "glitchedSlots:HashSet`1<int> _mysteryPick:PowerUp _alignmentDeal:bool"),
        ("PowerUp", "", "Name:string Description:string Tier:BookTier IsBook:bool IsWeapon:bool IsArmor:bool IsPassive:bool " +
                        "AutoPickStats:int AutoPickAmounts:float[]"),
        ("RankedMode", "", "@Active:bool @Coop:bool @Duel:bool"),
        ("CoopRunMode", "", "@Mode:Kind"),
        ("ArcadeMode", "", "@Current:Game"),
        ("NetworkServer", "Mirror", "@active:bool"),
        ("NetworkClient", "Mirror", "connectState:ConnectState"),
    ];

    /// <summary>What the choices other than a level-up need, and the extras that make the advice better.</summary>
    internal static readonly (string Class, string Namespace, string Fields)[] Optional =
    [
        ("VendorShopUI", "", "@Instance:VendorShopUI slots:Slot[] activeVendor:VendorNPC"),
        ("VaultShopUI", "", "@Instance:VaultShopUI activeVendor:VendorNPC"),
        ("VendorNPC", "", "inventory:ItemDef[] sold:bool[] hasPurchased:bool IsWitch:bool IsExchange:bool"),
        // Several classes are called Slot. Only the merchant's has these fields.
        ("Slot", "", "priceValue:int popRatio:float"),
        ("AltarRewardUI", "", "@Instance:AltarRewardUI options:PowerUp[] open:bool"),
        ("StatueShrineUI", "", "@Instance:StatueShrineUI pacts:StatuePact[] open:bool"),
        ("StatuePact", "", "boostLabel:string costLabel:string boostIconKey:string costIconKey:string costIndex:int"),
        ("AnvilDepositUI", "", "@Instance:AnvilDepositUI weapons:List`1<WeaponBase> open:bool"),
        ("ChestCinemaUI", "", "Instance:ChestCinemaUI _phase:Phase _btnReady:bool _rolled:ItemDef _bonus:ItemDef"),
        ("BanishCharges", "", "s_left:int"),
        ("SingularityBonuses", "", "s_enabled:bool s_ones:int"),
        ("GameTimer", "", "@Instance:GameTimer @Elapsed:float"),
        ("AstronomyItems", "", "s_run:int"),
        ("PowerupManager", "", "s_buffs:List`1<ActiveBuff>"),
        ("RankedRandomAll", "", "s_latched:bool"),
        ("WeaponVariants", "", "All:List`1<Variant> s_active:HashSet`1<string> s_heroOff:HashSet`1<string>"),
        ("Variant", "", "Id:string Base:WeaponType Name:string Description:string Hero:string"),
        ("RunStats", "", "s_tallies:List`1<Tally> @TotalDamageDealt:double"),
        ("Tally", "", "Name:string Kind:Source Damage:double"),
        ("PrestigeObjectives", "", "s_skullTotal:int s_skullsUsed:int s_lampTotal:int s_lampsUsed:int s_superBossDown:bool"),
        ("WarboarBossSpawner", "", "s_bonusPerWave:int"),
        ("RunDifficulty", "", "EnemyHealthMult:float"),
        ("BossHealthBar", "", "@Instance:BossHealthBar _slots:List`1<Slot>"),
        // The mixer has a small panel next to it and a full window. Both hold the machine.
        ("SmoothieFloatUI", "", "@Instance:SmoothieFloatUI _machine:LootSmoothie"),
        ("SmoothieMachineUI", "", "@Instance:SmoothieMachineUI machine:LootSmoothie open:bool"),
        ("LootSmoothie", "", "costPerUse:int @UsesLeft:int"),
        ("Drop.ItemDef", "", "BaseDropWeight:float OwnedDropWeightMult:float"),
        ("PlayerUnlocks", "", "s_items:HashSet`1<string>"),
        ("RunContentFilter", "", "s_itemsOff:HashSet`1<string> s_runItemsOff:HashSet`1<string>"),
        ("ChestItems", "", "s_banished:HashSet`1<string>"),
        // The phone booth. Its rows are the items on the tab that is open.
        ("ForgeUI", "", "@Instance:ForgeUI open:bool bonusView:bool world:int _rows:List`1<ForgeItem>[]"),
        ("ForgeItem", "", "Id:string Name:string Map:int Tier:ForgeRank Gold:int RoleCost:int[] Children:ForgeItem[] Lines:PrestigeLine[]"),
        ("PrestigeLine", "", "Stat:ArmorStatType Special:PrestigeSpecial Amount:float"),
        ("ForgeState", "", "s_owned:Dictionary`2<string,int> s_visited:HashSet`1<int> s_dealt:Dictionary`2<string,ArmorPassiveId> " +
                           "s_linesFrom:Dictionary`2<string,string> s_bossDealt:Dictionary`2<string,ResourceType> s_bonus:Dictionary`2<int,ForgeItem[]> RerollPrices:int[]"),
        ("ForgeCatalog", "", "s_all:ForgeItem[]"),
        ("ResourceInventory", "", "s_counts:int[]"),
        ("ResourceDropFx", "", "s_monRes:ResourceType[][]"),
        ("ArmorPrestigeCosts", "", "kMapScenes:string[] kOffRouteScenes:string[]"),
        ("MapResourceTable", "", "LocalSets:Set[]"),
        ("MapResourceTable.Set", "", "Scene:string Tree:ResourceType Ore:ResourceType Special:ResourceType Monsters:ResourceType[]"),
        ("BossHealthBar.Slot", "", "inUse:bool superBoss:bool bossName:string lastCur:double lastMax:double"),
    ];

    /// <summary>Lists of names that the phone booth's items refer to by number, with the first name in each.</summary>
    internal static readonly (string Name, string First)[] Lists = [("ResourceType", "Cloth"), ("ArmorStatType", "Xp"), ("PrestigeSpecial", "None"), ("ArmorPassiveId", "Executioner")];

    // Classes whose static data is never read need no slot; their field offsets are enough.
    private static readonly HashSet<string> NoSlotNeeded = ["Object", "ItemDef", "WeaponBase", "WeaponDef", "PowerUp", "VendorNPC", "Slot", "StatuePact", "Variant", "Tally", "BossHealthBar.Slot",
        "LootSmoothie", "Drop.ItemDef", "ForgeItem", "PrestigeLine", "MapResourceTable.Set"];

    public static GameLayout Extract(string gameFolder) => Extract(
        ReadShared(GameFiles.Assembly(gameFolder)), ReadShared(GameFiles.Metadata(gameFolder)));

    internal static GameLayout Extract(byte[] assembly, byte[] metadataBytes)
    {
        var image = new PeImage(assembly);
        var metadata = new Metadata(metadataBytes);
        var types = new TypeTable(image, metadata);

        var byName = metadata.TypeDefs.ToLookup(t => (t.Namespace, t.Name));
        var problems = new List<string>();
        var found = new List<(string Class, string Namespace, int Byval, Dictionary<string, FieldLayout> Fields)>();
        var missing = new List<string>();
        foreach (var (cls, ns, wanted, isOptional) in Wanted.Select(w => (w.Class, w.Namespace, w.Fields, false)).Concat(Optional.Select(o => (o.Class, o.Namespace, o.Fields, true))))
        {
            var matches = byName[(ns, cls[(cls.LastIndexOf('.') + 1)..])].Select(t => (Type: t, Read: FieldsOf(t, cls, wanted))).ToList();
            // Classes inside other classes can share a name, so the one with the right fields counts.
            var fitting = matches.Where(m => m.Read.Problems.Count == 0).ToList();
            if (fitting.Count == 1) { found.Add((cls, ns, fitting[0].Type.ByvalType, fitting[0].Read.Fields)); continue; }
            var wrong = matches.Count == 1 ? matches[0].Read.Problems : [$"class {cls}: found {matches.Count}"];
            (isOptional ? missing : problems).AddRange(wrong);
        }
        if (problems.Count > 0) throw new InvalidDataException("This game version is different: " + string.Join("; ", problems));

        (Dictionary<string, FieldLayout> Fields, List<string> Problems) FieldsOf(Metadata.TypeDef definition, string cls, string wanted)
        {
            var all = types.FieldsOf(definition).ToLookup(f => f.Name);
            var fields = new Dictionary<string, FieldLayout>();
            var wrong = new List<string>();
            foreach (var entry in wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = entry.IndexOf(':');
                var (name, type) = (entry[..colon], entry[(colon + 1)..]);
                var real = name[0] == '@' ? $"<{name[1..]}>k__BackingField" : name;
                var field = all[real].FirstOrDefault();
                if (field is null) wrong.Add($"{cls}.{real} is gone");
                else if (field.Type != type) wrong.Add($"{cls}.{real} is now {field.Type}, not {type}");
                else fields[name.TrimStart('@')] = field;
            }
            return (fields, wrong);
        }

        var slots = FindSlots(image, found.Where(c => !NoSlotNeeded.Contains(c.Class)).Select(c => c.Byval).ToHashSet());
        var classes = new Dictionary<string, ClassLayout>();
        foreach (var (cls, ns, byval, fields) in found)
        {
            ulong slot = 0;
            if (!NoSlotNeeded.Contains(cls) && !slots.TryGetValue(byval, out slot))
            {
                if (Optional.Any(o => o.Class == cls)) { missing.Add($"nothing points to {cls}"); continue; }
                throw new InvalidDataException($"This game version is different: nothing points to {cls}");
            }
            classes[cls] = new ClassLayout(cls, ns, slot, fields);
        }

        Dictionary<int, string> Constants(Metadata.TypeDef type) => metadata.FieldsOf(type)
            .Select(f => (f.Name, Value: metadata.IntConstant(f.Index)))
            .Where(f => f.Value is not null && f.Name != "value__")
            .ToDictionary(f => f.Value!.Value, f => f.Name);
        var names = new Dictionary<string, IReadOnlyDictionary<int, string>>();
        foreach (var (name, first) in Lists)
            // Other lists can share the name, so the one with the right first entry counts.
            if (byName[("", name)].Select(Constants).Where(c => c.GetValueOrDefault(0) == first).ToList() is [var only]) names[name] = only;
            else missing.Add($"the list {name} is different");
        return new GameLayout(CheckObjectLayout(image), classes, Constants(byName[("", "WeaponType")].Single())) { Missing = missing, Names = names };
    }

    /// <summary>
    /// Before its first use, a class slot holds (1 &lt;&lt; 29 | type &lt;&lt; 1 | 1). Two slots for one class
    /// would be ambiguous, so that is refused.
    /// </summary>
    private static Dictionary<int, ulong> FindSlots(PeImage image, HashSet<int> types)
    {
        var data = image.Sections.Single(s => s.Name == ".data");
        var words = image.Words(data);
        var slots = new Dictionary<int, ulong>();
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word >> 29 != 1 || (word & 1) == 0) continue;
            var type = (int)(word >> 1 & 0xFFFFFFF);
            if (!types.Contains(type)) continue;
            if (!slots.TryAdd(type, data.Rva + (ulong)i * 8)) throw new InvalidDataException("a class has two slots");
        }
        return slots;
    }

    /// <summary>
    /// The game exports tiny functions that return parts of its objects. Their machine code shows the
    /// offsets, which must be the ones <see cref="GameMemory"/> uses.
    /// </summary>
    private static int CheckObjectLayout(PeImage image)
    {
        var exports = image.Exports();
        ReadOnlySpan<byte> Code(string name, int count)
        {
            var at = exports.TryGetValue(name, out var a) ? a : throw new InvalidDataException($"GameAssembly.dll does not export {name}");
            var code = image.Bytes(at, 5);
            if (code[0] == 0xE9) at += 5 + (ulong)(long)BitConverter.ToInt32(code[1..]);
            return image.Bytes(at, count);
        }
        void Expect(string name, params byte[] code)
        {
            if (!Code(name, code.Length).SequenceEqual(code)) throw new InvalidDataException($"{name} has changed, so objects may be laid out differently");
        }
        Expect("il2cpp_object_get_class", 0x48, 0x8B, 0x01, 0xC3);
        Expect("il2cpp_class_get_name", 0x48, 0x8B, 0x41, GameMemory.ClassName, 0xC3);
        Expect("il2cpp_class_get_namespace", 0x48, 0x8B, 0x41, GameMemory.ClassNamespace, 0xC3);
        Expect("il2cpp_string_length", 0x8B, 0x41, GameMemory.StringLength, 0xC3);
        Expect("il2cpp_string_chars", 0x48, 0x8D, 0x41, GameMemory.StringText, 0xC3);
        Expect("il2cpp_array_length", 0x8B, 0x41, GameMemory.ArrayLength, 0xC3);
        Expect("il2cpp_array_object_header_size", 0xB8, GameMemory.ArrayItems, 0, 0, 0, 0xC3);

        // mov rax, [rcx + offset]; ret
        var code = Code("il2cpp_class_get_static_field_data", 8);
        if (code[0] != 0x48 || code[1] != 0x8B || code[2] != 0x81 || code[7] != 0xC3)
            throw new InvalidDataException("il2cpp_class_get_static_field_data has changed");
        return BitConverter.ToInt32(code[3..]);
    }

    private static byte[] ReadShared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Types and field offsets, which are compiled into GameAssembly.dll.</summary>
    private sealed class TypeTable
    {
        private readonly PeImage _image;
        private readonly Metadata _metadata;
        private readonly ulong _types, _fieldOffsets;
        private readonly int _typeCount;

        public TypeTable(PeImage image, Metadata metadata)
        {
            _image = image;
            _metadata = metadata;
            // The table holds the number of classes twice: count, field offsets, count, class sizes.
            var count = (ulong)metadata.TypeDefs.Count;
            foreach (var section in image.Sections.Where(s => s.Name is ".rdata" or ".data"))
            {
                var words = image.Words(section);
                for (var i = 4; i < words.Length - 3; i++)
                {
                    if (words[i] != count || words[i + 2] != count) continue;
                    (_typeCount, _types, _fieldOffsets) = ((int)words[i - 4], words[i - 3], words[i + 1]);
                    return;
                }
            }
            throw new InvalidDataException("GameAssembly.dll has no type table that matches global-metadata.dat");
        }

        public IEnumerable<FieldLayout> FieldsOf(Metadata.TypeDef type)
        {
            var offsets = _image.Pointer(_fieldOffsets + (ulong)type.Index * 8);
            if (offsets == 0) yield break;
            ulong i = 0;
            foreach (var field in _metadata.FieldsOf(type))
            {
                var at = TypeAt(field.Type);
                yield return new FieldLayout(field.Name, Describe(at), _image.Int32(offsets + i++ * 4), (_image.Int32(at + 8) & 0x10) != 0);
            }
        }

        private ulong TypeAt(int index) => index >= 0 && index < _typeCount
            ? _image.Pointer(_types + (ulong)index * 8)
            : throw new InvalidDataException("a type number is out of range");

        // Il2CppType: 8 bytes of data, then flags whose third byte is the kind.
        private string Describe(ulong type)
        {
            var data = _image.Pointer(type);
            var kind = _image.Int32(type + 8) >> 16 & 0xFF;
            return kind switch
            {
                2 => "bool", 8 => "int", 12 => "float", 13 => "double", 14 => "string", 24 => "nint", 28 => "object",
                17 or 18 when data < (ulong)_metadata.TypeDefs.Count => _metadata.TypeDefs[(int)data].Name,
                29 => Describe(data) + "[]",
                21 => DescribeGeneric(data),
                _ => $"kind{kind}",
            };
        }

        private string DescribeGeneric(ulong generic)
        {
            var arguments = _image.Pointer(generic + 8);
            var count = (int)_image.Pointer(arguments);
            var list = _image.Pointer(arguments + 8);
            var names = Enumerable.Range(0, count).Select(i => Describe(_image.Pointer(list + (ulong)i * 8)));
            return $"{Describe(_image.Pointer(generic))}<{string.Join(",", names)}>";
        }
    }
}
