using System.Text.Json.Nodes;
using BattleLab.Outerplane;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

[TestFixture]
public sealed class BattlePowerTests
{
    private static readonly StatSheet Small = new(101, 11, 501, 101, 10, 10, 50, 50, 1500, 0, 0, 0, 0);
    private static readonly Progress BaseProgress = new(2, 2, 100, 0, 1, 1, 0);
    private static readonly Skills BaseSkills = new(1, 1, 1, 1);

    [TestCase(1500, 1200)]
    [TestCase(2000, 1223)]
    [TestCase(2001, 1245)]
    [TestCase(4499, 1335)]
    [TestCase(4500, 1335)]
    [TestCase(5000, 1335)]
    public void MatchesIndependentFormulaWitnessAtKneeAndCap(int criticalDamage, int expected)
    {
        // Synthetic inputs, expected output from executing pinned Gear Solver cp.ts.
        Assert.That(BattlePower.Calculate(Small with { CriticalDamagePermille = criticalDamage },
            BaseProgress, BaseSkills, false), Is.EqualTo(expected));
    }

    [Test]
    public void IncludesRatingsAndKnownBonusesInApplicationOrder()
    {
        var sheet = new StatSheet(2845, 1730, 15980, 243, 97, 112, 1412, 1412, 2052, 316, 172, 121, 90);
        var progress = BaseProgress with { DisplayStars = 6, PlusSteps = 2 };
        Assert.That(BattlePower.Calculate(sheet, progress, new(5, 4, 5, 3), true, new(10, 5), new(8, 6)),
            Is.EqualTo(67636));
        Assert.That(BattlePower.Calculate(Small, BaseProgress, BaseSkills with { First = 2 }, false),
            Is.EqualTo(1300));
        Assert.Throws<ArgumentException>(() => BattlePower.Calculate(Small, BaseProgress, BaseSkills with { ChainPassive = null }, false));
    }

    [Test]
    public void Float32OrderAffectsIntegerDisplay()
    {
        var witness = new StatSheet(371, 1585, 20010, 203, 103, 60, 753, 753, 2211, 132, 72, 71, 88);
        // Float64 evaluation of the mathematical expression returns 32264.
        Assert.That(BattlePower.Calculate(witness, BaseProgress, BaseSkills, false), Is.EqualTo(32263));
    }

    [Test]
    public void PartialInputsStayDistinctFromKnownBaselineAndSumConservatively()
    {
        var tables = Fixture.Tables();
        var raw = Fixture.Account(tables, Fixture.Character(0, 1, 200));
        Assert.That(StatAssembly.Compose(tables, raw, 101).DisplayPower, Is.Null);
        var complete = raw with { Characters = new Dictionary<ulong, CharacterInstance>
            { [101] = raw.Characters[101] with { Skills = BaseSkills } } };
        var assembled = StatAssembly.Compose(tables, complete, 101, null, true);
        var partial = StatAssembly.Compose(tables, raw, 101, null, true);
        Assert.That(assembled.DisplayPower!.IsComplete, Is.True);
        Assert.That(assembled.DisplayPower.Value, Is.EqualTo(1200));
        Assert.That(partial.DisplayPower!.IsComplete, Is.False);
        Assert.That(partial.DisplayPower.Omissions, Is.EquivalentTo(new[] { "skill-chain-passive" }));
        Assert.That(partial.DisplayPower.Value, Is.EqualTo(assembled.DisplayPower.Value));
        Assert.That(BattlePower.SumParty([assembled.DisplayPower, partial.DisplayPower]), Is.EqualTo(new PartyPowerEstimate(2400, false)));
        Assert.That(BattlePower.SumParty([assembled.DisplayPower, null]), Is.Null);
        Assert.That(BattlePower.SumParty([]), Is.Null);
    }

    [Test]
    public void AffinitySensitivityIsOptInSingleRowAndPostSheet()
    {
        var input = Fixture.Input();
        input["trust-buffs.json"] = """
            [{"stat":"ST_ATK","apply":"OAT_ADD","value":60},
             {"stat":"ST_ATK","apply":"OAT_ADD","value":60},
             {"stat":"ST_DEF","apply":"OAT_ADD","value":40},
             {"stat":"ST_HP","apply":"OAT_ADD","value":300},
             {"stat":"ST_ATK","apply":"OAT_RATE","value":27},
             {"stat":"ST_SPEED","apply":"OAT_ADD","value":5}]
            """;
        var tables = StaticImport.Read(input.GetValueOrDefault, Fixture.Version).Value!;
        var raw = Fixture.Account(tables, Fixture.Character(0, 1, 200));
        var defaultPower = StatAssembly.Compose(tables, raw, 101, null, true);
        Assert.That(defaultPower.DisplayPower!.AffinityHypotheses, Is.Empty);
        var preview = StatAssembly.Compose(tables, raw, 101, null, true, true);
        Assert.That(preview.Stats, Is.EqualTo(defaultPower.Stats));
        Assert.That(preview.DisplayPower!.Value, Is.EqualTo(defaultPower.DisplayPower.Value));
        Assert.That(preview.DisplayPower.Omissions, Is.EqualTo(defaultPower.DisplayPower.Omissions));
        Assert.That(preview.DisplayPower.AffinityHypotheses, Is.EquivalentTo(new AffinityPowerHypothesis[] {
            new("ST_ATK", 60, 1248), new("ST_DEF", 40, 1249), new("ST_HP", 300, 1563)
        }));
    }

    [Test]
    public void MissingGeasIsPartialWhileKnownEmptyAndRankedGeasAreDistinct()
    {
        var input = Fixture.Input();
        var characters = JsonNode.Parse(input["characters.json"])!;
        characters["1"]!["ingredients"]!["geasByNode"] = JsonNode.Parse("""
            {"9":{"source":"stat","levels":{"1":{"atk":20,"spd":3},"2":{"atk":35,"spd":5}}}}
            """);
        input["characters.json"] = characters.ToJsonString();
        var tables = StaticImport.Read(input.GetValueOrDefault, Fixture.Version).Value!;
        var account = Fixture.Account(tables, Fixture.Character(0, 1, 200));
        account = account with { Characters = new Dictionary<ulong, CharacterInstance>
            { [101] = account.Characters[101] with { Skills = BaseSkills } } };
        var empty = StatAssembly.Compose(tables, account, 101, null, true);
        var excluded = StatAssembly.Compose(tables, account with { GiftLevels = null }, 101, null, true);
        var first = StatAssembly.Compose(tables, account with { GiftLevels = new Dictionary<int, int> { [9] = 1 } }, 101, null, true);
        var second = StatAssembly.Compose(tables, account with { GiftLevels = new Dictionary<int, int> { [9] = 2 } }, 101, null, true);
        Assert.That(empty.IsComplete, Is.True);
        Assert.That(excluded.IsComplete, Is.False);
        Assert.That(excluded.Diagnostics.Any(x => x.Code == "geas-levels-unverified"), Is.True);
        Assert.That(excluded.Stats, Is.EqualTo(empty.Stats));
        Assert.That(excluded.DisplayPower!.IsComplete, Is.False);
        Assert.That((first.Stats!.Attack, first.Stats.Speed), Is.EqualTo((121, 104)));
        Assert.That((second.Stats!.Attack, second.Stats.Speed), Is.EqualTo((136, 106)));
        Assert.That((first.DisplayPower!.Value, second.DisplayPower!.Value), Is.EqualTo((1218, 1231)));
    }
}
