using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace StationTerminal.Net8Readiness;

public sealed class Finding
{
    public Finding(Rule rule)
    {
        Rule = rule;
    }

    public Rule Rule { get; }
    public int Count { get; set; }

    /// <summary>Where it was found: a reference, a property, or file:line. Capped at a few examples.</summary>
    public List<string> Evidence { get; } = [];

    public void Add(string evidence)
    {
        Count++;
        if (Evidence.Count < 3)
        {
            Evidence.Add(evidence);
        }
    }
}

public sealed class ProjectInfo
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public bool SdkStyle { get; init; }
    public List<string> TargetFrameworks { get; } = [];
    public string Kind { get; set; } = "library";
    public List<string> References { get; } = [];
    public List<string> BinaryReferences { get; } = [];
    public List<string> Packages { get; } = [];
    public HashSet<string> TrueProperties { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool HasPackagesConfig { get; set; }
    public List<string> ProjectReferences { get; } = [];
    public int SourceFiles { get; set; }
    public int Lines { get; set; }
    public List<Finding> Findings { get; } = [];

    /// <summary>Already runs on .NET 8 or later, alone or next to .NET Framework.</summary>
    public bool OnNet8 => TargetFrameworks.Any(Analyzer.IsNet8OrLater);

    /// <summary>Usable from .NET 8 without changes (.NET 8 or .NET Standard).</summary>
    public bool UsableFromNet8 => OnNet8 || TargetFrameworks.Any(t => t.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase));

    public int Points => Findings.Sum(f => f.Rule.Points);
    public bool HasBlocker => Findings.Any(f => f.Rule.Severity == Severity.Blocker);

    /// <summary>Set by the ordering: the wave the project can move in, 0 when it is already done.</summary>
    public int Wave { get; set; }
    public int Order { get; set; }

    /// <summary>Projects with a blocker that this project waits for, itself included.</summary>
    public List<string> BlockedBy { get; } = [];

    public string Effort => Analyzer.EffortOf(this);
}

public sealed class Report
{
    public required string Root { get; init; }
    public required RuleSet Rules { get; init; }
    public required List<ProjectInfo> Projects { get; init; }
    public int Waves => Projects.Count == 0 ? 0 : Projects.Max(p => p.Wave);
}

public static class Analyzer
{
    private static readonly Regex Net = new(@"^net(\d+)\.(\d+)", RegexOptions.IgnoreCase);
    private static readonly string[] SkippedFolders = ["bin", "obj", ".git", ".vs", "node_modules", "packages", "TestResults"];

    public static bool IsNet8OrLater(string tfm)
    {
        var match = Net.Match(tfm);
        return match.Success && int.Parse(match.Groups[1].Value) >= 8;
    }

    /// <summary>XS: retarget only; S up to 2 points; M up to 6; L up to 12; XL above. A blocker is at least L.</summary>
    public static string EffortOf(ProjectInfo project)
    {
        if (project.UsableFromNet8)
        {
            return "Done";
        }

        var points = project.Points;
        var effort = points == 0 ? "XS" : points <= 2 ? "S" : points <= 6 ? "M" : points <= 12 ? "L" : "XL";
        return project.HasBlocker && effort is "XS" or "S" or "M" ? "L" : effort;
    }

