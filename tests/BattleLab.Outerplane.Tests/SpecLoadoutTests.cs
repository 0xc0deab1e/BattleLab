using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class SpecLoadoutTests
{
    [Test]
    public void ExactSnapshotAndReassignmentAreDistinctAndReuseStatAssembly()
    {
        var t = Fixture.Tables();
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11]), Fixture.Item(202, 201, 0, main: [14], owner: 0)]);
        var actor = account.Characters[101];
        var equipped = SpecLoadout.Assess(t, actor, [account.Items[201]], account);
        Assert.That(equipped.Status, Is.EqualTo(SpecLoadoutStatus.SnapshotEquipped));
        Assert.That(equipped.SnapshotProjection?.Stats, Is.EqualTo(StatAssembly.Compose(t, account, 101).Stats));
        var alternative = account.Items[202] with { MainOptions = [14], SubOptions = [], EquippedTo = 101 };
        var owned = SpecLoadout.Assess(t, actor, [alternative], account);
        Assert.That(owned.Status, Is.EqualTo(SpecLoadoutStatus.SnapshotInventory));
        Assert.That(owned.SnapshotItemIds, Is.EqualTo(new ulong[] { 202 }));
        Assert.That(owned.SnapshotProjection?.Stats?.Attack, Is.EqualTo(equipped.SnapshotProjection!.Stats!.Attack - 20));
        Assert.That(account.Items[202].EquippedTo, Is.Null);
        Assert.That(account.Items[201].EquippedTo, Is.EqualTo(101));
    }

    [Test]
    public void ModifiedFutureAndMissingRowsDoNotBorrowSnapshotEvidence()
    {
        var t = Fixture.Tables();
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200), [Fixture.Item(201, 201, 0, main: [11])]);
        var actor = account.Characters[101];
        var item = account.Items[201];
        var modifiedItem = SpecLoadout.Assess(t, actor, [item with { MainOptions = [14] }], account);
        var otherActor = SpecLoadout.Assess(t, actor with { Experience = 300 }, [item], account);
        var futureItem = SpecLoadout.Assess(t, actor, [item with { Id = 202 }], account);
        var unknown = SpecLoadout.Assess(t, actor, [item with { MainOptions = null }], account);
        var rejected = SpecLoadout.Assess(t, actor, [item, item], account);

        foreach (var validated in new[] { modifiedItem, otherActor, futureItem })
        {
            Assert.That(validated.Status, Is.EqualTo(SpecLoadoutStatus.ConformsToCheckedRules));
            Assert.That(validated.SnapshotProjection, Is.Null);
            Assert.That(validated.SnapshotItemIds, Is.Empty);
        }
        Assert.That(unknown.Status, Is.EqualTo(SpecLoadoutStatus.Undetermined));
        Assert.That(rejected.Status, Is.EqualTo(SpecLoadoutStatus.RejectedByCheckedRules));
        Assert.That(rejected.Validation.Diagnostics.Select(x => x.Code), Does.Contain("spec-repeated-item-instance"));
    }

    [Test]
    public void OwningSpecialGearIsNotProofThatAnotherCharacterCanEquipIt()
    {
        var t = Fixture.Tables();
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(206, 206, 0, owner: 0)]);
        var result = SpecLoadout.Assess(t, account.Characters[101], [account.Items[206]], account);
        Assert.That(result.Status, Is.EqualTo(SpecLoadoutStatus.Undetermined));
        Assert.That(result.Validation.Diagnostics.Select(x => x.Code),
            Does.Contain("spec-snapshot-special-reassignment-not-established"));
        Assert.That(result.SnapshotProjection, Is.Null);
    }

    [Test]
    public void FusionProfileDoesNotInventStatRowsOrTreatUnfusedPlaceholdersAsErrors()
    {
        var t = Fixture.Tables();
        var profile = SpecCharacterSpace.Describe(t, 2)!;
        Assert.That(profile.FusionStatRows, Is.EqualTo(new[] { 1 }));
        Assert.That(profile.GeasStatRows, Is.Empty);
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200, fusion: 2));
        var character = account.Characters[101];
        var result = SpecSpace.Validate(t, character with { FusionLevel = 2 }, []);
        Assert.That(result.Diagnostics.Select(x => x.Code), Does.Contain("spec-unmapped-fusion-level"));
        Assert.That(result.Feasibility, Is.EqualTo(SpecFeasibility.Undetermined));
        var unfused = SpecSpace.Validate(t, character with { FusionDefinitionId = null, FusionLevel = 1 }, []);
        Assert.That(unfused.Diagnostics.Select(x => x.Code), Does.Not.Contain("spec-unmapped-fusion-level"));
    }

    [Test]
    public void GemSocketUsesIndexedWireSlotsNotNumberOfNonemptyEntries()
    {
        var files = Fixture.Input();
        files["enhance.json"] = """{"gemSlots":{"baseByGrade":{"test":2},"unlocks":{"exclusive":[{"enhanceLevel":1,"slots":1}]}},""" +
            files["enhance.json"].TrimStart()[1..];
        var t = StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(206, 206, 0, sub: [(13, 0, 0), (0, 0, 0), (13, 0, 0)])]);
        var actor = account.Characters[101];
        var item = account.Items[206];
        var locked = SpecSpace.Validate(t, actor, [item]);
        Assert.That(locked.Diagnostics.Single(x => x.Code == "spec-gem-in-locked-socket").Location,
            Is.EqualTo("gear/0/socket/3"));
        Assert.That(locked.Feasibility, Is.EqualTo(SpecFeasibility.RejectedByCheckedRules));
        Assert.That(SpecSpace.Validate(t, actor, [item with { Experience = 100 }]).Feasibility,
            Is.EqualTo(SpecFeasibility.Undetermined), "the next enhancement opens socket 3");
        var missing = SpecSpace.Validate(Fixture.Tables(), actor, [item]);
        Assert.That(missing.Diagnostics.Select(x => x.Code), Does.Contain("spec-gem-socket-capacity-unknown"));
        Assert.That(missing.Feasibility, Is.EqualTo(SpecFeasibility.Undetermined));
    }

    [Test]
    public void TransistoneAllValidatesKnownTypesButAnIndividualRerollMayRetainOtherRows()
    {
        var t = OrdinaryTables();
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11], sub: [(19, 0, 0)])]);
        var actor = account.Characters[101];
        var gear = account.Items[201];
        var policy = new Dictionary<ulong, SpecGearRules> { [201] = SpecGearRules.OrdinaryReforge2026 };
        SpecValidation Run(SpecOrigin origin, ItemInstance item) => SpecSpace.Validate(t, actor, [item], gearRules: policy,
            origins: new Dictionary<ulong, SpecOrigin> { [201] = origin });
        Assert.That(SpecGearSpace.TransistoneAllAxes, Has.Count.EqualTo(13));
        Assert.That(Run(SpecOrigin.LegendaryTransistoneAll, gear).Diagnostics.Select(x => x.Code),
            Does.Contain("spec-transistone-all-sub-stat-outside-pool"), "mapped penetration is not a listed reroll type");
        Assert.That(Run(SpecOrigin.LegendaryTransistoneIndividual, gear).Feasibility,
            Is.EqualTo(SpecFeasibility.Undetermined));
        Assert.That(Run(SpecOrigin.LegendaryTransistoneAll, gear with { SubOptions = [new(12, 0, 0)] }).Feasibility,
            Is.EqualTo(SpecFeasibility.Undetermined), "flat speed is in the pool; a one-line tuple does not prove reachability");
    }

    [Test]
    public void AscensionChecksThePreActivationCounterNotTheSumOfVisibleRanks()
    {
        var t = OrdinaryTables();
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, xp: 1000, sub: [(12, 3, 3)])]);
        var row = account.Items[201];
        Assert.That(SpecGearSpace.CheckAscensionPrerequisites(t, row).Status,
            Is.EqualTo(SpecConstraintStatus.Undetermined), "the capture has no SmeltingCount");
        var insufficient = SpecGearSpace.CheckAscensionPrerequisites(t, row with { Experience = 900, Smelting = 5 });
        Assert.That(insufficient.Reasons, Is.EquivalentTo(new[]
            { "ascension-first-requires-max-enhancement", "ascension-first-requires-max-reforge" }));
        var stage = SpecGearSpace.CheckAscensionPrerequisites(t, row with { Smelting = 6 });
        Assert.That(stage.Status, Is.EqualTo(SpecConstraintStatus.ConformsToCheckedRules));
        Assert.That(stage.RequiredReforges, Is.EqualTo(6));
        Assert.That(SpecGearSpace.CheckAscensionPrerequisites(t, row with { Smelting = 6, SingularityStep = 1 }).Reasons,
            Does.Contain("ascension-already-activated"));
    }

    [Test]
    public void BoundedPreviewProjectsOnlyCheckedActivationAndKeepsVirtualGrowthSeparate()
    {
        var t = OrdinaryTables();
        var original = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, xp: 1000, main: [11])]);
        var snapshot = original with
        {
            Items = new Dictionary<ulong, ItemInstance> { [201] = original.Items[201] with { Smelting = 6 } }
        };
        var result = SpecPreview.Compare(t, snapshot, 1, 201, true, projectedEffectiveLevel: 120);
        Assert.That(result.Rows.Select(row => row.Status), Is.EqualTo(new[]
            { "SnapshotEquipped", "SnapshotEquipped", "CheckedGrowthProjection", "RejectedByCheckedRules" }));
        var before = result.Rows[0].Stats!;
        var after = result.Rows[2].Stats!;
        Assert.That(int.Parse(after["attack"]) - int.Parse(before["attack"]), Is.EqualTo(6));
        Assert.That(result.Rows[2].Diagnostics, Does.Contain("spec-ascension-cost-not-verified"));
        Assert.That(result.Rows[3].Stats, Is.Null);
        Assert.That(snapshot.Items[201].SingularityStep, Is.EqualTo(0));

        var missingCostGeometry = SpecPreview.Compare(t, original, 1, 201, true);
        Assert.That(missingCostGeometry.Rows[2].Status, Is.EqualTo("Undetermined"));
        Assert.That(missingCostGeometry.Rows[2].Stats, Is.Null);
    }

    [Test]
    public void CombinedGrowthReassemblesAnUnusedOrdinaryItemWithoutMutatingSnapshot()
    {
        var t = Fixture.Tables();
        var original = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11]), Fixture.Item(202, 201, 0, main: [14], owner: 0)]);
        var result = SpecPreview.Compare(t, original, 1, 202, projectedEffectiveLevel: 2);
        var growth = result.Rows.Single(x => x.Kind == "growth");
        var combined = result.Rows.Single(x => x.Kind == "growth_reassignment");
        Assert.That(combined.Status, Is.EqualTo("ConformsToCheckedRules"));
        Assert.That(combined.Complete, Is.True);
        Assert.That(int.Parse(growth.Stats!["attack"]) - int.Parse(combined.Stats!["attack"]), Is.EqualTo(20));
        Assert.That(original.Items[202].EquippedTo, Is.Null);
        Assert.That(original.Items[201].EquippedTo, Is.EqualTo(101));
        var occupied = original with { Items = original.Items.ToDictionary(pair => pair.Key,
            pair => pair.Key == 202 ? pair.Value.WithOwner(102) : pair.Value) };
        Assert.That(SpecPreview.Compare(t, occupied, 1, 202, projectedEffectiveLevel: 2)
            .Rows.Select(x => x.Kind), Does.Not.Contain("growth_reassignment"));
    }

    [Test]
    public void SkillGrowthReassemblesStaticPassiveWithoutChangingSnapshotOrOtherSkills()
    {
        var tables = Fixture.Tables();
        var snapshot = Fixture.Account(tables, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11])]);
        var preview = SpecPreview.Compare(tables, snapshot, 1, projectedSkills: new(2, null, null, null));
        var before = preview.Rows.Single(row => row.Kind == "equipped");
        var after = preview.Rows.Single(row => row.Kind == "growth");
        Assert.That(after.Complete, Is.True);
        Assert.That(int.Parse(after.Stats!["attack"]) - int.Parse(before.Stats!["attack"]), Is.EqualTo(10));
        Assert.That(after.CharacterGrowth!.Skills, Is.EqualTo(snapshot.Characters[101].Skills with { First = 2 }));
        Assert.That(snapshot.Characters[101].Skills.First, Is.EqualTo(1));
        Assert.That(after.Gear, Is.EqualTo(before.Gear));
        Assert.That(after.Stats["speed"], Is.EqualTo(before.Stats["speed"]));
        Assert.That(after.CharacterGrowth.Progress.EffectiveLevel, Is.EqualTo(2));
        Assert.That(after.Diagnostics, Does.Contain("spec-acquisition-and-growth-not-proven"));
    }

    [Test]
    public void GrowthWithOutOfRangeOrMissingSkillIsNotBattleEvidence()
    {
        var tables = Fixture.Tables();
        var valid = Fixture.Account(tables, Fixture.Character(0, 1, 200));
        var invalid = SpecPreview.Compare(tables, valid, 1, projectedSkills: new(6, null, null, null))
            .Rows.Single(row => row.Kind == "growth");
        Assert.That(invalid.Status, Is.EqualTo("RejectedByCheckedRules"));
        Assert.That(invalid.CharacterGrowth, Is.Null);

        var incomplete = Fixture.Account(tables, Fixture.Character(0, 1, 200, first: null));
        var unknown = SpecPreview.Compare(tables, incomplete, 1, projectedSkills: new(null, 3, null, null))
            .Rows.Single(row => row.Kind == "growth");
        Assert.That(unknown.Status, Is.EqualTo("Undetermined"));
        Assert.That(unknown.Diagnostics, Does.Contain("spec-missing-skill-rank"));
        Assert.That(unknown.Stats, Is.Null);
    }

    [Test]
    public void SpecialGrowthKeepsIdentityOwnerAndUnchangedInputs()
    {
        var tables = Fixture.Tables();
        var original = Fixture.Account(tables, Fixture.Character(0, 1, 200),
            [Fixture.Item(206, 206, 0, main: [11]), Fixture.Item(205, 205, 0)]);
        var rows = SpecPreview.Compare(tables, original, 1, projectedRank: 2,
            projectedSkills: new(2, null, null, null), projectedExclusiveEnhancement: 1,
            projectedTalismanEnhancement: 2).Rows;
        var candidate = rows.Single(x => x.Kind == "growth");
        Assert.That(candidate.Complete, Is.True);
        Assert.That(candidate.CharacterGrowth!.BattleReady, Is.True);
        Assert.That(candidate.CharacterGrowth.Progress.Transcendence, Is.EqualTo(2));
        Assert.That(candidate.CharacterGrowth.Skills.First, Is.EqualTo(2));
        Assert.That(candidate.Gear.Single(x => x.DefinitionId == 206).Enhancement, Is.EqualTo(1));
        Assert.That(candidate.Gear.Single(x => x.DefinitionId == 205).Enhancement, Is.EqualTo(2));
        Assert.That(int.Parse(candidate.Stats!["attack"]) - int.Parse(rows[0].Stats!["attack"]), Is.EqualTo(26));
        Assert.That(original.Items.Values.All(x => x.Experience == 0 && x.EquippedTo == 101), Is.True);
        Assert.That(SpecPreview.Compare(tables, original, 1, projectedExclusiveEnhancement: 3).Rows.Last().Status,
            Is.EqualTo("Undetermined"));
    }

    [Test]
    public void ZeroPaddedTalismanExperienceDoesNotProveAnEnhancementPath()
    {
        var files = Fixture.Input();
        files["enhance.json"] = files["enhance.json"].Replace(
            "\"ooparts|test|5\":[0,100,200]", "\"ooparts|test|5\":[0,0,0,0,0,0,0,0,0,0,0]");
        var tables = StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
        var original = Fixture.Account(tables, Fixture.Character(0, 1, 200), [Fixture.Item(205, 205, 0)]);
        var row = SpecPreview.Compare(tables, original, 1, projectedTalismanEnhancement: 10).Rows.Last();
        Assert.That(row.Status, Is.EqualTo("Undetermined"));
        Assert.That(row.CharacterGrowth, Is.Null);
        Assert.That(row.Diagnostics, Does.Contain("growth-special-enhancement-not-representable"));
    }

    [Test]
    public void FusionGrowthHasStatEvidenceButNotStageCombatEvidence()
    {
        var files = Fixture.Input();
        files["characters.json"] = files["characters.json"].Replace(
            "\"corePassiveByFusion\":{\"1\":{\"atk\":30}}",
            "\"corePassiveByFusion\":{\"1\":{\"atk\":30},\"2\":{\"atk\":42}}");
        var tables = StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
        var original = Fixture.Account(tables, Fixture.Character(0, 1, 200, fusion: 2));
        var comparison = SpecPreview.Compare(tables, original, 1, projectedFusionLevel: 2);
        var row = comparison.Rows.Last();
        Assert.That(comparison.FusionStatRows, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(row.Complete, Is.True);
        Assert.That(int.Parse(row.Stats!["attack"]) - int.Parse(comparison.Rows[0].Stats!["attack"]), Is.EqualTo(12));
        Assert.That(row.CharacterGrowth!.BattleReady, Is.False);
        Assert.That(row.Diagnostics, Does.Contain("growth-fusion-stage-combat-effects-not-verified"));
        Assert.That(original.Characters[101].FusionLevel, Is.EqualTo(1));
        Assert.That(SpecPreview.Compare(tables, original, 1, projectedFusionLevel: 3).Rows.Last().Stats, Is.Null);
        Assert.That(SpecPreview.Compare(tables, Fixture.Account(tables, Fixture.Character(0, 1, 200)), 1,
            projectedFusionLevel: 2).Rows.Last().Status, Is.EqualTo("RejectedByCheckedRules"));
    }

    [Test]
    public void GrowthReassignmentWithChangedDeferredEffectsHasOnlyAStatWitness()
    {
        var tables = Fixture.Tables();
        var original = Fixture.Account(tables, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11]), Fixture.Item(202, 201, 0, main: [15], owner: 0)]);
        var rows = SpecPreview.Compare(tables, original, 1, swapItemId: 202, projectedSkills: new(2, null, null, null)).Rows;
        Assert.That(rows.Single(x => x.Kind == "growth").CharacterGrowth!.BattleReady, Is.True);
        var row = rows.Single(x => x.Kind == "growth_reassignment");
        Assert.That(row.Complete, Is.True);
        Assert.That(row.CharacterGrowth!.BattleReady, Is.False);
        Assert.That(row.Diagnostics, Does.Contain("growth-deferred-effects-changed"));
    }

    [Test]
    public void OopartsAndTalismanAliasesDoNotCreateAnExtraSlot()
    {
        var inputs = Fixture.Input();
        inputs["equipment.json"] = """{"205":{"slot":"ooparts","grade":"test","star":5},"208":{"slot":"talisman","grade":"test","star":5}}""";
        var t = StaticImport.Read(inputs.GetValueOrDefault, Fixture.Version).Value!;
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(205, 205, 0), Fixture.Item(208, 208, 0)]);
        var result = SpecSpace.Validate(t, account.Characters[101], account.Items.Values);
        Assert.That(result.Diagnostics.Select(row => row.Code), Does.Contain("spec-repeated-equipment-slot"));
    }

    [Test]
    public void GearGrowthUsesAssemblyForExactEnhancementAndDoesNotChangeSource()
    {
        var t = OrdinaryTables();
        var snapshot = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11])]);
        var input = new SpecEquipmentGrowthRequest(1, null, false, []);
        var result = SpecPreview.Compare(t, snapshot, 1, 201, equipmentGrowth: input);
        var candidate = result.Rows.Single(row => row.Kind == "equipment_growth");
        var stats = result.Rows.Single(row => row.Kind == "equipped").Stats!;
        Assert.That(candidate.Growth?.BattleReady, Is.True);
        Assert.That(candidate.Gear.Single().Enhancement, Is.EqualTo(1));
        Assert.That(int.Parse(candidate.Stats!["attack"]) - int.Parse(stats["attack"]), Is.EqualTo(16));
        var independentlyAssembled = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, xp: 100, main: [11])]);
        Assert.That(candidate.Stats, Is.EquivalentTo(BattleStatInput.FromAssembly(
            StatAssembly.Compose(t, independentlyAssembled, 101), true)!.ToDslFields()));
        Assert.That(snapshot.Items[201].Experience, Is.Zero);
    }

    [Test]
    public void GearGrowthChecksJointReforgeBudgetAndActivationBeforeAnActualAssembly()
    {
        var t = OrdinaryTables();
        var snapshot = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, xp: 900, main: [11], sub: [(12, 2, 2), (19, 1, 1), (20, 1, 1), (21, 1, 1)])]);
        snapshot = snapshot with { Items = new Dictionary<ulong, ItemInstance> { [201] = snapshot.Items[201] with { Smelting = 5 } } };
        var current = snapshot.Items[201];
        SpecPreviewRow Run(SpecEquipmentGrowthRequest request) => SpecPreview
            .Compare(t, snapshot, 1, 201, equipmentGrowth: request).Rows.Single(row => row.Kind == "equipment_growth");
        var chosen = Run(new(10, null, true, [new(1, 1)]));
        Assert.That(chosen.Growth?.BattleReady, Is.True);
        Assert.That(chosen.Growth?.Activated, Is.True);
        Assert.That(chosen.Stats!["speed"], Is.EqualTo("113")); // 101 base + 4 visible speed ticks x 3.
        Assert.That(Run(new(10, null, true, [])).Diagnostics, Does.Contain("ascension-first-requires-max-reforge"));
        Assert.That(Run(new(10, null, true, [new(1, 1), new(2, 1)])).Diagnostics,
            Does.Contain("gear-growth-shared-reforge-budget-exceeded"));
        Assert.That(SpecEquipmentGrowth.Project(t, current with { Smelting = 0 }, new(null, null, false, [new(1, 4)]))
            .Reasons, Does.Contain("gear-growth-reforge-option-cap-exceeded"));
        Assert.That(snapshot.Items[201].Smelting, Is.EqualTo(5));
        Assert.That(snapshot.Items[201].SubOptions![0].Level, Is.EqualTo(2));
        Assert.That(snapshot.Items[201].SingularityStep, Is.Zero);
        var combined = Run(new(10, 4, true, [new(1, 1)]));
        Assert.That(combined.Growth?.BattleReady, Is.True);
        Assert.That(combined.Growth?.Activated, Is.True);
        Assert.That(combined.Status, Is.EqualTo("Undetermined"));
        Assert.That(combined.Stats!["speed"], Is.EqualTo("113"));
        Assert.That(Run(new(10, 4, true, [new(1, 1), new(2, 1)])).Growth?.BattleReady, Is.False);
        Assert.That(Run(new(null, null, false, [new(5, 1)])).Growth?.BattleReady, Is.False);
    }

    [Test]
    public void GearGrowthWithAlteredDeferredCombatEffectsIsComparisonOnly()
    {
        var t = OrdinaryTables();
        var snapshot = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11, 15])]);
        var candidate = SpecPreview.Compare(t, snapshot, 1, 201, equipmentGrowth: new(1, null, false, []))
            .Rows.Single(row => row.Kind == "equipment_growth");
        Assert.That(candidate.Stats, Is.Not.Null);
        Assert.That(candidate.Growth?.BattleReady, Is.False);
        Assert.That(candidate.Diagnostics, Does.Contain("gear-growth-deferred-effects-changed"));
    }

    [TestCase("known", true)]
    [TestCase("changed", false)]
    [TestCase("opaque", false)]
    [TestCase("missing", false)]
    public void BreakthroughKeepsTransitionUncertaintySeparateFromBattleReadiness(string passive, bool ready)
    {
        var t = OrdinaryTables(passive);
        var snapshot = Fixture.Account(t, Fixture.Character(0, 1, 200), [Fixture.Item(201, 201, 0, main: [11])]);
        var item = snapshot.Items[201];
        var preview = SpecPreview.Compare(t, snapshot, 1, item.Id, equipmentGrowth: new(null, 4, false, []));
        var candidate = preview.Rows.Single(row => row.Kind == "equipment_growth");
        Assert.That(candidate.Status, Is.EqualTo("Undetermined"));
        Assert.That(candidate.Diagnostics, Does.Contain("gear-growth-breakthrough-transition-not-established"));
        Assert.That(candidate.Growth?.BattleReady, Is.EqualTo(ready));
        if (ready)
        {
            var baseline = preview.Rows.Single(row => row.Kind == "equipped").Stats!;
            Assert.That(int.Parse(candidate.Stats!["attack"]) - int.Parse(baseline["attack"]), Is.EqualTo(11));
        }
        if (passive == "changed") Assert.That(candidate.Diagnostics, Does.Contain("gear-growth-deferred-effects-changed"));
        if (passive == "opaque") Assert.That(candidate.Diagnostics, Does.Contain("gear-growth-breakthrough-passive-not-resolved"));
        if (passive == "missing") Assert.That(candidate.Diagnostics, Does.Contain("missing-equipment-passive-tier"));
        Assert.That(snapshot.Items[201].Breakthrough, Is.Zero);
        var invalid = SpecPreview.Compare(t, snapshot, 1, item.Id, equipmentGrowth: new(null, 5, false, []))
            .Rows.Single(row => row.Kind == "equipment_growth");
        Assert.That(invalid.Status, Is.EqualTo("RejectedByCheckedRules"));
        Assert.That(invalid.Growth?.BattleReady, Is.False);
    }

    [Test]
    public void BoundedEquipmentGrowthBatchKeepsOrderAndAssemblesJointLoadout()
    {
        var t = OrdinaryTables(twoPieces: true);
        var snapshot = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11]), Fixture.Item(202, 202, 0, main: [11])]);
        var first = new SpecGrowthEdit(201, new(1, null, false, []));
        var second = new SpecGrowthEdit(202, new(2, null, false, []));
        var bad = new SpecGrowthEdit(202, new(null, 5, false, []));
        var result = SpecPreview.Compare(t, snapshot, 1, growthCandidates:
            [new([first]), new([first, bad]), new([first, second])]);
        var rows = result.GrowthCandidates!;
        Assert.That(rows[0].Growth!.BattleReady, Is.True);
        Assert.That(rows[1].Status, Is.EqualTo("RejectedByCheckedRules"));
        Assert.That(rows[1].Stats, Is.Null);
        Assert.That(rows[2].Growth!.BattleReady, Is.True);
        var directly = Fixture.Account(t, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, xp: 100, main: [11]), Fixture.Item(202, 202, 0, xp: 200, main: [11])]);
        Assert.That(rows[2].Stats, Is.EquivalentTo(BattleStatInput.FromAssembly(
            StatAssembly.Compose(t, directly, 101), true)!.ToDslFields()));
        Assert.That(snapshot.Items.Values.Select(item => item.Experience), Is.All.EqualTo(0));
        Assert.Throws<ArgumentException>(() => SpecPreview.Compare(t, snapshot, 1,
            growthCandidates: [new([first, first])]));
        Assert.Throws<ArgumentException>(() => SpecPreview.Compare(t, snapshot, 1,
            growthCandidates: Enumerable.Repeat(new SpecGrowthCandidate([first]), 33).ToArray()));
    }

    private static StaticData OrdinaryTables(string passive = "known", bool twoPieces = false)
    {
        var files = Fixture.Input();
        files["equipment.json"] = """{"201":{"slot":"weapon","grade":"unique","star":6}}""";
        files["enhance.json"] = """{"reforge":{"countByStar":{"6":6}},""" +
            files["enhance.json"].TrimStart()[1..].Replace("\"weapon|test|5\":[0,100,200]",
                "\"weapon|unique|6\":[0,100,200,300,400,500,600,700,800,900,1000]");
        if (twoPieces)
        {
            files["equipment.json"] = files["equipment.json"][..^1] +
                ""","202":{"slot":"accessory","grade":"unique","star":6}}""";
            files["enhance.json"] = files["enhance.json"].Replace(
                "\"weapon|unique|6\":[0,100,200,300,400,500,600,700,800,900,1000]",
                "\"weapon|unique|6\":[0,100,200,300,400,500,600,700,800,900,1000]," +
                "\"accessory|unique|6\":[0,100,200,300,400,500,600,700,800,900,1000]");
        }
        files["options.json"] = """{"19":{"st":"ST_PIERCE","ap":"add","v":10},"20":{"st":"ST_DEF","ap":"add","v":2},"21":{"st":"ST_HP","ap":"add","v":5},""" +
            files["options.json"].TrimStart()[1..];
        files["stat-keys.json"] = """{"ST_PIERCE":{"add":{"key":"pen","percent":true}},"ST_DEF":{"add":{"key":"def"}},"ST_HP":{"add":{"key":"hp"}},""" +
            files["stat-keys.json"].TrimStart()[1..];
        if (passive == "changed")
            files["equipment-passives.json"] = """{"201":{"statsByTier":[[],[],[],[],[{"st":"ST_KILL_AP","ap":"add","v":3}]]}}""";
        if (passive == "opaque")
            files["multi-tier-passives.json"] = """{"201":{}}""";
        if (passive == "missing")
            files["equipment-passives.json"] = """{"201":{"statsByTier":[[],[],[],[]]}}""";
        return StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
    }
}
