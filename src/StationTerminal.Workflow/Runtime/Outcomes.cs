using System.Collections.Generic;
using System.Linq;
using StationTerminal.Common;

namespace StationTerminal.Workflow.Runtime
{
    public enum StepStatus
    {
        Ok,
        Nio,
        Aborted,
        Skipped,
    }

    public sealed class StepOutcome
    {
        private StepOutcome(StepStatus status, string message)
        {
            Status = status;
            Message = message;
        }

        public StepStatus Status { get; private set; }
        public string Message { get; private set; }

        public static StepOutcome Ok(string message)
        {
            return new StepOutcome(StepStatus.Ok, message);
        }

        /// <summary>The part is not OK; the cycle ends and the part goes to rework.</summary>
        public static StepOutcome Nio(string message)
        {
            return new StepOutcome(StepStatus.Nio, message);
        }

        /// <summary>The step could not finish (no valid input, no PLC answer); the cycle ends without a result for the part.</summary>
        public static StepOutcome Aborted(string message)
        {
            return new StepOutcome(StepStatus.Aborted, message);
        }

        public static StepOutcome Skipped(string message)
        {
            return new StepOutcome(StepStatus.Skipped, message);
        }
    }

    public enum CycleOutcome
    {
        /// <summary>In order: every step passed and the part was released.</summary>
        IO,

        /// <summary>Not in order: a check found the part not OK.</summary>
        NIO,

        Aborted,
    }

    public sealed class StepTrace
    {
        public StepTrace()
        {
            OperatorErrors = new List<string>();
        }

        public string StepId { get; set; }
        public string ActivityType { get; set; }
        public string Title { get; set; }
        public StepStatus Status { get; set; }
        public string Message { get; set; }

        /// <summary>True when the step ran because the PLC raised a stop signal, not at its place in the list.</summary>
        public bool Interrupt { get; set; }

        /// <summary>Errors the operator was shown during the step, such as a wrong release code.</summary>
        public List<string> OperatorErrors { get; private set; }
    }

    public sealed class CycleResult
    {
        public CycleResult()
        {
            Steps = new List<StepTrace>();
        }

        public string Workplace { get; set; }
        public int StationRevision { get; set; }
        public WorkOrder Order { get; set; }
        public string WorkerBadge { get; set; }
        public CycleOutcome Outcome { get; set; }
        public string Reason { get; set; }
        public List<StepTrace> Steps { get; private set; }

        /// <summary>Ids of the steps that ran, in order (skipped steps left out).</summary>
        public IList<string> ExecutedStepIds
        {
            get { return Steps.Where(s => s.Status != StepStatus.Skipped).Select(s => s.StepId).ToList(); }
        }
    }
}
