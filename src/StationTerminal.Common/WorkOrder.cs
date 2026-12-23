using System;

namespace StationTerminal.Common
{
    /// <summary>A production order for one part, as scanned at a workplace.</summary>
    public sealed class WorkOrder
    {
        public string Barcode { get; set; }
        public string SequenceNumber { get; set; }
        public string ProductionNumber { get; set; }
        public DateTime NeedsTime { get; set; }
        public string PartsGroup { get; set; }
        public string Model { get; set; }
    }
}
