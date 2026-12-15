using System.Text.Json;
using System.Text.Json.Nodes;
using BattleLab.Content;
using BattleLab.Engine;
using BattleLab.Runtime;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Core;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class D24GearCandidateTests
{
    private const int Santa = 2000125;
    private const int Delta = 2000099;
    private const int Charm = 95083;
    private const string CharmContent = "talisman-mages-charm";
    private const string SantaSkill = "santas-spree";

    [TestCase(true, true, 230, 200, 200, true)]
    [TestCase(true, false, 230, 200, 170, false)]
    [TestCase(false, true, 218, 212, 200, false)]
    [TestCase(false, false, 218, 212, 170, false)]
    public void ImportedGearCandidatesMustMeetBothInitiativeAndActionPointGoals(bool fastOnSanta, bool charmOnSanta,
        int santaSpeed, int deltaSpeed, int apAfterAoe, bool meetsBoth)
    {
        var (files, items) = Assignment(fastOnSanta, charmOnSanta);
        var roster = Import(files);
        Assert.That(Stat(roster[Santa], "speed"), Is.EqualTo(santaSpeed));
        Assert.That(Stat(roster[Delta], "speed"), Is.EqualTo(deltaSpeed));
        Assert.That(Stat(roster[Santa], "attack"), Is.EqualTo(fastOnSanta ? 141 : 173));
        Assert.That(Stat(roster[Santa], "critical_rate"), Is.EqualTo(fastOnSanta ? 0.075m : 0.05m));
        var equipped = roster.Values.Single(row => row.TryGetProperty("sharedEquipment", out _));
        Assert.That(equipped.GetProperty("definitionId").GetInt32(), Is.EqualTo(charmOnSanta ? Santa : Delta));
        Assert.That(equipped.GetProperty("equipmentRanks").GetProperty(CharmContent).GetProperty("stars").GetInt32(),
            Is.EqualTo(6));

        var documents = Documents();
        object SelectedSpree() => new { kind = "skill_used", actorId = "santa", skillId = SantaSkill, actionKind = "selected" };
        var goals = new[]
        {
            new { name = "Santa selects area attack before any other actor", condition = (object)new { kind = "occurs", @event = SelectedSpree() }, checkpointAfter = (object?)null },
            new { name = "200 AP after the area attack", condition = (object)new
                {
                    kind = "compare", metric = new { kind = "state", field = "ap", actorId = "santa" },
                    @operator = "gte", value = 200
                }, checkpointAfter = (object?)new { @event = SelectedSpree(), number = 1 } }
        };
        var outcome = Send(new { op = "analyze_conditions", mode = "seed",
            documents = documents.Append(("candidate.battle", Scenario(roster, 90, ""))).Select(Document),
            horizon = new { maxDepth = 1 }, budget = new { maxNodes = 12 },
            goals = goals.Select(x => x.checkpointAfter is { } checkpoint ? (object)new { x.name, x.condition, checkpointAfter = checkpoint } : new { x.name, x.condition })
        }).GetProperty("statistics");
        Assert.That(outcome.GetProperty("complete").GetBoolean(), Is.True);
        Assert.That(outcome.GetProperty("successPaths").GetInt32() > 0, Is.EqualTo(meetsBoth));

        // Hold actor/skill/target/Seed constant to separate damage and AP from initiative.
        var sameAttack = Send(new { op = "batch", documents = documents
            .Append(("candidate.battle", Scenario(roster, 100, "(act santa santas-spree)"))).Select(Document) })
            .GetProperty("state").GetProperty("units").EnumerateArray()
            .ToDictionary(x => x.GetProperty("id").GetString()!);
        Assert.That(sameAttack["santa"].GetProperty("actionPoints").GetInt32(), Is.EqualTo(apAfterAoe));
        Assert.That(sameAttack["foe"].GetProperty("hp").GetInt32(), Is.LessThan(20000));
        TestContext.Progress.WriteLine($"Fixed attack/both candidates: speed={santaSpeed}; foeHP={sameAttack["foe"].GetProperty("hp").GetInt32()}; AP={apAfterAoe}");

        // Reassignment creates one snapshot row per real item, never one per prospective owner.
        Assert.That(items.Select(row => row["ItemUID"]!.GetValue<int>()).Distinct().Count(), Is.EqualTo(items.Length));
    }

    [Test]
    public void InverseGridReportsAStatThresholdWithoutPretendingItIsAnInventoryAssignment()
    {
        var (files, _) = Assignment(fastOnSanta: true, charmOnSanta: true);
        var roster = Import(files);
        var docs = ListModule.OfSeq(Documents().Append(("candidate.battle", Scenario(roster, 90, "")))
            .Select(doc => Tuple.Create(doc.Item1, doc.Item2)));
        var compiled = BattleLab.Dsl.Dsl.loadMany(docs);
        Assert.That(compiled.IsOk, Is.True, compiled.ToString());

        var variables = ListModule.OfSeq(new[]
        {
            new InputVariable("santa", InputField.NewStat(ModifierStat.SpeedStat),
                InputValues.NewDiscrete(ListModule.OfSeq(new[] { 218m, 223m, 225m, 230m }))),
            new InputVariable("santa", InputField.InitialAp, InputValues.NewDiscrete(ListModule.OfSeq(new[] { 119m, 120m })))
        });
        var metric = FuncConvert.ToFSharpFunc<EvaluationContext, decimal>(_ => 0m);
        var goal = FuncConvert.ToFSharpFunc<SearchHistory, Tuple<Verdict, FSharpOption<ConditionMatch>>>(history =>
        {
            var success = history.Path.Actions.Any(action => action.ActorId == "santa" && action.Choice.SkillId == SantaSkill)
                && history.Path.FinalState.Units["santa"].ActionPoints >= 200;
            return Tuple.Create<Verdict, FSharpOption<ConditionMatch>>(success ? Verdict.Yes : Verdict.No, null!);
        });
        var request = new SweepRequest(variables, null, new SearchLimits(1, FSharpOption<int>.Some(12)), null,
            FSharpList<Constraint>.Empty, null, new Objective(metric, OptimizationDirection.Minimize));
        var observed = InverseSearch.paths(false, FSharpList<PolicyBinding>.Empty, goal, request, compiled.ResultValue);
        Assert.That(observed.IsOk, Is.True, observed.ToString());
        var report = observed.ResultValue;
        Assert.That(report.IsProvenMinimumOnGrid, Is.True);
        Assert.That(report.MinimumObserved.Value.Values.ToArray(), Is.EqualTo(new[] { 225m, 120m }));
        Assert.That(report.Candidates.Where(c => c.Verdict == Verdict.Yes).Select(c => c.Values.ToArray()),
            Is.EqualTo(new[] { new[] { 225m, 120m }, new[] { 230m, 120m } }));
        Assert.That(report.UntestedCount.IsZero, Is.True);
        Assert.That(new[] { 218m, 230m }, Does.Not.Contain(report.MinimumObserved.Value.Values.Head),
            "the stat grid's minimum need not exist in the inventory");
    }

    [Test]
    public void OptInImportListsEquippedAndUnassignedInstances()
    {
        var request = GearRequest("seed", 90, 8, new { kind = "attack", actorId = "santa" }, []);
        var inventory = request["inventory"]!.DeepClone();
        var files = inventory["files"]!.AsArray();
        var itemFile = files.Single(file => file!["file"]!.GetValue<string>() == "user_item.json")!;
        var source = JsonNode.Parse(itemFile["source"]!.GetValue<string>())!;
        source["ItemList"]!.AsArray().Single(item => item!["ItemUID"]!.GetValue<int>() == 302)!["CharUID"] = 0;
        itemFile["source"] = source.ToJsonString();
        inventory["op"] = "import_outerplane";
        Assert.That(Send(inventory).TryGetProperty("inventory", out _), Is.False);
        inventory["includeInventory"] = true;
        var result = Send(inventory).GetProperty("inventory");
        var characters = result.GetProperty("characters").EnumerateArray().ToArray();
        Assert.That(characters.Select(row => row.GetProperty("characterId").GetString()), Is.EqualTo(new[] { "101", "102" }));
        var items = result.GetProperty("items").EnumerateArray().ToDictionary(row => row.GetProperty("itemId").GetString()!);
        Assert.That(items.Count, Is.EqualTo(6));
        Assert.That(items["301"].GetProperty("equippedTo").GetString(), Is.EqualTo("101"));
        Assert.That(items["302"].GetProperty("equippedTo").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(items["301"].GetProperty("set").GetString(), Is.EqualTo("speed"));
    }

    [Test]
    public void RuntimeOptimizesD24AssignmentsUnderDuplicateAndBudgetConstraints()
    {
        var selected = new { kind = "skill_used", actorId = "santa", skillId = SantaSkill, actionKind = "selected" };
        var request = GearRequest("seed", 90, 4, new { kind = "attack", actorId = "santa" }, [
            new { name = "Santa acts first", condition = (object)new { kind = "occurs", @event = selected },
                checkpointAfter = (object?)null },
            new { name = "AP after area attack", condition = (object)new { kind = "compare",
                metric = new { kind = "state", field = "ap", actorId = "santa" }, @operator = "gte", value = 200 },
                checkpointAfter = (object)new { @event = selected, number = 1 } }
        ]);
        var report = Send(request);
        Assert.That(report.GetProperty("slotProduct").GetString(), Is.EqualTo("16"));
        Assert.That(report.GetProperty("duplicateAssignmentsExcluded").GetInt32(), Is.EqualTo(10));
        Assert.That(report.GetProperty("legalAssignments").GetInt32(), Is.EqualTo(6));
        Assert.That(report.GetProperty("untested").GetArrayLength(), Is.EqualTo(2));
        Assert.That(report.GetProperty("isProvenOptimal").GetBoolean(), Is.False);
        var rows = report.GetProperty("candidates");
        Assert.That(rows[0].GetProperty("stats").GetProperty("santa").GetProperty("speed").GetString(), Is.EqualTo("230"));
        Assert.That(rows[0].GetProperty("changes").GetArrayLength(), Is.Zero);
        Assert.That(rows[0].GetProperty("verdict").GetString(), Is.EqualTo("success"));
        Assert.That(rows[1].GetProperty("verdict").GetString(), Is.EqualTo("failure"));
        request["budget"]!["maxCombinations"] = 8;
        var complete = Send(request);
        Assert.That(complete.GetProperty("bestIndex").GetInt32(), Is.Zero);
        Assert.That(complete.GetProperty("isProvenOptimal").GetBoolean(), Is.True);
    }

    [Test]
    public void RuntimeRanksGearByAttackAndExactCombatProbability()
    {
        object[] santaActs = [new { name = "Santa uses area attack", condition = new
        {
            kind = "occurs", @event = new { kind = "skill_used", actorId = "santa", skillId = SantaSkill }
        } }];
        var attack = Send(GearRequest("seed", 100, 8, new { kind = "attack", actorId = "santa" }, santaActs));
        var bestAttack = attack.GetProperty("candidates")[attack.GetProperty("bestIndex").GetInt32()];
        Assert.That(bestAttack.GetProperty("objective").GetProperty("numerator").GetString(), Is.EqualTo("173"));
        Assert.That(attack.GetProperty("isProvenOptimal").GetBoolean(), Is.True);

        object[] damage = [new { name = "Santa deals at least 350 HP of damage", condition = new
        {
            kind = "compare", metric = new { kind = "state", field = "hp", actorId = "foe" }, @operator = "lte", value = 19650
        } }];
        var request = GearRequest("exact", 100, 8, new { kind = "success_probability" }, damage);
        request["minSuccess"] = 0.01m;
        var exact = Send(request);
        var candidates = exact.GetProperty("candidates");
        Assert.That(candidates[0].GetProperty("objective").GetProperty("numerator").GetString(), Is.EqualTo("3"));
        Assert.That(candidates[0].GetProperty("objective").GetProperty("denominator").GetString(), Is.EqualTo("40"));
        Assert.That(candidates[3].GetProperty("objective").GetProperty("denominator").GetString(), Is.EqualTo("20"));
        Assert.That(exact.GetProperty("bestIndex").GetInt32(), Is.Zero);
        Assert.That(exact.GetProperty("isProvenOptimal").GetBoolean(), Is.True);
    }

    [Test]
    public void RuntimeChecksTheEntireAllySequenceBeforeTheOpponent()
    {
        var santaAction = new { @event = new { kind = "skill_used", actorId = "santa", skillId = SantaSkill, actionKind = "selected" }, number = 1 };
        var deltaAction = new { @event = new { kind = "skill_used", actorId = "delta", actionKind = "selected" }, number = 1 };
        var foeAction = new { kind = "skill_used", actorId = "foe", actionKind = "selected" };
        object[] goals =
        [
            new { name = "Santa then Delta", condition = new { kind = "precedes", first = santaAction, last = deltaAction } },
            new { name = "No foe selection through ally sequence", condition = new
                { kind = "compare", metric = new { kind = "count", @event = foeAction }, @operator = "eq", value = 0 } }
        ];
        var result = Send(GearRequest("seed", 100, 8, new { kind = "speed", actorId = "delta" }, goals, maxDepth: 2, deltaGauge: 91));
        // Delta needs 9/200 or 9/212 to acquire the turn. The foe needs 10/224.
        Assert.That(result.GetProperty("candidates")[0].GetProperty("verdict").GetString(), Is.EqualTo("failure"));
        Assert.That(result.GetProperty("candidates")[3].GetProperty("verdict").GetString(), Is.EqualTo("success"));
    }

    private static JsonObject GearRequest(string mode, int gauge, int cap, object objective, object[] goals,
        int maxDepth = 1, int deltaGauge = 90)
    {
        var (files, _) = Assignment(fastOnSanta: true, charmOnSanta: true);
        static object Slot(string actorId, string slot, params string?[] candidates) => new { actorId, slot, candidates };
        var request = JsonSerializer.SerializeToNode(new
        {
            op = "optimize_gear", mode, minSuccess = 1, horizon = new { maxDepth },
            budget = new { maxNodes = 12, maxCombinations = cap }, goals, objective,
            policy = new
            {
                kind = "priorities", actors = new[] { new { actorId = "santa",
                    choices = new[] { new { skillId = SantaSkill, burstLevel = 0, targets = Array.Empty<string>() } } } }
            },
            actors = new[] { new { actorId = "santa", characterId = "101" }, new { actorId = "delta", characterId = "102" } },
            slots = new[] { Slot("santa", "weapon", "301", "302"), Slot("delta", "weapon", "302", "301"),
                Slot("santa", "talisman", "306", null), Slot("delta", "talisman", null, "306") },
            inventory = new { version = new { schema = 2, resource = "synthetic", hash = "test" },
                files = files.Select(x => new { file = x.Key, source = x.Value }) },
            documents = Documents().Append(("candidate.battle", $$"""
                (scenario (seed 77) (max_turns {{maxDepth}})
                  (fighter santa santa-sweetheart-luna blue (gauge {{gauge}}) (ap 120))
                  (fighter delta delta blue (gauge {{deltaGauge}}))
                  (fighter foe reserve red (speed 224) (max_hp 20000) (gauge 90)))
                """)).Select(Document)
        })!.AsObject();
        if (mode == "seed") request["seeds"] = new JsonArray("77");
        return request;
    }

    [Test]
    public void SameInstanceForTwoCharactersIsRejectedEvenWhenDefinitionsMayBeShared()
    {
        var (files, items) = Assignment(fastOnSanta: true, charmOnSanta: true);
        var duplicate = (JsonObject)items.Single(row => row["ItemUID"]!.GetValue<int>() == 301).DeepClone();
        duplicate["CharUID"] = 102;
        var tables = StaticImport.Read(files.GetValueOrDefault, Fixture.Version).Value!;
        var imported = AccountImport.Read(new(files["user_character.json"],
            JsonSerializer.Serialize(new { ItemList = items.Append(duplicate) })), tables);
        Assert.That(imported.Diagnostics.Count(x => x.Code == "duplicate-item-instance" && x.Impact == Impact.Invalid), Is.EqualTo(1));
        Assert.That(imported.Diagnostics.Count(x => x.Code == "ambiguous-equipped-item" && x.Impact == Impact.Invalid), Is.EqualTo(2));
        Assert.That(imported.Value!.Items.ContainsKey(301), Is.False);
        Assert.That(imported.Value.Items[302].DefinitionId, Is.EqualTo(201));
        Assert.That(StatAssembly.Compose(tables, imported.Value, 101).IsComplete, Is.False);
        Assert.That(StatAssembly.Compose(tables, imported.Value, 102).IsComplete, Is.False);
    }

    private static (Dictionary<string, string> Files, JsonObject[] Items) Assignment(bool fastOnSanta, bool charmOnSanta)
    {
        var files = Fixture.Input();
        var characters = JsonNode.Parse(files["characters.json"])!.AsObject();
        foreach (var (id, speed) in new[] { (Santa, 172), (Delta, 197) })
        {
            var row = characters["1"]!.DeepClone();
            var ingredients = row["ingredients"]!;
            ingredients["base"]!["spd"] = JsonSerializer.SerializeToNode(new { min = speed, max = speed });
            // These rows are synthetic. Keep the same fully known progression on all candidates.
            ingredients["transcendByStar"]!["5"] = JsonNode.Parse("""{"showUIStar":5,"starPlus":0,"skillLevel":0}""");
            characters[id.ToString()] = row;
        }
        files["characters.json"] = characters.ToJsonString();
        var gear = JsonNode.Parse(files["equipment.json"])!.AsObject();
        gear[Charm.ToString()] = JsonSerializer.SerializeToNode(new { slot = "talisman", grade = "test", star = 6 });
        files["equipment.json"] = gear.ToJsonString();
        var enhance = JsonNode.Parse(files["enhance.json"])!;
        enhance["expCurves"]!["talisman|test|6"] = JsonSerializer.SerializeToNode(Enumerable.Range(0, 11).Select(x => x * 100));
        files["enhance.json"] = enhance.ToJsonString();
        files["user_character.json"] = JsonSerializer.Serialize(new { CharList = new[]
        {
            new { CharUID = 101, CharID = Santa, FusionCharID = 0, FusionLevel = 0, Exp = 200,
                TransStar = 5, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 },
            new { CharUID = 102, CharID = Delta, FusionCharID = 0, FusionLevel = 0, Exp = 200,
                TransStar = 5, LevelMaxStep = 0, First = 1, Second = 1, Ultimate = 1 }
        } });
        files["user_gift.json"] = """{"GiftList":[]}""";
        files["user_archive.json"] = """{"ArchiveCharacterRewardInfo":[]}""";
        files["synchro_info.json"] = """{"SynchroList":[]}""";
        var items = new[]
        {
            Fixture.Item(301, 201, 0, main: [11], sub: [(12, 4, 1), (13, 0, 0)], owner: fastOnSanta ? 101 : 102),
            Fixture.Item(302, 201, 0, xp: 200, main: [11], sub: [(12, 0, 0)], owner: fastOnSanta ? 102 : 101),
            Fixture.Item(303, 202, 0), Fixture.Item(304, 203, 0), Fixture.Item(305, 204, 0),
            Fixture.Item(306, Charm, 0, owner: charmOnSanta ? 101 : 102)
        }.Select(x => JsonSerializer.SerializeToNode(x)!.AsObject()).ToArray();
        files["user_item.json"] = JsonSerializer.Serialize(new { ItemList = items });
        return (files, items);
    }

    private static Dictionary<int, JsonElement> Import(Dictionary<string, string> files)
    {
        var rows = Send(new { op = "import_outerplane", version = new { schema = 2, resource = "synthetic", hash = "test" },
            files = files.Select(x => new { file = x.Key, source = x.Value }) })
            .GetProperty("characters").EnumerateArray().ToDictionary(x => x.GetProperty("definitionId").GetInt32());
        foreach (var row in rows.Values)
            Assert.That(row.GetProperty("complete").GetBoolean(), Is.True, row.GetRawText());
        return rows;
    }

    private static string Scenario(Dictionary<int, JsonElement> roster, int gauge, string planned)
    {
        string Fields(JsonElement row)
        {
            var stats = string.Join(" ", row.GetProperty("stats").EnumerateObject().Select(x => $"({x.Name} {x.Value.GetString()})"));
            var rank = row.TryGetProperty("equipmentRanks", out var ranks) && ranks.TryGetProperty(CharmContent, out var charm)
                ? $"(equipment ({CharmContent} (stars {charm.GetProperty("stars").GetInt32()}) (enhancement {charm.GetProperty("enhancement").GetInt32()})))"
                : "";
            return $"(stat_source assembled) {stats} {rank} (growth {row.GetProperty("progress").GetProperty("displayStars").GetInt32()})";
        }
        return $$"""
            (scenario (seed 77) (max_turns 1)
              (fighter santa santa-sweetheart-luna blue (gauge {{gauge}}) (ap 120) {{Fields(roster[Santa])}})
              (fighter delta delta blue (gauge 90) {{Fields(roster[Delta])}})
              (fighter foe reserve red (speed 224) (max_hp 20000) (gauge 90))
              {{planned}})
            """;
    }

    private static IEnumerable<(string File, string Source)> Documents()
    {
        var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "content", "packs"))) root = root.Parent;
        Assert.That(root, Is.Not.Null);
        var packs = Path.Combine(root!.FullName, "content", "packs");
        var pack = Path.Combine(packs, "outerplane");
        // Follow the registered file paths (which may be equipment or rules,
        // not just statuses) and include each transitive dependency once.
        var entries = new Dictionary<string, (string File, string[] Dependencies)>(StringComparer.Ordinal);
        foreach (var manifest in Directory.EnumerateFiles(Path.Combine(pack, "registrations"), "*.json"))
        {
            using var registration = JsonDocument.Parse(File.ReadAllText(manifest));
            if (!registration.RootElement.TryGetProperty("entries", out var rows)) continue;
            foreach (var entry in rows.EnumerateArray())
                entries.Add("outerplane/" + entry.GetProperty("id").GetString(), (
                    entry.GetProperty("file").GetString()!,
                    entry.TryGetProperty("dependencies", out var dependencies)
                        ? dependencies.EnumerateArray().Select(dep => dep.GetString()!).ToArray() : []));
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var files = new HashSet<string>(StringComparer.Ordinal);
        IEnumerable<(string File, string Source)> Resolve(string key)
        {
            if (!visited.Add(key)) yield break;
            var entry = entries[key];
            foreach (var dependency in entry.Dependencies)
                foreach (var document in Resolve(dependency)) yield return document;
            if (files.Add(entry.File)) yield return (entry.File, File.ReadAllText(Path.Combine(pack, entry.File)));
        }

        foreach (var id in new[] { "santa-sweetheart-luna", "delta", CharmContent })
            foreach (var document in Resolve("outerplane/" + id)) yield return document;
        yield return ("units/reserve.battle", File.ReadAllText(Path.Combine(packs, "synthetic", "units", "reserve.battle")));
    }

    private static object Document((string File, string Source) d) => new { file = d.File, source = d.Source };
    private static decimal Stat(JsonElement row, string stat) => decimal.Parse(row.GetProperty("stats").GetProperty(stat).GetString()!,
        System.Globalization.CultureInfo.InvariantCulture);

    private static JsonElement Send(object request)
    {
        using var response = JsonDocument.Parse(new RuntimeSession().Handle(JsonSerializer.Serialize(request)));
        var root = response.RootElement;
        Assert.That(root.GetProperty("ok").GetBoolean(), Is.True, root.GetRawText());
        return root.GetProperty("data").Clone();
    }
}
