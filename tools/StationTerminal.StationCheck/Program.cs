using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Diagrams;
using StationTerminal.Workflow.Simulation;

return StationCheck.Run(args, Console.Out, Console.Error);

/// <summary>
/// stationcheck validate [--replay] [--station OP9000] [--root DIR]
/// stationcheck mermaid OP9000|path/to/station.json [--base path/to/previous.json] [--root DIR]
/// </summary>
public static class StationCheck
{
    public const string Usage = """
        Usage:
          stationcheck validate [--replay] [--station OP9000] [--root DIR]
              Checks every file under config/ against the activity catalog. With --replay, also
              runs each station's simulated cycles and prints the steps in the order they ran.
          stationcheck mermaid <OP9000 | path/to/station.json> [--base path/to/previous.json] [--root DIR]
              Prints the station's workflow as a Mermaid flowchart. With --base, activities added
              or changed since that file are highlighted and the changes are listed.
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
        output.WriteLine($"Catalog: {set.Catalog.Types.Count()} activity types in config/catalog");
        foreach (var station in set.Stations.Where(s => options.Station == null || s.Workplace == options.Station))
        {
            output.WriteLine($"OK    {station.DisplayPath}  {station.Workplace} {station.Description}, revision {station.Revision}, {station.Steps().Count()} steps");
        }

        foreach (var issue in set.Issues)
        {
            output.WriteLine("ERROR " + issue);
        }

        var replayFailed = false;
        if (options.Replay)
        {
            var replayer = new CycleReplayer();
            foreach (var station in set.Stations.Where(s => options.Station == null || s.Workplace == options.Station))
            {
                if (!set.Simulations.TryGetValue(station.Workplace, out var simulation))
                {
                    continue;
                }

                var replay = replayer.Replay(station, simulation);
                output.WriteLine();
                output.Write(replay.Format());
                replayFailed |= !replay.Passed;
            }
        }

        if (options.Station != null && set.Stations.All(s => s.Workplace != options.Station))
        {
            output.WriteLine($"ERROR no valid station {options.Station} in config/stations/base");
            return 1;
        }

        output.WriteLine();
        var cycles = set.Simulations.Values.Sum(s => s.Cycles.Count);
        if (set.Issues.Count > 0 || replayFailed)
        {
            output.WriteLine($"FAILED: {set.Issues.Count} configuration issue(s){(replayFailed ? ", simulated cycles differ from what is expected" : string.Empty)}.");
            return 1;
        }

        output.WriteLine($"PASSED: {set.Stations.Count} stations valid{(options.Replay ? $", {cycles} simulated cycles ran as expected" : string.Empty)}.");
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
        var catalog = StationConfigSet.LoadCatalog(root, issues);
        var station = LoadStation(root, options.Target, catalog, issues);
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
        public string? Root { get; private set; }
        public string? Base { get; private set; }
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
                    case "--root": options.Root = Next(); break;
                    case "--base": options.Base = Next(); break;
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
