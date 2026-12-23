using StationTerminal.Workflow.Runtime;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Workflow.Tests;

public class StationRunnerTests
{
    private static readonly string[] AllSteps = { "scan-order", "downtime", "scan-continue", "visual-check", "permission", "release" };

    [Fact]
    public void PartsGroupInTheConditionRunsTheVisualCheck()
    {
        var (result, _, plc) = Repo.Run(Repo.Station(Repo.SmallStation), Repo.Cycle("WO1"));
        Assert.Equal(CycleOutcome.IO, result.Outcome);
        Assert.Equal(AllSteps, result.ExecutedStepIds);
        Assert.Equal(new[] { "Release := 1", "Release := 0" }, plc.WriteLog);
        Assert.Equal("B-1", result.WorkerBadge);
    }

    [Fact]
    public void OtherPartsGroupSkipsTheVisualCheck()
    {
        var (result, _, _) = Repo.Run(Repo.Station(Repo.SmallStation), Repo.Cycle("WO2"));
        Assert.Equal(CycleOutcome.IO, result.Outcome);
        Assert.DoesNotContain("visual-check", result.ExecutedStepIds);
        var skipped = Assert.Single(result.Steps, s => s.StepId == "visual-check");
        Assert.Equal(StepStatus.Skipped, skipped.Status);
        Assert.Equal("parts group 1564_FSL is not in [1563_FSL]", skipped.Message);
    }

    [Fact]
    public void DefectMakesThePartNioAndNothingAfterItRuns()
    {
        var cycle = Repo.Cycle("WO1");
        cycle.VisualChecks.Add(new VisualCheckScript { Defects = { new DefectMark { Code = "02 Wrinkle", Position = "B3" } } });
        var (result, _, plc) = Repo.Run(Repo.Station(Repo.SmallStation), cycle);
        Assert.Equal(CycleOutcome.NIO, result.Outcome);
        Assert.Equal(new[] { "scan-order", "downtime", "scan-continue", "visual-check" }, result.ExecutedStepIds);
        Assert.Equal("defects: 02 Wrinkle at B3", result.Reason);
        Assert.Empty(plc.WriteLog);
    }

    [Fact]
    public void DefectOutsideTheGridAbortsTheCycle()
    {
        var cycle = Repo.Cycle("WO1");
        cycle.VisualChecks.Add(new VisualCheckScript { Defects = { new DefectMark { Code = "01 Stain", Position = "E1" } } });
        var (result, _, _) = Repo.Run(Repo.Station(Repo.SmallStation), cycle);
        Assert.Equal(CycleOutcome.Aborted, result.Outcome);
        Assert.Contains("outside the 4 x 4 grid", result.Reason);
    }

    [Fact]
    public void WorkerWithoutPermissionCannotReleaseThePart()
    {
        var (result, terminal, plc) = Repo.Run(Repo.Station(Repo.SmallStation), Repo.Cycle("WO1", worker: "B-2"));
        Assert.Equal(CycleOutcome.Aborted, result.Outcome);
        Assert.Equal("permission", result.ExecutedStepIds.Last());
        Assert.Equal(3, terminal.Messages.Count(m => m == "B-2 does not have permission quality-release"));
        Assert.Empty(plc.WriteLog);
    }

    [Fact]
    public void SecondBadgeWithPermissionIsAccepted()
    {
        var cycle = Repo.Cycle("WO2", worker: "B-2");
        cycle.Scans.Badge.AddRange(new[] { "B-2", "B-1" });
        var (result, _, _) = Repo.Run(Repo.Station(Repo.SmallStation), cycle);
        Assert.Equal(CycleOutcome.IO, result.Outcome);
        Assert.Equal("B-1", result.WorkerBadge);
        Assert.Equal(new[] { "B-2 does not have permission quality-release" }, result.Steps.Single(s => s.StepId == "permission").OperatorErrors);
    }

    [Fact]
    public void StopSignalNeedsAValidReleaseCode()
    {
        var cycle = Repo.Cycle("WO2");
        cycle.Plc["Stop"] = 1;
        cycle.Scans.ReleaseCode.AddRange(new[] { "1234", "4711" });
        var repository = Repo.Repository();
        var (result, _, plc) = Repo.Run(Repo.Station(Repo.SmallStation), cycle, repository);
        Assert.Equal(CycleOutcome.IO, result.Outcome);
        var downtime = result.Steps.Single(s => s.StepId == "downtime");
        Assert.Equal(new[] { "Wrong release code" }, downtime.OperatorErrors);
        Assert.Equal(0, plc.Read("Stop"));
        Assert.Equal(2, Assert.Single(repository.Downtimes).ReleaseAttempts);
    }

