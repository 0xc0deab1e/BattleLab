namespace BattleLab.Outerplane;

internal sealed class GearAssembly(StaticData tables, List<Diagnostic> diagnostics, List<DeferredEffect> deferred)
{
    internal StatBlock Ordinary { get; } = new();
    internal StatBlock Premium { get; } = new();
    internal StatBlock TeamDisplayPremium { get; } = new();
    internal List<TalismanTeamOption> TeamTalismanOptions { get; } = [];
    internal int BreakDamageBonusPermille { get; private set; }
    internal int RevengeSetTier { get; private set; }
    internal int PatienceSetTier { get; private set; }
    internal int SwiftnessSetTier { get; private set; }
    internal int FortificationCharges { get; private set; }
    internal int WeaknessDamageBonusPermille { get; private set; }
    internal int AugmentationDamageBonusPermille { get; private set; }
    internal int ArmorEntryAp { get; private set; }
    internal int ExclusiveKillAp { get; private set; }
    internal int ExclusiveHitAp { get; private set; }
    internal bool ArmorEntryImmunity { get; private set; }
    internal int LifestealPermille { get; private set; }
    internal int CounterRatePermille { get; private set; }
    internal int ArmorDamageReductionPermille { get; private set; }

    internal void Read(CharacterInstance character, IEnumerable<ItemInstance> equipped)
    {
        var selected = new List<(EquipmentDefinition Definition, ItemInstance Item)>();
        var resolved = new List<(EquipmentDefinition Definition, ItemInstance Item)>();
        foreach (var item in equipped)
            if (item.Kind == ItemKind.Equipment && tables.Equipment.TryGetValue(item.DefinitionId, out var definition))
                resolved.Add((definition, item));
            else Issue("unresolved-equipped-item", $"items/{item.Id}");
        var slots = resolved.GroupBy(x => SpecGearSpace.SlotKey(x.Definition.Identity.Slot), StringComparer.Ordinal);
        foreach (var slot in slots)
        {
            var available = slot.ToArray();
            if (available.Length != 1)
            {
                var path = $"characters/{character.Id}/{slot.Key}";
                if (!diagnostics.Any(x => x.Code == "slot-collision" && x.Location == path)) Issue("slot-collision", path);
                continue;
            }
            var entry = available[0];
            selected.Add(entry);
            ReadItem(character, entry.Definition, entry.Item);
        }
        ReadSets(selected);
    }

    // These coverage decisions pair the GV802 identity and rank with exercised
    // Runtime/DSL gates. Unknown identities and invalid ranks keep the broad reason.
    internal static string? UnresolvedMultiTierPassive(StaticData tables, CharacterInstance character,
        EquipmentIdentity identity, int? enhancement)
    {
        if (!tables.CombatPassives.Contains(identity.Id)) return null;
        var key = $"multi-tier-passive/{identity.Id}";
        if (enhancement is not (>= 0 and <= 10)) return key;
        if (identity.Slot is "talisman" or "ooparts")
            return (identity.Id, identity.Stars) switch
            {
                (10002, 4) or (10107, 5) => null,
                (10003, 4) => key + "/unquantified-critical",
                (10209, 6) => key + "/automatic-area",
                _ => key
            };
        if (identity.Slot == "exclusive" && identity.Stars == 6 && identity.Id == character.EffectiveDefinitionId &&
            identity.Id is 2000110 or 2000119) return null;
        return key;
    }

    private static readonly int[] ExclusiveDarkDamageRates = [170, 175, 180, 185, 191, 197, 203, 209, 216, 223, 230];

    private static bool HasLiveMainOption(CharacterInstance character, EquipmentIdentity identity,
        int id, string buff, Option active, int level) =>
        identity is { Slot: "exclusive", Stars: 6 } && character.EffectiveDefinitionId == identity.Id &&
        (identity.Id, id) is ((2000110, 20110) or (2000119, 20119)) && buff == "BID_CEQUIP_MAIN_DMG_LIGHT" && level is >= 0 and <= 10 &&
        active is { Stat: "ST_DMG_BOOST", Apply: "OAT_RATE", CombatOnly: true, TargetElement: "CET_DARK" } &&
        active.Value == ExclusiveDarkDamageRates[level];

