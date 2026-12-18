using Cadmus.Import.Excel;
using Cadmus.Import.Proteus;
using Microsoft.Extensions.Logging;
using Proteus.Core.Regions;
using Proteus.Entries.Config;
using Proteus.Entries.Pipeline;
using Spectre.Console;
using Spectre.Console.Cli;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tes.Cli.Services;

namespace Tes.Cli.Commands;

internal sealed class ImportCommand : AsyncCommand<ImportCommandSettings>
{
    private static void ShowSettings(ImportCommandSettings settings)
    {
        AnsiConsole.MarkupLine("[yellow]RUN IMPORT PIPELINE[/]");
        AnsiConsole.MarkupLine($"Pipeline: [cyan]{settings.PipelinePath}[/]");
    }

    private static string LoadFileContent(string path)
    {
        using StreamReader reader = new(path);
        return reader.ReadToEnd();
    }

    private static ThesaurusEntryMap LoadThesaurusMap()
    {
        string path = Path.Combine(
            Directory.GetCurrentDirectory(), "Assets", "Thesauri.json");

        ThesaurusEntryMap map = new();
        using Stream stream = File.OpenText(path).BaseStream;
        map.Load(stream);
        return map;
    }

    /// <summary>
    /// Loads all the item IDs sets (<c>item-ids*.json</c>) found in the
    /// specified directory. Each set is keyed under its file name without
    /// extension.
    /// </summary>
    private static Dictionary<string, ExportedItemIdSet> LoadItemIdSets(
        string dir)
    {
        Dictionary<string, ExportedItemIdSet> sets = [];
        if (!Directory.Exists(dir)) return sets;

        foreach (string path in Directory.EnumerateFiles(dir, "item-ids*.json")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine(
                $"Loading exported item IDs set from [cyan]{path}[/]...");
            sets[Path.GetFileNameWithoutExtension(path)] =
                ExportedItemIdSet.Load(path);
        }
        return sets;
    }

    /// <summary>
    /// Merges all the specified item IDs sets into a single one.
    /// </summary>
    private static ExportedItemIdSet? MergeItemIdSets(
        Dictionary<string, ExportedItemIdSet> sets)
    {
        if (sets.Count == 0) return null;

        List<ExportedItemId> all = [];
        HashSet<string> ids = [];
        foreach (KeyValuePair<string, ExportedItemIdSet> p in sets
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            foreach (ExportedItemId id in p.Value)
            {
                if (ids.Add(id.Id)) all.Add(id);
                else
                {
                    AnsiConsole.MarkupLineInterpolated(
                        $"[yellow]Duplicate item ID {id.Id} in {p.Key}[/]");
                }
            }
        }
        return new ExportedItemIdSet(all);
    }

    /// <summary>
    /// Runs the pipeline without its exporters and log to get the IDs of all
    /// its items, reusing those already present in the loaded set, and assigning
    /// new ones to the other items. The loaded set is then replaced by the
    /// resulting one, so that the items can link to any other item in the same
    /// source, whatever their order, even when running for the first time.
    /// </summary>
    private static async Task CollectItemIdsAsync(string config, string name,
        ThesaurusEntryMap map, Dictionary<string, ExportedItemIdSet> sets)
    {
        AnsiConsole.MarkupLineInterpolated(
            $"Collecting item IDs for [cyan]{name}[/]...");

        if (sets.TryGetValue(name, out ExportedItemIdSet? old))
            sets[name] = ItemIdPrepass.RemoveAmbiguous(old);

        string path = Path.GetTempFileName();
        try
        {
            await RunPipelineAsync(PipelineFactoryProvider.GetFactory(
                ItemIdPrepass.BuildConfig(config, path), false), map, sets);

            ExportedItemIdSet all = ExportedItemIdSet.Load(path);
            ExportedItemIdSet set = ItemIdPrepass.RemoveAmbiguous(all);
            if (set.Count < all.Count)
            {
                AnsiConsole.MarkupLineInterpolated(
                    $"[yellow]{all.Count - set.Count} items share their EID with others: they will get new IDs, and cannot be linked[/]");
            }
            sets[name] = set;
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Runs the pipeline built by the specified factory.
    /// </summary>
    private static async Task RunPipelineAsync(IEntryPipelineFactory factory,
        ThesaurusEntryMap map, Dictionary<string, ExportedItemIdSet> sets)
    {
        ExportedItemIdSet? merged = MergeItemIdSets(sets);

        EntryPipeline pipeline;
        try
        {
            pipeline = new(factory);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.ToString());
            throw;
        }

        // get entry reader
        AnsiConsole.WriteLine("Getting entries set reader...");
        EntrySetReader setReader = factory.GetEntrySetReader();

        // open exporters outputs
        if (pipeline.Exporters.Count > 0)
        {
            AnsiConsole.WriteLine("Opening exporters...");
            foreach (IEntrySetExporter exporter in pipeline.Exporters)
            {
                await exporter.OpenAsync();
            }
        }

        // process sets
        AnsiConsole.WriteLine("Reading entry sets: ");
        int count = 0;
        await pipeline.StartAsync();
        try
        {
            while (await setReader.ReadAsync())
            {
                // get context and assign thesaurus map and IDs set if present
                CadmusEntrySetContext c =
                    (CadmusEntrySetContext)setReader.Set.Context;
                c.ThesaurusEntryMap = map;
                if (merged != null) c.Data[ImportHelper.ITEM_IDS_KEY] = merged;
                foreach (KeyValuePair<string, ExportedItemIdSet> p in sets)
                    c.Data[ImportHelper.GetItemIdsKey(p.Key)] = p.Value;

                count++;
                AnsiConsole.Write('.');
                factory.Logger?.LogInformation("Reading set #{Number}",
                    c.Number);
                await pipeline.ExecuteAsync(setReader.Set);
            }
        }
        finally
        {
            AnsiConsole.WriteLine();
            await pipeline.EndAsync();
        }
        AnsiConsole.MarkupLine($"\n[green]Sets read: {count}[/]");

        // close exporters output
        if (pipeline.Exporters.Count > 0)
        {
            AnsiConsole.WriteLine("Closing exporters...");
            foreach (IEntrySetExporter exporter in pipeline.Exporters)
            {
                await exporter.CloseAsync();
            }
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context,
        ImportCommandSettings settings, CancellationToken cancellationToken)
    {
        ShowSettings(settings);

        try
        {
            // load thesaurus map
            ThesaurusEntryMap map = LoadThesaurusMap();

            // load item IDs sets if present
            Dictionary<string, ExportedItemIdSet> sets = LoadItemIdSets(
                Path.GetDirectoryName(Path.GetFullPath(settings.PipelinePath!))
                    ?? "");

            // load pipeline config
            AnsiConsole.WriteLine("Building pipeline...");
            string config = LoadFileContent(settings.PipelinePath!);

            // collect the IDs of all the items in this source when required
            string? name = ItemIdPrepass.GetReusedSetName(config);
            if (name != null)
                await CollectItemIdsAsync(config, name, map, sets);

            // run pipeline (either from stock components or from plugin)
            await RunPipelineAsync(PipelineFactoryProvider.GetFactory(config),
                map, sets);

            return 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Error: {ex.Message}[/]");
            return 1;
        }
    }
}

public class ImportCommandSettings : CommandSettings
{
    [CommandArgument(0, "<PIPELINE_PATH>")]
    [Description("The pipeline configuration file path")]
    public string PipelinePath { get; set; } = "";
}