    [Fact]
    public void StopSignalWithoutAValidReleaseCodeAbortsTheCycle()
    {
        var cycle = Repo.Cycle("WO2");
        cycle.Plc["Stop"] = 1;
        cycle.Scans.ReleaseCode.Add("1234");
        var (result, _, _) = Repo.Run(Repo.Station(Repo.SmallStation), cycle);
        Assert.Equal(CycleOutcome.Aborted, result.Outcome);
        Assert.Equal("downtime not released", result.Reason);
    }

    [Fact]
    public void StopSignalDuringTheCycleIsHandledBeforeTheNextStep()
    {
        var cycle = Repo.Cycle("WO2");
        cycle.Scans.ReleaseCode.Add("4711");
        var terminal = new StopWhileScanningContinue(cycle);
        var station = Repo.Station(Repo.SmallStation);
        var plc = new SimulatedDeviceGateway(station.PlcTags, cycle.Plc, true);
        terminal.Plc = plc;
        var result = new StationRunner().RunCycle(station, terminal, plc, Repo.Repository(), new SimulatedClock());

        Assert.Equal(CycleOutcome.IO, result.Outcome);
        Assert.Equal(new[] { "scan-order", "downtime", "scan-continue", "downtime", "permission", "release" }, result.ExecutedStepIds);
        Assert.True(result.Steps.Where(s => s.StepId == "downtime").Last().Interrupt);
    }

    [Fact]
    public void MissingPlcAcknowledgementAbortsAfterTheTimeout()
    {
        var cycle = Repo.Cycle("WO2");
        cycle.AutoAck = false;
        var (result, _, plc) = Repo.Run(Repo.Station(Repo.SmallStation), cycle);
        Assert.Equal(CycleOutcome.Aborted, result.Outcome);
        Assert.Equal("PLC did not acknowledge on ReleaseAck within 2000 ms", result.Reason);
        Assert.Equal(new[] { "Release := 1", "Release := 0" }, plc.WriteLog);
    }

    [Fact]
    public void WrongWorkOrderScansAreRetried()
    {
        var cycle = Repo.Cycle("XX1");
        cycle.Scans.WorkOrder.AddRange(new[] { "WO404", "WO1" });
        var (result, _, _) = Repo.Run(Repo.Station(Repo.SmallStation), cycle);
        Assert.Equal(CycleOutcome.IO, result.Outcome);
        Assert.Equal(new[] { "XX1 is not a work order for OP1000", "Work order WO404 not found" }, result.Steps[0].OperatorErrors);
    }

    [Fact]
    public void ConditionOnASequenceSkipsItsChildren()
    {
        var station = Repo.Station("""
            {
              "workplace": "OP1001", "description": "Sequence test", "revision": 1,
              "plcTags": { "Current": "input:1" },
              "activities": [
                { "id": "scan-order", "type": "ScanWorkOrder", "parameters": { "barcodePattern": "^WO" } },
                { "id": "heater", "type": "Sequence", "when": { "partsGroup": ["1564_FSL"] }, "activities": [
                  { "id": "current", "type": "CheckPlcValue", "parameters": { "tag": "Current", "min": 1, "max": 5 } },
                  { "id": "note", "type": "ShowText", "parameters": { "text": "done" } } ] },
                { "id": "end", "type": "ShowText", "parameters": { "text": "end" } }
              ]
            }
            """);

        var (skipped, _, _) = Repo.Run(station, Repo.Cycle("WO1"));
        Assert.Equal(new[] { "scan-order", "end" }, skipped.ExecutedStepIds);
        Assert.Equal("condition on 'heater': parts group 1563_FSL is not in [1564_FSL]", skipped.Steps.Single(s => s.StepId == "current").Message);

        var cycle = Repo.Cycle("WO2");
        cycle.Plc["Current"] = 9;
        var (nio, _, _) = Repo.Run(station, cycle);
        Assert.Equal(CycleOutcome.NIO, nio.Outcome);
        Assert.Equal(new[] { "scan-order", "current" }, nio.ExecutedStepIds);
    }

    [Fact]
    public void EveryCycleIsRecorded()
    {
        var repository = Repo.Repository();
        Repo.Run(Repo.Station(Repo.SmallStation), Repo.Cycle("WO1"), repository);
        var record = Assert.Single(repository.Cycles);
        Assert.Equal("IO", record.Result);
        Assert.Equal("WO1", record.OrderBarcode);
        Assert.Equal(AllSteps.Length, record.Steps.Count);
    }

    private sealed class StopWhileScanningContinue(SimulatedCycle cycle) : ScriptedOperator(cycle)
    {
        public SimulatedDeviceGateway? Plc { get; set; }

        public override string RequestScan(ScanRequest request)
        {
            if (request.Kind == ScanKind.Continue)
            {
                Plc!.Set("Stop", 1);
            }

            return base.RequestScan(request);
        }
    }
}