    private void ReadItem(CharacterInstance character, EquipmentDefinition definition, ItemInstance item)
    {
        var identity = definition.Identity;
        var path = $"items/{item.Id}";
        var resolvedLevel = tables.EnhancementLevel(item);
        if (UnresolvedMultiTierPassive(tables, character, identity, resolvedLevel) is { } remaining)
            deferred.Add(new(path, remaining));
        ReadSubOptions(item, path);
        if (item.Experience is null || item.Breakthrough is not { } breakthrough ||
            item.SingularityStep is not { } step || item.SingularityLevel is not { } singularityLevel)
            return; // The account reader reports these missing fields.

        var enhance = tables.Enhance;
        var curveKey = $"{identity.Slot}|{identity.Grade}|{identity.Stars}";
        if (!enhance.Curves.ContainsKey(curveKey))
        {
            Issue("missing-equipment-experience-curve", path);
            return;
        }
        if (resolvedLevel is not { } level)
        {
            Issue("unknown-equipment-progression", path);
            return;
        }

        var mainOptions = item.MainOptions ?? [];
        var isTalisman = identity.Slot is "ooparts" or "talisman";
        var fixedTeamOption = isTalisman && definition.MainGroup is { Length: 5 } group &&
            int.TryParse(group, out var groupId) && groupId is >= 13001 and <= 13009 ? groupId + 27000 : 0;
        if (fixedTeamOption != 0 && !mainOptions.Any(id => id > 0))
            mainOptions = [fixedTeamOption];
        foreach (var id in mainOptions)
        {
            if (id <= 0) continue;
            if (!tables.Options.TryGetValue(id, out var option))
            {
                if (isTalisman) Issue("unknown-talisman-main-option", path + "/" + id);
                continue;
            }
            if (option.Buff is { } buff)
            {
                if (option.Stat is "ST_HIT_AP" or "ST_KILL_AP" && option is { Factor: { } factor, Max: { } max })
                {
                    var amount = Math.Min(level * factor, max);
                    // GV802 exclusive main groups use the owner ID. The option ID
                    // keeps the character series and its index within that series.
                    var owner = character.EffectiveDefinitionId;
                    var expected = owner / 100000 * 1000 + owner % 100000;
                    var scaled = option.Stat switch
                    {
                        "ST_HIT_AP" when (factor, max) == (1m, 10m) => true,
                        "ST_KILL_AP" when (factor, max) is (1m, 10m) or (2m, 20m) => true,
                        _ => false
                    };
                    if (identity.Slot == "exclusive" && identity.Stars == 6 && identity.Id == owner &&
                        definition.MainGroup == owner.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                        id == expected && option.Apply == "OAT_ADD" && scaled && level is >= 0 and <= 10)
                    {
                        if (option.Stat == "ST_HIT_AP") ExclusiveHitAp = (int)amount;
                        else ExclusiveKillAp = (int)amount;
                    }
                    else
                        deferred.Add(new(path, option.Stat, amount));
                }
                // The fixed Ooparts buff tables have a single row and do not scale with enhancement.
                if (!tables.Buffs.TryGetValue(buff, out var rows))
                    Issue("missing-buff-enhancement-level", path + "/" + buff);
                else
                {
                    var index = isTalisman && rows.Length == 1 ? 0 : level;
                    if (index >= rows.Length || rows[index] is not { } active)
                        Issue("missing-buff-enhancement-level", path + "/" + buff);
                    else if (isTalisman && ReadTeamOption(id, identity.Stars, fixedTeamOption, buff, active, path)) { }
                    else if (HasLiveMainOption(character, identity, id, buff, active, level)) { }
                    else if (!(identity.Id == 2000023 && character.EffectiveDefinitionId == 2000023 && id == 20023 &&
                        buff == "BID_CEQUIP_MAIN_DMG_REDUCE_EARTH" && active is { Stat: "ST_DMG_REDUCE_RATE", CombatOnly: true }))
                        Apply(active, active.Value, Premium, path + "/" + buff); // Cloud Relic's conditional rate is resolved by its combat equipment definition.
                }
                continue;
            }
            var value = option.Value;
            if (value.HasValue)
                value = enhance.ScaleMain(value.Value, identity.Slot, level, breakthrough, step > 0, singularityLevel);
            Apply(option, value, Ordinary, path + "/main/" + id);
        }
        var passive = tables.EquipmentPassives.GetValueOrDefault(identity.Id);
        if (passive?.Stats is { Length: > 0 } tiers)
        {
            if (breakthrough >= tiers.Length) Issue("missing-equipment-passive-tier", path);
            else foreach (var option in tiers[breakthrough].OfType<Option>()) Apply(option, option.Value, Premium, path);
        }
        if (NormalEquipmentPassives.HasUnresolvedPassive(identity, breakthrough, passive))
            deferred.Add(new(path, "equipment-passive/" + identity.Id));

        if (identity.Slot == "exclusive")
        {
            var exclusives = tables.ExclusivePassives.GetValueOrDefault(character.EffectiveDefinitionId) ?? [];
            foreach (var option in exclusives.OfType<Option>())
            {
                if (option.LevelThreshold is not { } threshold) Issue("missing-exclusive-passive-threshold", path);
                else if (level >= threshold) Apply(option, option.Value, Premium, path);
            }
        }
        if (step > 0 && item.SingularityOption is > 0 and { } special && tables.SingularityOptions.TryGetValue(special, out var selected))
            Apply(selected, selected.Value, Premium, path + "/singularity/" + special);
        else if (step == 0 && item.SingularityOption > 0) Issue("inactive-singularity-option", path);
    }

