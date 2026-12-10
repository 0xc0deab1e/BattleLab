using System.Text.Json;
using BattleLab.Runtime;
using NUnit.Framework;

namespace BattleLab.Outerplane.Tests;

public sealed class SnapshotShapeTests
{
    [Test]
    public void LocalSnapshotAcceptsDecimalStringIdentitiesAndRequiresCompatibleSpecialOptionField()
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

        JsonElement Import(string optionField)
        {
            files["user_item.json"] = $$"""
                {"ItemList":[{"ItemUID":"{{equippedItem}}","CharUID":"{{owned}}","ItemID":201,
                    "Exp":0,"BreakLimitLevel":0,"SingularityStep":0,"SingularityLevel":0,
                    "{{optionField}}":0,"OptionList":[11],"SubOptionList":[]},
                    {"ItemUID":"9007199254740996","CharUID":"0","ItemID":201,
                    "Exp":0,"BreakLimitLevel":0,"SingularityStep":0,"SingularityLevel":0,
                    "{{optionField}}":0,"OptionList":[14],"SubOptionList":[]}]}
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

        var compatible = Import("SingularityOptionID").GetProperty("characters")[0];
        Assert.That(compatible.GetProperty("complete").GetBoolean(), Is.True);
        // 101 base attack at fixture level 2 + 40 equipped main stat; unowned slot ignored.
        Assert.That(compatible.GetProperty("stats").GetProperty("attack").GetString(), Is.EqualTo("141"));

        var newer = Import("SpecialOptionID");
        Assert.That(newer.GetProperty("characters")[0].GetProperty("complete").GetBoolean(), Is.False,
            "The currently unsupported Steam 1.4.23+ field must not look like complete stats.");
        Assert.That(newer.GetProperty("diagnostics").EnumerateArray().Select(x => x.GetProperty("code").GetString()),
            Does.Contain("missing-or-invalid-account-value"));
    }
}
