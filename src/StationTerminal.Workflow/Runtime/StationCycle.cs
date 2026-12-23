using System;
using System.Collections.Generic;
using System.Linq;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;

namespace StationTerminal.Workflow.Runtime
{
    /// <summary>
    /// The state of one cycle at a station. Hosts call <see cref="ExecuteStep"/> for each activity in
    /// tree order and then <see cref="Complete"/>; the plain runner and the Workflow Foundation host
    /// both drive this class, so they produce the same result.
    /// </summary>
    public sealed class StationCycle
    {
        private const string DowntimeType = "DowntimeHandling";

        private readonly StationDefinition station;
        private readonly ActivityHandlerRegistry handlers;
        private readonly CycleContext context;
        private readonly RecordingTerminal terminal;
        private readonly Dictionary<string, ActivityNode> nodes;
        private readonly List<StepTrace> steps = new List<StepTrace>();
        private readonly ActivityNode downtimeGuard;
        private readonly DateTime startedUtc;
        private bool guardArmed;
        private CycleOutcome? ended;
        private string endReason;
        private CycleResult result;

        public StationCycle(StationDefinition station, ActivityHandlerRegistry handlers, IOperatorTerminal terminal, IDeviceGateway devices, IProductionRepository repository, ICycleClock clock)
        {
            this.station = station;
            this.handlers = handlers ?? ActivityHandlerRegistry.CreateDefault();
            this.terminal = new RecordingTerminal(terminal);
            context = new CycleContext(station, this.terminal, devices, repository, clock);
            nodes = station.AllNodes().ToDictionary(n => n.Id, StringComparer.Ordinal);
            downtimeGuard = station.Steps().FirstOrDefault(n => n.Type == DowntimeType);
            startedUtc = clock.UtcNow;
            terminal.CycleStarted(station);
        }

        public CycleContext Context
        {
            get { return context; }
        }

        public void ExecuteStep(string stepId)
        {
            ActivityNode node;
            if (!nodes.TryGetValue(stepId, out node))
            {
                throw new ArgumentException("Station " + station.Workplace + " has no activity '" + stepId + "'.", "stepId");
            }

            if (result != null)
            {
                throw new InvalidOperationException("The cycle is already complete.");
            }

            if (node.Definition.IsContainer)
            {
                return;
            }

            if (ended.HasValue)
            {
                Record(node, StepOutcome.Skipped("cycle already ended " + ended.Value), false);
                return;
            }

            var unmet = FindUnmetCondition(node);
            if (unmet != null)
            {
                Record(node, StepOutcome.Skipped(unmet), false);
                return;
            }

            // Once the station's downtime step has run, a stop signal raised later is handled
            // before the next step instead of waiting for the next cycle.
            if (guardArmed && node != downtimeGuard && StopRaised())
            {
                Run(downtimeGuard, true);
                if (ended.HasValue)
                {
                    Record(node, StepOutcome.Skipped("cycle already ended " + ended.Value), false);
                    return;
                }
            }

            Run(node, false);
            if (node == downtimeGuard)
            {
                guardArmed = true;
            }
        }

        public CycleResult Complete()
        {
            if (result != null)
            {
                return result;
            }

            result = new CycleResult
            {
                Workplace = station.Workplace,
                StationRevision = station.Revision,
                Order = context.Order,
                WorkerBadge = context.WorkerBadge,
                Outcome = ended ?? CycleOutcome.IO,
                Reason = endReason,
            };
            result.Steps.AddRange(steps);

            var record = new CycleRecord
            {
                Workplace = station.Workplace,
                StationRevision = station.Revision,
                OrderBarcode = context.Order != null ? context.Order.Barcode : null,
                WorkerBadge = context.WorkerBadge,
                Result = result.Outcome.ToString(),
                StartedUtc = startedUtc,
                FinishedUtc = context.Clock.UtcNow,
            };
            record.Steps.AddRange(steps.Select(s => new StepRecord { StepId = s.StepId, ActivityType = s.ActivityType, Status = s.Status.ToString(), Message = s.Message }));
            context.Repository.RecordCycle(record);
            terminal.CycleFinished(result);
            return result;
        }