    // GV1.11.802 uses the last digit for the same nine effects in the random and fixed pools.
    private bool ReadTeamOption(int id, int stars, int fixedTeamOption, string buff, Option active, string path)
    {
        var baseId = id / 100 * 100;
        var validRank = baseId switch { 10000 => 4, 10100 => 5, 10200 or 40000 => 6, _ => 0 };
        if (!buff.StartsWith("BID_ITEM_STAT_OOPARTS_", StringComparison.Ordinal)) return false;
        if (validRank == 0 || id % 100 is < 1 or > 9 || (baseId == 40000 || fixedTeamOption != 0) && id != fixedTeamOption)
        {
            Issue("unverified-team-talisman-option", path + "/" + id);
            return true;
        }
        (string Suffix, string RawStat, string Mode, string Dsl)[] effects = [
            ("ATK", "ST_ATK", "OAT_RATE", "attack"), ("DEF", "ST_DEF", "OAT_RATE", "defense"),
            ("HP", "ST_HP", "OAT_RATE", "max_hp"), ("CRI", "ST_CRITICAL_RATE", "OAT_ADD", "critical_rate"),
            ("CRI_DMG", "ST_CRITICAL_DMG_RATE", "OAT_ADD", "critical_damage"),
            ("DMG_REDUCE", "ST_DMG_REDUCE_RATE", "OAT_ADD", "damage_reduction"),
            ("DMG", "ST_DMG_BOOST", "OAT_ADD", "damage_increase"),
            ("BUFF_CHANCE", "ST_BUFF_CHANCE", "OAT_RATE", "effectiveness"),
            ("BUF_RESIST", "ST_BUFF_RESIST", "OAT_RATE", "resilience")
        ];
        var effect = effects[id % 100 - 1];
        if (stars != validRank || buff != $"BID_ITEM_STAT_OOPARTS_{effect.Suffix}_{validRank}" ||
            active.Stat != effect.RawStat || active.Apply != effect.Mode ||
            active.Value is not { } points || points is <= 0 or > 1000 || decimal.Truncate(points) != points)
        {
            Issue("unverified-team-talisman-option", path + "/" + id);
            return true;
        }
        Apply(active, points, TeamDisplayPremium, path + "/" + id);
        TeamTalismanOptions.Add(new(id, effect.Dsl, (int)points));
        return true;
    }

