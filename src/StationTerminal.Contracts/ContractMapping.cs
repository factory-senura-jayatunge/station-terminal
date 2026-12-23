using System.Linq;
using StationTerminal.Common;

namespace StationTerminal.Contracts
{
    /// <summary>Converts between the shared models and the WCF data contracts.</summary>
    public static class ContractMapping
    {
        public static WorkOrderData ToData(this WorkOrder order)
        {
            return order == null ? null : new WorkOrderData
            {
                Barcode = order.Barcode,
                SequenceNumber = order.SequenceNumber,
                ProductionNumber = order.ProductionNumber,
                NeedsTime = order.NeedsTime,
                PartsGroup = order.PartsGroup,
                Model = order.Model,
            };
        }

        public static WorkOrder ToModel(this WorkOrderData data)
        {
            return data == null ? null : new WorkOrder
            {
                Barcode = data.Barcode,
                SequenceNumber = data.SequenceNumber,
                ProductionNumber = data.ProductionNumber,
                NeedsTime = data.NeedsTime,
                PartsGroup = data.PartsGroup,
                Model = data.Model,
            };
        }

        public static CycleRecordData ToData(this CycleRecord record)
        {
            return new CycleRecordData
            {
                Workplace = record.Workplace,
                StationRevision = record.StationRevision,
                OrderBarcode = record.OrderBarcode,
                WorkerBadge = record.WorkerBadge,
                Result = record.Result,
                StartedUtc = record.StartedUtc,
                FinishedUtc = record.FinishedUtc,
                Steps = record.Steps.Select(s => new StepRecordData { StepId = s.StepId, ActivityType = s.ActivityType, Status = s.Status, Message = s.Message }).ToArray(),
            };
        }

        public static CycleRecord ToModel(this CycleRecordData data)
        {
            var record = new CycleRecord
            {
                Workplace = data.Workplace,
                StationRevision = data.StationRevision,
                OrderBarcode = data.OrderBarcode,
                WorkerBadge = data.WorkerBadge,
                Result = data.Result,
                StartedUtc = data.StartedUtc,
                FinishedUtc = data.FinishedUtc,
            };
            record.Steps.AddRange((data.Steps ?? new StepRecordData[0]).Select(s => new StepRecord { StepId = s.StepId, ActivityType = s.ActivityType, Status = s.Status, Message = s.Message }));
            return record;
        }

        public static DowntimeRecordData ToData(this DowntimeRecord record)
        {
            return new DowntimeRecordData
            {
                Workplace = record.Workplace,
                OrderBarcode = record.OrderBarcode,
                StartedUtc = record.StartedUtc,
                ReleasedUtc = record.ReleasedUtc,
                ReleaseAttempts = record.ReleaseAttempts,
            };
        }

        public static DowntimeRecord ToModel(this DowntimeRecordData data)
        {
            return new DowntimeRecord
            {
                Workplace = data.Workplace,
                OrderBarcode = data.OrderBarcode,
                StartedUtc = data.StartedUtc,
                ReleasedUtc = data.ReleasedUtc,
                ReleaseAttempts = data.ReleaseAttempts,
            };
        }
    }
}
