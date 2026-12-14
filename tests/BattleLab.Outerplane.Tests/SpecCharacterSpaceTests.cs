using NUnit.Framework;
namespace BattleLab.Outerplane.Tests;

public sealed class SpecCharacterSpaceTests
{
    [TestCase(0, 100, 0, true)]
    [TestCase(1, 105, 200, false)]
    [TestCase(2, 110, 400, false)]
    [TestCase(3, 120, 700, false)]
    public void ProfilesSeparateTableCapsFromFallback(int rank, int cap, int modifier, bool fallback)
    {
        var tables = Fixture.Tables();
        var profile = SpecCharacterSpace.Describe(tables, 1)!;
        Assert.That(profile.Version, Is.EqualTo(Fixture.Version));
        Assert.That(profile.LevelCaps.Single(x => x.LimitBreak == rank),
            Is.EqualTo(new SpecLevelCap(rank, cap, modifier, fallback)));
        Assert.That(profile.Ranks.Single(x => x.InternalRank == 5),
            Is.EqualTo(new SpecTranscendence(5, 4, 1, 2)));
        Assert.That(profile.Evolutions.Single(x => x.Stage == 7).MinimumEffectiveLevel, Is.EqualTo(105));
        Assert.That(SpecCharacterSpace.Describe(tables, -1), Is.Null);
    }

    [Test]
    public void UnequippedRetainsAccountBonusAndDoesNotMutateInventory()
    {
        var tables = Fixture.Tables();
        var account = Fixture.Account(tables, Fixture.Character(0, 1, 200),
            [Fixture.Item(201, 201, 0, main: [11])]);
        var options = new AssemblyOptions(ArchiveLevel: 1);
        var result = SpecCharacterSpace.ComposeUnequipped(tables, account, 101, options);
        var direct = StatAssembly.Compose(tables,
            account with { Items = new Dictionary<ulong, ItemInstance>() }, 101, options);
        Assert.That(result.Stats, Is.Not.Null.And.EqualTo(direct.Stats));
        Assert.That(result.Archive?.Level, Is.EqualTo(1));
        Assert.That(account.Items.Count, Is.EqualTo(1));
        Assert.That(StatAssembly.Compose(tables, account, 101, options).Stats?.Attack,
            Is.GreaterThan(result.Stats!.Attack));
    }
}
