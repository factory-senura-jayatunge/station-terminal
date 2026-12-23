using System;
using System.Collections.Generic;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.Workflow.Simulation
{
    /// <summary>
    /// Simulated cycles for one station (config/simulation/&lt;workplace&gt;.json): the orders, workers and
    /// release codes the in-memory database holds, and per cycle the scans, PLC values and expected steps.
    /// </summary>
    public sealed class StationSimulation
    {
        public StationSimulation()
        {
            Orders = new List<SimulatedOrder>();
            Workers = new List<SimulatedWorker>();
            ReleaseCodes = new List<string>();
            Cycles = new List<SimulatedCycle>();
        }

        public string Workplace { get; set; }
        public List<SimulatedOrder> Orders { get; set; }
        public List<SimulatedWorker> Workers { get; set; }
        public List<string> ReleaseCodes { get; set; }
        public List<SimulatedCycle> Cycles { get; set; }
    }

    public sealed class SimulatedOrder
    {
        public string Barcode { get; set; }
        public string SequenceNumber { get; set; }
        public string ProductionNumber { get; set; }
        public DateTime NeedsTime { get; set; }
        public string PartsGroup { get; set; }
        public string Model { get; set; }
    }

    public sealed class SimulatedWorker
    {
        public SimulatedWorker()
        {
            Permissions = new List<string>();
        }

        public string Badge { get; set; }
        public string Name { get; set; }
        public List<string> Permissions { get; set; }
    }

    public sealed class SimulatedCycle
    {
        public SimulatedCycle()
        {
            Scans = new ScriptedScans();
            VisualChecks = new List<VisualCheckScript>();
            Plc = new Dictionary<string, int>();
            AutoAck = true;
        }

        public string Name { get; set; }

        /// <summary>The worker logged in at the terminal; scanned at permission checks unless scans.badge says otherwise.</summary>
        public string Worker { get; set; }

        public ScriptedScans Scans { get; set; }
        public List<VisualCheckScript> VisualChecks { get; set; }

        /// <summary>PLC tag values at the start of the cycle, by the station's tag names.</summary>
        public Dictionary<string, int> Plc { get; set; }

        /// <summary>When true, the simulated PLC sets &lt;Tag&gt;Ack whenever the terminal writes &lt;Tag&gt;.</summary>
        public bool AutoAck { get; set; }

        public CycleExpectation Expect { get; set; }
    }

    public sealed class ScriptedScans
    {
        public ScriptedScans()
        {
            WorkOrder = new List<string>();
            Continue = new List<string>();
            Badge = new List<string>();
            ReleaseCode = new List<string>();
        }

        public List<string> WorkOrder { get; set; }

        /// <summary>When empty, the operator scans the code the step expects.</summary>
        public List<string> Continue { get; set; }

        /// <summary>When empty, the operator scans the logged-in worker's badge.</summary>
        public List<string> Badge { get; set; }

        public List<string> ReleaseCode { get; set; }
    }

    public sealed class VisualCheckScript
    {
        public VisualCheckScript()
        {
            Defects = new List<DefectMark>();
        }

        public List<DefectMark> Defects { get; set; }
    }

    public sealed class CycleExpectation
    {
        public CycleExpectation()
        {
            Steps = new List<string>();
        }

        /// <summary>IO, NIO or Aborted.</summary>
        public string Result { get; set; }

        /// <summary>Ids of the steps that run, in order.</summary>
        public List<string> Steps { get; set; }
    }
}
