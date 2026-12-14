using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class SpecSpaceTests
{
    private static CharacterInstance Character() => new(101, 1, null, null, 200, 1, 0,
        new Skills(1, 1, 1, null), null, null);
    private static ItemInstance Item(ulong id = 201) => new(id, 201, ItemKind.Equipment, null,
        0, 0, null, null, null, null, 0, 0, 0, [11], []);
    private static string[] Codes(SpecValidation result) => result.Diagnostics.Select(x => x.Code).ToArray();

    [Test]
    public void CalculableCandidateDoesNotProveReachabilityAndDoesNotChangeAssembly()
    {
        var t = Fixture.Tables();
        var account = Fixture.Account(t, Fixture.Character(0, 1, 200), [Fixture.Item(201, 201, 0, main: [11])]);
        var a = StatAssembly.Compose(t, account, 101);
        var spec = SpecSpace.Validate(t, account.Characters[101], account.Items.Values);
        var b = StatAssembly.Compose(t, account, 101);
        Assert.That(a.Stats, Is.Not.Null);
        Assert.That(b.Stats, Is.EqualTo(a.Stats));
        Assert.That(spec.Version, Is.EqualTo(Fixture.Version));
        Assert.That(spec.Feasibility, Is.EqualTo(SpecFeasibility.Undetermined));
        Assert.That(Codes(spec), Is.EqualTo(new[] { "spec-acquisition-and-growth-not-proven" }));
    }

    [TestCase(100, SpecFeasibility.Undetermined)]
    [TestCase(101, SpecFeasibility.RejectedByCheckedRules)]
    public void EffectiveLevelChecksTheSameCapAsAssembly(int level, SpecFeasibility expected) =>
        Assert.That(SpecSpace.Validate(Fixture.Tables(), Character(), [], new(level, "synthetic")).Feasibility, Is.EqualTo(expected));

    [Test]
    public void InvalidShapeAndUnmappedDataStaySeparate()
    {
        var spec = SpecSpace.Validate(Fixture.Tables(), Character(),
        [
            Item() with { SingularityLevel = 1, SubOptions = [new(12, 0, 1)] },
            Item() with { MainOptions = [999] }
        ]);
        Assert.That(spec.Feasibility, Is.EqualTo(SpecFeasibility.RejectedByCheckedRules));
        Assert.That(Codes(spec), Does.Contain("spec-repeated-item-instance")
            .And.Contain("spec-repeated-equipment-slot").And.Contain("spec-inactive-singularity-level")
            .And.Contain("spec-invalid-option-ticks"));
        Assert.That(spec.Diagnostics.Single(x => x.Code == "spec-unmapped-main-option").Impact, Is.EqualTo(Impact.Incomplete));
    }

    [Test]
    public void ReforgePolicyIsOptInAndDoesNotCountGemRecordsAsAffixes()
    {
        var gear = Item() with { SubOptions = [new(11, 0, 0), new(12, 0, 0), new(12, 0, 0),
            new(13, null, null), new(13, null, null)] };
        var t = Fixture.Tables();
        Assert.That(SpecSpace.Validate(t, Character(), [gear]).Feasibility,
            Is.EqualTo(SpecFeasibility.Undetermined));
        var policy = new Dictionary<ulong, SpecGearRules> { [gear.Id] = SpecGearRules.OrdinaryReforge2026 };
        var spec = SpecSpace.Validate(t, Character(), [gear], gearRules: policy);
        Assert.That(Codes(spec), Does.Contain("spec-ordinary-sub-stat-matches-main")
            .And.Contain("spec-duplicate-ordinary-sub-stat").And.Not.Contain("spec-too-many-ordinary-sub-stats"));
    }
    [TestCase(5, SpecFeasibility.Undetermined)]
    [TestCase(6, SpecFeasibility.RejectedByCheckedRules)]
    public void DocumentedPlus15BoundaryDoesNotFillMissingTables(int level, SpecFeasibility expected)
    {
        var gear = Item() with { SingularityStep = 1, SingularityLevel = level };
        var result = SpecSpace.Validate(Fixture.Tables(), Character(), [gear],
            gearRules: new Dictionary<ulong, SpecGearRules> { [gear.Id] = SpecGearRules.OrdinaryReforge2026 });
        Assert.That(result.Feasibility, Is.EqualTo(expected));
        Assert.That(Codes(result), Does.Contain("spec-singularity-level-not-in-table"),
            "the synthetic fixture only supplies three growth rows");
    }
    [TestCase(5, SpecFeasibility.Undetermined)]
    [TestCase(6, SpecFeasibility.RejectedByCheckedRules)]
    public void RawLevelStartsAtZeroForAnOrdinarySubStat(int raw, SpecFeasibility expected)
    {
        var gear = Item() with { SubOptions = [new(12, raw, 0)] };
        var result = SpecSpace.Validate(Fixture.Tables(), Character(), [gear],
            gearRules: new Dictionary<ulong, SpecGearRules> { [gear.Id] = SpecGearRules.OrdinaryReforge2026 });
        Assert.That(result.Feasibility, Is.EqualTo(expected));
    }
}
