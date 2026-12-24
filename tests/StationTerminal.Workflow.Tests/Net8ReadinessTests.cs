using StationTerminal.Net8Readiness;

namespace StationTerminal.Workflow.Tests;

/// <summary>net8readiness on a small made-up codebase with one example of each kind of project.</summary>
public sealed class Net8ReadinessTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "net8readiness-" + Guid.NewGuid().ToString("N"));
    private readonly Report report;

    public Net8ReadinessTests()
    {
        Write("lib/Lib.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net462</TargetFramework></PropertyGroup>
            </Project>
            """);
        // The fixture code is split inside its strings so that net8readiness, run on this repository,
        // does not report this test file as using the APIs it describes.
        Write("lib/Repository.cs", "using System.Data." + "SqlClient;\nclass Repository { void Save() { using (var scope = new Transaction" + "Scope()) { } } }");

        Write("legacy/Legacy.csproj", """
            <?xml version="1.0" encoding="utf-8"?>
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup>
                <OutputType>WinExe</OutputType>
                <TargetFrameworkVersion>v4.6.2</TargetFrameworkVersion>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="System.Activities" />
                <Reference Include="Vendor.Grid, Version=24.2.0.0, Culture=neutral">
                  <HintPath>..\lib\Vendor.Grid.dll</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        Write("legacy/packages.config", "<packages />");

        Write("server/Server.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net462</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="..\lib\Lib.csproj" /></ItemGroup>
            </Project>
            """);
        Write("server/Program.cs", "class Program { static void Main() { var host = new Service" + "Host(typeof(Program)); } }");
        Write("server/app.config", "<configuration><system.serviceModel></system.serviceModel></configuration>");
        Write("server/bin/Debug/Generated.cs", "class Old { Binary" + "Formatter f; }");

        Write("modern/Modern.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net462;net8.0</TargetFrameworks></PropertyGroup>
              <ItemGroup><ProjectReference Include="..\lib\Lib.csproj" /></ItemGroup>
            </Project>
            """);
        Write("modern/Notes.cs", "// using System.Activities; was removed\nclass Notes { }");

        report = Analyzer.Analyze(root, RuleSet.Load(Path.Combine(AppContext.BaseDirectory, "rules.json")));
    }

    public void Dispose()
    {
        Directory.Delete(root, true);
    }

    [Fact]
    public void ReadsTargetsAndKindsOfBothProjectFormats()
    {
        Assert.Equal(["net462"], Project("Legacy").TargetFrameworks);
        Assert.Equal("desktop app", Project("Legacy").Kind);
        Assert.False(Project("Legacy").SdkStyle);
        Assert.Equal("executable", Project("Server").Kind);
        Assert.Equal(["net462", "net8.0"], Project("Modern").TargetFrameworks);
        Assert.Equal(["Vendor.Grid"], Project("Legacy").BinaryReferences);
    }

    [Fact]
    public void FindsEachRuleWithItsEvidence()
    {
        Assert.Equal(["sql-client", "transaction-scope"], Ids("Lib"));
        Assert.Equal(["legacy-project", "packages-config", "binary-reference", "workflow-foundation"], Ids("Legacy"));
        Assert.Equal(["wcf-service-host", "wcf-config"], Ids("Server"));
        Assert.Empty(Ids("Modern"));

        var sql = Project("Lib").Findings.Single(f => f.Rule.Id == "sql-client");
        Assert.Equal(["lib/Repository.cs:1"], sql.Evidence);
        Assert.Contains("reference Vendor.Grid", Project("Legacy").Findings.Single(f => f.Rule.Id == "binary-reference").Evidence);
    }

    [Fact]
    public void RatesEffortFromPointsAndBlockers()
    {
        Assert.Equal("M", Project("Lib").Effort);
        Assert.Equal("XL", Project("Legacy").Effort);
        Assert.True(Project("Legacy").HasBlocker);
        Assert.Equal("M", Project("Server").Effort);
        Assert.Equal("Done", Project("Modern").Effort);
    }

    [Fact]
    public void OrdersByReferencesThenBlockersThenEffort()
    {
        Assert.Equal((1, 1), (Project("Lib").Wave, Project("Lib").Order));
        Assert.Equal((1, 2), (Project("Legacy").Wave, Project("Legacy").Order));
        Assert.Equal((2, 3), (Project("Server").Wave, Project("Server").Order));
        Assert.Equal(0, Project("Modern").Wave);
    }

    [Fact]
    public void WritesTheReportAsMarkdown()
    {
        var markdown = MarkdownReport.Write(report);
        Assert.Contains("| 3 (wave 2) | `Server` | executable | net462 |", markdown);
        Assert.Contains("3. `Server` (M): after `Lib`", markdown);
        Assert.Contains("2. `Legacy` (XL): blocked by Windows Workflow Foundation", markdown);
        Assert.Contains("| done | `Modern` |", markdown);
    }

    private ProjectInfo Project(string name) => report.Projects.Single(p => p.Name == name);

    private string[] Ids(string name) => Project(name).Findings.Select(f => f.Rule.Id).ToArray();

    private void Write(string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
