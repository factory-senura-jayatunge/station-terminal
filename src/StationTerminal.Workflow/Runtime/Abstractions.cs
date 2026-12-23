using System;
using System.Collections.Generic;
using System.Threading;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;

namespace StationTerminal.Workflow.Runtime
{
    public enum ScanKind
    {
        WorkOrder,
        Continue,
        Badge,
        ReleaseCode,
    }

    public sealed class ScanRequest
    {
        public ScanRequest(ScanKind kind, string prompt, string expectedCode = null)
        {
            Kind = kind;
            Prompt = prompt;
            ExpectedCode = expectedCode;
        }

        public ScanKind Kind { get; private set; }
        public string Prompt { get; private set; }

        /// <summary>The code the step waits for, when it waits for a fixed one (Scan continue).</summary>
        public string ExpectedCode { get; private set; }
    }

    public sealed class VisualCheckRequest
    {
        public string Prompt { get; set; }
        public string Image { get; set; }
        public int Rows { get; set; }
        public int Columns { get; set; }
        public IList<string> Defects { get; set; }
    }

    /// <summary>A defect the operator marked, at a grid position such as B4 (row B, column 4).</summary>
    public sealed class DefectMark
    {
        public string Code { get; set; }
        public string Position { get; set; }

        public override string ToString()
        {
            return Code + " at " + Position;
        }
    }

    public sealed class VisualCheckResult
    {
        public VisualCheckResult()
        {
            Defects = new List<DefectMark>();
        }

        public IList<DefectMark> Defects { get; set; }
    }

    /// <summary>
    /// What the operator sees and enters. The WPF terminal implements it on screen; the simulator
    /// answers from a script. Request methods block until the operator answers and return null
    /// when the request is cancelled.
    /// </summary>
    public interface IOperatorTerminal
    {
        void CycleStarted(StationDefinition station);

        void StepStarted(ActivityNode node);

        void StepFinished(ActivityNode node, StepOutcome outcome);

        void OrderLoaded(WorkOrder order);

        void ShowOrderDetail(WorkOrder order, IList<string> fields);

        string RequestScan(ScanRequest request);

        bool RequestConfirm(string prompt);

        VisualCheckResult RequestVisualCheck(VisualCheckRequest request);

        void ShowDowntime(string text);

        void ShowMessage(string text);

        void ShowError(string text);

        void CycleFinished(CycleResult result);
    }

    /// <summary>PLC access by the station's tag names (see plcTags in the station file).</summary>
    public interface IDeviceGateway
    {
        int Read(string tag);

        void Write(string tag, int value);
    }

    public interface ICycleClock
    {
        DateTime UtcNow { get; }

        void Sleep(int milliseconds);
    }

    public sealed class SystemClock : ICycleClock
    {
        public DateTime UtcNow
        {
            get { return DateTime.UtcNow; }
        }

        public void Sleep(int milliseconds)
        {
            Thread.Sleep(milliseconds);
        }
    }

    /// <summary>Runs one cycle of a station; implemented by the plain runner and by the Workflow Foundation host.</summary>
    public interface ICycleRunner
    {
        CycleResult RunCycle(StationDefinition station, IOperatorTerminal terminal, IDeviceGateway devices, IProductionRepository repository, ICycleClock clock);
    }
}
