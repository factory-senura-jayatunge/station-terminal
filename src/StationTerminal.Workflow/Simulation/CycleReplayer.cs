using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.Workflow.Simulation
{
    /// <summary>Runs a station's simulated cycles and compares each with what the simulation file expects.</summary>
    public sealed class CycleReplayer
    {
        private readonly ICycleRunner runner;

        public CycleReplayer(ICycleRunner runner = null)
        {
            this.runner = runner ?? new StationRunner();
        }

        public StationReplay Replay(StationDefinition station, StationSimulation simulation)
        {
            var repository = InMemoryProductionRepository.FromSimulation(simulation);
            var replay = new StationReplay(station);
            foreach (var cycle in simulation.Cycles)
            {
                var terminal = new ScriptedOperator(cycle);
                var plc = new SimulatedDeviceGateway(station.PlcTags, cycle.Plc, cycle.AutoAck);
                var result = runner.RunCycle(station, terminal, plc, repository, new SimulatedClock());
                replay.Cycles.Add(new CycleReplay(cycle, result, plc.WriteLog, Compare(cycle.Expect, result)));
            }

            return replay;
        }

        private static IList<string> Compare(CycleExpectation expect, CycleResult result)
        {
            var mismatches = new List<string>();
            if (expect == null)
            {
                return mismatches;
            }

            if (!string.Equals(expect.Result, result.Outcome.ToString(), StringComparison.Ordinal))
            {
                mismatches.Add("expected result " + expect.Result + " but got " + result.Outcome
                    + (result.Reason == null ? string.Empty : " (" + result.Reason + ")"));
            }

            var ran = result.ExecutedStepIds;
            if (!expect.Steps.SequenceEqual(ran))
            {
                mismatches.Add("expected steps " + string.Join(", ", expect.Steps) + " but ran " + string.Join(", ", ran));
            }

            return mismatches;
        }
    }

    public sealed class StationReplay
    {
        public StationReplay(StationDefinition station)
        {
            Station = station;
            Cycles = new List<CycleReplay>();
        }

        public StationDefinition Station { get; private set; }
        public List<CycleReplay> Cycles { get; private set; }

        public bool Passed
        {
            get { return Cycles.All(c => c.Mismatches.Count == 0); }
        }

        /// <summary>The executed step order of every cycle, as printed by the validation tool.</summary>
        public string Format()
        {
            var text = new StringBuilder();
            text.AppendLine(Station.Workplace + "  " + Station.Description + "  (revision " + Station.Revision.ToString(CultureInfo.InvariantCulture) + ")");
            var traces = Cycles.SelectMany(c => c.Result.Steps).ToList();
            var idWidth = Math.Max(28, traces.Select(t => t.StepId.Length + (t.Interrupt ? 14 : 0)).DefaultIfEmpty(0).Max());
            var titleWidth = Math.Max(26, traces.Select(t => t.Title.Length).DefaultIfEmpty(0).Max());
            var number = 0;
            foreach (var cycle in Cycles)
            {
                number++;
                var result = cycle.Result;
                text.AppendLine("  Cycle " + number + ": " + cycle.Cycle.Name);
                var order = result.Order;
                text.AppendLine("    order " + (order == null ? "none" : order.Barcode + ", parts group " + order.PartsGroup)
                    + (cycle.Cycle.Worker == null ? string.Empty : ", logged-in worker " + cycle.Cycle.Worker));

                var step = 0;
                foreach (var trace in result.Steps)
                {
                    var skipped = trace.Status == StepStatus.Skipped;
                    var index = skipped ? "   " : (++step).ToString(CultureInfo.InvariantCulture).PadLeft(2) + ".";
                    var id = trace.StepId + (trace.Interrupt ? " (stop signal)" : string.Empty);
                    text.AppendLine("    " + index + " " + id.PadRight(idWidth) + " " + trace.Title.PadRight(titleWidth) + " "
                        + StatusText(trace.Status).PadRight(8) + " " + trace.Message);
                    foreach (var error in trace.OperatorErrors)
                    {
                        text.AppendLine("           operator saw: " + error);
                    }
                }

                if (cycle.PlcWrites.Count > 0)
                {
                    text.AppendLine("    PLC writes: " + string.Join(", ", cycle.PlcWrites));
                }

                var expected = cycle.Cycle.Expect == null ? string.Empty : " (expected " + cycle.Cycle.Expect.Result + ")";
                text.AppendLine("    result: " + result.Outcome + expected + (result.Reason == null ? string.Empty : ": " + result.Reason));
                foreach (var mismatch in cycle.Mismatches)
                {
                    text.AppendLine("    MISMATCH: " + mismatch);
                }
            }

            return text.ToString();
        }

        private static string StatusText(StepStatus status)
        {
            switch (status)
            {
                case StepStatus.Ok: return "OK";
                case StepStatus.Nio: return "NIO";
                case StepStatus.Aborted: return "ABORTED";
                default: return "skipped";
            }
        }
    }

    public sealed class CycleReplay
    {
        public CycleReplay(SimulatedCycle cycle, CycleResult result, IList<string> plcWrites, IList<string> mismatches)
        {
            Cycle = cycle;
            Result = result;
            PlcWrites = plcWrites;
            Mismatches = mismatches;
        }

        public SimulatedCycle Cycle { get; private set; }
        public CycleResult Result { get; private set; }
        public IList<string> PlcWrites { get; private set; }
        public IList<string> Mismatches { get; private set; }
    }
}
