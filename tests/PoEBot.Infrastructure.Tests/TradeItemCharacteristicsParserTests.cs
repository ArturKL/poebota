using PoEBot.Infrastructure.Persistence;

namespace PoEBot.Infrastructure.Tests;

public sealed class TradeItemCharacteristicsParserTests
{
    [Fact]
    public void Parses_Item_Properties_Requirements_Mods_Flags_And_Socketed_Items()
    {
        const string rawJson = """
            {
              "item": {
                "name": "Grasp of Undeath",
                "baseType": "Galvanic Wand",
                "ilvl": 69,
                "corrupted": true,
                "identified": false,
                "properties": [
                  {"name": "[Wand]", "values": []},
                  {"name": "[Critical|Critical Hit] Chance", "values": [["5.00%", 0]]},
                  {"name": "Recovers {0} Life over {1} Seconds", "values": [["920", 0], ["3", 0]]},
                  {"name": "[ElementalDamage|Elemental] Damage", "values": [["60-81", 4], ["2-74", 6]]}
                ],
                "requirements": [
                  {"name": "[Intelligence|Int]", "values": [["46", 0]]}
                ],
                "implicitMods": [
                  {"description": "+12 to [Dexterity|Dexterity]"}
                ],
                "explicitMods": [
                  "+115 to maximum Mana",
                  {"description": "50% increased [Physical|Physical] Damage"}
                ],
                "runeMods": ["[SocketBound|Socket-bound]"],
                "socketedItems": [
                  {"name": "Mana Drain", "typeLine": "Mana Drain"},
                  {"name": "", "typeLine": "Raise Husk"}
                ]
              }
            }
            """;

        var item = TradeItemCharacteristicsParser.Parse(rawJson);

        Assert.NotNull(item);
        Assert.Equal("Grasp of Undeath", item.Name);
        Assert.Equal("Galvanic Wand", item.BaseType);
        Assert.Equal(69, item.ItemLevel);
        Assert.Equal(["Corrupted", "Unidentified"], item.Flags);
        Assert.Equal(
            [
                "Wand",
                "Critical Hit Chance: 5.00%",
                "Recovers 920 Life over 3 Seconds",
                "Elemental Damage: 60-81 / 2-74",
            ],
            Assert.Single(item.Sections, section => section.Title == "Свойства").Lines);
        Assert.Equal(
            ["Int: 46"],
            Assert.Single(item.Sections, section => section.Title == "Требования").Lines);
        Assert.Equal(
            ["+12 to Dexterity"],
            Assert.Single(item.Sections, section => section.Title == "Имплиситы").Lines);
        Assert.Equal(
            ["+115 to maximum Mana", "50% increased Physical Damage"],
            Assert.Single(item.Sections, section => section.Title == "Эксплиситы").Lines);
        Assert.Equal(
            ["Socket-bound"],
            Assert.Single(item.Sections, section => section.Title == "Рунные моды").Lines);
        Assert.Equal(
            ["Mana Drain", "Raise Husk"],
            Assert.Single(item.Sections, section => section.Title == "В сокетах").Lines);
    }

    [Fact]
    public void Returns_Null_For_Item_Without_Details()
    {
        const string rawJson = """
            {
              "item": {
                "name": "No details",
                "baseType": "Base type",
                "ilvl": 0
              }
            }
            """;

        Assert.Null(TradeItemCharacteristicsParser.Parse(rawJson));
    }

    [Fact]
    public void Returns_Null_For_Invalid_Json()
    {
        Assert.Null(TradeItemCharacteristicsParser.Parse("{not valid json"));
    }
}
