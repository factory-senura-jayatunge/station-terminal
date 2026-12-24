namespace StationTerminal.Net8Readiness;

/// <summary>
/// net8readiness [ROOT] [--rules rules.json] [--out report.md]
/// Scans every *.csproj under ROOT (default: the current folder) and writes a Markdown report.
/// </summary>
public static class Program
{
    private const string Usage = """
        Usage: net8readiness [ROOT] [--rules FILE] [--out FILE]
          ROOT     folder to scan for *.csproj (default: current folder)
          --rules  rules file (default: rules.json next to the tool)
          --out    write the Markdown report to FILE instead of the console
        """;

    public static int Main(string[] args)
    {
        string? root = null;
        string? rulesPath = null;
        string? outPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                case "--rules" when i + 1 < args.Length:
                    rulesPath = args[++i];
                    break;
                case "--out" when i + 1 < args.Length:
                    outPath = args[++i];
                    break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal) || root != null)
                    {
                        Console.Error.WriteLine($"Unexpected argument '{args[i]}'.");
                        Console.Error.WriteLine(Usage);
                        return 2;
                    }

                    root = args[i];
                    break;
            }
        }

        root = Path.GetFullPath(root ?? Directory.GetCurrentDirectory());
        if (!Directory.Exists(root))
        {
            Console.Error.WriteLine($"No folder {root}.");
            return 2;
        }

        var rules = RuleSet.Load(rulesPath ?? Path.Combine(AppContext.BaseDirectory, "rules.json"));
        var report = Analyzer.Analyze(root, rules);
        var markdown = MarkdownReport.Write(report);
        if (outPath != null)
        {
            File.WriteAllText(outPath, markdown);
            Console.WriteLine($"{report.Projects.Count} projects; report written to {outPath}");
        }
        else
        {
            Console.Write(markdown);
        }

        return 0;
    }
}
