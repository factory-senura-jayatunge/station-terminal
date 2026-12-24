using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Diagrams;
using StationTerminal.Workflow.Simulation;

return StationCheck.Run(args, Console.Out, Console.Error);

/// <summary>
/// stationcheck validate [--replay] [--station OP9000] [--plant plant-b] [--root DIR]
/// stationcheck mermaid OP9000|path/to/station.json [--plant plant-b] [--base path/to/previous.json] [--root DIR]
/// stationcheck export --plant plant-b --out DIR [--root DIR]
/// </summary>
public static class StationCheck
{
    public const string Usage = """
        Usage:
          stationcheck validate [--replay] [--station OP9000] [--plant plant-b] [--root DIR]
              Checks every file under config/ against the activity catalog, plant overlays included.
              With --replay, also runs each station's simulated cycles, and each plant's overlaid
              stations with their simulated cycles, and prints the steps in the order they ran.
              --station and --plant limit what is listed and replayed.
          stationcheck mermaid <OP9000 | path/to/station.json> [--plant plant-b] [--base path/to/previous.json] [--root DIR]
              Prints the station's workflow as a Mermaid flowchart; with --plant, as that plant runs it.
              With --base, activities added or changed since that file are highlighted and the
              changes are listed.
          stationcheck export --plant plant-b --out DIR [--root DIR]
              Writes the configuration one plant runs to DIR/config: the catalog, every station with
              the plant's overlays applied, and the simulated cycles that go with them. A plant
              without overlays gets the base release unchanged. Fails if any configuration is invalid.
        Exit codes: 0 OK, 1 validation or replay failed, 2 usage error.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            output.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        var options = Options.Parse(args.Skip(1).ToArray(), out var problem);
        if (problem == null && options.Plant != null && !PlantOverlay.PlantNamePattern.IsMatch(options.Plant))
        {
            problem = $"Plant names are lower-case letters, digits and dashes, for example plant-b; got '{options.Plant}'.";
        }

        if (problem != null)
        {
            error.WriteLine(problem);
            error.WriteLine(Usage);
            return 2;
        }

        var root = options.Root ?? ConfigLocator.FindRepositoryRoot(Directory.GetCurrentDirectory())
            ?? ConfigLocator.FindRepositoryRoot(AppContext.BaseDirectory);
        if (root == null)
        {
            error.WriteLine("Cannot find config/catalog; run inside the repository or pass --root.");
            return 2;
        }

        return args[0] switch
        {
            "validate" => Validate(root, options, output),
            "mermaid" => Mermaid(root, options, output, error),
            "export" => Export(root, options, output, error),
            _ => UnknownCommand(args[0], error),
        };
    }

    private static int UnknownCommand(string command, TextWriter error)
    {
        error.WriteLine($"Unknown command '{command}'.");
        error.WriteLine(Usage);
        return 2;
    }

    private static int Validate(string root, Options options, TextWriter output)
    {
        var set = StationConfigSet.Load(root);
        bool Wanted(string workplace) => options.Station == null || workplace == options.Station;
        var plantStations = set.Plants
            .Where(p => options.Plant == null || p.Name == options.Plant)
            .SelectMany(p => p.Stations)
            .Where(s => Wanted(s.Workplace))
            .ToList();

        output.WriteLine($"Catalog: {set.Catalog.Types.Count()} activity types in config/catalog");
        foreach (var station in set.Stations.Where(s => Wanted(s.Workplace)))
        {
            output.WriteLine($"OK    {station.DisplayPath}  {station.Workplace} {station.Description}, revision {station.Revision}, {station.Steps().Count()} steps");
        }

        foreach (var overlaid in plantStations)
        {
            output.WriteLine($"OK    {overlaid.OverlayDisplayPath}  plant {overlaid.Plant}: {overlaid.Workplace} revision {overlaid.Station.Revision} {string.Join(", ", overlaid.Changes)}; {overlaid.Station.Steps().Count()} steps");
        }

        if (options.Plant != null && set.FindPlant(options.Plant) == null)
        {
            output.WriteLine($"NOTE  plant {options.Plant} has no overlays in config/stations/plants, so it runs the base release unchanged");
        }

        foreach (var issue in set.Issues)
        {
            output.WriteLine("ERROR " + issue);
        }

        var replayFailed = false;
        var cycles = 0;
        if (options.Replay)
        {
            var replayer = new CycleReplayer();
            foreach (var station in set.Stations.Where(s => Wanted(s.Workplace)))
            {
                if (!set.Simulations.TryGetValue(station.Workplace, out var simulation))
                {
                    continue;
                }

                var replay = replayer.Replay(station, simulation);
                output.WriteLine();
                output.Write(replay.Format());
                replayFailed |= !replay.Passed;
                cycles += simulation.Cycles.Count;
            }

            foreach (var overlaid in plantStations)
            {
                var replay = replayer.Replay(overlaid.Station, overlaid.Simulation);
                output.WriteLine();
                output.WriteLine($"Plant {overlaid.Plant}: {overlaid.OverlayDisplayPath} applied to config/stations/base/{overlaid.Workplace}.json, cycles from {overlaid.SimulationDisplayPath}");
                output.Write(replay.Format());
                replayFailed |= !replay.Passed;
                cycles += overlaid.Simulation.Cycles.Count;
            }
        }

        if (options.Station != null && set.Stations.All(s => s.Workplace != options.Station))
        {
            output.WriteLine($"ERROR no valid station {options.Station} in config/stations/base");
            return 1;
        }

        output.WriteLine();
        if (set.Issues.Count > 0 || replayFailed)
        {
            output.WriteLine($"FAILED: {set.Issues.Count} configuration issue(s){(replayFailed ? ", simulated cycles differ from what is expected" : string.Empty)}.");
            return 1;
        }

        var overlays = set.Plants.Sum(p => p.Stations.Count);
        var plantText = overlays == 0 ? ", no plant overlays" : $", {overlays} plant overlay(s) valid ({string.Join("; ", set.Plants.Select(p => p.Name + ": " + string.Join(", ", p.Stations.Select(s => s.Workplace))))})";
        output.WriteLine($"PASSED: {set.Stations.Count} stations valid{plantText}{(options.Replay ? $", {cycles} simulated cycles ran as expected" : string.Empty)}.");
        return 0;
    }

    private static int Mermaid(string root, Options options, TextWriter output, TextWriter error)
    {
        if (options.Target == null)
        {
            error.WriteLine("mermaid needs a workplace (OP9000) or a station file.");
            return 2;
        }

        var issues = new List<ValidationIssue>();
        ActivityCatalog catalog;
        StationDefinition? station;
        if (options.Plant != null)
        {
            var set = StationConfigSet.Load(root);
            catalog = set.Catalog;
            issues.AddRange(set.Issues);
            station = set.FindPlant(options.Plant)?.Find(options.Target)?.Station ?? set.Stations.FirstOrDefault(s => s.Workplace == options.Target);
            if (station == null && issues.Count == 0)
            {
                issues.Add(new ValidationIssue(options.Target, 0, "no such workplace in config/stations/base"));
            }
        }
        else
        {
            catalog = StationConfigSet.LoadCatalog(root, issues);
            station = LoadStation(root, options.Target, catalog, issues);
        }

        StationDefinition? previous = options.Base == null ? null : StationLoader.Load(options.Base, options.Base, catalog, issues, requireFileNameMatch: false);
        if (station == null || issues.Count > 0 || (options.Base != null && previous == null))
        {
            foreach (var issue in issues)
            {
                error.WriteLine("ERROR " + issue);
            }

            return 1;
        }

        var diff = previous == null ? null : StationDiff.Compare(previous, station);
        output.WriteLine("```mermaid");
        output.Write(MermaidRenderer.Render(station, diff?.NodeClasses()));
        output.WriteLine("```");
        if (diff != null)
        {
            output.WriteLine();
            output.WriteLine($"Added: {Describe(diff.Added)}. Changed: {Describe(diff.Changed)}. Removed: {Describe(diff.Removed)}.");
        }

        return 0;
    }

    private static int Export(string root, Options options, TextWriter output, TextWriter error)
    {
        if (options.Plant == null || options.Out == null || options.Target != null)
        {
            error.WriteLine("export needs --plant <name> and --out <folder>.");
            return 2;
        }

        var target = Path.Combine(options.Out, "config");
        if (Directory.Exists(target))
        {
            error.WriteLine($"{target} already exists; export writes to a new folder.");
            return 2;
        }

        var set = StationConfigSet.Load(root);
        if (set.Issues.Count > 0)
        {
            foreach (var issue in set.Issues)
            {
                error.WriteLine("ERROR " + issue);
            }

            error.WriteLine($"Nothing exported: the configuration has {set.Issues.Count} issue(s).");
            return 1;
        }

        var plant = set.FindPlant(options.Plant);
        CopyFolder(StationConfigSet.CatalogFolder(root), StationConfigSet.CatalogFolder(options.Out));
        var stationsOut = Directory.CreateDirectory(StationConfigSet.BaseStationsFolder(options.Out)).FullName;
        var simulationOut = Directory.CreateDirectory(StationConfigSet.SimulationFolder(options.Out)).FullName;
        foreach (var station in set.Stations)
        {
            var file = station.Workplace + ".json";
            var overlaid = plant?.Find(station.Workplace);
            if (overlaid == null)
            {
                File.Copy(station.SourcePath, Path.Combine(stationsOut, file));
                if (set.Simulations.ContainsKey(station.Workplace))
                {
                    File.Copy(Path.Combine(StationConfigSet.SimulationFolder(root), file), Path.Combine(simulationOut, file));
                }

                output.WriteLine($"{station.Workplace}  base release, revision {station.Revision}");
                continue;
            }

            File.WriteAllText(Path.Combine(stationsOut, file), overlaid.Json.ToString(Formatting.Indented) + "\n");
            File.Copy(overlaid.SimulationPath, Path.Combine(simulationOut, file));
            output.WriteLine($"{station.Workplace}  revision {station.Revision} with {overlaid.OverlayDisplayPath}: {string.Join(", ", overlaid.Changes)}");
        }

        var manifest = new JObject
        {
            ["plant"] = options.Plant,
            ["overlays"] = new JArray((plant?.Stations ?? new List<PlantStation>()).Select(s => new JObject
            {
                ["workplace"] = s.Workplace,
                ["overlay"] = s.OverlayDisplayPath,
                ["note"] = s.Note,
                ["changes"] = new JArray(s.Changes),
                ["simulation"] = s.SimulationDisplayPath,
            })),
        };
        File.WriteAllText(Path.Combine(target, "plant.json"), manifest.ToString(Formatting.Indented) + "\n");
        output.WriteLine(plant == null
            ? $"Exported plant {options.Plant} to {target}: no overlays, the base release unchanged."
            : $"Exported plant {options.Plant} to {target}: {plant.Stations.Count} overlaid station(s).");
        return 0;
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    private static string Describe(List<string> ids) => ids.Count == 0 ? "none" : string.Join(", ", ids);

    private static StationDefinition? LoadStation(string root, string target, ActivityCatalog catalog, List<ValidationIssue> issues)
    {
        if (File.Exists(target))
        {
            return StationLoader.Load(target, target, catalog, issues, requireFileNameMatch: false);
        }

        var path = Path.Combine(StationConfigSet.BaseStationsFolder(root), target + ".json");
        if (!File.Exists(path))
        {
            issues.Add(new ValidationIssue(target, 0, "no such station file or workplace in config/stations/base"));
            return null;
        }

        return StationLoader.Load(path, "config/stations/base/" + target + ".json", catalog, issues);
    }

    private sealed class Options
    {
        public bool Replay { get; private set; }
        public string? Station { get; private set; }
        public string? Plant { get; private set; }
        public string? Root { get; private set; }
        public string? Base { get; private set; }
        public string? Out { get; private set; }
        public string? Target { get; private set; }

        public static Options Parse(string[] args, out string? problem)
        {
            var options = new Options();
            problem = null;
            for (var i = 0; i < args.Length; i++)
            {
                string? Next() => i + 1 < args.Length ? args[++i] : null;
                switch (args[i])
                {
                    case "--replay": options.Replay = true; break;
                    case "--station": options.Station = Next(); break;
                    case "--plant": options.Plant = Next(); break;
                    case "--root": options.Root = Next(); break;
                    case "--base": options.Base = Next(); break;
                    case "--out": options.Out = Next(); break;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal) || options.Target != null)
                        {
                            problem = $"Unexpected argument '{args[i]}'.";
                            return options;
                        }

                        options.Target = args[i];
                        break;
                }
            }

            return options;
        }
    }
}
