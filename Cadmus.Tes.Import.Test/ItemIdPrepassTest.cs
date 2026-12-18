using Cadmus.Import.Proteus;
using System.Linq;
using System.Text.Json.Nodes;
using Tes.Cli.Services;

namespace Cadmus.Tes.Import.Test;

public sealed class ItemIdPrepassTest
{
    private const string CONFIG = """
        {
          "entryReader": { "id": "entry-reader.xlsx" },
          "entryRegionParsers": [
            { "id": "a" },
            { "id": "b", "options": { "tag": "x" } },
            { "id": "c", "options": { "reuseIdsFrom": "item-ids-c" } }
          ],
          "entrySetExporters": [
            { "id": "it.vedph.entry-set-exporter.cadmus.mongo" },
            { "id": "it.vedph.entry-set-exporter.cadmus.item-id" }
          ]
        }
        """;

    private static ExportedItemId CreateId(string id, params string[] eids) =>
        new() { Id = id, Title = id, MetadataPartId = "md-" + id, Eids = eids };

    [Fact]
    public void GetReusedSetName_Reused_ReturnsName()
    {
        Assert.Equal("item-ids-c", ItemIdPrepass.GetReusedSetName(CONFIG));
    }

    [Fact]
    public void GetReusedSetName_NotReused_ReturnsNull()
    {
        Assert.Null(ItemIdPrepass.GetReusedSetName(
            CONFIG.Replace("reuseIdsFrom", "itemIdsSet")));
    }

    [Fact]
    public void BuildConfig_ReplacesExportersOnly()
    {
        const string path = @"C:\temp\ids.json";

        JsonNode root = JsonNode.Parse(ItemIdPrepass.BuildConfig(CONFIG, path))!;

        JsonNode exporter = Assert.Single(root["entrySetExporters"]!.AsArray())!;
        Assert.Equal("it.vedph.entry-set-exporter.cadmus.item-id",
            (string?)exporter["id"]);
        Assert.Equal(path, (string?)exporter["options"]!["outputPath"]);

        JsonNode source = JsonNode.Parse(CONFIG)!;
        Assert.True(JsonNode.DeepEquals(source["entryReader"],
            root["entryReader"]));
        Assert.True(JsonNode.DeepEquals(source["entryRegionParsers"],
            root["entryRegionParsers"]));
    }

    [Fact]
    public void RemoveAmbiguous_SharedEid_RemovesAllItsItems()
    {
        ExportedItemIdSet set = ItemIdPrepass.RemoveAmbiguous(new(
        [
            CreateId("1", "A"), CreateId("2", "B"), CreateId("3", "A"),
            CreateId("4")
        ]));

        Assert.Equal(["2", "4"], set.Select(i => i.Id));
    }
}
