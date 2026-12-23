using System;
using System.Collections.Generic;

namespace StationTerminal.Common
{
    public sealed class CycleRecord
    {
        public CycleRecord()
        {
            Steps = new List<StepRecord>();
        }

        public string Workplace { get; set; }
        public int StationRevision { get; set; }
        public string OrderBarcode { get; set; }
        public string WorkerBadge { get; set; }

        /// <summary>IO, NIO or Aborted.</summary>
        public string Result { get; set; }

        public DateTime StartedUtc { get; set; }
        public DateTime FinishedUtc { get; set; }
        public List<StepRecord> Steps { get; private set; }
    }

    public sealed class StepRecord
    {
        public string StepId { get; set; }
        public string ActivityType { get; set; }

        /// <summary>Ok, Nio, Aborted or Skipped.</summary>
        public string Status { get; set; }

        public string Message { get; set; }
    }

    public sealed class DowntimeRecord
    {
        public string Workplace { get; set; }
        public string OrderBarcode { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime ReleasedUtc { get; set; }
        public int ReleaseAttempts { get; set; }
    }
}