    private void ReadSubOptions(ItemInstance item, string path)
    {
        foreach (var sub in item.SubOptions ?? [])
        {
            if (sub.Id <= 0) continue;
            if (tables.Gems.TryGetValue(sub.Id, out var gem))
                Apply(gem, gem.Value, Ordinary, path + "/gem/" + sub.Id);
            else if (tables.Options.TryGetValue(sub.Id, out var option))
            {
                var value = sub.Level is { } level && sub.BaseLevel is { } origin && option.Value is { } raw
                    ? StatMath.SubOption(raw, level, origin) : null;
                if (value is not { } contribution) Issue("invalid-sub-option-ticks", path + "/" + sub.Id);
                else Apply(option, contribution.Value, Ordinary, path + "/sub/" + sub.Id);
            }
        }
    }

    private void ReadSets(List<(EquipmentDefinition Definition, ItemInstance Item)> items)
    {
        foreach (var group in items.Where(x => x.Definition.Identity.ArmorSet is not null)
            .GroupBy(x => x.Definition.Identity.ArmorSet!, StringComparer.Ordinal))
        {
            var tiers = new List<SetTier>();
            foreach (var entry in group)
            {
                var matches = tables.Sets[group.Key].Where(x =>
                    entry.Item.Breakthrough is { } step && x.Breakthroughs.Contains(step)).ToArray();
                if (matches.Length != 1) Issue("unknown-set-tier", "sets/" + group.Key);
                else tiers.Add(matches[0]);
            }
            tiers.Sort((a, b) => b.Level.CompareTo(a.Level));
            if (tiers.Count < 2) continue;
            var two = tiers[1];
            var four = tiers.Count >= 4 ? tiers[3] : null;
            var source = "sets/" + group.Key;
            if (two.Two is { } small &&
                !(four is { IgnoreLowSet: true, Four: { } larger } && small.Stat == larger.Stat && small.Apply == larger.Apply))
                ApplySetOption(group.Key, 2, small, source);
            if (four?.Four is { } large) ApplySetOption(group.Key, 4, large, source);
            ReadSetCombat(source, 2, two.TwoCombat);
            if (four is not null) ReadSetCombat(source, 4, four.FourCombat);
        }
    }

    private void ApplySetOption(string setId, int pieces, Option option, string source)
    {
        if (setId == "7" && option is { Stat: "ST_COUNTER_RATE", Apply: "OAT_ADD", Buff: null }
            && ((pieces == 2 && option.Value is 120 or 150) || (pieces == 4 && option.Value is 80 or 100)))
            CounterRatePermille += (int)option.Value!.Value;
        else if (setId == "10" && option is { Stat: "ST_VAMPIRIC", Apply: "OAT_ADD", Buff: null }
            && ((pieces == 2 && option.Value is 100 or 120) || (pieces == 4 && option.Value is 50 or 70)))
            LifestealPermille += (int)option.Value!.Value;
        else if (setId == "14" && option is { Stat: "ST_ENTER_AP", Apply: "OAT_ADD", Buff: null }
            && ((pieces == 2 && option.Value == 15) || (pieces == 4 && option.Value is 10 or 25)))
            ArmorEntryAp += (int)option.Value!.Value;
        else
            Apply(option, option.Value, Ordinary, source + "/" + pieces);
    }

