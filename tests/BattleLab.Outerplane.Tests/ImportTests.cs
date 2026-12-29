using System.Text.Json;
using System.Text.Json.Nodes;
using BattleLab.Runtime;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class ImportTests
{
    private const int DeltaId = 2000099;
    private const int MysticSageAmeId = 2000110;
    private const int ProphetId = 10205;
    private const int MageAliasId = 95083;
    private const string Prophet = "talisman-prophets-charm";
    private const string Mage = "talisman-mages-charm";

    [TestCase("14", "", 0, false, false)]
    [TestCase("14", "4", 0, false, false)]
    [TestCase("14", "00", 0, false, false)]
    [TestCase("14", "44", 15, false, false)]
    [TestCase("14", "0000", 25, false, false)]
    [TestCase("14", "4400", 25, false, false)]
    [TestCase("14", "4444", 25, false, false)]
    [TestCase("18", "4", 0, false, false)]
    [TestCase("18", "00", 0, true, false)]
    [TestCase("18", "4440", 0, true, false)]
    [TestCase("18", "4444", 0, true, true)]
    public void EntryArmorSetsUseActiveTiersAndReachBattle(string set, string tiers, int ap, bool immunity, bool reduction)
    {
        var files = TalismanImportFiles();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        string[] slots = ["helmet", "armor", "gloves", "shoes"];
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        foreach (var (slot, index) in slots.Select((slot, index) => (slot, index)))
        {
            gear[(501 + index).ToString()] = JsonSerializer.SerializeToNode(new { slot, grade = "test", star = 5, armorSetId = set });
            enhance["expCurves"]![$"{slot}|test|5"] = JsonSerializer.SerializeToNode(new[] { 0, 100, 200 });
        }
        files["equipment.json"] = gear.ToJsonString();
        files["enhance.json"] = enhance.ToJsonString();
        // Subset of schema 2 GV 1.11.802, 9e04e03d6be5, Gear Solver abbd3d93. Synthetic items and account.
        var sets = JsonNode.Parse(files["sets.json"])!.AsObject();
        sets["14"] = JsonNode.Parse("""
            {"levels":[
              {"level":1,"breakLimitCounts":[0,1,2,3],"ignoreLowSet":true,"p4":{"st":"ST_ENTER_AP","ap":"OAT_ADD","v":25}},
              {"level":2,"breakLimitCounts":[4],"p2":{"st":"ST_ENTER_AP","ap":"OAT_ADD","v":15},"p4":{"st":"ST_ENTER_AP","ap":"OAT_ADD","v":10}}]}
            """);
        sets["18"] = JsonNode.Parse("""
            {"levels":[
              {"level":1,"breakLimitCounts":[0,1,2,3],"combatEffects":{"p2":[{"buffId":"BID_ITEM_UO_SET_18","type":"BT_IMMUNE","ap":"OAT_NONE","target":"ME"}]}},
              {"level":2,"breakLimitCounts":[4],"combatEffects":{"p2":[{"buffId":"BID_ITEM_UO_SET_18","type":"BT_IMMUNE","ap":"OAT_NONE","target":"ME"}],
                 "p4":[{"buffId":"BID_ITEM_UO_SET_18_1","type":"BT_DMG_REDUCE","ap":"OAT_RATE","target":"ME","v":300}]}}]}
            """);
        files["sets.json"] = sets.ToJsonString();
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = tiers.Select((tier, i) => Fixture.Item(301 + i, 501 + i, tier - '0', main: [11])) });
        var inventory = files["user_item.json"];
        var imported = ImportRows(files)[DeltaId];
        var stats = imported.GetProperty("stats");
        Assert.That(stats.TryGetProperty("armor_entry_ap", out var entryAp) ? int.Parse(entryAp.GetString()!) : 0, Is.EqualTo(ap));
        Assert.That(stats.TryGetProperty("armor_entry_immunity", out _), Is.EqualTo(immunity));
        Assert.That(stats.TryGetProperty("armor_damage_reduction", out _), Is.EqualTo(reduction));
        Assert.That(imported.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()),
            Has.None.Matches<string>(value => value is "ST_ENTER_AP" or "BID_ITEM_UO_SET_18" or "BID_ITEM_UO_SET_18_1"));
        var fields = string.Join(" ", stats.EnumerateObject().Where(x => x.Name is not ("speed" or "defense" or "max_hp"))
            .Select(x => $"({x.Name} {x.Value.GetString()})"));
        var documents = new[] { new { file = "armor-entry.battle", source = $$"""
            (status slow (category debuff) (duration owner_turn_end 1))
            (unit probe (stats (speed 100) (max_hp 5000))
              (passive (trigger own-entry entered_battle owner 1 (targets self (ap 5))))
              (skill wait (input_targets none) (burst 1 85 0))
              (skill strike (input_targets enemies 1)
                (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))
                (effect weaken (each chosen (attempt (status slow) skip ignore check (apply slow))))))
            (scenario (seed 7) (max_turns 3)
              (fighter d probe blue (speed 105) (defense 0) (max_hp 5000) {{fields}} (stat_source assembled) (ap 67) (max_ap 90))
              (fighter a probe red (speed 100) (gauge 100) (attack 1000))
              (act a strike d) (act d wait) (act a strike d))
            """ } };
        var result = RuntimeData(new { op = "batch", documents });
        var events = result.GetProperty("events").EnumerateArray().ToArray();
        var defender = result.GetProperty("state").GetProperty("units").EnumerateArray().Single(unit => unit.GetProperty("id").GetString() == "d");
        Assert.That(defender.GetProperty("actionPoints").GetInt32(), Is.EqualTo(Math.Min(90, 72 + ap)));
        Assert.That(events.Count(eventRow => eventRow.GetProperty("kind").GetString() == "status_applied" &&
            eventRow.GetProperty("data").GetProperty("statusId").GetString() == "slow"), Is.EqualTo(immunity ? 1 : 2));
        var damage = events.Where(row => row.GetProperty("kind").GetString() == "damage_resolved")
            .Select(row => row.GetProperty("data").GetProperty("hpLost").GetInt32()).ToArray();
        Assert.That(damage, Is.EqualTo(Enumerable.Repeat(reduction ? 700 : 1000, 2)));
        if (ap > 0)
        {
            var burstDocuments = documents.Select(doc => new { doc.file, source = doc.source.Replace("(act d wait)", "(act d wait (burst 1))") });
            var burst = RuntimeData(new { op = "batch", documents = burstDocuments });
            var afterBurst = burst.GetProperty("state").GetProperty("units").EnumerateArray()
                .Single(unit => unit.GetProperty("id").GetString() == "d");
            Assert.That(afterBurst.GetProperty("actionPoints").GetInt32(), Is.EqualTo(Math.Min(90, 72 + ap) - 85));
        }
        Assert.That(files["user_item.json"], Is.EqualTo(inventory));
    }

    [Test]
    public void TalismanImportUsesEquippedDefinitionRankAndNotOwnedItemOrInstanceId()
    {
        var files = TalismanImportFiles();
        var uncertain = ItemRow(Fixture.Item(302, MageAliasId, 0, owner: 102));
        uncertain.Remove("Exp");
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[]
        {
            ItemRow(Fixture.Item(MageAliasId, ProphetId, 0, xp: 1000)),
            uncertain,
            ItemRow(Fixture.Item(303, 10999, 0, owner: 0)),
            ItemRow(Fixture.Item(304, DeltaId, 0, xp: 1000))
        } });
        var rows = ImportRows(files);
        var delta = rows[DeltaId];
        Assert.That(Equipment(delta), Is.EquivalentTo(new[] { "delta-ee", "delta-ee-plus10", Prophet }));
        Assert.That(delta.GetProperty("sharedEquipment").EnumerateArray().Select(x => x.GetString()),
            Is.EqualTo(new[] { Prophet }), "only the registered shared equipment needs an explicit document");
        var deltaRanks = delta.GetProperty("equipmentRanks");
        Assert.That(deltaRanks.GetProperty(Prophet).GetProperty("stars").GetInt32(), Is.EqualTo(6));
        Assert.That(deltaRanks.GetProperty(Prophet).GetProperty("enhancement").GetInt32(), Is.EqualTo(10));
        Assert.That(deltaRanks.GetProperty("delta-ee").GetProperty("enhancement").GetInt32(), Is.EqualTo(10));
        var ame = rows[MysticSageAmeId];
        Assert.That(Equipment(ame), Is.EqualTo(new[] { Mage }));
        Assert.That(ame.GetProperty("sharedEquipment").EnumerateArray().Select(x => x.GetString()),
            Is.EqualTo(new[] { Mage }));
        var mageRank = ame.GetProperty("equipmentRanks").GetProperty(Mage);
        Assert.That(mageRank.GetProperty("stars").GetInt32(), Is.EqualTo(6));
        Assert.That(mageRank.TryGetProperty("enhancement", out _), Is.False);
    }

    [TestCase(10201, 0, false, false, "(attack 10201 120)")]
    [TestCase(10201, 1000, false, false, "(attack 10201 150)")]
    [TestCase(40001, 1000, true, false, "(attack 40001 150)")]
    [TestCase(10201, 1000, false, true, null)]
    [TestCase(10990, 0, false, false, null)]
    public void TeamTalismanPreservesPersonalBattleStatsAndResolvesPublicOption(
        int optionId, int experience, bool fixedPool, bool missingEnhancement, string? expected)
    {
        var files = TalismanImportFiles();
        var options = JsonNode.Parse(files["options.json"])!.AsObject();
        options["10201"] = JsonNode.Parse("""{"buffId":"BID_ITEM_STAT_OOPARTS_ATK_6"}""");
        options["40001"] = options["10201"]!.DeepClone();
        files["options.json"] = options.ToJsonString();
        var buffs = JsonNode.Parse(files["buffs.json"])!.AsObject();
        buffs["BID_ITEM_STAT_OOPARTS_ATK_6"] = JsonSerializer.SerializeToNode(Enumerable.Range(0, 11)
            .Select(i => new { st = "ST_ATK", ap = "OAT_RATE", v = 120 + i * 3 }));
        files["buffs.json"] = buffs.ToJsonString();
        var statKeys = JsonNode.Parse(files["stat-keys.json"])!.AsObject();
        statKeys["ST_ATK"]!["OAT_RATE"] = JsonNode.Parse("""{"key":"atkPct","percent":true}""");
        files["stat-keys.json"] = statKeys.ToJsonString();
        var equipment = JsonNode.Parse(files["equipment.json"])!.AsObject();
        if (fixedPool) equipment[MageAliasId.ToString()]!["mainGroup"] = "13001";
        files["equipment.json"] = equipment.ToJsonString();

        files["user_item.json"] = """{"ItemList":[]}""";
        var baseline = ImportRows(files)[DeltaId];
        var item = ItemRow(Fixture.Item(301, fixedPool ? MageAliasId : ProphetId, 0, xp: experience,
            main: fixedPool ? [] : [optionId]));
        if (missingEnhancement) item.Remove("Exp");
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[] { item } });
        var result = ImportRows(files)[DeltaId];
        var battle = result.GetProperty("stats");
        Assert.That(battle.GetProperty("attack").GetString(), Is.EqualTo(baseline.GetProperty("stats").GetProperty("attack").GetString()));
        Assert.That(battle.TryGetProperty("team_talisman", out var team), Is.EqualTo(expected is not null));
        if (expected is not null)
        {
            Assert.That(team.GetString(), Is.EqualTo(expected));
            var attack = int.Parse(battle.GetProperty("attack").GetString()!);
            var rate = experience == 0 ? 120 : 150;
            Assert.That(result.GetProperty("displayStats").GetProperty("attack").GetString(),
                Is.EqualTo((attack * (1000 + rate) / 1000).ToString()));
            var power = result.GetProperty("displayPower").GetProperty("value").GetInt32();
            var baselinePower = baseline.GetProperty("displayPower").GetProperty("value").GetInt32();
            Assert.That(power - baselinePower, Is.GreaterThan(300 + experience));
        }
    }

    [TestCase(10005, 4, 0, 0)]
    [TestCase(10105, 5, 0, 0)]
    [TestCase(10205, 6, 0, 0)]
    [TestCase(10205, 6, 900, 9)]
    [TestCase(10205, 6, 1000, 10)]
    public void TalismanImportMapsZeroExperienceWithoutInventingEnhancement(
        int gearId, int stars, int experience, int expectedEnhancement)
    {
        var files = TalismanImportFiles();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[gearId.ToString()] = JsonSerializer.SerializeToNode(new { slot = "ooparts", grade = "test", star = stars });
        files["equipment.json"] = gear.ToJsonString();
        // The public GV802 4/5-star unique curves have eleven zero thresholds.
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        if (stars < 6)
            enhance["expCurves"]![$"ooparts|test|{stars}"] = JsonSerializer.SerializeToNode(new int[11]);
        files["enhance.json"] = enhance.ToJsonString();
        files["user_item.json"] = """{"ItemList":[]}""";
        var baseline = ImportRows(files)[DeltaId];
        files["user_item.json"] = JsonSerializer.Serialize(new
        {
            ItemList = new[] { Fixture.Item(301, gearId, 0, xp: experience) }
        });

        var row = ImportRows(files)[DeltaId];
        var rank = row.GetProperty("equipmentRanks").GetProperty(Prophet);
        Assert.That(Equipment(row), Is.EqualTo(new[] { Prophet }));
        Assert.That(rank.GetProperty("stars").GetInt32(), Is.EqualTo(stars));
        Assert.That(rank.GetProperty("enhancement").GetInt32(), Is.EqualTo(expectedEnhancement));
        Assert.That(row.GetProperty("gear")[0].GetProperty("enhancement").GetInt32(), Is.EqualTo(expectedEnhancement));
        Assert.That(row.GetProperty("stats").GetRawText(), Is.EqualTo(baseline.GetProperty("stats").GetRawText()));
        int Power(JsonElement card) => card.GetProperty("displayPower").GetProperty("value").GetInt32();
        Assert.That(Power(row) - Power(baseline), Is.EqualTo(100 * expectedEnhancement + 50 * stars));
    }

    [TestCase(2000110, 0, 2000110, 9, "mystic-sage-ame-ee")]
    [TestCase(2000110, 0, 2000110, 10, "mystic-sage-ame-ee")]
    [TestCase(2000106, 0, 2000106, 10, "summer-knights-dream-ember-ee")]
    [TestCase(2000005, 2700005, 2000005, 9, "lisha-ee")]
    [TestCase(2000005, 2700005, 2000005, 10, "lisha-ee")]
    [TestCase(2000005, 2700005, 2700005, 10, "core-fusion-lisha-ee")]
    [TestCase(2000005, 2700005, 2000110, 10, "")]
    public void ExclusiveImportPreservesCanonicalRankAndOnlySupportedSharedIdentity(
        int hero, int fusion, int gearId, int enhancement, string expectedId)
    {
        var files = TalismanImportFiles();
        var characters = JsonNode.Parse(files["characters.json"])!.AsObject();
        characters[hero.ToString()] = characters["1"]!.DeepClone();
        if (fusion != 0) characters[fusion.ToString()] = characters["1"]!.DeepClone();
        files["characters.json"] = characters.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[gearId.ToString()] = JsonSerializer.SerializeToNode(new { slot = "exclusive", grade = "test", star = 5 });
        files["equipment.json"] = gear.ToJsonString();
        files["user_character.json"] = JsonSerializer.Serialize(new { CharList = new[]
        {
            new { CharUID = 101, CharID = hero, FusionCharID = fusion, FusionLevel = 1,
                Exp = 200, TransStar = 1, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 }
        } });
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[]
        {
            Fixture.Item(301, gearId, 0, xp: enhancement * 100)
        } });
        var row = ImportRows(files).Values.Single();
        if (expectedId.Length == 0)
        {
            Assert.That(Equipment(row), Is.Empty);
            Assert.That(row.TryGetProperty("equipmentRanks", out _), Is.False);
            return;
        }
        Assert.That(Equipment(row), Is.EqualTo(enhancement == 10 ? new[] { expectedId, expectedId + "-plus10" } : new[] { expectedId }));
        var rank = row.GetProperty("equipmentRanks").GetProperty(expectedId);
        Assert.That(rank.GetProperty("enhancement").GetInt32(), Is.EqualTo(enhancement));
    }

    [TestCase(2000074, 20074, "dianne-ee", "ST_HIT_AP", 6, 0)]
    [TestCase(2000074, 20074, "dianne-ee", "ST_HIT_AP", 6, 1)]
    [TestCase(2000074, 20074, "dianne-ee", "ST_HIT_AP", 6, 10)]
    [TestCase(2000074, 20074, "dianne-ee", "ST_HIT_AP", 5, 10)]
    [TestCase(2000110, 20110, "mystic-sage-ame-ee", "ST_KILL_AP", 6, 0)]
    [TestCase(2000110, 20110, "mystic-sage-ame-ee", "ST_KILL_AP", 6, 1)]
    [TestCase(2000110, 20110, "mystic-sage-ame-ee", "ST_KILL_AP", 6, 5)]
    [TestCase(2000110, 20110, "mystic-sage-ame-ee", "ST_KILL_AP", 6, 10)]
    [TestCase(2000119, 20119, "demiurge-luna-ee", "ST_KILL_AP", 6, 0)]
    [TestCase(2000119, 20119, "demiurge-luna-ee", "ST_KILL_AP", 6, 1)]
    [TestCase(2000119, 20119, "demiurge-luna-ee", "ST_KILL_AP", 6, 10)]
    public void ExclusivePreservesCombatOnlyDamageForTheBattleDefinition(
        int characterId, int optionId, string equipmentId, string uniqueStat, int stars, int enhancement)
    {
        var files = TalismanImportFiles();
        var characters = JsonNode.Parse(files["characters.json"])!.AsObject();
        characters[characterId.ToString()] = characters["1"]!.DeepClone();
        files["characters.json"] = characters.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[characterId.ToString()] = JsonSerializer.SerializeToNode(new
        {
            slot = "exclusive", grade = "test", star = stars, mainGroup = characterId.ToString()
        });
        files["equipment.json"] = gear.ToJsonString();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        var curves = enhance["expCurves"]!.AsObject();
        curves[$"exclusive|test|{stars}"] = curves["talisman|test|6"]!.DeepClone();
        files["enhance.json"] = enhance.ToJsonString();
        var options = JsonNode.Parse(files["options.json"])!.AsObject();
        var factor = uniqueStat == "ST_KILL_AP" ? 2 : 1;
        options[optionId.ToString()] = JsonSerializer.SerializeToNode(new
        {
            st = uniqueStat, ap = "OAT_ADD", f = factor, max = factor * 10, buffId = "BID_CEQUIP_MAIN_DMG_LIGHT"
        });
        files["options.json"] = options.ToJsonString();
        var buffs = JsonNode.Parse(files["buffs.json"])!.AsObject();
        buffs["BID_CEQUIP_MAIN_DMG_LIGHT"] = JsonSerializer.SerializeToNode(
            new[] {170, 175, 180, 185, 191, 197, 203, 209, 216, 223, 230}
                .Select(v => new { st = "ST_DMG_BOOST", ap = "OAT_RATE", v, combatOnly = true, targetElement = "CET_DARK" }));
        files["buffs.json"] = buffs.ToJsonString();
        files["user_character.json"] = JsonSerializer.Serialize(new { CharList = new[]
        {
            new { CharUID = 101, CharID = characterId, Exp = 200, TransStar = 1, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 }
        } });
        files["user_item.json"] = """{"ItemList":[]}""";
        var baseline = ImportRows(files)[characterId];
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[]
        {
            Fixture.Item(301, characterId, 0, xp: enhancement * 100, main: [optionId])
        } });
        files["multi-tier-passives.json"] = $$"""{"{{characterId}}": {} }""";
        var equipped = ImportRows(files)[characterId];

        var unsupported = equipped.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.That(unsupported.Contains(uniqueStat), Is.EqualTo(stars != 6));
        if (characterId is 2000110 or 2000119)
        {
            Assert.That(unsupported, Does.Not.Contain("ST_DMG_BOOST"));
            Assert.That(unsupported, Does.Not.Contain($"multi-tier-passive/{characterId}"));
        }

        Assert.That(Equipment(equipped), Is.EqualTo(enhancement == 10 ? new[] { equipmentId, equipmentId + "-plus10" } : new[] { equipmentId }));
        Assert.That(equipped.GetProperty("equipmentRanks").GetProperty(equipmentId).GetProperty("enhancement").GetInt32(), Is.EqualTo(enhancement));
        var stats = JsonNode.Parse(equipped.GetProperty("stats").GetRawText())!.AsObject();
        var apStat = uniqueStat == "ST_KILL_AP" ? "exclusive_kill_ap" : "exclusive_hit_ap";
        Assert.That(stats[apStat]?.GetValue<string>(), Is.EqualTo(stars == 6 && enhancement > 0
            ? (factor * enhancement).ToString() : null));
        stats.Remove(apStat);
        Assert.That(stats.ToJsonString(), Is.EqualTo(baseline.GetProperty("stats").GetRawText()),
            "the target-specific rate must not also be included in assembled flat combat stats");
        if (characterId == 2000110)
        {
            var changed = buffs["BID_CEQUIP_MAIN_DMG_LIGHT"]![enhancement]!;
            changed["targetElement"] = "CET_FIRE";
            files["buffs.json"] = buffs.ToJsonString();
            var incompatible = ImportRows(files)[characterId];
            Assert.That(incompatible.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()),
                Does.Contain("ST_DMG_BOOST"), "unmatched source option must keep its warning");
        }
    }

    [TestCase(10002, 4, 0, null)]
    [TestCase(10002, 4, 10, null)]
    [TestCase(10002, 5, 10, "")]
    [TestCase(10003, 4, 0, "/unquantified-critical")]
    [TestCase(10003, 4, 10, "/unquantified-critical")]
    [TestCase(10107, 5, 0, null)]
    [TestCase(10107, 5, 10, null)]
    [TestCase(10209, 6, 0, "/automatic-area")]
    [TestCase(10209, 6, 10, "/automatic-area")]
    [TestCase(10999, 5, 0, "")]
    public void MultiTierTalismanCoverageKeepsOnlyTheUnimplementedScope(int gearId, int stars, int level, string? gap)
    {
        var files = TalismanImportFiles();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[gearId.ToString()] = JsonSerializer.SerializeToNode(new { slot = "ooparts", grade = "test", star = stars });
        files["equipment.json"] = gear.ToJsonString();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        var curves = enhance["expCurves"]!.AsObject();
        if (stars != 6) curves[$"ooparts|test|{stars}"] = curves["ooparts|test|6"]!.DeepClone();
        files["enhance.json"] = enhance.ToJsonString();
        files["multi-tier-passives.json"] = $$"""{"{{gearId}}": {} }""";
        files["user_item.json"] = """{"ItemList":[]}""";
        Assert.That(ImportRows(files)[DeltaId].GetProperty("unsupported").EnumerateArray(), Is.Empty);
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[] { Fixture.Item(301, gearId, 0, xp: level * 100) } });
        var row = ImportRows(files)[DeltaId];
        Assert.That(row.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()),
            Is.EqualTo(gap is null ? Array.Empty<string>() : new[] { $"multi-tier-passive/{gearId}{gap}" }));
    }

    [TestCase("talisman", 5, false)]
    [TestCase("weapon", 6, false)]
    [TestCase("accessory", 6, false)]
    [TestCase("talisman", 6, true)]
    [TestCase("ooparts", 6, true)]
    public void ContradictoryIdentityOrAmbiguousSlotDoesNotEnableTalisman(string slot, int stars, bool collision)
    {
        var files = TalismanImportFiles(slot, stars);
        var items = new List<object> { Fixture.Item(301, ProphetId, 0) };
        if (collision) items.Add(Fixture.Item(302, MageAliasId, 0));
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = items });
        var row = ImportRows(files)[DeltaId];
        Assert.That(Equipment(row), Is.Empty);
        Assert.That(row.TryGetProperty("equipmentRanks", out _), Is.False);
        Assert.That(row.TryGetProperty("sharedEquipment", out _), Is.False);
    }

    [TestCase("talisman")]
    [TestCase("ooparts")]
    public void ImportedAndManualTalismanUseSameLiveDefinitionWithoutReaddingAssembledStats(string rawSlot)
    {
        var files = TalismanImportFiles(rawSlot);
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[]
        {
            Fixture.Item(301, ProphetId, 0, xp: 1000, main: [11])
        } });
        var row = ImportRows(files)[DeltaId];
        var rank = row.GetProperty("equipmentRanks").GetProperty(Prophet);
        var stats = row.GetProperty("stats");
        var statFields = string.Join(" ", stats.EnumerateObject().Select(x => $"({x.Name} {x.Value.GetString()})"));
        var assemblyAttack = int.Parse(stats.GetProperty("attack").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        // Same stat totals for both paths. Only the Import path declares those totals already assembled.
        var importedId = Equipment(row).Single();
        Assert.That(importedId, Is.EqualTo(Prophet));
        var imported = "(stat_source assembled) "
            + $"(equipment ({importedId} (stars {rank.GetProperty("stars").GetInt32()}) (enhancement {rank.GetProperty("enhancement").GetInt32()})))";
        const string manual = "(equipment (talisman-prophets-charm (stars 6) (enhancement 10)))";
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "content", "packs"))) directory = directory.Parent;
        Assert.That(directory, Is.Not.Null);
        var path = Path.Combine(directory!.FullName, "content", "packs", "outerplane", "equipment", Prophet + ".battle");
        var equipmentSource = File.ReadAllText(path);

        JsonElement Run(string equipmentFields, bool includeEquipment)
        {
            var documents = new List<object>
            {
                new { file = "synthetic.battle", source = $$"""
                    (unit dummy (stats (speed 100) (max_hp 750))
                      (skill tap (input_targets enemies 1) (skill_class attack)
                        (effect hit (targets chosen (attack_contact)))
                        (effect wg (targets chosen (wg_damage 2)))))
                    (scenario (seed 9) (max_turns 1) (team_cp blue 4)
                      (fighter a dummy blue (gauge 100) {{statFields}} {{equipmentFields}})
                      (fighter b dummy red (weakness_gauge 10))
                      (act a tap b))
                    """ }
            };
            if (includeEquipment) documents.Add(new { file = Prophet + ".battle", source = equipmentSource });
            return RuntimeData(new { op = "batch", documents }).GetProperty("state");
        }

        var assembled = Run(imported, true);
        var authored = Run(manual, true);
        var withoutDefinition = Run(imported, false);
        var unknownEnhancement = Run("(stat_source assembled) (equipment (talisman-prophets-charm (stars 6)))", true);
        foreach (var (state, expectedCp, expectedWg) in new[]
        {
            (assembled, 20, 7), (authored, 20, 7), (withoutDefinition, 4, 8), (unknownEnhancement, 20, 8)
        })
        {
            Assert.That(state.GetProperty("teamChainPoints").GetProperty("blue").GetInt32(), Is.EqualTo(expectedCp));
            var units = state.GetProperty("units").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!);
            Assert.That(units["b"].GetProperty("weaknessGauge").GetProperty("current").GetInt32(), Is.EqualTo(expectedWg));
            var attack = units["a"].GetProperty("effectiveStats").GetProperty("attack");
            Assert.That(attack.GetProperty("numerator").GetString(), Is.EqualTo(assemblyAttack.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(attack.GetProperty("denominator").GetString(), Is.EqualTo("1"));
        }
    }

    [TestCase("20", "", 0)]
    [TestCase("20", "4", 0)]
    [TestCase("20", "40", 250)]
    [TestCase("20", "4400", 350)]
    [TestCase("21", "4", 0)]
    [TestCase("21", "00", 200)]
    [TestCase("21", "44", 300)]
    [TestCase("21", "4000", 200)]
    public void ConditionalArmorUsesLiveStatusPerDamageRecipient(string set, string tiers, int bonus)
    {
        var files = TalismanImportFiles();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        string[] slots = ["helmet", "armor", "gloves", "shoes"];
        foreach (var (slot, index) in slots.Select((slot, index) => (slot, index)))
        {
            gear[(501 + index).ToString()] = JsonSerializer.SerializeToNode(new { slot, grade = "test", star = 5, armorSetId = set });
            enhance["expCurves"]![$"{slot}|test|5"] = JsonSerializer.SerializeToNode(new[] { 0, 100, 200 });
        }
        files["equipment.json"] = gear.ToJsonString();
        files["enhance.json"] = enhance.ToJsonString();

        // Set rows from GV 1.11.802 / Gear Solver abbd3d93. Account and damage inputs are synthetic.
        var weakness = set == "20";
        var type = weakness ? "BT_DMG_REDUCE" : "BT_DMG";
        var target = weakness ? "ENEMY_TEAM" : "ME";
        var sets = JsonNode.Parse(files["sets.json"])!.AsObject();
        sets[set] = JsonNode.Parse($$"""
            {"levels":[
              {"level":1,"breakLimitCounts":[0,1,2,3],"combatEffects":{"p2":[
                {"buffId":"BID_ITEM_UO_SET_{{set}}","type":"{{type}}","ap":"OAT_RATE","v":{{(weakness ? -250 : 200)}},"target":"{{target}}","cond":"OWNER_HAS_BUFF"}] } },
              {"level":2,"breakLimitCounts":[4],"combatEffects":{"p2":[
                {"buffId":"BID_ITEM_UO_SET_{{set}}","type":"{{type}}","ap":"OAT_RATE","v":{{(weakness ? -350 : 300)}},"target":"{{target}}","cond":"OWNER_HAS_BUFF"}] } }]}
            """);
        files["sets.json"] = sets.ToJsonString();
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = tiers.Select((tier, i) => Fixture.Item(301 + i, 501 + i, tier - '0', main: [11])) });
        var imported = ImportRows(files)[DeltaId];
        var field = weakness ? "weakness_damage_bonus" : "augmentation_damage_bonus";
        Assert.That(imported.GetProperty("stats").TryGetProperty(field, out var rate), Is.EqualTo(bonus > 0));
        if (bonus > 0) Assert.That(rate.GetString(), Is.EqualTo(bonus.ToString()));
        Assert.That(imported.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()), Does.Not.Contain("BID_ITEM_UO_SET_" + set));

        var data = RuntimeData(new { op = "batch", documents = new[] { new { file = "conditional-armor.battle", source = $$"""
            (status slow (category debuff) (duration owner_turn_end 2))
            (status boon (category buff) (duration owner_turn_end 2))
            (unit probe (stats (speed 100) (max_hp 10000) (attack 1000))
              (skill strike (input_targets enemies 1)
                (effect before (targets chosen (integer_damage 1000 normal)))
                (effect weaken (targets chosen (apply slow)))
                (effect empower (targets self (apply boon)))
                (effect sweep (targets enemies (integer_damage 1000 normal)))
                (effect fixed (targets chosen (damage 100)))
                (effect dot (targets chosen (dot_damage 100 1000)))
                (effect cleanse (targets chosen (clear_debuffs all)))
                (effect dispel (targets self (clear_buffs all)))
                (effect after (targets chosen (integer_damage 1000 normal)))))
            (unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (skill wait))
            (scenario (seed 7) (max_turns 1)
              (fighter a probe blue (gauge 100) {{(bonus == 0 ? "" : $"({field} {rate.GetString()})")}})
              (fighter b dummy red (damage_reduction 10%) (final_damage_reduction 20%))
              (fighter c dummy red)
              (act a strike b))
            """ } } });
        var hits = data.GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "damage_resolved")
            .Select(e => e.GetProperty("data").GetProperty("hpLost").GetInt32());
        Assert.That(hits, Is.EqualTo(new[] { 720, (900 + bonus) * 80 / 100, weakness ? 1000 : 1000 + bonus, 100, 90, 720 }));
    }


    [TestCase("", 0)]
    [TestCase("4", 0)]
    [TestCase("00", 1)]
    [TestCase("40", 1)]
    [TestCase("4000", 1)]
    [TestCase("44", 2)]
    [TestCase("4400", 2)]
    [TestCase("4444", 2)]
    public void FortificationArmorUsesSelectedTierAndOneTurnSlow(string tiers, int charges)
    {
        var files = TalismanImportFiles();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        string[] slots = ["helmet", "armor", "gloves", "shoes"];
        foreach (var (slot, index) in slots.Select((slot, index) => (slot, index)))
        {
            gear[(501 + index).ToString()] = JsonSerializer.SerializeToNode(new { slot, grade = "test", star = 5, armorSetId = "8" });
            enhance["expCurves"]![$"{slot}|test|5"] = JsonSerializer.SerializeToNode(new[] { 0, 100, 200 });
        }
        files["equipment.json"] = gear.ToJsonString();
        files["enhance.json"] = enhance.ToJsonString();

        // Set 8 from GV 1.11.802 / Gear Solver abbd3d93. Account and damage inputs are synthetic.
        var sets = JsonNode.Parse(files["sets.json"])!.AsObject();
        sets["8"] = JsonNode.Parse("""
            {"levels":[
              {"level":1,"breakLimitCounts":[0,1,2,3],"combatEffects":{"p2":[
                {"buffId":"BID_ITEM_UO_SET_23_1","type":"BT_DMG_REDUCE","ap":"OAT_RATE","v":400,"target":"ME"},
                {"buffId":"BID_ITEM_UO_SET_23_2","type":"BT_STAT","st":"ST_SPEED","ap":"OAT_RATE","v":-300,"target":"ME"}]}},
              {"level":2,"breakLimitCounts":[4],"combatEffects":{"p2":[
                {"buffId":"BID_ITEM_UO_SET_23_3","type":"BT_DMG_REDUCE","ap":"OAT_RATE","v":400,"target":"ME"},
                {"buffId":"BID_ITEM_UO_SET_23_4","type":"BT_STAT","st":"ST_SPEED","ap":"OAT_RATE","v":-300,"target":"ME"}]}}]}
            """);
        files["sets.json"] = sets.ToJsonString();
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = tiers.Select((tier, i) => Fixture.Item(301 + i, 501 + i, tier - '0', main: [11])) });
        var row = ImportRows(files)[DeltaId];
        Assert.That(row.GetProperty("stats").TryGetProperty("fortification_charges", out var assembled), Is.EqualTo(charges > 0));
        if (charges > 0) Assert.That(assembled.GetString(), Is.EqualTo(charges.ToString()));
        Assert.That(row.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()),
            Has.None.Matches<string>(value => value.StartsWith("BID_ITEM_UO_SET_23_")));

        var data = RuntimeData(new { op = "batch", documents = new[] { new { file = "fortification.battle", source = $$"""
            (unit probe (stats (speed 100) (max_hp 10000) (attack 1000))
              (skill strike (input_targets enemies 1)
                (effect clear-buff (targets chosen (clear_buffs all)))
                (effect clear-debuff (targets chosen (clear_debuffs all)))
                (effect hit (targets chosen (integer_damage 1000 normal)))))
            (unit dummy (stats (speed 120) (max_hp 10000) (defense 0)) (skill wait))
            (scenario (seed 7) (max_turns 6)
              (fighter a probe blue)
              (fighter d dummy red (immunity debuff) (armor_entry_immunity 1) {{(charges == 0 ? "" : $"(fortification_charges {assembled.GetString()})")}})
              {{(charges == 0 ? "(act d wait) (act a strike d)" : "(act a strike d) (act d wait)")}}
              {{(charges == 0 ? "(act d wait) (act a strike d) (act d wait) (act a strike d)" :
                                "(act a strike d) (act d wait) (act d wait) (act a strike d)")}})
            """ } } });
        var events = data.GetProperty("events").EnumerateArray().ToArray();
        var first = events.First(e => e.GetProperty("kind").GetString() == "turn_started");
        Assert.That(first.GetProperty("data").GetProperty("actorId").GetString(), Is.EqualTo(charges > 0 ? "a" : "d"));
        var hits = events.Where(e => e.GetProperty("kind").GetString() == "damage_resolved")
            .Select(e => e.GetProperty("data").GetProperty("hpLost").GetInt32());
        Assert.That(hits, Is.EqualTo(Enumerable.Range(0, 3).Select(i => i < charges ? 600 : 1000)));
        var defender = data.GetProperty("state").GetProperty("units")[1];
        Assert.That(defender.GetProperty("effectiveStats").GetProperty("speed").GetProperty("numerator").GetString(), Is.EqualTo("120"));
        if (charges > 0)
        {
            var slow = events.Single(e => e.GetProperty("kind").GetString() == "status_removed"
                && e.GetProperty("data").GetProperty("statusId").GetString() == "armor-set-8-speed-decrease");
            Assert.That(slow.GetProperty("data").GetProperty("reason").GetString(), Is.EqualTo("Expired"));
        }
    }

    [TestCase("clips", new[] { 600, 600, 1000 })]
    [TestCase("assist", new[] { 600, 1000, 1000 })]
    [TestCase("shielded", new[] { 0, 1000 })]
    [TestCase("zero", new[] { 0, 1000 })]
    [TestCase("extra", new[] { 100, 100, 600 })]
    [TestCase("fixed-hit", new[] { 100, 1000 })]
    public void FortificationArmorConsumesTheExistingDirectAttackContact(string skill, int[] expected)
    {
        var data = RuntimeData(new { op = "batch", documents = new[] { new { file = "fortification-contacts.battle", source = $$"""
            (status ward (category buff) (duration permanent) (interceptor incoming 0 (shield)))
            (unit probe (stats (speed 100) (max_hp 10000) (attack 1000))
              (skill strike (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal))))
              (skill clips (input_targets enemies 1)
                (effect one (targets chosen (integer_damage 1000 normal (hit 500 2 reuse))))
                (effect two (targets chosen (integer_damage 1000 normal))))
              (skill assist (input_targets enemies 1)
                (effect hit (targets chosen (integer_damage 1000 normal)))
                (effect call (targets other_allies (assist))))
              (skill shielded (input_targets enemies 1)
                (effect grant (targets chosen (apply ward 600)))
                (effect hit (targets chosen (integer_damage 1000 normal))))
              (skill zero (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal (hit 0 1 reuse)))))
              (skill extra (input_targets enemies 1)
                (effect add (targets chosen (additional_damage 100)))
                (effect dot (targets chosen (dot_damage 100 1000))))
              (skill fixed-hit (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
            (unit helper (stats (speed 1) (max_hp 10000) (attack 1000))
              (assist_skill strike)
              (skill strike (input_targets enemies 1) (effect hit (targets chosen (integer_damage 1000 normal)))))
            (unit dummy (stats (speed 1) (max_hp 10000) (defense 0)) (skill wait))
            (scenario (seed 7) (max_turns 2)
              (fighter a probe blue (gauge 100)) (fighter ally helper blue)
              (fighter d dummy red (fortification_charges 1)) (act a {{skill}} d) (act a strike d))
            """ } } });
        var hits = data.GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "damage_resolved")
            .Select(e => e.GetProperty("data").GetProperty("hpLost").GetInt32());
        Assert.That(hits, Is.EqualTo(expected));
    }

    [TestCase("15", "", 0)]
    [TestCase("15", "4", 0)]
    [TestCase("15", "44", 0)]
    [TestCase("15", "444", 0)]
    [TestCase("15", "4440", 1)]
    [TestCase("15", "4444", 2)]
    [TestCase("16", "444", 0)]
    [TestCase("16", "0000", 1)]
    [TestCase("16", "4444", 2)]
    [TestCase("19", "4", 0)]
    [TestCase("19", "40", 1)]
    [TestCase("19", "44", 2)]
    [TestCase("19", "4400", 2)]
    public void LostHpArmorImportsTheSelectedTier(string set, string pieces, int expectedTier)
    {
        var files = TalismanImportFiles();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        string[] slots = ["helmet", "armor", "gloves", "shoes"];
        foreach (var (slot, index) in slots.Select((slot, index) => (slot, index)))
        {
            gear[(501 + index).ToString()] = JsonSerializer.SerializeToNode(new { slot, grade = "test", star = 5, armorSetId = set });
            enhance["expCurves"]![$"{slot}|test|5"] = JsonSerializer.SerializeToNode(new[] { 0, 100, 200 });
        }
        files["equipment.json"] = gear.ToJsonString();
        files["enhance.json"] = enhance.ToJsonString();

        // Effect rows from GV 1.11.802 / Gear Solver abbd3d93. Equipment and account are synthetic.
        var (pieceField, field, stat, coefficient) = set switch
        {
            "15" => ("p4", "revenge_set_tier", "ST_ATK", 1600),
            "16" => ("p4", "patience_set_tier", "ST_DEF", 1600),
            _ => ("p2", "swiftness_set_tier", "ST_SPEED", 1000)
        };
        var sets = JsonNode.Parse(files["sets.json"])!.AsObject();
        sets[set] = JsonSerializer.SerializeToNode(new
        {
            levels = new[] { 1, 2 }.Select(tier => new
            {
                level = tier, breakLimitCounts = tier == 1 ? new[] { 0, 1, 2, 3 } : new[] { 4 },
                combatEffects = new Dictionary<string, object>
                {
                    [pieceField] = new[] { new { buffId = "BID_ITEM_UO_SET_" + set,
                        type = tier == 1 ? "BT_STAT_OWNER_LOST_HP_RATE" : "BT_STAT_OWNER_LOST_HP_RATE_HALF",
                        st = stat, ap = "OAT_RATE", v = coefficient, target = "ME" } }
                }
            })
        });
        files["sets.json"] = sets.ToJsonString();
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = pieces.Select((tier, i) => Fixture.Item(301 + i, 501 + i, tier - '0', main: [11])) });
        var row = ImportRows(files)[DeltaId];
        Assert.That(row.GetProperty("stats").TryGetProperty(field, out var value), Is.EqualTo(expectedTier != 0));
        if (expectedTier != 0) Assert.That(value.GetString(), Is.EqualTo(expectedTier.ToString()));
        Assert.That(row.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()), Does.Not.Contain("BID_ITEM_UO_SET_" + set));
    }

    [TestCase(1, 1000, 1000, 100)]
    [TestCase(1, 750, 1400, 125)]
    [TestCase(1, 500, 1800, 150)]
    [TestCase(1, 250, 2200, 175)]
    [TestCase(2, 1000, 1000, 100)]
    [TestCase(2, 750, 1800, 150)]
    [TestCase(2, 500, 2600, 200)]
    [TestCase(2, 250, 2600, 200)]
    public void LostHpArmorUsesCurrentHealthAndBattleBaseStats(int tier, int hp, int attackDefense, int speed)
    {
        var data = RuntimeData(new { op = "batch", documents = new[] { new { file = "lost-hp.battle", source = $$"""
            (unit probe (stats (speed 80) (max_hp 2000) (attack 800) (defense 800))
              (skill wait (input_targets none)))
            (scenario (seed 7) (max_turns 1)
              (fighter a probe blue (max_hp 1000) (hp {{hp}}) (attack 1000) (defense 1000) (speed 100) (gauge 100)
                (stat_source assembled) (effectiveness 0) (resilience 0) (critical_rate 0%) (critical_damage 150%)
                (penetration 0%) (damage_increase 0%) (damage_reduction 0%) (critical_damage_reduction 0%)
                (revenge_set_tier {{tier}}) (patience_set_tier {{tier}}) (swiftness_set_tier {{tier}}))
              (fighter d probe red (speed 1)) (act a wait))
            """ } } });
        var unit = data.GetProperty("state").GetProperty("units")[0];
        var stats = unit.GetProperty("effectiveStats");
        foreach (var (stat, expected) in new[] { ("attack", attackDefense), ("defense", attackDefense), ("speed", speed) })
        {
            Assert.That(stats.GetProperty(stat).GetProperty("numerator").GetString(), Is.EqualTo(expected.ToString()), stat);
            Assert.That(stats.GetProperty(stat).GetProperty("denominator").GetString(), Is.EqualTo("1"), stat);
        }
    }

    [Test]
    public void LostHpArmorReadsDamageAndRecoveryWithinAnAction()
    {
        var data = RuntimeData(new { op = "batch", documents = new[] { new { file = "lost-hp-combat.battle", source = """
            (unit striker (stats (speed 100) (max_hp 1000) (attack 1000) (defense 0))
              (skill strike (input_targets enemies 1)
                (effect full (targets chosen (integer_damage 1000 normal)))
                (effect injury (targets self (damage 500)))
                (effect injured (targets chosen (integer_damage 1000 normal)))
                (effect heal (targets self (heal 250)))
                (effect restore-defender (targets chosen (heal 1000)))
                (effect healed (targets chosen (integer_damage 1000 normal)))))
            (unit defender (stats (speed 1) (max_hp 100000) (defense 1000)) (skill wait))
            (scenario (seed 7) (max_turns 1)
              (fighter a striker blue (gauge 100) (revenge_set_tier 1))
              (fighter d defender red (patience_set_tier 1))
              (act a strike d))
            """ } } });
        var calculations = data.GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("kind").GetString() == "damage_calculated").Select(e => e.GetProperty("data")).ToArray();
        // Defense rises to 1008 after the first hit and returns to 1006 after the second hit and recovery.
        Assert.That(calculations.Select(e => e.GetProperty("defense").GetString()), Is.EqualTo(new[] { "1000", "1008", "1006" }));
        // Attack goes 1000 → 1800 → 1400; each hit divides by 1000 + current defense.
        Assert.That(calculations.Select(e => e.GetProperty("referenceDamage").GetString()), Is.EqualTo(new[] { "500", "896", "697" }));
    }

    [TestCase(false, "a")]
    [TestCase(true, "b")]
    public void LostHpArmorHealingPreservesGaugeAndChangesWhoActsNext(bool heal, string next)
    {
        const string units = """
            (unit medic (stats (speed 100) (max_hp 1000))
              (skill treat (input_targets allies 1) (effect heal (targets chosen (heal 250))))
              (skill wait (input_targets none)))
            (unit probe (stats (speed 100) (max_hp 1000)) (skill wait (input_targets none)))
            """;
        JsonElement Battle(int turns, string actions) => RuntimeData(new { op = "batch", documents = new[] { new {
            file = "lost-hp-order.battle", source = $$"""
            {{units}}
            (scenario (seed 7) (max_turns {{turns}})
              (fighter m medic blue (gauge 100))
              (fighter a probe blue (gauge 40) (hp 500) (swiftness_set_tier 1))
              (fighter b probe red (gauge 35) (speed 140))
              {{(heal ? "(act m treat a)" : "(act m wait)")}} {{actions}})
            """ } } });
        var first = Battle(1, "").GetProperty("state").GetProperty("units")[1];
        var gauge = first.GetProperty("gauge");
        Assert.That(gauge.GetProperty("numerator").GetString(), Is.EqualTo("40"));
        Assert.That(gauge.GetProperty("denominator").GetString(), Is.EqualTo("1"));
        Assert.That(first.GetProperty("effectiveStats").GetProperty("speed").GetProperty("numerator").GetString(), Is.EqualTo(heal ? "125" : "150"));
        var turns = Battle(2, $"(act {next} wait)").GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("kind").GetString() == "turn_started")
            .Select(e => e.GetProperty("data").GetProperty("actorId").GetString());
        Assert.That(turns, Is.EqualTo(new[] { "m", next }));
    }

    [TestCase(0, 0, 0)]
    [TestCase(1, 1, 0)]
    [TestCase(2, 0, 350)]
    [TestCase(2, 2, 700)]
    [TestCase(4, 0, 600)]
    [TestCase(4, 2, 950)]
    [TestCase(4, 4, 1200)]
    public void PulverizationUsesSelectedSetTiersAndActiveBreak(int pieces, int fullyBrokenPieces, int bonus)
    {
        // Set 17 combat rows from the Gear Solver GV 1.11.802 fixture. Other gear and character stats are synthetic.
        var files = TalismanImportFiles();
        var sets = JsonNode.Parse(files["sets.json"])!.AsObject();
        sets["17"] = JsonNode.Parse("""
            {"levels":[{"level":1,"breakLimitCounts":[0,1,2,3],"combatEffects":{
                "p2":[{"buffId":"BID_ITEM_UO_SET_17","type":"BT_DMG_TARGET_BREAK","ap":"OAT_RATE","v":350,"target":"ME"}],
                "p4":[{"buffId":"BID_ITEM_UO_SET_17_1","type":"BT_DMG_TARGET_BREAK","ap":"OAT_RATE","v":250,"target":"ME"}]}},
              {"level":2,"breakLimitCounts":[4],"combatEffects":{
                "p2":[{"buffId":"BID_ITEM_UO_SET_17","type":"BT_DMG_TARGET_BREAK","ap":"OAT_RATE","v":700,"target":"ME"}],
                "p4":[{"buffId":"BID_ITEM_UO_SET_17_1","type":"BT_DMG_TARGET_BREAK","ap":"OAT_RATE","v":500,"target":"ME"}]}}]}
            """);
        sets["18"] = JsonNode.Parse("""
            {"levels":[{"level":1,"breakLimitCounts":[0],"combatEffects":{"p2":[{"buffId":"other-set-effect","type":"BT_DMG_TARGET_BREAK","ap":"OAT_RATE","v":100,"target":"ME"}]}}]}
            """);
        files["sets.json"] = sets.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        string[] slots = ["helmet", "gloves", "armor", "boots"];
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        var curves = enhance["expCurves"]!.AsObject();
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            gear[(301 + i).ToString()] = JsonSerializer.SerializeToNode(new { slot, grade = "test", star = 5, armorSetId = "17" });
            curves[$"{slot}|test|5"] = curves["helmet|test|5"]!.DeepClone();
        }
        gear["309"] = JsonSerializer.SerializeToNode(new { slot = "weapon", grade = "test", star = 5, armorSetId = "18" });
        gear["310"] = JsonSerializer.SerializeToNode(new { slot = "accessory", grade = "test", star = 5, armorSetId = "18" });
        files["equipment.json"] = gear.ToJsonString();
        files["enhance.json"] = enhance.ToJsonString();
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = Enumerable.Range(0, pieces)
            .Select(i => Fixture.Item(401 + i, 301 + i, i < fullyBrokenPieces ? 4 : 0))
            .Concat([Fixture.Item(409, 309, 0), Fixture.Item(410, 310, 0)]) });
        var row = ImportRows(files)[DeltaId];
        var combatFields = row.GetProperty("stats");
        Assert.That(combatFields.TryGetProperty("break_damage_bonus", out var rate), Is.EqualTo(bonus != 0));
        if (bonus != 0) Assert.That(rate.GetString(), Is.EqualTo(bonus.ToString()));
        Assert.That(row.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()), Is.EqualTo(new[] { "other-set-effect" }));

        var data = RuntimeData(new { op = "batch", documents = new[] { new { file = "pulverization.battle", source = $$"""
            (unit striker (stats (speed 100) (max_hp 10000) (attack 1000))
              (skill crack (input_targets enemies 1)
                (effect deplete (targets chosen (wg_damage 1)))
                (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse)))))
              (skill strike (input_targets enemies 1)
                (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse)))))
              (skill recover (input_targets enemies 1)
                (effect refill (targets chosen (restore_wg)))
                (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))))
            (unit dummy (stats (speed 1) (max_hp 10000)) (skill wait))
            (scenario (seed 7) (max_turns 5)
              (fighter a striker blue (gauge 100) {{(bonus == 0 ? "" : $"(break_damage_bonus {rate.GetString()})")}})
              (fighter ally striker blue (gauge 97.5) (speed 1))
              (fighter b dummy red (weakness_gauge 5 1))
              (fighter c dummy red)
              (act a crack b)
              (act a strike b)
              (act a strike c)
              (act ally strike b)
              (act a recover b))
            """ } } });
        var hits = data.GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "damage_resolved")
            .Select(e => e.GetProperty("data").GetProperty("hpLost").GetInt32());
        Assert.That(hits, Is.EqualTo(new[] { 1000, 1000 + bonus, 1000, 1000, 1000 }));
    }

    [TestCase(0, 0, 800)]
    [TestCase(10, 1000, 730)]
    public void ImportedAndManualCloudRelicMitigateTheSameAttack(int enhancement, int xp, int expected)
    {
        const int saeran = 2000023;
        const int mainOption = 20023;
        const string buff = "BID_CEQUIP_MAIN_DMG_REDUCE_EARTH";
        var files = TalismanImportFiles();
        var characters = JsonNode.Parse(files["characters.json"])!.AsObject();
        characters[saeran.ToString()] = characters["1"]!.DeepClone();
        files["characters.json"] = characters.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[saeran.ToString()] = JsonSerializer.SerializeToNode(new { slot = "exclusive", grade = "test", star = 6 });
        files["equipment.json"] = gear.ToJsonString();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        var curves = enhance["expCurves"]!.AsObject();
        curves["exclusive|test|6"] = curves["talisman|test|6"]!.DeepClone();
        files["enhance.json"] = enhance.ToJsonString();
        var options = JsonNode.Parse(files["options.json"])!.AsObject();
        options[mainOption.ToString()] = JsonSerializer.SerializeToNode(new { st = "ST_HIT_AP", ap = "OAT_ADD", f = 1, max = 10, buffId = buff });
        files["options.json"] = options.ToJsonString();
        var buffs = JsonNode.Parse(files["buffs.json"])!.AsObject();
        buffs[buff] = JsonSerializer.SerializeToNode(Enumerable.Range(0, 11)
            .Select(rank => new { st = "ST_DMG_REDUCE_RATE", ap = "OAT_RATE", v = 200 + 7 * rank, combatOnly = true }));
        files["buffs.json"] = buffs.ToJsonString();
        files["user_character.json"] = JsonSerializer.Serialize(new { CharList = new[]
        {
            new { CharUID = 101, CharID = saeran, Exp = 200, TransStar = 1, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 }
        } });
        files["user_item.json"] = """{"ItemList":[]}""";
        var baseline = ImportRows(files)[saeran];
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[] { Fixture.Item(301, saeran, 0, xp, [mainOption]) } });
        var imported = ImportRows(files)[saeran];
        Assert.That(imported.GetProperty("stats").GetRawText(), Is.EqualTo(baseline.GetProperty("stats").GetRawText()));
        Assert.That(imported.GetProperty("unsupported").EnumerateArray().Select(x => x.GetString()), Does.Not.Contain("ST_DMG_REDUCE_RATE"));
        var rank = imported.GetProperty("equipmentRanks").GetProperty("saeran-ee").GetProperty("enhancement").GetInt32();
        Assert.That(rank, Is.EqualTo(enhancement));
        var equipped = string.Join(" ", Equipment(imported).Select(id =>
            id == "saeran-ee" ? $"(saeran-ee (enhancement {rank}))" : id));

        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "content", "packs"))) directory = directory.Parent;
        Assert.That(directory, Is.Not.Null);
        var root = Path.Combine(directory!.FullName, "content", "packs", "outerplane", "equipment");
        var equipment = new[] { "saeran-ee.battle", "saeran-ee-plus10.battle" }
            .Select(file => new { file, source = File.ReadAllText(Path.Combine(root, file)) }).ToArray();
        int Damage(string equip, bool assembled)
        {
            const string fields = "(speed 1) (max_hp 5000) (attack 0) (defense 0) (effectiveness 0) (resilience 0) "
                + "(critical_rate 0) (critical_damage 0) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0)";
            var documents = equipment.Append(new { file = "relic-probe.battle", source = $$"""
                (unit probe (element water) (stats (speed 100) (max_hp 5000) (attack 1000))
                  (skill strike (input_targets enemies 1)
                    (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))))
                (scenario (seed 7) (max_turns 1)
                  (fighter a probe red (gauge 100))
                  (fighter d probe blue {{fields}} {{(assembled ? "(stat_source assembled)" : "")}} (equipment {{equip}}))
                  (act a strike d))
                """ });
            var units = RuntimeData(new { op = "batch", documents }).GetProperty("state").GetProperty("units").EnumerateArray();
            return 5000 - units.Single(unit => unit.GetProperty("id").GetString() == "d").GetProperty("hp").GetInt32();
        }
        Assert.That(Damage(equipped, true), Is.EqualTo(expected));
        Assert.That(Damage($"(saeran-ee (enhancement {enhancement}))", false), Is.EqualTo(expected));
    }

    [TestCase(0, 0, 1300)]
    [TestCase(9, 900, 1300)]
    [TestCase(10, 1000, 1600)]
    public void ImportedAndManualBrynShieldAuraApplySameRank(int enhancement, int xp, int expected)
    {
        const int bryn = 2000076;
        var files = TalismanImportFiles();
        var characters = JsonNode.Parse(files["characters.json"])!.AsObject();
        characters[bryn.ToString()] = characters["1"]!.DeepClone();
        files["characters.json"] = characters.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[bryn.ToString()] = JsonSerializer.SerializeToNode(new { slot = "exclusive", grade = "test", star = 6 });
        files["equipment.json"] = gear.ToJsonString();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        var curves = enhance["expCurves"]!.AsObject();
        curves["exclusive|test|6"] = curves["talisman|test|6"]!.DeepClone();
        files["enhance.json"] = enhance.ToJsonString();
        files["user_character.json"] = JsonSerializer.Serialize(new { CharList = new[]
        {
            new { CharUID = 101, CharID = bryn, Exp = 200, TransStar = 1, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 }
        } });
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = new[] { Fixture.Item(301, bryn, 0, xp, []) } });
        var imported = ImportRows(files)[bryn];
        var rank = imported.GetProperty("equipmentRanks").GetProperty("bryn-ee").GetProperty("enhancement").GetInt32();
        Assert.That(rank, Is.EqualTo(enhancement));
        Assert.That(Equipment(imported), Is.EquivalentTo(enhancement == 10 ? new[] { "bryn-ee", "bryn-ee-plus10" } : new[] { "bryn-ee" }));
        var equipped = string.Join(" ", Equipment(imported).Select(id =>
            id == "bryn-ee" ? $"(bryn-ee (enhancement {rank}))" : id));

        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "content", "packs"))) directory = directory.Parent;
        Assert.That(directory, Is.Not.Null);
        var root = Path.Combine(directory!.FullName, "content", "packs", "outerplane", "equipment");
        var equipment = new[] { "bryn-ee.battle", "bryn-ee-plus10.battle" }
            .Select(file => new { file, source = File.ReadAllText(Path.Combine(root, file)) }).ToArray();
        int Damage(string equip, bool assembled)
        {
            const string fields = "(speed 1) (max_hp 5000) (attack 0) (defense 0) (effectiveness 0) (resilience 0) "
                + "(critical_rate 0) (critical_damage 0) (penetration 0) (damage_increase 0) (damage_reduction 0) (critical_damage_reduction 0)";
            var documents = equipment.Append(new { file = "bryn-aura-probe.battle", source = $$"""
                (status barrier (category buff) (interceptor incoming 10 (shield)))
                (unit probe (element neutral) (stats (speed 100) (max_hp 5000) (attack 1000))
                  (skill strike (input_targets enemies 1)
                    (effect hit (targets chosen (scaled_damage 1000 normal)))))
                (unit provider (element neutral) (stats (speed 1) (max_hp 5000))
                  (passive (trigger shield entered_battle owner 1 (targets allies (apply barrier 1000))))
                  (skill wait (input_targets none)))
                (scenario (seed 7) (max_turns 1)
                  (fighter a probe blue (gauge 100))
                  (fighter b provider blue {{fields}} {{(assembled ? "(stat_source assembled)" : "")}} (equipment {{equip}}))
                  (fighter x provider red)
                  (act a strike x))
                """ });
            var events = RuntimeData(new { op = "batch", documents }).GetProperty("events").EnumerateArray();
            return events.Single(e => e.GetProperty("kind").GetString() == "attack_hit")
                .GetProperty("data").GetProperty("context").GetProperty("requested").GetInt32();
        }
        Assert.That(Damage(equipped, true), Is.EqualTo(expected));
        Assert.That(Damage($"(bryn-ee (enhancement {enhancement}))", false), Is.EqualTo(expected));
    }

    private static JsonObject ItemRow(object row) => JsonSerializer.SerializeToNode(row)!.AsObject();

    private static Dictionary<string, string> TalismanImportFiles(string prophetSlot = "talisman", int prophetStars = 6)
    {
        var files = Fixture.Input();
        var characters = JsonNode.Parse(files["characters.json"])!.AsObject();
        var stats = characters["1"]!;
        characters[DeltaId.ToString()] = stats.DeepClone();
        characters[MysticSageAmeId.ToString()] = stats.DeepClone();
        files["characters.json"] = characters.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[ProphetId.ToString()] = JsonSerializer.SerializeToNode(new { slot = prophetSlot, grade = "test", star = prophetStars });
        gear[MageAliasId.ToString()] = JsonSerializer.SerializeToNode(new { slot = "talisman", grade = "test", star = 6 });
        gear["10999"] = JsonSerializer.SerializeToNode(new { slot = "talisman", grade = "test", star = 5 });
        gear[DeltaId.ToString()] = JsonSerializer.SerializeToNode(new { slot = "exclusive", grade = "test", star = 5 });
        files["equipment.json"] = gear.ToJsonString();
        var enhance = JsonNode.Parse(files["enhance.json"])!.AsObject();
        var curves = enhance["expCurves"]!.AsObject();
        curves["talisman|test|6"] = JsonSerializer.SerializeToNode(Enumerable.Range(0, 11).Select(x => x * 100));
        curves["ooparts|test|6"] = curves["talisman|test|6"]!.DeepClone();
        curves["exclusive|test|5"] = curves["talisman|test|6"]!.DeepClone();
        files["enhance.json"] = enhance.ToJsonString();
        files["user_character.json"] = JsonSerializer.Serialize(new { CharList = new[]
        {
            new { CharUID = 101, CharID = DeltaId, FusionCharID = 0, FusionLevel = 0, Exp = 200, TransStar = 1, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 },
            new { CharUID = 102, CharID = MysticSageAmeId, FusionCharID = 0, FusionLevel = 0, Exp = 200, TransStar = 1, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 }
        } });
        files["user_gift.json"] = """{"GiftList":[]}""";
        files["user_archive.json"] = """{"ArchiveCharacterRewardInfo":[]}""";
        files["synchro_info.json"] = """{"SynchroList":[]}""";
        return files;
    }

    private static Dictionary<int, JsonElement> ImportRows(Dictionary<string, string> files) =>
        RuntimeData(new { op = "import_outerplane", version = new { schema = 2, resource = "synthetic", hash = "test" },
            files = files.Select(x => new { file = x.Key, source = x.Value }) })
            .GetProperty("characters").EnumerateArray().ToDictionary(x => x.GetProperty("definitionId").GetInt32());

    private static string[] Equipment(JsonElement row) =>
        row.GetProperty("equipment").EnumerateArray().Select(x => x.GetString()!).ToArray();

    private static JsonElement RuntimeData(object request)
    {
        using var response = JsonDocument.Parse(new RuntimeSession().Handle(JsonSerializer.Serialize(request)));
        var root = response.RootElement;
        Assert.That(root.GetProperty("ok").GetBoolean(), Is.True, root.GetRawText());
        return root.GetProperty("data").Clone();
    }

    [TestCase(0, 111)]
    [TestCase(2, 111)]
    [TestCase(3, 121)]
    [TestCase(5, 121)]
    [TestCase(6, 129)]
    public void CharacterArchiveUsesThresholdsAndTruncatesOnlyBaseBonus(int completionCount, int attack)
    {
        var tables = Fixture.Tables();
        var archive = $$"""
            {"ArchiveCharacterRewardInfo":[{"CharacterID":1,"RewardList":[{{completionCount / 2}}]},
                {"CharacterID":2,"RewardList":[0,{{completionCount - completionCount / 2}}]}],
             "ArchiveItemRewardInfo":[{"ItemSubType":1,"RewardLevel":100}],
             "ArchiveRelationRewardInfo":[100],"ArchiveEventDungeonInfo":[{"AreaID":1,"DungeonID":100}]}
            """;
        var account = Fixture.Account(tables, Fixture.Character(0, 1, 200, first: 2), archive: archive);
        var result = StatAssembly.Compose(tables, account, 101);
        Assert.That(result.Stats?.Attack, Is.EqualTo(attack));
        Assert.That(result.IsComplete, Is.True);
        Assert.That(result.Archive?.CompletionCount, Is.EqualTo(completionCount));
        Assert.That(StatAssembly.Compose(tables, account, 101, new(ArchiveCount: 0)).Stats?.Attack, Is.EqualTo(111));
        Assert.That(StatAssembly.Compose(tables, account, 101, new(ArchiveLevel: -1)).Archive, Is.Null);
    }

    [TestCase(null)]
    [TestCase("{}")]
    [TestCase("invalid")]
    [TestCase("""{"ArchiveCharacterRewardInfo":[{"CharacterID":1}]}""")]
    [TestCase("""{"ArchiveCharacterRewardInfo":[{"CharacterID":1,"RewardList":[5,-1]}]}""")]
    [TestCase("""{"ArchiveCharacterRewardInfo":[{"CharacterID":1,"RewardList":[3]},{"CharacterID":1,"RewardList":[3]}]}""")]
    [TestCase("""{"ArchiveCharacterRewardInfo":[{"CharacterID":1,"RewardList":[2147483647,1]}]}""")]
    public void InvalidArchiveIsDistinctFromEmptyAndExplicitOverridesTakePriority(string? archive)
    {
        var tables = Fixture.Tables();
        var character = Fixture.Character(0, 1, 200);
        var account = Fixture.Account(tables, character, archive: archive);
        var result = StatAssembly.Compose(tables, account, 101);
        Assert.That(result.Stats?.Attack, Is.EqualTo(101));
        Assert.That(result.Diagnostics.Select(x => x.Code), Does.Contain("archive-level-unverified"));
        Assert.That(account.Archive?.CharacterCompletionCount, Is.Null);
        var empty = Fixture.Account(tables, character, archive: """{"ArchiveCharacterRewardInfo":[]}""");
        Assert.That(StatAssembly.Compose(tables, empty, 101).IsComplete, Is.True);
        Assert.That(empty.Archive?.CharacterCompletionCount, Is.Zero);
        Assert.That(StatAssembly.Compose(tables, account, 101, new(ArchiveLevel: 2)).Stats?.Attack, Is.EqualTo(119));
        Assert.That(StatAssembly.Compose(tables, account, 101, new(ArchiveCount: 3)).Stats?.Attack, Is.EqualTo(111));
        Assert.That(StatAssembly.Compose(tables, empty, 101, new(ArchiveLevel: 2, ArchiveCount: 0))
            .Diagnostics.Select(x => x.Code), Does.Contain("ambiguous-archive-input"));
    }

    [TestCase(1, 1, 101, true)]
    [TestCase(1, 2, 111, true)]
    [TestCase(2, 1, 101, true)]
    [TestCase(1, 5, 101, true)]
    [TestCase(1, 6, 101, false)]
    [TestCase(1, 0, 101, false)]
    [TestCase(1, null, 101, false)]
    public void SparsePassivesRequireAValidLevelWithoutInheritingStats(int star, int? first, int attack, bool complete)
    {
        var tables = Fixture.Tables();
        var account = Fixture.Account(tables, Fixture.Character(0, star, 200, first: first));
        var result = StatAssembly.Compose(tables, account, 101, new(ArchiveLevel: 0));
        Assert.That(result.Stats?.Attack, Is.EqualTo(attack));
        Assert.That(result.IsComplete, Is.EqualTo(complete));
    }

    [TestCase("\"broken\"")]
    [TestCase("{\"2\":null}")]
    [TestCase("{\"6\":{\"atk\":10}}")]
    [TestCase("{\"2\":{\"atk\":\"broken\"}}")]
    public void DamagedSparseTablesAreRejected(string replacement)
    {
        var input = Fixture.Input();
        input["characters.json"] = input["characters.json"].Replace("""{"2":{"atk":10}}""", replacement);
        Assert.That(StaticImport.Read(input.GetValueOrDefault, Fixture.Version).Value, Is.Null);
    }

    [TestCase(0, 1, 100, 0, 15000, 199)]
    [TestCase(1, 5, 105, 200, 15000, 257)]
    [TestCase(2, 7, 110, 400, 15000, 288)]
    [TestCase(3, 8, 120, 700, 15000, 324)]
    public void GrowthUsesExperienceCapsAndInternalTranscendence(int step, int star, int cap, int modifier, int xp, int attack)
    {
        var tables = Fixture.Tables();
        var account = Fixture.Account(tables, Fixture.Character(step, star, xp));
        var assembled = StatAssembly.Compose(tables, account, 101, new(ArchiveLevel: 0));
        Assert.That(assembled.IsComplete, Is.True, string.Join("\n", assembled.Diagnostics));
        Assert.That(assembled.Progress, Is.EqualTo(new Progress(cap, cap, cap, modifier, star,
            star == 1 ? 1 : star == 5 ? 4 : 5, star == 8 ? 2 : star > 1 ? 1 : 0)));
        Assert.That(assembled.Stats?.Attack, Is.EqualTo(attack));
    }

    [Test]
    public void GearSubOptionsGemsAndMixedSetRespectTheirSeparateUnits()
    {
        var tables = Fixture.Tables();
        var account = Fixture.Account(tables, Fixture.Character(0, 1, 100), [
            Fixture.Item(301, 201, 4, 190, [11], [(12, 0, 0), (13, 9, 0)]),
            Fixture.Item(302, 202, 4), Fixture.Item(303, 203, 3), Fixture.Item(304, 204, 3),
            Fixture.Item(305, 205, 0, 200, [14, 18]), Fixture.Item(306, 206, 0, 200, [15]),
            Fixture.Item(307, 207, 0, 990, [16], step: 1, singularity: 2, special: 17)
        ]);
        var result = StatAssembly.Compose(tables, account, 101, new(ArchiveCount: 3));
        Assert.That(result.IsComplete, Is.True, string.Join("\n", result.Diagnostics));
        Assert.That(result.Stats?.Attack, Is.EqualTo(236));
        Assert.That(result.Stats?.Speed, Is.EqualTo(129));
        Assert.That(result.Stats?.CriticalChancePermille, Is.EqualTo(75));
        Assert.That(result.DeferredEffects.Single(x => x.Key == "ST_KILL_AP").Amount, Is.EqualTo(4));
        Assert.That(result.DeferredEffects.Any(x => x.Key == "ST_CONDITIONAL"), Is.True);
    }

    [Test]
    public void UnknownInputsAndSlotConflictsStayVisible()
    {
        var tables = Fixture.Tables();
        var result = AccountImport.Read(new(JsonSerializer.Serialize(new { CharList = new[] { Fixture.Character(0, 1, 100, fusion: 2) } }),
            JsonSerializer.Serialize(new { ItemList = new[] { Fixture.Item(301, 201, 4, main: [11]),
                Fixture.Item(302, 201, 4, main: [11]), Fixture.Item(303, 999, 0, owner: 0), Fixture.Item(304, 208, 0, owner: 0) } }),
            Synchro: """{"SynchroList":[{"ID":1,"CharUID":"101"}]}"""), tables);
        var account = result.Value!;
        Assert.That(account.CharacterRows, Is.EqualTo(1));
        Assert.That(account.Characters[101].DefinitionId, Is.EqualTo(1));
        Assert.That(account.Characters[101].EffectiveDefinitionId, Is.EqualTo(2));
        Assert.That(account.Items[303].Kind, Is.EqualTo(ItemKind.Unclassified));
        Assert.That(account.Items[304].Kind, Is.EqualTo(ItemKind.Material));
        Assert.That(result.Diagnostics.Select(x => x.Code), Does.Contain("slot-collision").And.Contain("missing-item-definition"));
        var partial = StatAssembly.Compose(tables, account, 101);
        Assert.That(partial.IsComplete, Is.False);
        Assert.That(partial.Stats?.Attack, Is.EqualTo(130));
        Assert.That(partial.Diagnostics.Select(x => x.Code), Does.Contain("archive-level-unverified")
            .And.Contain("effective-level-unverified").And.Contain("slot-collision"));
        Assert.That(BattleStatInput.FromAssembly(partial), Is.Null);
        Assert.That(BattleStatInput.FromAssembly(partial, allowPartial: true)?.CriticalChance, Is.EqualTo(0.05m));
        var supplied = StatAssembly.Compose(tables, account, 101, new(ArchiveLevel: 1, EffectiveLevel: new(2, "synthetic observation")));
        Assert.That(supplied.Progress?.EffectiveLevel, Is.EqualTo(2));
        Assert.That(supplied.Assumptions, Does.Contain("effective-level: synthetic observation"));
    }

    [Test]
    public void VersionAndRequiredReferencesAreChecked()
    {
        var input = Fixture.Input();
        Assert.That(StaticImport.Read(input.GetValueOrDefault, new(2, "different", "test")).Value, Is.Null);
        input.Remove("gems.json");
        Assert.That(StaticImport.Read(input.GetValueOrDefault, Fixture.Version).Diagnostics.Select(x => x.Location), Does.Contain("gems"));
        input = Fixture.Input();
        input["buffs.json"] = "{}";
        Assert.That(StaticImport.Read(input.GetValueOrDefault, Fixture.Version).Diagnostics.Select(x => x.Code), Does.Contain("missing-option-buff"));
        input = Fixture.Input();
        input["sets.json"] = """{"duplicate":{},"duplicate":{}}""";
        Assert.That(StaticImport.Read(input.GetValueOrDefault, Fixture.Version).Diagnostics.Select(x => x.Code), Does.Contain("duplicate-json-property"));
    }

    [Test]
    public void AssembledScalarsRunThroughExistingDsl()
    {
        var tables = Fixture.Tables();
        var account = Fixture.Account(tables, Fixture.Character(0, 1, 100));
        var imported = BattleStatInput.FromAssembly(StatAssembly.Compose(tables, account, 101, new(ArchiveLevel: 0)))!;
        var source = $$"""
            (unit imported (stats (speed 100) (max_hp 100))
              (skill pass (effect self (targets self (heal 0)))))
            (scenario (seed 0) (max_turns 1)
              (fighter a imported ally (gauge 100) {{imported.ToDslStats()}})
              (fighter b imported enemy)
              (act a pass))
            """;
        var scenario = BattleLab.Dsl.Dsl.load("synthetic.battle", source);
        Assert.That(scenario.IsOk, Is.True, scenario.ToString());
        var executed = BattleLab.Content.ScenarioModule.run(scenario.ResultValue);
        Assert.That(executed.IsOk, Is.True, executed.ToString());
        var fighter = executed.ResultValue.State.Units["a"];
        Assert.That(fighter.Hp, Is.EqualTo(500));
    }

    [Test]
    public void MathUsesSeparateTruncationAndSinglePrecisionEnhancement()
    {
        Assert.That(StatMath.Compose(new(101, 0, 0, 19, 0, 0, 0, 0, 19, 19)), Is.EqualTo(104));
        Assert.That(StatMath.ComposeSpeed(101, 0, 0, -15, 0, 0, 0), Is.EqualTo(99));
        Assert.That(StatMath.MainOption(420, 10, .4f, 0, .05f, 0, []), Is.EqualTo(2100));
        Assert.That(StatMath.MainOption(60, 0, .4f, 1, .05f, 0, []), Is.EqualTo(62));
        Assert.That(StatMath.MainOption(100, 2, .4f, 2, .05f, .15f, [.1f, .1f]), Is.EqualTo(236));
        Assert.That(StatMath.SubOption(9, 0, 0), Is.EqualTo((9m, 0)));
        Assert.That(StatMath.SubOption(3, 5, 2), Is.EqualTo((18m, 3)));
        Assert.That(StatMath.SubOption(3, 1, 2), Is.Null);
        Assert.That(StatMath.LevelAt(189, [0, 100, 200], 950), Is.EqualTo(1));
        Assert.That(StatMath.LevelAt(190, [0, 100, 200], 950), Is.EqualTo(2));
    }
}

