using Newtonsoft.Json.Linq;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Diagrams;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Workflow.Tests;

/// <summary>Plant overlays on a copy of the repository configuration.</summary>
public sealed class PlantOverlayTests : IDisposable
{
    private const string SkipVisualCheck = """
        {
          "workplace": "OP9100",
          "note": "Plant B checks the cover at an earlier station",
          "line": "Front seats, line 3",
          "remove": ["visual-check"]
        }
        """;

    private readonly string root = Directory.CreateTempSubdirectory("plant-overlay-").FullName;

    public PlantOverlayTests()
    {
        Repo.CopyDirectory(Path.Combine(Repo.Root, "config"), Path.Combine(root, "config"));

        // Each test writes the overlays it needs; the repository's own plants must not leak in.
        foreach (var plant in Directory.GetDirectories(StationConfigSet.PlantsFolder(root)))
        {
            Directory.Delete(plant, recursive: true);
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void RemovedActivityIsGoneAtThePlantOnly()
    {
        WritePlantB(SkipVisualCheck, WithoutVisualCheck());
        var set = StationConfigSet.Load(root);
        Assert.True(set.Issues.Count == 0, string.Join(Environment.NewLine, set.Issues));

        var overlaid = Assert.Single(Assert.Single(set.Plants).Stations);
        Assert.Equal("plant-b", overlaid.Plant);
        Assert.Null(overlaid.Station.Find("visual-check"));
        Assert.Equal("Front seats, line 3", overlaid.Station.Line);
        Assert.Equal(new[] { "line is \"Front seats, line 3\"", "removes visual-check" }, overlaid.Changes);
        Assert.True(overlaid.HasOwnSimulation);
        Assert.True(new CycleReplayer().Replay(overlaid.Station, overlaid.Simulation).Passed);

        var baseStation = Assert.Single(set.Stations, s => s.Workplace == "OP9100");
        Assert.NotNull(baseStation.Find("visual-check"));
        Assert.Equal("Front seats, line 1", baseStation.Line);
    }

    [Fact]
    public void BaseSimulationThatExpectsARemovedActivityFails()
    {
        WritePlantB(SkipVisualCheck);
        var issues = StationConfigSet.Load(root).Issues;
        Assert.NotEmpty(issues);
        Assert.All(issues, issue =>
        {
            Assert.Equal("config/stations/plants/plant-b/OP9100.json", issue.File);
            Assert.Contains("the base simulation config/simulation/OP9100.json does not fit plant plant-b", issue.Message);
            Assert.Contains("expect.steps names 'visual-check'", issue.Message);
            Assert.Contains("add config/stations/plants/plant-b/simulation/OP9100.json", issue.Message);
        });
    }

    [Fact]
    public void InsertsAndParameterChangesAreMerged()
    {
        WritePlantB("""
            {
              "workplace": "OP9100",
              "note": "Plant B scans the cover label and uses its own continue code",
              "insert": [
                { "after": "order-detail", "activity": { "id": "scan-cover", "type": "ScanContinue", "title": "Scan cover label", "parameters": { "continueCode": "COVER" } } }
              ],
              "parameters": { "scan-continue": { "continueCode": "WEITER", "prompt": null } }
            }
            """);
        var set = StationConfigSet.Load(root);
        Assert.True(set.Issues.Count == 0, string.Join(Environment.NewLine, set.Issues));
        var overlaid = Assert.Single(Assert.Single(set.Plants).Stations);
        Assert.Equal(new[] { "changes scan-continue (continueCode, prompt)", "adds scan-cover after order-detail" }, overlaid.Changes);
        Assert.False(overlaid.HasOwnSimulation);
        var station = overlaid.Station;

        // The base cycles do not expect the inserted step, so replaying them at the plant fails.
        var replay = new CycleReplayer().Replay(station, overlaid.Simulation);
        Assert.False(replay.Passed);
        Assert.Contains("expected steps scan-order, downtime, order-detail, scan-continue", replay.Format());

        Assert.Equal(new[] { "scan-order", "downtime", "order-detail", "scan-cover", "scan-continue", "visual-check", "release" }, station.Steps().Select(s => s.Id));
        Assert.Equal("WEITER", station.Find("scan-continue")!.GetString("continueCode"));
        var promptDefault = Repo.Catalog.Find("ScanContinue").FindParameter("prompt").Default;
        Assert.Equal(promptDefault == null ? null : (string?)promptDefault, station.Find("scan-continue")!.GetString("prompt"));
        Assert.NotEqual("Check the details, then scan Continue", station.Find("scan-continue")!.GetString("prompt"));

        var diff = StationDiff.Compare(Assert.Single(set.Stations, s => s.Workplace == "OP9100"), station);
        Assert.Equal(new[] { "scan-cover" }, diff.Added);
        Assert.Equal(new[] { "scan-continue" }, diff.Changed);
    }

    [Fact]
    public void MergedStationIsValidatedAgainstTheCatalog()
    {
        WritePlantB("""
            { "workplace": "OP9100", "note": "x", "parameters": { "release": { "releaseTag": "Missing" } } }
            """);
        var issue = Assert.Single(StationConfigSet.Load(root).Issues);
        Assert.Equal("config/stations/plants/plant-b/OP9100.json", issue.File);
        Assert.StartsWith("after applying the overlay to config/stations/base/OP9100.json: activity 'release'", issue.Message);
        Assert.Contains("Missing", issue.Message);
    }

    [Theory]
    [InlineData("plant-b/OP9100.json", """{ "workplace": "OP9100", "note": "x", "remove": ["nope"] }""", "cannot remove 'nope': the station has no such activity")]
    [InlineData("plant-b/OP9100.json", """{ "workplace": "OP9100", "note": "x", "replace": [] }""", "unknown key 'replace'")]
    [InlineData("plant-b/OP9100.json", """{ "workplace": "OP9100", "remove": ["visual-check"] }""", "'note' is missing")]
    [InlineData("plant-b/OP9100.json", """{ "workplace": "OP9000", "note": "x" }""", "does not match the file name OP9100.json")]
    [InlineData("plant-b/OP1234.json", """{ "workplace": "OP1234", "note": "x" }""", "there is no base station config/stations/base/OP1234.json")]
    [InlineData("plant-b/OP9100.json", """{ "workplace": "OP9100", "note": "x", "insert": [ { "after": "release", "before": "release", "activity": {} } ] }""", "exactly one of 'after' and 'before'")]
    [InlineData("OP9100.json", """{ "workplace": "OP9100", "note": "x" }""", "an overlay goes in its plant's folder")]
    [InlineData("Plant_B/OP9100.json", """{ "workplace": "OP9100", "note": "x" }""", "plant folder names are lower-case")]
    [InlineData("plant-b/simulation/OP9000.json", "{}", "no overlay config/stations/plants/plant-b/OP9000.json")]
    [InlineData("plant-b/extra/OP9100.json", "{}", "a plant folder holds <workplace>.json overlays and simulation/<workplace>.json")]
    public void OverlayProblemsAreReported(string file, string json, string expected)
    {
        Write("config/stations/plants/" + file, json);
        var issues = StationConfigSet.Load(root).Issues;
        Assert.Contains(issues, i => i.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateReplaysTheBaseStationAndThePlant()
    {
        WritePlantB(SkipVisualCheck, WithoutVisualCheck());
        var output = new StringWriter();
        var exit = StationCheck.Run(new[] { "validate", "--replay", "--station", "OP9100", "--plant", "plant-b", "--root", root }, output, new StringWriter());
        var text = output.ToString();
        Assert.True(exit == 0, text);
        Assert.Contains("OK    config/stations/plants/plant-b/OP9100.json  plant plant-b: OP9100 revision 1", text);
        Assert.Contains("Plant plant-b: config/stations/plants/plant-b/OP9100.json applied to config/stations/base/OP9100.json", text);
        Assert.Contains("1 plant overlay(s) valid (plant-b: OP9100)", text);

        var plantPart = text[text.IndexOf("Plant plant-b:", StringComparison.Ordinal)..];
        Assert.Contains(" 5. visual-check ", text[..text.IndexOf("Plant plant-b:", StringComparison.Ordinal)]);
        Assert.DoesNotContain("visual-check", plantPart);
    }

    [Fact]
    public void ValidateSaysWhenAPlantRunsTheBaseRelease()
    {
        var output = new StringWriter();
        Assert.Equal(0, StationCheck.Run(new[] { "validate", "--plant", "plant-a", "--root", root }, output, new StringWriter()));
        Assert.Contains("NOTE  plant plant-a has no overlays", output.ToString());
        Assert.Equal(2, StationCheck.Run(new[] { "validate", "--plant", "Plant A", "--root", root }, new StringWriter(), new StringWriter()));
    }

    [Fact]
    public void ExportWritesWhatThePlantRuns()
    {
        WritePlantB(SkipVisualCheck, WithoutVisualCheck());
        var outB = Path.Combine(root, "out-b");
        var output = new StringWriter();
        Assert.Equal(0, StationCheck.Run(new[] { "export", "--plant", "plant-b", "--out", outB, "--root", root }, output, new StringWriter()));
        Assert.Contains("OP9100  revision 1 with config/stations/plants/plant-b/OP9100.json: line is \"Front seats, line 3\", removes visual-check", output.ToString());

        var exported = StationConfigSet.Load(outB);
        Assert.True(exported.Issues.Count == 0, string.Join(Environment.NewLine, exported.Issues));
        Assert.Empty(exported.Plants);
        Assert.Null(Assert.Single(exported.Stations, s => s.Workplace == "OP9100").Find("visual-check"));
        Assert.True(new CycleReplayer().Replay(exported.Stations.Single(s => s.Workplace == "OP9100"), exported.Simulations["OP9100"]).Passed);
        Assert.Equal(File.ReadAllText(Path.Combine(root, "config/stations/base/OP9000.json")), File.ReadAllText(Path.Combine(outB, "config/stations/base/OP9000.json")));
        var manifest = JObject.Parse(File.ReadAllText(Path.Combine(outB, "config/plant.json")));
        Assert.Equal("plant-b", (string?)manifest["plant"]);
        Assert.Equal("OP9100", (string?)manifest["overlays"]![0]!["workplace"]);

        var outA = Path.Combine(root, "out-a");
        Assert.Equal(0, StationCheck.Run(new[] { "export", "--plant", "plant-a", "--out", outA, "--root", root }, new StringWriter(), new StringWriter()));
        foreach (var file in Directory.GetFiles(Path.Combine(root, "config/stations/base")))
        {
            Assert.Equal(File.ReadAllText(file), File.ReadAllText(Path.Combine(outA, "config/stations/base", Path.GetFileName(file))));
        }

        Assert.Equal(2, StationCheck.Run(new[] { "export", "--plant", "plant-a", "--out", outA, "--root", root }, new StringWriter(), new StringWriter()));
    }

    [Fact]
    public void ExportRefusesAnInvalidConfiguration()
    {
        WritePlantB(SkipVisualCheck);
        var error = new StringWriter();
        Assert.Equal(1, StationCheck.Run(new[] { "export", "--plant", "plant-a", "--out", Path.Combine(root, "out"), "--root", root }, new StringWriter(), error));
        Assert.Contains("Nothing exported", error.ToString());
        Assert.False(Directory.Exists(Path.Combine(root, "out")));
    }

    [Fact]
    public void MermaidDrawsThePlantsWorkflow()
    {
        WritePlantB(SkipVisualCheck, WithoutVisualCheck());
        var output = new StringWriter();
        var exit = StationCheck.Run(new[] { "mermaid", "OP9100", "--plant", "plant-b", "--base", Path.Combine(root, "config/stations/base/OP9100.json"), "--root", root }, output, new StringWriter());
        Assert.Equal(0, exit);
        Assert.DoesNotContain("s_visual_check", output.ToString());
        Assert.Contains("Removed: visual-check.", output.ToString());
    }

    private void WritePlantB(string overlay, string? simulation = null)
    {
        Write("config/stations/plants/plant-b/OP9100.json", overlay);
        if (simulation != null)
        {
            Write("config/stations/plants/plant-b/simulation/OP9100.json", simulation);
        }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>The base OP9100 cycles without the visual check: the NIO cycle goes, the others skip the step.</summary>
    private string WithoutVisualCheck()
    {
        var simulation = JObject.Parse(File.ReadAllText(Path.Combine(root, "config/simulation/OP9100.json")));
        var cycles = (JArray)simulation["cycles"]!;
        foreach (var cycle in cycles.Where(c => c["visualChecks"] != null).ToList())
        {
            cycle.Remove();
        }

        foreach (var steps in cycles.Select(c => (JArray)c["expect"]!["steps"]!))
        {
            steps.Where(s => (string?)s == "visual-check").ToList().ForEach(s => s.Remove());
        }

        return simulation.ToString();
    }
}
