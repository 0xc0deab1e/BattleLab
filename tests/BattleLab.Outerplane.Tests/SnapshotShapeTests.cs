using System.Text.Json;
using BattleLab.Runtime;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class SnapshotShapeTests
{
    [Test]
    public void LocalSnapshotPreservesStringIdentitiesAndAdaptsOrdinarySpecialOptionFields()
    {
        // Synthetic data shaped like the public Gear Solver header; no collected values.
        // Above Number.MAX_SAFE_INTEGER to catch a lossy conversion in the transport.
        const string owned = "9007199254740993";
        const string equippedItem = "9007199254740995";
        var files = Fixture.Input();
        files["user_character.json"] = $$"""
            {"CharList":[{"CharUID":"{{owned}}","CharID":1,"FusionCharID":0,"FusionLevel":0,
                "Exp":200,"TransStar":1,"LevelMaxStep":0,"First":1,"Second":1,"Ultimate":1}]}
            """;
        files["user_gift.json"] = """{"GiftList":[]}""";
        files["user_archive.json"] = """
            {"ArchiveCharacterRewardInfo":[],"ArchiveItemInfo":[],"ArchiveItemRewardInfo":[],
             "ArchiveRelationRewardInfo":[],"ArchiveEventDungeonInfo":[]}
            """;
        files["synchro_info.json"] = """{"SynchroList":[]}""";

        JsonElement Import(string options, int definition = 201, int step = 0)
        {
            files["user_item.json"] = $$"""
                {"ItemList":[{"ItemUID":"{{equippedItem}}","CharUID":"{{owned}}","ItemID":{{definition}},
                    "Exp":0,"BreakLimitLevel":0,"SingularityStep":{{step}},"SingularityLevel":0,
                    {{options}},"OptionList":[11],"SubOptionList":[]},
                    {"ItemUID":"9007199254740996","CharUID":"0","ItemID":201,
                    "Exp":0,"BreakLimitLevel":0,"SingularityStep":0,"SingularityLevel":0,
                    "SingularityOptionID":0,"OptionList":[14],"SubOptionList":[]}]}
                """;
            var request = new { op = "import_outerplane",
                version = new { schema = 2, resource = "synthetic", hash = "test" },
                files = files.Select(file => new { file = file.Key, source = file.Value }) };
            using var response = JsonDocument.Parse(new RuntimeSession().Handle(JsonSerializer.Serialize(request)));
            var root = response.RootElement;
            Assert.That(root.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(root.GetRawText(), Does.Not.Contain(owned).And.Not.Contain(equippedItem));
            return root.GetProperty("data").Clone();
        }

        JsonElement FirstCharacter(JsonElement data) => data.GetProperty("characters")[0];
        string?[] Codes(JsonElement data) =>
            data.GetProperty("diagnostics").EnumerateArray().Select(x => x.GetProperty("code").GetString()).ToArray();

        var legacy = FirstCharacter(Import(""" "SingularityOptionID":0 """));
        var current = FirstCharacter(Import(""" "SpecialOptionID":0 """));
        var agreement = FirstCharacter(Import(""" "SingularityOptionID":0,"SpecialOptionID":0 """));
        Assert.That(legacy.GetProperty("complete").GetBoolean(), Is.True);
        // 101 base attack at fixture level 2 + 40 equipped main stat; unowned slot ignored.
        Assert.That(legacy.GetProperty("stats").GetProperty("attack").GetString(), Is.EqualTo("141"));
        Assert.That(current.GetRawText(), Is.EqualTo(legacy.GetRawText()));
        Assert.That(agreement.GetRawText(), Is.EqualTo(legacy.GetRawText()));

        var legacyActive = Import(""" "SingularityOptionID":17 """, step: 1);
        var currentActive = Import(""" "SpecialOptionID":17 """, step: 1);
        Assert.That(FirstCharacter(currentActive).GetRawText(), Is.EqualTo(FirstCharacter(legacyActive).GetRawText()));
        Assert.That(Codes(currentActive), Does.Not.Contain("missing-or-invalid-account-value"));

        var conflict = Import(""" "SingularityOptionID":0,"SpecialOptionID":17 """);
        Assert.That(FirstCharacter(conflict).GetProperty("complete").GetBoolean(), Is.False);
        Assert.That(Codes(conflict), Does.Contain("conflicting-singularity-option-fields"));
        Assert.That(Codes(Import(""" "SpecialOptionID":-1 """)), Does.Contain("missing-or-invalid-account-value"));
        Assert.That(Codes(Import(""" "SpecialOptionID":99 """, step: 1)), Does.Contain("missing-singularity-option"));
        Assert.That(Codes(Import(""" "SpecialOptionID":17 """, definition: 999)), Does.Contain("missing-item-definition"));
        Assert.That(Codes(Import(""" "SpecialOptionID":0 """, definition: 206)),
            Does.Contain("missing-or-invalid-account-value"), "Do not extend the alias to equipment outside the six ordinary slots.");
    }
}
