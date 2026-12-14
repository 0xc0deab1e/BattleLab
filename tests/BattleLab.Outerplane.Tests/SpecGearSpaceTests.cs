using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class SpecGearSpaceTests
{
    private static SpecAffixLine[] Lines(params int[] values) => values.Select(v => new SpecAffixLine(v, v)).ToArray();

    [TestCase(SpecOrigin.OrdinaryDrop, 4, 3, 3, 3, SpecConstraintStatus.ConformsToCheckedRules)]
    [TestCase(SpecOrigin.PrecisionCraft, 4, 4, 3, 2, SpecConstraintStatus.ViolatesCheckedRules)]
    [TestCase(SpecOrigin.LegendaryTransistoneAll, 4, 4, 3, 3, SpecConstraintStatus.ViolatesCheckedRules)]
    [TestCase(SpecOrigin.DimensionalSupplyPickupBest, 4, 4, 3, 2, SpecConstraintStatus.ConformsToCheckedRules)]
    [TestCase(SpecOrigin.DimensionalSupplyPickupBest, 4, 4, 3, 3, SpecConstraintStatus.ViolatesCheckedRules)]
    [TestCase(SpecOrigin.June2026IrregularAccessoryReward, 4, 4, 3, 3, SpecConstraintStatus.ConformsToCheckedRules)]
    [TestCase(SpecOrigin.Unspecified, 4, 4, 4, 3, SpecConstraintStatus.Undetermined)]
    public void RoutesDoNotImplyAGlobalMaximum(SpecOrigin route, int a, int b, int c, int d, SpecConstraintStatus status) =>
        Assert.That(SpecGearSpace.Check(route, Lines(a,b,c,d), 6).Status, Is.EqualTo(status));

    [Test]
    public void SharedBudgetRejectsSimultaneousMaximaButReferenceEnumerationIsCompleteWithinItsScope()
    {
        int[] initial = [4, 3, 3, 3];
        var cap = initial.Select(r => new SpecAffixLine(r, 6)).ToArray();
        Assert.That(SpecGearSpace.Check(SpecOrigin.OrdinaryDrop, cap, 9).Status,
            Is.EqualTo(SpecConstraintStatus.ViolatesCheckedRules)); // 2+3+3+3 = 11
        var enumeration = SpecGearSpace.EnumerateFinals(SpecOrigin.OrdinaryDrop, initial, 2);
        var rows = enumeration.ToArray();
        Assert.That(rows, Has.Length.EqualTo(15)); // 1 empty + 4 single + 10 multisets of two
        Assert.That(rows.All(r => SpecGearSpace.Check(SpecOrigin.OrdinaryDrop, r, 2).Status ==
            SpecConstraintStatus.ConformsToCheckedRules), Is.True);
        Assert.That(enumeration.Count(), Is.EqualTo(rows.Length));
        Assert.That(SpecGearSpace.Check(SpecOrigin.OrdinaryDrop, Lines(4,3,3,3), null).Status,
            Is.EqualTo(SpecConstraintStatus.Undetermined));
    }

    [Test]
    public void TransistoneRetainsIncrementsButDoesNotInventOverflowBehavior()
    {
        SpecAffixLine[] before = [new(3,5),new(3,3),new(3,3),new(3,3)];
        SpecAffixLine[] after = [new(4,6),new(3,3),new(3,3),new(3,3)];
        Assert.That(SpecGearSpace.CheckTransistone(before, after, 6, 0).Status,
            Is.EqualTo(SpecConstraintStatus.ConformsToCheckedRules));
        Assert.That(SpecGearSpace.CheckTransistone(before, after, 6, 1).Status,
            Is.EqualTo(SpecConstraintStatus.ViolatesCheckedRules));
        before[0] = new(3,6);
        Assert.That(SpecGearSpace.CheckTransistone(before, after, 6, 0).Status,
            Is.EqualTo(SpecConstraintStatus.Undetermined));
        Assert.That(SpecGearSpace.CheckTransistone(Lines(4,4,3,3), Lines(4,4,3,3), 6, 0).Status,
            Is.EqualTo(SpecConstraintStatus.Undetermined), "reroll of the existing special rank4 is not known");
        Assert.That(SpecGearSpace.CheckTransistone(Lines(4,4,3,3), Lines(4,4,2,3), 6, 2).Status,
            Is.EqualTo(SpecConstraintStatus.ConformsToCheckedRules), "unchanged reward exceptions remain");
    }

    [Test]
    public void OptionalDerivedBudgetsAreNotInventedForOldTables()
    {
        Assert.That(SpecGearSpace.Describe(Fixture.Tables(), 201)?.BaseReforgeBudget, Is.Null);
        var data = Fixture.Input();
        data["enhance.json"] = """{"reforge":{"maxTicksPerSub":6,"countByStar":{"5":5},"ascendedBonus":3},""" +
            data["enhance.json"].TrimStart()[1..];
        var t = StaticImport.Read(data.GetValueOrDefault, Fixture.Version).Value!;
        var profile = SpecGearSpace.Describe(t, 201)!;
        Assert.That(profile.BaseReforgeBudget, Is.EqualTo(5));
        Assert.That(profile.ActivationReforgeBonus, Is.Null, "synthetic 5-star is not a qualified ascension candidate");
        Assert.That(SpecGearSpace.DescribeOption(t,11)?.IsRate, Is.False);
        Assert.That(SpecGearSpace.DescribeOption(t,15)?.Deferred, Is.True);
        Assert.That(SpecGearSpace.ProjectMain(t,201,11,0,0)?.PerSegmentRaw, Is.EqualTo(40));
        Assert.That(SpecGearSpace.ProjectMain(t,201,11,3,0), Is.Null);
    }
    [Test]
    public void GemSlotsUseOnlyDeclaredSlotAndEnhancementRows()
    {
        var files = Fixture.Input();
        files["enhance.json"] = """{"gemSlots":{"baseByGrade":{"test":2},"unlocks":{"exclusive":[{"enhanceLevel":1,"slots":1}]}},""" +
            files["enhance.json"].TrimStart()[1..];
        var tables = StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
        Assert.That(SpecGearSpace.GemSlotsAt(tables, 206, 0), Is.EqualTo(2));
        Assert.That(SpecGearSpace.GemSlotsAt(tables, 206, 1), Is.EqualTo(3));
        Assert.That(SpecGearSpace.GemSlotsAt(tables, 201, 1), Is.Null);
    }
    [Test]
    public void ActivationIncludesItsRawMultiplierBeforeAnyAdditionalLevels()
    {
        var files = Fixture.Input();
        files["equipment.json"] = """{"201":{"slot":"weapon","grade":"unique","star":6}}""";
        files["enhance.json"] = files["enhance.json"].Replace(
            "\"weapon|test|5\":[0,100,200]", "\"weapon|unique|6\":[0,100,200,300,400,500,600,700,800,900,1000]");
        var tables = StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
        var normal = SpecGearSpace.ProjectMain(tables, 201, 11, 10, 0);
        var activated = SpecGearSpace.ProjectMain(tables, 201, 11, 10, 0, singularitySteps: 0);
        Assert.That(normal?.PerSegmentRaw, Is.EqualTo(200));
        Assert.That(activated?.PerSegmentRaw, Is.EqualTo(206));
        Assert.That(SpecGearSpace.ProjectMain(tables, 201, 11, 9, 0, singularitySteps: 0), Is.Null);
    }
}
