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

    private static StaticData OrdinaryTables()
    {
        var files = Fixture.Input();
        files["equipment.json"] = """{"201":{"slot":"weapon","grade":"unique","star":6}}""";
        files["enhance.json"] = """{"reforge":{"countByStar":{"6":6}},""" +
            files["enhance.json"].TrimStart()[1..].Replace("\"weapon|test|5\":[0,100,200]",
                "\"weapon|unique|6\":[0,100,200,300,400,500,600,700,800,900,1000]");
        files["options.json"] = """{"19":{"st":"ST_PIERCE","ap":"add","v":10},""" +
            files["options.json"].TrimStart()[1..];
        files["stat-keys.json"] = """{"ST_PIERCE":{"add":{"key":"pen","percent":true}},""" +
            files["stat-keys.json"].TrimStart()[1..];
        return StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
    }
}
