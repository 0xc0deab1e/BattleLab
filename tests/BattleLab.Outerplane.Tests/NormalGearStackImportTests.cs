using System.Text.Json;
using System.Text.Json.Nodes;
using BattleLab.Runtime;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class NormalGearStackImportTests
{
    [Test]
    public void NormalEquipmentRegistryHasUniqueEffectValuesAndDefinitionIds()
    {
        var effects = Enum.GetValues<NormalEquipmentEffect>();
        Assert.That(effects.Distinct().Count(), Is.EqualTo(effects.Length));
        var ids = NormalEquipmentPassives.Definitions.SelectMany(row => row.DefinitionIds).ToArray();
        Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Length));
    }

    private static JsonElement Send(JsonNode request)
    {
        using var response = JsonDocument.Parse(new RuntimeSession().Handle(request.ToJsonString()));
        var root = response.RootElement;
        Assert.That(root.GetProperty("ok").GetBoolean(), Is.True, root.GetRawText());
        return root.GetProperty("data").Clone();
    }

    private static void Edit(JsonArray files, string file, Action<JsonObject> edit)
    {
        var input = files.Single(row => row!["file"]!.GetValue<string>() == file)!;
        var content = JsonNode.Parse(input["source"]!.GetValue<string>())!.AsObject();
        edit(content);
        input["source"] = content.ToJsonString();
    }

    [TestCase("confirmed", false)]
    [TestCase("static-only", true)]
    [TestCase("changed-static", true)]
    public void PreservationImportChecksBothPartsOfTheSource(string source, bool unresolved)
    {
        var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "examples", "analysis", "gear-request.json")))
            root = root.Parent;
        Assert.That(root, Is.Not.Null);
        var request = JsonNode.Parse(File.ReadAllText(Path.Combine(root!.FullName,
            "examples", "analysis", "gear-request.json")))!.AsObject();
        var inventory = request["inventory"]!.AsObject();
        var files = inventory["files"]!.AsArray();
        inventory["op"] = "import_outerplane";
        Edit(files, "stat-keys.json", data => data["ST_SPEED"]!["OAT_RATE"] = data["ST_SPEED"]!["rate"]!.DeepClone());
        Edit(files, "user_item.json", data =>
            data["ItemList"]!.AsArray().Single(row => row!["ItemUID"]!.GetValue<int>() == 301)!["CharUID"] = 0);
        var baselineSpeed = int.Parse(Send(inventory).GetProperty("characters")[0].GetProperty("stats").GetProperty("speed").GetString()!);
        Edit(files, "equipment.json", data =>
        {
            var weapon = data["201"]!.DeepClone();
            weapon["armorSetId"] = null;
            data["24"] = weapon;
        });
        Edit(files, "equipment-passives.json", data =>
        {
            // The synthetic inventory exercises the pinned GV 1.11.802 tier-zero contract.
            var rate = source == "changed-static" ? -200 : -300;
            var passive = new JsonObject
            {
                ["statsByTier"] = JsonSerializer.SerializeToNode(new[] { new[] { new { st = "ST_SPEED", ap = "OAT_RATE", v = rate } } })
            };
            if (source != "static-only")
                passive["textByTier"] = new JsonArray("Reduces Speed of the wielder by <color=#28d9ed>30%</color>, and reduces damage taken / increases Counterattack chance proportional to missing Health (Max: <color=#28d9ed>15%</color>/<color=#28d9ed>15%</color>)");
            data["24"] = passive;
        });
        Edit(files, "user_item.json", data =>
        {
            var item = data["ItemList"]!.AsArray().Single(row => row!["ItemUID"]!.GetValue<int>() == 301)!;
            item["ItemID"] = 24;
            item["CharUID"] = 101;
            item["OptionList"] = new JsonArray();
            item["SubOptionList"] = new JsonArray();
        });

        var wearer = Send(inventory).GetProperty("characters")[0];
        var expectedSpeed = baselineSpeed * (source == "changed-static" ? 800 : 700) / 1000;
        Assert.That(wearer.GetProperty("stats").GetProperty("speed").GetString(), Is.EqualTo(expectedSpeed.ToString()));
        var unsupported = wearer.GetProperty("unsupported").EnumerateArray().Select(row => row.GetString());
        Assert.That(unsupported.Contains("equipment-passive/24"), Is.EqualTo(unresolved));
    }

    [TestCase(759, "weapon", 6, "minds-eye-60")]
    [TestCase(479, "weapon", 4, "minds-eye-20")]
    [TestCase(645, "weapon", 5, "minds-eye-20")]
    [TestCase(1651, "accessory", 5, "shining-barrel-20")]
    [TestCase(1641, "accessory", 5, "irregular-inspection-40")]
    [TestCase(1644, "accessory", 5, "blade-sharpening-50")]
    public void GearOptimizationReassemblesNewStackPolicyAndUnequippedBaseline(
        int definitionId, string slot, int stars, string stackId)
    {
        var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "examples", "analysis", "gear-request.json")))
            root = root.Parent;
        Assert.That(root, Is.Not.Null);
        var request = JsonNode.Parse(File.ReadAllText(Path.Combine(root!.FullName,
            "examples", "analysis", "gear-request.json")))!.AsObject();
        var inventory = request["inventory"]!.AsObject();
        var files = inventory["files"]!.AsArray();

        // The account and stat tables are synthetic. Passive IDs, slots, stars
        // and tier values come from the pinned GV 1.11.802 equipment data.
        Edit(files, "equipment.json", data =>
        {
            var weapon = data[slot == "weapon" ? "201" : "207"]!.DeepClone();
            weapon["grade"] = "unique";
            weapon["star"] = stars;
            weapon["armorSetId"] = null;
            weapon["enchantCostRate"] = 0;
            data[definitionId.ToString()] = weapon;
        });
        Edit(files, "enhance.json", data =>
        {
            data["expCurves"]![$"{slot}|unique|{stars}"] =
                JsonSerializer.SerializeToNode(Enumerable.Range(0, 11).Select(x => x*100));
            data["reforge"] = JsonNode.Parse("""{"countByStar":{"6":6},"ascendedBonus":3,"maxTicksPerSub":6}""");
        });
        Edit(files, "equipment-passives.json", data =>
            data[definitionId.ToString()] = JsonNode.Parse("""{"textByTier":["opaque to the runtime"]}"""));
        Edit(files, "options.json", data =>
        {
            data["19"] = JsonNode.Parse("""{"st":"ST_HP","ap":"add","v":1}""");
            data["20"] = JsonNode.Parse("""{"st":"ST_DEF","ap":"add","v":1}""");
            data["21"] = JsonNode.Parse("""{"st":"ST_RES","ap":"add","v":1}""");
        });
        Edit(files, "stat-keys.json", data =>
        {
            data["ST_HP"] = JsonNode.Parse("""{"add":{"key":"hp"}}""");
            data["ST_DEF"] = JsonNode.Parse("""{"add":{"key":"def"}}""");
            data["ST_RES"] = JsonNode.Parse("""{"add":{"key":"resRate","percent":true}}""");
        });
        Edit(files, "user_item.json", data =>
        {
            var items = data["ItemList"]!.AsArray();
            var source = items.Single(row => row!["ItemUID"]!.GetValue<int>() == 301)!;
            var weapon = source.DeepClone();
            weapon["ItemID"] = definitionId;
            weapon["ItemUID"] = 307;
            weapon["CharUID"] = 0;
            weapon["BreakLimitLevel"] = 4;
            weapon["SmeltingCount"] = 3;
            weapon["SubOptionList"] = JsonSerializer.SerializeToNode(new[]
            {
                new { OptionID = 12, Level = 4, BaseLevel = 1 },
                new { OptionID = 19, Level = 0, BaseLevel = 0 },
                new { OptionID = 20, Level = 0, BaseLevel = 0 },
                new { OptionID = 21, Level = 0, BaseLevel = 0 }
            });
            // Keep exactly one candidate weapon for this participant; the
            // initially unequipped stack item must enter via reconfiguration.
            items.Remove(source);
            items.Remove(items.Single(row => row!["ItemUID"]!.GetValue<int>() == 306));
            items.Add(weapon);
        });

        request["documents"] = JsonSerializer.SerializeToNode(new[]
        {
            new { file = "fixture.battle", source = """
                (unit santa-sweetheart-luna (stats (speed 100) (max_hp 10000) (attack 1000))
                  (skill wait (slot 1) (input_targets none)))
                (unit target (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
                (scenario (seed 7) (max_turns 1)
                  (fighter santa santa-sweetheart-luna blue (gauge 100))
                  (fighter foe target red))
                """ }
        });
        request["actors"] = JsonNode.Parse("""[{"actorId":"santa","characterId":"101"}]""");
        request["slots"] = JsonNode.Parse($$"""[{"actorId":"santa","slot":"{{slot}}","candidates":["307",null]}]""");
        request["goals"] = JsonNode.Parse($$$"""
            [{"name":"Equipment stack granted exactly once",
              "condition":{"kind":"compare","metric":{"kind":"state","actorId":"santa",
                "field":"status_stacks","statusId":"outerplane-normal-stack-{{{stackId}}}"},
                "operator":"gte","value":1}}]
            """);
        request["policy"] = JsonNode.Parse("""
            {"kind":"priorities","actors":[{"actorId":"santa",
             "choices":[{"skillId":"wait","burstLevel":0,"targets":[]}]}]}
            """);
        var report = Send(request);
        var baseline = report.GetProperty("baseline");
        static string Observed(JsonElement row) => row.GetProperty("goalObservations")[0].GetProperty("observed")[0].GetString()!;
        Assert.That(Observed(baseline), Is.EqualTo("No"));
        var candidates = report.GetProperty("candidates").EnumerateArray().ToArray();
        Assert.That(candidates.Length, Is.EqualTo(2));
        var equipped = candidates.Single(row => row.GetProperty("assignment")[0].GetProperty("itemId").ValueKind == JsonValueKind.String);
        Assert.That(equipped.GetProperty("assignment")[0].GetProperty("itemId").GetString(), Is.EqualTo("307"));
        Assert.That(Observed(equipped), Is.EqualTo("Yes"), equipped.GetRawText());
        Assert.That(equipped.GetProperty("deferred").GetProperty("santa").EnumerateArray().Select(x=>x.GetString()),
            Does.Not.Contain($"equipment-passive/{definitionId}"));
        Assert.That(Observed(candidates.Single(row => row.GetProperty("assignment")[0].GetProperty("itemId").ValueKind == JsonValueKind.Null)),
            Is.EqualTo("No"));
    }
}
