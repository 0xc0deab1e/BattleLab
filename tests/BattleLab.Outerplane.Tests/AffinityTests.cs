using System.Text.Json;
using System.Text.Json.Nodes;
using BattleLab.Outerplane;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

[TestFixture]
public sealed class AffinityTests
{
    private static StaticData Tables(string resource, bool includeRewards = true, int? gift = 200, string axis = "atk", int amount = 60)
    {
        var input = Fixture.Input();
        var version = new TableVersion(2, resource, "synthetic-affinity");
        input["version.json"] = JsonSerializer.Serialize(new { schema = 2, resVersion = resource, hash = version.Hash });
        // Synthetic, strictly increasing cumulative XP curve. Level 20 = 1900.
        input["trust-character.json"] = JsonSerializer.Serialize(Enumerable.Range(0, 101).Select(i => Math.Max(0, i - 1) * 100));
        var characters = JsonNode.Parse(input["characters.json"])!;
        var rewards = JsonSerializer.Serialize(new { stat = axis,
            steps = new[] { 20, 40, 60, 80, 100 }.Select(level => new[] { level, amount }) });
        characters["1"]!["ingredients"]!["classPassive"] = JsonNode.Parse("""{"defPct":30}""");
        characters["1"]!["ingredients"]!["base"]!["def"] = JsonNode.Parse("""{"min":100,"max":100}""");
        input["codex-curve.json"] = """[{},{"atkPct":10,"defPct":50,"hpPct":100},{"atkPct":18}]""";
        if (includeRewards)
            characters["1"]!["trust"] = JsonNode.Parse(rewards);
        if (resource == "1.11.903")
            characters["2"]!["trust"] = JsonNode.Parse(rewards);
        if (gift is { } n) characters["1"]!["giftInfusion"] = n;
        input["characters.json"] = characters.ToJsonString();
        return StaticImport.Read(input.GetValueOrDefault, version).Value!;
    }

    private static AssemblyResult Compose(StaticData tables, int? xp, int? reset = 0)
    {
        var account = Fixture.Account(tables, Fixture.Character(0, 1, 200));
        var original = account.Characters[101];
        return StatAssembly.Compose(tables, account with { Characters = new Dictionary<ulong, CharacterInstance> {
            [101] = original with { TrustExperience = xp, TrustResetLevel = reset, Skills = new(1,1,1,1) }
        } }, 101, new AssemblyOptions(1, null, null), true);
    }

    [TestCase(1899, 19, 0)]
    [TestCase(1900, 20, 60)]
    [TestCase(3900, 40, 120)]
    [TestCase(9900, 100, 300)]
    [TestCase(999999, 100, 300)]
    public void ResolveCompactRewardsWithoutApplyingToModeIndependentStats(int xp, int level, int flat)
    {
        var tables = Tables("1.11.903");
        var baseline = Compose(tables, 0);
        var result = Compose(tables, xp);
        Assert.That(result.Affinity!.Level, Is.EqualTo(level));
        Assert.That(result.Affinity.Flat, Is.EqualTo(flat));
        Assert.That(result.Affinity.Stat, Is.EqualTo("atk"));
        Assert.That(result.Affinity.DailyGiftInfusionPermille, Is.EqualTo(200));
        Assert.That(result.Stats, Is.EqualTo(baseline.Stats));
        Assert.That(result.DisplayPower!.Value, Is.EqualTo(baseline.DisplayPower!.Value));
        Assert.That(result.DisplayPower.Omissions, Does.Not.Contain("affinity-display-layer-unverified"));
        Assert.That(result.DeferredEffectsFor(false).Select(x => x.Key), Does.Not.Contain("trust-combat-effects"));
        Assert.That(BattleStatInput.FromAssembly(result, true)!.AffinityAttackDelta, Is.EqualTo(flat));
        Assert.That(result.DeferredEffectsFor(false).Select(x => x.Key), Does.Contain("daily-gift-activation-unverified"));
        Assert.That(result.DeferredEffectsFor(true).Select(x => x.Key), Does.Not.Contain("trust-combat-effects"));
        Assert.That(result.DeferredEffectsFor(true).Select(x => x.Key), Does.Not.Contain("daily-gift-activation-unverified"));
    }

