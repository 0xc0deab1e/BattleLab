using System.Text.Json;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class LocalInputTests
{
    [Test]
    public void SuppliedAnchorsAndAccount()
    {
        var root = Environment.GetEnvironmentVariable("BATTLELAB_IMPORT_KIT");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("Set BATTLELAB_IMPORT_KIT to the local input directory.");
        string Read(string folder, string name) => File.ReadAllText(Path.Combine(root!, folder, name + ".json"));
        using var manifest = JsonDocument.Parse(Read("reference", "static-manifest"));
        var version = manifest.RootElement.GetProperty("expectedVersion");
        var imported = StaticImport.Read(name =>
        {
            var path = Path.Combine(root!, "static", name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }, new(version.GetProperty("schema").GetInt32(), version.GetProperty("resVersion").GetString()!,
            version.GetProperty("hash").GetString()!));
        Assert.That(imported.Value, Is.Not.Null, string.Join("\n", imported.Diagnostics.Take(25)));
        var tables = imported.Value!;
        var eva = Fixture.Account(tables, new
        {
            CharID = 2000084, CharUID = 101, FusionCharID = 0, FusionLevel = 0, Exp = 1996632,
            TransStar = 3, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1
        });
        var evaBaseline = StatAssembly.Compose(tables, eva, 101).Stats!;
        Assert.That((evaBaseline.Attack, evaBaseline.Defense, evaBaseline.MaxHp, evaBaseline.Speed,
            evaBaseline.Effectiveness, evaBaseline.Resistance), Is.EqualTo((788, 589, 4329, 100, 60, 150)));
        using var anchorsDoc = JsonDocument.Parse(Read("reference", "source-anchors"));
        var anchors = anchorsDoc.RootElement;
        using var characters = JsonDocument.Parse(Read("static", "characters"));
        foreach (var character in anchors.GetProperty("characters").EnumerateObject())
        {
            Assert.That(tables.FindCharacter(int.Parse(character.Name))?.BirthStars, Is.EqualTo(character.Value.GetProperty("star").GetInt32()));
            var baseline = characters.RootElement.GetProperty(character.Name).GetProperty("ingredients").GetProperty("base");
            MatchFields(character.Value.GetProperty("base"), baseline);
        }
        using var xp = JsonDocument.Parse(Read("static", "exp-character"));
        var curve = xp.RootElement.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        foreach (var row in anchors.GetProperty("expAnchors").EnumerateObject())
        {
            int level = int.Parse(row.Name);
            Assert.That(StatMath.LevelAt(row.Value.GetInt32(), curve), Is.EqualTo(level));
            Assert.That(StatMath.LevelAt(row.Value.GetInt32() - 1, curve), Is.EqualTo(level - 1));
        }
        using var progression = JsonDocument.Parse(Read("static", "progression"));
        MatchFields(anchors.GetProperty("evoUnlockLevel"), progression.RootElement.GetProperty("evoUnlockLevel"));
        using var caps = JsonDocument.Parse(Read("static", "char-level-max"));
        foreach (var row in anchors.GetProperty("levelMaxSteps").EnumerateObject())
        {
            var cap = caps.RootElement.GetProperty("3|" + row.Name);
            Assert.That(cap.GetProperty("maxLevel").GetInt32(), Is.EqualTo(row.Value.GetProperty("maxLevel").GetInt32()));
            Assert.That(cap.GetProperty("statModifierAfter100").GetInt32(), Is.EqualTo(row.Value.GetProperty("modifierPermille").GetInt32()));
        }
        using var enhance = JsonDocument.Parse(Read("static", "enhance"));
        MatchFields(anchors.GetProperty("enhance"), enhance.RootElement);
        using var archive = JsonDocument.Parse(Read("static", "archive-bonus"));
        Assert.That(archive.RootElement.EnumerateArray().Select(x => x.GetProperty("requiredCount").GetInt32()),
            Is.EqualTo(anchors.GetProperty("archiveThresholds").EnumerateArray().Select(x => x.GetInt32())));
        using var options = JsonDocument.Parse(Read("static", "options"));
        using var gems = JsonDocument.Parse(Read("static", "gems"));
        foreach (var row in anchors.GetProperty("options").EnumerateObject())
            MatchFields(row.Value, ResolveOption(row.Name));
        using var cases = JsonDocument.Parse(Read("reference", "calculation-cases"));
        foreach (var row in cases.RootElement.GetProperty("baseInterpolation").EnumerateArray())
        {
            var baseline = characters.RootElement.GetProperty(row.GetProperty("charId").GetInt32().ToString())
                .GetProperty("ingredients").GetProperty("base");
            foreach (var axis in row.GetProperty("expectedBaseOnly").EnumerateObject())
            {
                var range = baseline.GetProperty(axis.Name);
                Assert.That(StatMath.Interpolate(range.GetProperty("min").GetInt32(), range.GetProperty("max").GetInt32(),
                    row.GetProperty("level").GetInt32(), row.GetProperty("modifierPermille").GetInt32()), Is.EqualTo(axis.Value.GetInt32()));
            }
        }
        foreach (var row in cases.RootElement.GetProperty("compound").EnumerateArray())
        {
            var input = row.GetProperty("input");
            decimal At(string name) => input.GetProperty(name).GetDecimal();
            var axis = new StatAxis(At("base"), At("evo"), At("awakFlat"), At("awakRatePM"), At("transRatePM"),
                At("gearRatePM"), At("gearFlat"), At("buffFlat"), At("buffRatePM"), At("archiveRatePM"));
            Assert.That(StatMath.Compose(axis), Is.EqualTo(row.GetProperty("expected").GetInt32()));
        }
        foreach (var row in cases.RootElement.GetProperty("options").EnumerateArray())
        {
            var id = row.GetProperty("optionId").GetInt32().ToString();
            var unit = ResolveOption(id).GetProperty("v").GetDecimal();
            if (row.TryGetProperty("baseLevel", out var level))
            {
                var value = StatMath.SubOption(unit, row.GetProperty("level").GetInt32(), level.GetInt32())!.Value;
                if (row.TryGetProperty("expectedReforgeTicks", out var reforge))
                    Assert.That(value.ReforgeTicks, Is.EqualTo(reforge.GetInt32()));
                if (row.TryGetProperty("expectedValue", out var expected)) Assert.That(value.Value, Is.EqualTo(expected.GetDecimal()));
                else Assert.That(value.Value / 10, Is.EqualTo(row.GetProperty("expectedDisplayPercent").GetDecimal()));
            }
            else
            {
                Assert.That(gems.RootElement.TryGetProperty(id, out _), Is.True);
                Assert.That(unit / 10, Is.EqualTo(row.GetProperty("expectedDisplayPercent").GetDecimal()));
            }
        }
        var account = AccountImport.Read(new(Read("account", "user_character"), Read("account", "user_item"),
            Read("account", "user_gift"), Read("account", "user_archive"), Read("account", "synchro_info")), tables).Value!;
        Assert.That((account.CharacterRows, account.ItemRows, account.EquippedRows), Is.EqualTo((78, 1389, 156)));
        Assert.That(account.Characters.Count, Is.EqualTo(account.CharacterRows));
        Assert.That(account.Items.Count, Is.EqualTo(account.ItemRows));
        Assert.That(account.GiftLevels?.Count, Is.EqualTo(62));
        Assert.That(account.Synchro?.Count, Is.EqualTo(5));
        Assert.That(account.Archive?.CharacterRewards.Count, Is.EqualTo(73));
        Assert.That(account.Archive?.CharacterCompletionCount, Is.EqualTo(176));
        var stats = account.Characters.Keys.Select(id => StatAssembly.Compose(tables, account, id)).ToArray();
        TestContext.Progress.WriteLine($"Characters={account.Characters.Count}, items={account.Items.Count}, equipment={account.Items.Values.Count(x => x.Kind == ItemKind.Equipment)}, materials={account.Items.Values.Count(x => x.Kind == ItemKind.Material)}, equipped={account.EquippedRows}, fused={account.Characters.Values.Count(x => x.FusionDefinitionId.HasValue)}");
        TestContext.Progress.WriteLine($"Stats produced={stats.Count(x => x.Stats is not null)}, complete={stats.Count(x => x.IsComplete)}");
        TestContext.Progress.WriteLine("Account: " + Counts(account.Diagnostics));
        TestContext.Progress.WriteLine("Assembly: " + Counts(stats.SelectMany(x => x.Diagnostics)));
        TestContext.Progress.WriteLine("Deferred: " + string.Join(", ", stats.SelectMany(x => x.DeferredEffects)
            .GroupBy(x => x.Key).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Count()}")));
        Assert.That(account.Diagnostics.Where(x => x.Code.Contains("definition") || x.Code == "missing-equipped-owner"), Is.Empty);
        Assert.That(stats.All(x => x.Stats is { MaxHp: > 0, Speed: > 0 }), Is.True);
        Assert.That(stats.Select(x => x.Archive).Distinct(),
            Is.EqualTo(new[] { new ArchiveBonus(176, 8, 70, 70, 70) }));
        Assert.That(stats.Count(x => x.IsComplete), Is.EqualTo(73));
        Assert.That(stats.SelectMany(x => x.Diagnostics).Select(d => d.Code),
            Is.EqualTo(Enumerable.Repeat("effective-level-unverified", 5)));
        if (Environment.GetEnvironmentVariable("BATTLELAB_IMPORT_REPORT") is { Length: > 0 } reportPath)
        {
            var report = stats.Select((x, index) => new
            {
                RosterPosition = index + 1,
                x.DefinitionId, x.Progress, x.Stats, x.Archive, x.Evidence, x.IsComplete, x.Assumptions,
                Diagnostics = x.Diagnostics.Select(d => new { d.Code, d.Impact }),
                DeferredEffects = x.DeferredEffects.Select(d => new { d.Key, d.Amount })
            });
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }

        JsonElement ResolveOption(string id) => options.RootElement.TryGetProperty(id, out var option) ? option : gems.RootElement.GetProperty(id);
    }

    private static string Counts(IEnumerable<Diagnostic> diagnostics) => string.Join(", ", diagnostics.GroupBy(x => x.Code)
        .OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Count()}"));

    private static void MatchFields(JsonElement expected, JsonElement actual)
    {
        foreach (var field in expected.EnumerateObject())
        {
            var supplied = actual.GetProperty(field.Name);
            if (field.Value.ValueKind == JsonValueKind.Object) MatchFields(field.Value, supplied);
            else Assert.That(JsonElement.DeepEquals(supplied, field.Value), Is.True, field.Name);
        }
    }
}
