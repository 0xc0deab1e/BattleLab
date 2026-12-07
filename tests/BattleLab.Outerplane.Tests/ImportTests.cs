using System.Text.Json;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class ImportTests
{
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