    [TestCase("def", 1899, 0)]
    [TestCase("def", 1900, 260)]
    [TestCase("def", 9900, 1300)]
    [TestCase("hp", 1899, 0)]
    [TestCase("hp", 1900, 200)]
    [TestCase("hp", 9900, 1000)]
    public void ComposeRewardBeforePremiumRateAndArchive(string axis, int xp, int expected)
    {
        var tables = Tables("1.11.903", gift: 400, axis: axis, amount: 200);
        var initial = Compose(tables, 0);
        var result = Compose(tables, xp);
        var battle = BattleStatInput.FromAssembly(result, true)!;
        Assert.That(result.Stats, Is.EqualTo(initial.Stats));
        Assert.That(result.DisplayPower!.Value, Is.EqualTo(initial.DisplayPower!.Value));
        Assert.That(battle.Defense, Is.EqualTo(180));
        Assert.That(battle.AffinityDefenseDelta, Is.EqualTo(axis == "def" ? expected : 0));
        Assert.That(battle.AffinityHpDelta, Is.EqualTo(axis == "hp" ? expected : 0));
        Assert.That(battle.DailyGiftEligibilityPermille, Is.EqualTo(400));
        Assert.That(BattleStatInput.FromDisplayAssembly(result)!.ToDslFields(), Does.Not.ContainKey("daily_gift_eligible"));
        Assert.That(result.CombatDeferredEffects(false, false, true).Select(x => x.Key),
            Does.Not.Contain("daily-gift-activation-unverified"));
    }

    [Test]
    public void OldKitMissingMappingResetAndFutureVersionRemainDistinct()
    {
        var old = Compose(Tables("1.11.802", false, null), 3900);
        Assert.That(old.Affinity!.Status, Is.EqualTo("unresolved"));
        Assert.That(old.Affinity.Flat, Is.Null);
        Assert.That(old.DeferredEffectsFor(false).Select(x => x.Key), Does.Contain("trust-combat-effects"));
        Assert.That(old.DeferredEffectsFor(true).Select(x => x.Key), Does.Not.Contain("trust-combat-effects"));
        var reset = Compose(Tables("1.11.903"), 3900, 1);
        Assert.That(reset.Affinity!.Status, Is.EqualTo("unresolved"));
        Assert.That(reset.Affinity.Level, Is.Null);
        var absent = Compose(Tables("1.11.903", false, null), 3900);
        Assert.That(absent.Affinity!.Status, Is.EqualTo("no-reward-in-source"));
        Assert.That(absent.DeferredEffectsFor(false).Select(x => x.Key), Does.Not.Contain("trust-combat-effects"));
        var future = Compose(Tables("1.11.999", false, null), 3900);
        Assert.That(future.DeferredEffectsFor(true).Select(x => x.Key), Does.Contain("trust-combat-effects"));
        Assert.That(future.DisplayPower!.Omissions, Does.Contain("affinity-display-layer-unverified"));
    }

    [Test]
    public void PvpFilterPreservesUnrelatedDeferredEffects()
    {
        var result = Compose(Tables("1.11.903"), 3900);
        var extra = result with { DeferredEffects = [..result.DeferredEffects, new("fixture", "equipment-passive/767")] };
        Assert.That(extra.DeferredEffectsFor(true).Select(x => x.Key), Is.EquivalentTo(new[] { "equipment-passive/767" }));
    }

    [Test]
    public void MalformedCompactTrustIsNotSilentlyAccepted()
    {
        var input = Fixture.Input();
        var characters = JsonNode.Parse(input["characters.json"])!;
        characters["1"]!["trust"] = JsonNode.Parse("""{"stat":"atk","steps":[[20,60],[20,60]]}""");
        input["characters.json"] = characters.ToJsonString();
        var loaded = StaticImport.Read(input.GetValueOrDefault, Fixture.Version);
        Assert.That(loaded.Value, Is.Null);
        Assert.That(loaded.Diagnostics.Select(d=>d.Code), Does.Contain("invalid-affinity-rewards"));
    }
}
