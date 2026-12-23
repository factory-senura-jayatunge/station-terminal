using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Diagrams;

namespace StationTerminal.Workflow.Tests;

public class DiagramAndToolTests
{
    [Fact]
    public void ConditionBecomesADecisionAndChecksCanEndInNio()
    {
        var mermaid = MermaidRenderer.Render(Repo.Station(Repo.SmallStation));
        Assert.StartsWith("flowchart TD", mermaid);
        Assert.Contains("c_s_visual_check{\"Parts group 1563_FSL?\"}", mermaid);
        Assert.Contains("s_scan_continue --> c_s_visual_check", mermaid);
        Assert.Contains("c_s_visual_check -- yes --> s_visual_check", mermaid);
        Assert.Contains("c_s_visual_check -- no --> s_permission", mermaid);
        Assert.Contains("s_visual_check --> s_permission", mermaid);
        Assert.Contains("s_visual_check -. NIO .-> nio", mermaid);
        Assert.Contains("s_release --> done", mermaid);
    }

    [Fact]
    public void DiffHighlightsAddedAndChangedActivities()
    {
        var before = Repo.Station(Repo.SmallStation.Replace(
            "{ \"id\": \"permission\", \"type\": \"CheckWorkerPermission\", \"parameters\": { \"permission\": \"quality-release\" } },", string.Empty));
        var after = Repo.Station(Repo.SmallStation.Replace("\"continueCode\": \"GO\"", "\"continueCode\": \"GO-ON\""));
        var diff = StationDiff.Compare(before, after);
        Assert.Equal(new[] { "permission" }, diff.Added);
        Assert.Equal(new[] { "scan-continue" }, diff.Changed);
        Assert.Empty(diff.Removed);

        var mermaid = MermaidRenderer.Render(after, diff.NodeClasses());
        Assert.Contains("class s_permission added", mermaid);
        Assert.Contains("class s_scan_continue changed", mermaid);
    }

    [Fact]
    public void ValidateCommandPassesOnTheRepositoryConfiguration()
    {
        var output = new StringWriter();
        var exit = StationCheck.Run(new[] { "validate", "--replay", "--root", Repo.Root }, output, new StringWriter());
        Assert.True(exit == 0, output.ToString());
        Assert.Contains("PASSED:", output.ToString());
    }

    [Fact]
    public void ValidateCommandFailsOnABrokenStationFile()
    {
        var root = Directory.CreateTempSubdirectory("stationcheck-").FullName;
        try
        {
            CopyDirectory(Path.Combine(Repo.Root, "config"), Path.Combine(root, "config"));
            var path = Path.Combine(root, "config", "stations", "base", "OP9000.json");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"ShowOrderDetail\"", "\"ShowOrderDetails\""));

            var output = new StringWriter();
            var exit = StationCheck.Run(new[] { "validate", "--root", root }, output, new StringWriter());
            Assert.Equal(1, exit);
            Assert.Contains("ERROR config/stations/base/OP9000.json:", output.ToString());
            Assert.Contains("unknown activity type 'ShowOrderDetails'", output.ToString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MermaidCommandPrintsAFencedDiagram()
    {
        var output = new StringWriter();
        var exit = StationCheck.Run(new[] { "mermaid", "OP9100", "--root", Repo.Root }, output, new StringWriter());
        Assert.Equal(0, exit);
        Assert.StartsWith("```mermaid", output.ToString());
        Assert.Contains("Parts group 1563_FSR?", output.ToString());
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(dir.Replace(from, to));
        }

        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, file.Replace(from, to));
        }
    }
}
