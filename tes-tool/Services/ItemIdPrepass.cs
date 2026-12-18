using Cadmus.Import.Proteus;
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace Tes.Cli.Services;

/// <summary>
/// Helper for the item IDs pre-pass. An item pipeline reusing IDs from its own
/// item IDs set (<c>reuseIdsFrom</c>) needs the IDs of all its items before
/// processing the first one, because an item can link to another item of the
/// same file. So, the pipeline is first run only to collect these IDs.
/// </summary>
public static class ItemIdPrepass
{
    private const string EXPORTER_ID = "it.vedph.entry-set-exporter.cadmus.item-id";

    /// <summary>
    /// Gets the name of the item IDs set the pipeline reuses IDs from.
    /// </summary>
    /// <param name="config">The pipeline JSON configuration.</param>
    /// <returns>Name, or null if the pipeline does not reuse IDs.</returns>
    public static string? GetReusedSetName(string config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return JsonNode.Parse(config)?["entryRegionParsers"]?.AsArray()
            .Select(p => (string?)p?["options"]?["reuseIdsFrom"])
            .FirstOrDefault(name => !string.IsNullOrEmpty(name));
    }

    /// <summary>
    /// Builds the configuration of the pre-pass pipeline, which is equal to
    /// the received one, except that all its exporters are replaced by a single
    /// item IDs exporter.
    /// </summary>
    /// <param name="config">The pipeline JSON configuration.</param>
    /// <param name="outputPath">The item IDs output file path.</param>
    /// <returns>JSON configuration.</returns>
    public static string BuildConfig(string config, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(outputPath);

        JsonNode root = JsonNode.Parse(config)!;
        root["entrySetExporters"] = new JsonArray(new JsonObject
        {
            ["id"] = EXPORTER_ID,
            ["options"] = new JsonObject { ["outputPath"] = outputPath }
        });
        return root.ToJsonString();
    }

    /// <summary>
    /// Removes from the set the items sharing an EID with other items. Reusing
    /// their IDs would give the same ID to different items, so that one would
    /// overwrite the other.
    /// </summary>
    /// <param name="set">The set.</param>
    /// <returns>New set.</returns>
    public static ExportedItemIdSet RemoveAmbiguous(ExportedItemIdSet set)
    {
        ArgumentNullException.ThrowIfNull(set);

        return new ExportedItemIdSet(set.Where(item =>
            (item.Eids ?? []).All(eid => string.IsNullOrEmpty(eid) ||
                set.GetAll(eid).Count == 1)));
    }
}