internal static class Fixture
{
    internal static TableVersion Version { get; } = new(2, "synthetic", "test");

    internal static StaticData Tables()
    {
        var imported = StaticImport.Read(Input().GetValueOrDefault, Version);
        Assert.That(imported.Value, Is.Not.Null, string.Join("\n", imported.Diagnostics));
        return imported.Value!;
    }

    internal static AccountState Account(StaticData tables, object character, IEnumerable<object>? items = null,
        string? archive = """{"ArchiveCharacterRewardInfo":[]}""") =>
        AccountImport.Read(new(JsonSerializer.Serialize(new { CharList = new[] { character } }),
            JsonSerializer.Serialize(new { ItemList = items ?? [] }), """{"GiftList":[]}""",
            archive,
            """{"SynchroList":[]}"""), tables).Value!;

    internal static object Character(int step, int star, int xp, int fusion = 0, int? first = 1) => new
    {
        CharID = 1, CharUID = 101, FusionCharID = fusion, FusionLevel = 1, Exp = xp,
        TransStar = star, LevelMaxStep = step, First = first, Second = 1, Ultimate = 1,
        UnusedAccountIdentifier = "ignored fixture field"
    };

    internal static object Item(int id, int definition, int breakthrough, int xp = 0, int[]? main = null,
        (int Id, int Level, int Base)[]? sub = null, int owner = 101, int step = 0, int singularity = 0, int special = 0) => new
    {
        ItemUID = id, ItemID = definition, CharUID = owner, Exp = xp, BreakLimitLevel = breakthrough,
        OptionList = main ?? [], SubOptionList = (sub ?? []).Select(x => new { OptionID = x.Id, x.Level, BaseLevel = x.Base }),
        SingularityStep = step, SingularityLevel = singularity, SingularityOptionID = special
    };

