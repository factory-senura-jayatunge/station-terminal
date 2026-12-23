using System;
using System.Collections.Generic;
using System.Linq;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.Workflow.Simulation
{
    /// <summary>An operator who answers from a cycle script.</summary>
    public class ScriptedOperator : IOperatorTerminal
    {
        private readonly Queue<string> workOrders;
        private readonly Queue<string> continues;
        private readonly Queue<string> badges;
        private readonly Queue<string> releaseCodes;
        private readonly Queue<VisualCheckScript> visualChecks;
        private readonly string worker;

        public ScriptedOperator(SimulatedCycle cycle)
        {
            var scans = cycle.Scans ?? new ScriptedScans();
            workOrders = new Queue<string>(scans.WorkOrder);
            continues = new Queue<string>(scans.Continue);
            badges = new Queue<string>(scans.Badge);
            releaseCodes = new Queue<string>(scans.ReleaseCode);
            visualChecks = new Queue<VisualCheckScript>(cycle.VisualChecks);
            worker = cycle.Worker;
            Messages = new List<string>();
        }

        /// <summary>Everything the terminal showed as text, in order.</summary>
        public List<string> Messages { get; private set; }

        public virtual string RequestScan(ScanRequest request)
        {
            switch (request.Kind)
            {
                case ScanKind.WorkOrder:
                    return workOrders.Count > 0 ? workOrders.Dequeue() : null;
                case ScanKind.Continue:
                    return continues.Count > 0 ? continues.Dequeue() : request.ExpectedCode;
                case ScanKind.Badge:
                    return badges.Count > 0 ? badges.Dequeue() : worker;
                case ScanKind.ReleaseCode:
                    return releaseCodes.Count > 0 ? releaseCodes.Dequeue() : null;
                default:
                    return null;
            }
        }

        public virtual VisualCheckResult RequestVisualCheck(VisualCheckRequest request)
        {
            var result = new VisualCheckResult();
            if (visualChecks.Count > 0)
            {
                foreach (var mark in visualChecks.Dequeue().Defects)
                {
                    result.Defects.Add(mark);
                }
            }

            return result;
        }

        public virtual bool RequestConfirm(string prompt)
        {
            return true;
        }

        public virtual void CycleStarted(StationDefinition station) { }
        public virtual void StepStarted(ActivityNode node) { }
        public virtual void StepFinished(ActivityNode node, StepOutcome outcome) { }
        public virtual void OrderLoaded(WorkOrder order) { }
        public virtual void ShowOrderDetail(WorkOrder order, IList<string> fields) { }
        public virtual void CycleFinished(CycleResult result) { }

        public virtual void ShowDowntime(string text)
        {
            Messages.Add(text);
        }

        public virtual void ShowMessage(string text)
        {
            Messages.Add(text);
        }

        public virtual void ShowError(string text)
        {
            Messages.Add(text);
        }
    }

    /// <summary>
    /// PLC tags in memory, addressed by the station's tag names. With auto-ack, writing a value to
    /// &lt;Tag&gt; sets &lt;Tag&gt;Ack to match, like a PLC program confirming a handshake.
    /// </summary>
    public sealed class SimulatedDeviceGateway : IDeviceGateway
    {
        private readonly object gate = new object();
        private readonly IReadOnlyDictionary<string, string> tags;
        private readonly Dictionary<string, int> values = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly bool autoAck;
        private readonly List<string> writeLog = new List<string>();

        public SimulatedDeviceGateway(IReadOnlyDictionary<string, string> tags, IDictionary<string, int> initialValues, bool autoAck)
        {
            this.tags = tags;
            this.autoAck = autoAck;
            foreach (var tag in tags.Keys)
            {
                values[tag] = 0;
            }

            if (initialValues != null)
            {
                foreach (var pair in initialValues)
                {
                    Check(pair.Key);
                    values[pair.Key] = pair.Value;
                }
            }
        }

        /// <summary>Every write the terminal made, as "Tag := value".</summary>
        public IList<string> WriteLog
        {
            get { lock (gate) { return writeLog.ToList(); } }
        }

        public int Read(string tag)
        {
            lock (gate)
            {
                Check(tag);
                return values[tag];
            }
        }

        public void Write(string tag, int value)
        {
            lock (gate)
            {
                Check(tag);
                values[tag] = value;
                writeLog.Add(tag + " := " + value);
                var ack = tag + "Ack";
                if (autoAck && tags.ContainsKey(ack))
                {
                    values[ack] = value != 0 ? 1 : 0;
                }
            }
        }

        /// <summary>Changes a value from the PLC side, for example a stop signal from the line.</summary>
        public void Set(string tag, int value)
        {
            lock (gate)
            {
                Check(tag);
                values[tag] = value;
            }
        }

        private void Check(string tag)
        {
            if (!tags.ContainsKey(tag))
            {
                throw new InvalidOperationException("unknown PLC tag '" + tag + "'");
            }
        }
    }

    public sealed class InMemoryProductionRepository : IProductionRepository
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, WorkOrder> orders = new Dictionary<string, WorkOrder>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> permissions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly HashSet<string> releaseCodes = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<CycleRecord> cycles = new List<CycleRecord>();
        private readonly List<DowntimeRecord> downtimes = new List<DowntimeRecord>();

        public IList<CycleRecord> Cycles
        {
            get { lock (gate) { return cycles.ToList(); } }
        }

        public IList<DowntimeRecord> Downtimes
        {
            get { lock (gate) { return downtimes.ToList(); } }
        }

        public static InMemoryProductionRepository FromSimulation(StationSimulation simulation)
        {
            var repository = new InMemoryProductionRepository();
            foreach (var order in simulation.Orders)
            {
                repository.AddOrder(new WorkOrder
                {
                    Barcode = order.Barcode,
                    SequenceNumber = order.SequenceNumber,
                    ProductionNumber = order.ProductionNumber,
                    NeedsTime = order.NeedsTime,
                    PartsGroup = order.PartsGroup,
                    Model = order.Model,
                });
            }

            foreach (var worker in simulation.Workers)
            {
                repository.AddWorker(worker.Badge, worker.Permissions);
            }

            foreach (var code in simulation.ReleaseCodes)
            {
                repository.AddReleaseCode(simulation.Workplace, code);
            }

            return repository;
        }

        public void AddOrder(WorkOrder order)
        {
            lock (gate) { orders[order.Barcode] = order; }
        }

        public void AddWorker(string badge, IEnumerable<string> workerPermissions)
        {
            lock (gate) { permissions[badge] = new HashSet<string>(workerPermissions, StringComparer.Ordinal); }
        }

        public void AddReleaseCode(string workplace, string code)
        {
            lock (gate) { releaseCodes.Add(workplace + "|" + code); }
        }

        public WorkOrder FindWorkOrder(string barcode)
        {
            lock (gate)
            {
                WorkOrder order;
                return orders.TryGetValue(barcode, out order) ? order : null;
            }
        }

        public bool HasPermission(string badge, string permission)
        {
            lock (gate)
            {
                HashSet<string> granted;
                return permissions.TryGetValue(badge, out granted) && granted.Contains(permission);
            }
        }

        public bool IsValidReleaseCode(string workplace, string code)
        {
            lock (gate) { return releaseCodes.Contains(workplace + "|" + code); }
        }

        public void RecordCycle(CycleRecord record)
        {
            lock (gate) { cycles.Add(record); }
        }

        public void RecordDowntime(DowntimeRecord record)
        {
            lock (gate) { downtimes.Add(record); }
        }
    }

    /// <summary>A clock that moves only when the cycle waits, so replays are instant and repeatable.</summary>
    public sealed class SimulatedClock : ICycleClock
    {
        private DateTime now;

        public SimulatedClock()
            : this(new DateTime(2026, 1, 5, 6, 0, 0, DateTimeKind.Utc))
        {
        }

        public SimulatedClock(DateTime startUtc)
        {
            now = startUtc;
        }

        public DateTime UtcNow
        {
            get { return now; }
        }

        public void Sleep(int milliseconds)
        {
            now = now.AddMilliseconds(milliseconds);
        }
    }
}