        private void Run(ActivityNode node, bool interrupt)
        {
            terminal.StepStarted(node);
            StepOutcome outcome;
            try
            {
                outcome = handlers.Get(node.Type).Execute(node, context);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                outcome = StepOutcome.Aborted(node.DisplayTitle + " failed: " + ex.Message);
            }

            Record(node, outcome, interrupt);
            if (outcome.Status == StepStatus.Nio)
            {
                ended = CycleOutcome.NIO;
                endReason = outcome.Message;
            }
            else if (outcome.Status == StepStatus.Aborted)
            {
                ended = CycleOutcome.Aborted;
                endReason = outcome.Message;
            }
        }

        private void Record(ActivityNode node, StepOutcome outcome, bool interrupt)
        {
            var trace = new StepTrace
            {
                StepId = node.Id,
                ActivityType = node.Type,
                Title = node.DisplayTitle,
                Status = outcome.Status,
                Message = outcome.Message,
                Interrupt = interrupt,
            };
            trace.OperatorErrors.AddRange(terminal.TakeErrors());
            steps.Add(trace);
            terminal.StepFinished(node, outcome);
        }

        private string FindUnmetCondition(ActivityNode node)
        {
            for (var current = node; current != null; current = current.Parent)
            {
                if (current.PartsGroups == null)
                {
                    continue;
                }

                var prefix = current == node ? string.Empty : "condition on '" + current.Id + "': ";
                if (context.Order == null)
                {
                    return prefix + "no work order to check the parts group against";
                }

                if (!current.PartsGroups.Contains(context.Order.PartsGroup))
                {
                    return prefix + "parts group " + context.Order.PartsGroup + " is not in [" + string.Join(", ", current.PartsGroups) + "]";
                }
            }

            return null;
        }

        private bool StopRaised()
        {
            try
            {
                return context.Devices.Read(downtimeGuard.GetString("stopTag")) != 0;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                terminal.ShowError("Cannot read the stop signal: " + ex.Message);
                return false;
            }
        }

        /// <summary>Passes everything through and keeps the errors shown during the current step.</summary>
        private sealed class RecordingTerminal : IOperatorTerminal
        {
            private readonly IOperatorTerminal inner;
            private readonly List<string> errors = new List<string>();

            public RecordingTerminal(IOperatorTerminal inner)
            {
                this.inner = inner;
            }

            public IList<string> TakeErrors()
            {
                var taken = errors.ToList();
                errors.Clear();
                return taken;
            }

            public void CycleStarted(StationDefinition station) { inner.CycleStarted(station); }
            public void StepStarted(ActivityNode node) { inner.StepStarted(node); }
            public void StepFinished(ActivityNode node, StepOutcome outcome) { inner.StepFinished(node, outcome); }
            public void OrderLoaded(WorkOrder order) { inner.OrderLoaded(order); }
            public void ShowOrderDetail(WorkOrder order, IList<string> fields) { inner.ShowOrderDetail(order, fields); }
            public string RequestScan(ScanRequest request) { return inner.RequestScan(request); }
            public bool RequestConfirm(string prompt) { return inner.RequestConfirm(prompt); }
            public VisualCheckResult RequestVisualCheck(VisualCheckRequest request) { return inner.RequestVisualCheck(request); }
            public void ShowDowntime(string text) { inner.ShowDowntime(text); }
            public void ShowMessage(string text) { inner.ShowMessage(text); }
            public void CycleFinished(CycleResult cycleResult) { inner.CycleFinished(cycleResult); }

            public void ShowError(string text)
            {
                errors.Add(text);
                inner.ShowError(text);
            }
        }
    }

    /// <summary>Runs a cycle by walking the station's activity tree in order.</summary>
    public sealed class StationRunner : ICycleRunner
    {
        private readonly ActivityHandlerRegistry handlers;

        public StationRunner(ActivityHandlerRegistry handlers = null)
        {
            this.handlers = handlers ?? ActivityHandlerRegistry.CreateDefault();
        }

        public CycleResult RunCycle(StationDefinition station, IOperatorTerminal terminal, IDeviceGateway devices, IProductionRepository repository, ICycleClock clock)
        {
            var cycle = new StationCycle(station, handlers, terminal, devices, repository, clock);
            foreach (var node in station.AllNodes())
            {
                cycle.ExecuteStep(node.Id);
            }

            return cycle.Complete();
        }
    }
}
