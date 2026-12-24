using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;
using StationTerminal.Workflow.Simulation;
using Xunit.Abstractions;

namespace StationTerminal.Workflow.Tests;

/// <summary>Every file under config/ is valid and every station's simulated cycles run as expected.</summary>
public class StationConfigTests(ITestOutputHelper output)
{
    public static TheoryData<string> Workplaces()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.GetFiles(StationConfigSet.BaseStationsFolder(Repo.Root), "*.json").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(path));
        }

        return data;
    }

    [Fact]
    public void AllConfigurationFilesAreValid()
    {
        var set = StationConfigSet.Load(Repo.Root);
        Assert.True(set.Issues.Count == 0, string.Join(Environment.NewLine, set.Issues));
        Assert.Equal(set.StationFileCount, set.Stations.Count);
        Assert.NotEmpty(set.Stations);
    }

    [Theory]
    [MemberData(nameof(Workplaces))]
    public void SimulatedCyclesRunAsExpected(string workplace)
    {
        var set = StationConfigSet.Load(Repo.Root);
        var station = Assert.Single(set.Stations, s => s.Workplace == workplace);
        Assert.True(set.Simulations.TryGetValue(workplace, out var simulation), "no simulated cycles for " + workplace);

        var replay = new CycleReplayer().Replay(station, simulation!);
        output.WriteLine(replay.Format());
        Assert.True(replay.Passed, replay.Format());
    }

    [Fact]
    public void EveryCatalogActivityHasAHandlerAndViceVersa()
    {
        var registry = ActivityHandlerRegistry.CreateDefault();
        var catalogTypes = Repo.Catalog.Types.Where(t => !t.IsContainer).Select(t => t.Type).Order().ToList();
        Assert.Equal(catalogTypes, registry.ActivityTypes.Order().ToList());
    }

    [Fact]
    public void EveryPlantOverlayRunsItsSimulatedCyclesAsExpected()
    {
        var set = StationConfigSet.Load(Repo.Root);
        Assert.True(File.Exists(Path.Combine(StationConfigSet.PlantsFolder(Repo.Root), "README.md")));
        foreach (var overlaid in set.Plants.SelectMany(p => p.Stations))
        {
            var replay = new CycleReplayer().Replay(overlaid.Station, overlaid.Simulation);
            output.WriteLine("Plant " + overlaid.Plant + ":");
            output.WriteLine(replay.Format());
            Assert.True(replay.Passed, replay.Format());
        }
    }
}