    public static Report Analyze(string root, RuleSet rules)
    {
        var files = ProjectFiles(root).ToList();
        var projectFolders = files.Select(f => System.IO.Path.GetDirectoryName(f)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var projects = files.Select(f => Read(root, f, projectFolders, rules)).OrderBy(p => p.Path, StringComparer.Ordinal).ToList();
        Order(projects);
        return new Report { Root = root, Rules = rules, Projects = projects };
    }

    private static IEnumerable<string> ProjectFiles(string folder)
    {
        foreach (var file in Directory.GetFiles(folder, "*.csproj"))
        {
            yield return file;
        }

        foreach (var sub in Directory.GetDirectories(folder))
        {
            if (SkippedFolders.Contains(System.IO.Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in ProjectFiles(sub))
            {
                yield return file;
            }
        }
    }

    private static ProjectInfo Read(string root, string file, HashSet<string> projectFolders, RuleSet rules)
    {
        var xml = XDocument.Load(file);
        var project = xml.Root!;
        var folder = System.IO.Path.GetDirectoryName(file)!;
        var info = new ProjectInfo
        {
            Path = Relative(root, file),
            Name = System.IO.Path.GetFileNameWithoutExtension(file),
            SdkStyle = project.Attribute("Sdk") != null || project.Elements().Any(e => e.Name.LocalName == "Sdk"),
        };

        // Old-style project files put every element in the MSBuild namespace; compare local names only.
        IEnumerable<XElement> All(string name) => project.Descendants().Where(e => e.Name.LocalName == name);

        foreach (var tfm in All("TargetFramework").Concat(All("TargetFrameworks")).SelectMany(e => e.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (!info.TargetFrameworks.Contains(tfm, StringComparer.OrdinalIgnoreCase))
            {
                info.TargetFrameworks.Add(tfm);
            }
        }

        foreach (var version in All("TargetFrameworkVersion").Select(e => e.Value.Trim()))
        {
            // v4.6.2 -> net462
            var tfm = "net" + version.TrimStart('v', 'V').Replace(".", "", StringComparison.Ordinal);
            if (!info.TargetFrameworks.Contains(tfm, StringComparer.OrdinalIgnoreCase))
            {
                info.TargetFrameworks.Add(tfm);
            }
        }

        foreach (var element in project.Descendants().Where(e => !e.HasElements && e.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)))
        {
            info.TrueProperties.Add(element.Name.LocalName);
        }

        foreach (var reference in All("Reference"))
        {
            var name = (reference.Attribute("Include")?.Value ?? "").Split(',')[0].Trim();
            if (name.Length == 0)
            {
                continue;
            }

            if (reference.Elements().Any(e => e.Name.LocalName == "HintPath"))
            {
                info.BinaryReferences.Add(name);
            }
            else
            {
                info.References.Add(name);
            }
        }

        info.Packages.AddRange(All("PackageReference").Select(e => e.Attribute("Include")?.Value ?? e.Attribute("Update")?.Value ?? "").Where(n => n.Length > 0));
        info.ProjectReferences.AddRange(All("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(v => !string.IsNullOrEmpty(v))
            .Select(v => Relative(root, System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, v!.Replace('\\', System.IO.Path.DirectorySeparatorChar)))))
            .Distinct(StringComparer.OrdinalIgnoreCase));
        info.HasPackagesConfig = File.Exists(System.IO.Path.Combine(folder, "packages.config"));

        var outputType = All("OutputType").Select(e => e.Value.Trim()).LastOrDefault() ?? "Library";
        info.Kind = info.TrueProperties.Contains("IsTestProject") || info.Packages.Contains("Microsoft.NET.Test.Sdk", StringComparer.OrdinalIgnoreCase)
            ? "test"
            : outputType.Equals("WinExe", StringComparison.OrdinalIgnoreCase) ? "desktop app"
            : outputType.Equals("Exe", StringComparison.OrdinalIgnoreCase) ? "executable"
            : "library";

        var findings = rules.Rules.ToDictionary(r => r.Id, r => new Finding(r));
        foreach (var rule in rules.Rules)
        {
            var finding = findings[rule.Id];
            switch (rule.Check)
            {
                case "legacy-project" when !info.SdkStyle:
                    finding.Add("project file");
                    break;
                case "packages-config" when info.HasPackagesConfig:
                    finding.Add("packages.config");
                    break;
                case "binary-reference":
                    info.BinaryReferences.ForEach(r => finding.Add("reference " + r));
                    break;
            }

            info.References.Where(r => rule.MatchesName(r, rule.References)).ToList().ForEach(r => finding.Add("reference " + r));
            info.Packages.Where(p => rule.MatchesName(p, rule.Packages)).ToList().ForEach(p => finding.Add("package " + p));
            rule.Properties.Where(info.TrueProperties.Contains).ToList().ForEach(p => finding.Add(p + " = true"));
        }

        foreach (var source in SourceFiles(folder, projectFolders))
        {
            var name = System.IO.Path.GetFileName(source);
            var isCode = name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
            var lines = File.ReadAllLines(source);
            if (isCode)
            {
                info.SourceFiles++;
                info.Lines += lines.Length;
            }

            var applicable = rules.Rules.Where(r => r.SourceRegexes.Length > 0 && r.AppliesToFile(name)).ToList();
            if (applicable.Count == 0)
            {
                continue;
            }

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (isCode && line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var rule in applicable)
                {
                    if (rule.SourceRegexes.Any(r => r.IsMatch(line)))
                    {
                        findings[rule.Id].Add(Relative(root, source) + ":" + (i + 1));
                    }
                }
            }
        }

        info.Findings.AddRange(rules.Rules.Select(r => findings[r.Id]).Where(f => f.Count > 0));
        return info;
    }

    /// <summary>Every file of the project folder, without build output and without folders of other projects.</summary>
    private static IEnumerable<string> SourceFiles(string folder, HashSet<string> projectFolders)
    {
        foreach (var file in Directory.GetFiles(folder).OrderBy(f => f, StringComparer.Ordinal))
        {
            yield return file;
        }

        foreach (var sub in Directory.GetDirectories(folder).OrderBy(f => f, StringComparer.Ordinal))
        {
            if (SkippedFolders.Contains(System.IO.Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase) || projectFolders.Contains(sub))
            {
                continue;
            }

            foreach (var file in SourceFiles(sub, projectFolders))
            {
                yield return file;
            }
        }
    }

    /// <summary>
    /// Waves: a project can move once every project it references is usable from .NET 8. Within a wave the
    /// projects without blockers come first, smallest effort first.
    /// </summary>
    private static void Order(List<ProjectInfo> projects)
    {
        var byPath = projects.ToDictionary(p => p.Path, StringComparer.OrdinalIgnoreCase);
        var moved = projects.Where(p => p.UsableFromNet8).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remaining = projects.Where(p => !p.UsableFromNet8).ToList();
        var wave = 0;
        var order = 0;
        while (remaining.Count > 0)
        {
            wave++;
            var ready = remaining.Where(p => p.ProjectReferences.All(r => moved.Contains(r) || !byPath.ContainsKey(r))).ToList();
            if (ready.Count == 0)
            {
                // A reference cycle: move the rest together.
                ready = remaining.ToList();
            }

            foreach (var project in ready)
            {
                project.Wave = wave;
                if (project.HasBlocker)
                {
                    project.BlockedBy.Add(project.Name);
                }

                foreach (var reference in project.ProjectReferences.Where(byPath.ContainsKey))
                {
                    project.BlockedBy.AddRange(byPath[reference].BlockedBy.Where(b => !project.BlockedBy.Contains(b)));
                }
            }

            foreach (var project in ready.OrderBy(p => p.BlockedBy.Count > 0).ThenBy(p => p.Points).ThenBy(p => p.Name, StringComparer.Ordinal))
            {
                project.Order = ++order;
            }

            moved.UnionWith(ready.Select(p => p.Path));
            remaining.RemoveAll(ready.Contains);
        }
    }

    private static string Relative(string root, string path)
    {
        return System.IO.Path.GetRelativePath(root, path).Replace('\\', '/');
    }
}
