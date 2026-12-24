using System.Text.Json;
using System.Text.RegularExpressions;

namespace StationTerminal.Net8Readiness;

public enum Severity
{
    Info,
    Work,
    Blocker,
}

/// <summary>
/// One thing that needs attention before a project can run on .NET 8. A rule matches a project when any
/// of its references, packages, true-valued properties or source patterns matches, or its built-in check does.
/// </summary>
public sealed class Rule
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public Severity Severity { get; init; } = Severity.Work;
    public int Points { get; init; }

    /// <summary>Built-in checks: legacy-project, packages-config, binary-reference.</summary>
    public string? Check { get; init; }

    /// <summary>Assembly references (Reference Include), case-insensitive; a trailing * matches a prefix.</summary>
    public string[] References { get; init; } = [];

    /// <summary>PackageReference ids, same matching as References.</summary>
    public string[] Packages { get; init; } = [];

    /// <summary>Project properties that turn the rule on when they are true, such as UseWPF.</summary>
    public string[] Properties { get; init; } = [];

    /// <summary>Regular expressions matched line by line against the project's source files.</summary>
    public string[] Source { get; init; } = [];

    /// <summary>File name patterns the Source expressions apply to (default *.cs).</summary>
    public string[] SourceFiles { get; init; } = ["*.cs"];

    public string Advice { get; init; } = "";

    internal Regex[] SourceRegexes { get; set; } = [];

    public bool MatchesName(string name, IEnumerable<string> patterns)
    {
        return patterns.Any(p => p.EndsWith('*')
            ? name.StartsWith(p[..^1], StringComparison.OrdinalIgnoreCase)
            : name.Equals(p, StringComparison.OrdinalIgnoreCase));
    }

    public bool AppliesToFile(string fileName)
    {
        return SourceFiles.Any(p => p.StartsWith("*.", StringComparison.Ordinal)
            ? fileName.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase)
            : fileName.Equals(p, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class RuleSet
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public RuleSet(string source, IReadOnlyList<Rule> rules)
    {
        Source = source;
        Rules = rules;
    }

    public string Source { get; }
    public IReadOnlyList<Rule> Rules { get; }

    public static RuleSet Load(string path)
    {
        return Parse(File.ReadAllText(path), Path.GetFileName(path));
    }

    public static RuleSet Parse(string json, string source)
    {
        var rules = JsonSerializer.Deserialize<List<Rule>>(json, Options) ?? [];
        foreach (var rule in rules)
        {
            rule.SourceRegexes = rule.Source.Select(s => new Regex(s, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)).ToArray();
        }

        return new RuleSet(source, rules);
    }
}