    private void ReadSetCombat(string source, int pieces, SetCombatEffect[] effects)
    {
        if (source == "sets/8" && pieces == 2 && effects.Length == 2)
        {
            foreach (var (reductionKey, speedKey, charges) in new[]
                { ("BID_ITEM_UO_SET_23_1", "BID_ITEM_UO_SET_23_2", 1), ("BID_ITEM_UO_SET_23_3", "BID_ITEM_UO_SET_23_4", 2) })
            {
                if (effects.Any(effect => effect.Key == reductionKey &&
                    effect is { Type: "BT_DMG_REDUCE", Apply: "OAT_RATE", Target: "ME", Value: 400 }) &&
                    effects.Any(effect => effect.Key == speedKey &&
                    effect is { Type: "BT_STAT", Stat: "ST_SPEED", Apply: "OAT_RATE", Target: "ME", Value: -300 }))
                {
                    FortificationCharges = charges;
                    return;
                }
            }
        }

        foreach (var effect in effects)
        {
            var key = pieces == 2 ? "BID_ITEM_UO_SET_17" : "BID_ITEM_UO_SET_17_1";
            if (source == "sets/17" && effect.Key == key &&
                effect is { Type: "BT_DMG_TARGET_BREAK", Apply: "OAT_RATE", Target: "ME", Value: > 0 and <= 700 and { } amount } &&
                effects.Count(row => row.Key == key) == 1)
                BreakDamageBonusPermille += amount;
            else if (source == "sets/18" && pieces == 2 &&
                effect is { Key: "BID_ITEM_UO_SET_18", Type: "BT_IMMUNE", Apply: "OAT_NONE", Target: "ME", Value: null })
                ArmorEntryImmunity = true;
            else if (source == "sets/18" && pieces == 4 &&
                effect is { Key: "BID_ITEM_UO_SET_18_1", Type: "BT_DMG_REDUCE", Apply: "OAT_RATE", Target: "ME", Value: 300 })
                ArmorDamageReductionPermille = 300;
            else if (effects.Length == 1 && effect is { Apply: "OAT_RATE", Target: "ME" } &&
                LostHpTier(effect.Type) is > 0 and var tier)
            {
                switch (source, pieces, effect.Key, effect.Stat, effect.Value)
                {
                    case ("sets/15", 4, "BID_ITEM_UO_SET_15", "ST_ATK", 1600): RevengeSetTier = tier; break;
                    case ("sets/16", 4, "BID_ITEM_UO_SET_16", "ST_DEF", 1600): PatienceSetTier = tier; break;
                    case ("sets/19", 2, "BID_ITEM_UO_SET_19", "ST_SPEED", 1000): SwiftnessSetTier = tier; break;
                    default: deferred.Add(new(source + "/" + pieces, effect.Key)); break;
                }
            }
            else if (source == "sets/20" && pieces == 2 && effects.Length == 1 &&
                effect is { Key: "BID_ITEM_UO_SET_20", Type: "BT_DMG_REDUCE", Apply: "OAT_RATE", Target: "ENEMY_TEAM",
                            Condition: "OWNER_HAS_BUFF", Value: (-250 or -350) and { } weakness })
                WeaknessDamageBonusPermille = -weakness;
            else if (source == "sets/21" && pieces == 2 && effects.Length == 1 &&
                effect is { Key: "BID_ITEM_UO_SET_21", Type: "BT_DMG", Apply: "OAT_RATE", Target: "ME",
                            Condition: "OWNER_HAS_BUFF", Value: (200 or 300) and { } augmentation })
                AugmentationDamageBonusPermille = augmentation;
            else
                deferred.Add(new(source + "/" + pieces, effect.Key));
        }
    }

    private static int LostHpTier(string? type) => type switch
    {
        "BT_STAT_OWNER_LOST_HP_RATE" => 1,
        "BT_STAT_OWNER_LOST_HP_RATE_HALF" => 2,
        _ => 0
    };

    private void Apply(Option option, decimal? amount, StatBlock block, string source)
    {
        if (option.CombatOnly || option.Stat is "ST_HIT_AP" or "ST_KILL_AP" or "ST_ENTER_AP")
        {
            deferred.Add(new(source, option.Stat, amount));
            return;
        }
        if (option.Buff is { } buff)
        {
            Issue("unresolved-option-buff", source + "/" + buff);
            return;
        }
        if (!tables.StatKeys.TryGetValue((option.Stat, option.Apply), out var mapped) ||
            !(StaticImport.Axes.Contains(mapped.Key) || StaticImport.HasRateBucket(mapped.Key)))
        {
            deferred.Add(new(source, option.Stat, amount));
            Issue("unsupported-static-option", source);
            return;
        }
        if (!amount.HasValue || mapped.Percent != StaticImport.IsPercent(mapped.Key))
            Issue("missing-or-inconsistent-option-value", source);
        else block.Add(mapped.Key, amount.Value); // Option table amounts are already flat or permille.
    }

    private void Issue(string code, string path) => diagnostics.Add(new(code, path, Impact.Incomplete));
}
