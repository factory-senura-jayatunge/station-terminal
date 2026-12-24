using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Workflow.Tests;

internal static class Repo
{
    public static string Root { get; } = ConfigLocator.FindRepositoryRoot(AppContext.BaseDirectory)
        ?? throw new InvalidOperationException("config/catalog not found above " + AppContext.BaseDirectory);

    private static readonly Lazy<ActivityCatalog> LazyCatalog = new(() =>
    {
        var issues = new List<ValidationIssue>();
        var catalog = StationConfigSet.LoadCatalog(Root, issues);
        Assert.Empty(issues);
        return catalog;
    });

    public static ActivityCatalog Catalog => LazyCatalog.Value;

    public static StationDefinition Station(string json)
    {
        var issues = new List<ValidationIssue>();
        var station = StationLoader.ParseText(json, "test.json", Catalog, issues);
        Assert.True(issues.Count == 0, string.Join(Environment.NewLine, issues));
        return station!;
    }

    public static List<ValidationIssue> Issues(string json)
    {
        var issues = new List<ValidationIssue>();
        StationLoader.ParseText(json, "test.json", Catalog, issues);
        return issues;
    }

    /// <summary>A small station: scan order, downtime, a visual check for 1563_FSL, permission check, release.</summary>
    public const string SmallStation = """
        {
          "workplace": "OP1000",
          "description": "Test station",
          "revision": 1,
          "plcTags": { "Stop": "coil:1", "Release": "coil:2", "ReleaseAck": "discrete:2" },
          "activities": [
            { "id": "scan-order", "type": "ScanWorkOrder", "parameters": { "barcodePattern": "^WO" } },
            { "id": "downtime", "type": "DowntimeHandling", "parameters": { "stopTag": "Stop" } },
            { "id": "scan-continue", "type": "ScanContinue", "parameters": { "continueCode": "GO" } },
            { "id": "visual-check", "type": "VisualCheck", "when": { "partsGroup": ["1563_FSL"] },
              "parameters": { "image": "seat", "gridRows": 4, "gridColumns": 4, "defects": ["01 Stain", "02 Wrinkle"] } },
            { "id": "permission", "type": "CheckWorkerPermission", "parameters": { "permission": "quality-release" } },
            { "id": "release", "type": "ReleasePart", "parameters": { "releaseTag": "Release", "ackTag": "ReleaseAck" } }
          ]
        }
        """;

    public static InMemoryProductionRepository Repository()
    {
        var repository = new InMemoryProductionRepository();
        repository.AddOrder(new WorkOrder { Barcode = "WO1", PartsGroup = "1563_FSL", SequenceNumber = "1", ProductionNumber = "1" });
        repository.AddOrder(new WorkOrder { Barcode = "WO2", PartsGroup = "1564_FSL", SequenceNumber = "2", ProductionNumber = "2" });
        repository.AddWorker("B-1", new[] { "quality-release" });
        repository.AddWorker("B-2", new[] { "assembly" });
        repository.AddReleaseCode("OP1000", "4711");
        return repository;
    }

    public static (CycleResult Result, ScriptedOperator Operator, SimulatedDeviceGateway Plc) Run(
        StationDefinition station, SimulatedCycle cycle, InMemoryProductionRepository? repository = null, ScriptedOperator? terminal = null)
    {
        terminal ??= new ScriptedOperator(cycle);
        var plc = new SimulatedDeviceGateway(station.PlcTags, cycle.Plc, cycle.AutoAck);
        var result = new StationRunner().RunCycle(station, terminal, plc, repository ?? Repository(), new SimulatedClock());
        return (result, terminal, plc);
    }

    public static SimulatedCycle Cycle(string order, string worker = "B-1") => new()
    {
        Name = "test",
        Worker = worker,
        Scans = new ScriptedScans { WorkOrder = { order } },
    };

    public static void CopyDirectory(string from, string to)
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