    internal static Dictionary<string, string> Input()
    {
        const string ingredients = """
            {"base":{"atk":{"min":100,"max":199},"def":{"min":10,"max":109},"hp":{"min":500,"max":599},
            "spd":{"min":101,"max":101},"eff":{"min":10,"max":10},"res":{"min":10,"max":10},
            "chc":{"min":5,"max":5},"chd":{"min":150,"max":150}},
            "evoByLevel":{"5":{"atk":10},"7":{"atk":5},"8":{"atk":3}},
            "transcendByStar":{"1":{"showUIStar":1,"starPlus":0,"skillLevel":0},"2":{"showUIStar":2,"starPlus":0,"skillLevel":1},
            "5":{"showUIStar":4,"starPlus":1,"skillLevel":2,"atkPct":19},
            "7":{"showUIStar":5,"starPlus":1,"skillLevel":3,"atkPct":25},"8":{"showUIStar":5,"starPlus":2,"skillLevel":3,"atkPct":28}},
            "skill8ByLevel":{"2":{"atk":2},"3":{"atk":3}}, "s1ByLevel":{"2":{"atk":10}},
            "s2ByLevel":{}, "s3ByLevel":{}, "corePassiveByFusion":{"1":{"atk":30}}}
            """;
        string[] slots = ["weapon", "helmet", "gloves", "armor", "ooparts", "exclusive", "accessory"];
        return new()
        {
            ["version.json"] = """{"schema":2,"resVersion":"synthetic","hash":"test"}""",
            ["characters.json"] = "{\"1\":{\"star\":3,\"ingredients\":" + ingredients + "},\"2\":{\"star\":3,\"ingredients\":" + ingredients + "}}",
            ["equipment.json"] = JsonSerializer.Serialize(slots.Select((slot, i) => (slot, i)).ToDictionary(x => 201 + x.i,
                x => new { x.slot, grade = "test", star = 5, armorSetId = x.i < 4 ? "speed" : null, enchantCostRate = x.i == 0 ? 950 : 0 })),
            ["exp-character.json"] = JsonSerializer.Serialize(Enumerable.Range(0, 121).Select(x => x * 100)),
            ["char-level-max.json"] = """{"3|1":{"maxLevel":105,"statModifierAfter100":200},"3|2":{"maxLevel":110,"statModifierAfter100":400},"3|3":{"maxLevel":120,"statModifierAfter100":700}}""",
            ["progression.json"] = """{"evoUnlockLevel":{"5":80,"7":105,"8":110}}""",
            ["archive-bonus.json"] = """[{"requiredCount":3,"level":1},{"requiredCount":6,"level":2}]""",
            ["codex-curve.json"] = """[{}, {"atkPct":10}, {"atkPct":18}]""",
            ["enhance.json"] = """
                {"enhanceFactor":0.4,"tierFactor":0.05,"maxEnhanceLevel":10,
                "singularity":{"activation":0.15,"steps":[0.1,0.1,0.1]},"expCurves":
                """ + JsonSerializer.Serialize(slots.ToDictionary(x => x + "|test|5", _ => new[] { 0, 100, 200 })) + "}",
            ["options.json"] = """
                {"11":{"st":"ST_ATK","ap":"add","v":40},"12":{"st":"ST_SPEED","ap":"add","v":3},
                "14":{"st":"ST_ATK","ap":"add","v":20},"15":{"st":"ST_KILL_AP","ap":"add","f":2,"max":10,"buffId":"test-buff"},
                "16":{"st":"ST_ATK","ap":"add","v":1},"18":{"buffId":"fixed"}}
                """,
            ["gems.json"] = """{"13":{"st":"ST_CHC","ap":"add","v":25}}""",
            ["buffs.json"] = """
                {"test-buff":[{"st":"ST_ATK","ap":"add","v":0},{"st":"ST_ATK","ap":"add","v":3},{"st":"ST_ATK","ap":"add","v":5}],
                "fixed":[{"st":"ST_ATK","ap":"add","v":7}]}
                """,
            ["sets.json"] = """
                {"speed":{"levels":[{"level":1,"breakLimitCounts":[0,1,2,3],"p4":{"st":"ST_SPEED","ap":"rate","v":250},"ignoreLowSet":true},
                {"level":2,"breakLimitCounts":[4],"p2":{"st":"ST_SPEED","ap":"rate","v":130},"p4":{"st":"ST_SPEED","ap":"rate","v":120}}]}}
                """,
            ["stat-keys.json"] = """
                {"ST_ATK":{"add":{"key":"atk"}},"ST_SPEED":{"add":{"key":"spd"},"rate":{"key":"spdPct","percent":true}},
                "ST_CHC":{"add":{"key":"chc","percent":true}}}
                """,
            ["singularity-options.json"] = """{"17":{"st":"ST_CONDITIONAL","ap":"add","v":25,"combatOnly":true}}""",
            ["equipment-passives.json"] = """{"201":{"statsByTier":[[],[],[],[],[{"st":"ST_ATK","ap":"add","v":3}]]}}""",
            ["ee-passives.json"] = """{"1":[{"st":"ST_ATK","ap":"add","v":0,"levelThreshold":2}]}""",
            ["multi-tier-passives.json"] = "{}", ["sub-ticks.json"] = "{}", ["items.json"] = "{\"208\":{}}",
            ["trust-buffs.json"] = "[]", ["trust-character.json"] = "[]"
        };
    }
}
