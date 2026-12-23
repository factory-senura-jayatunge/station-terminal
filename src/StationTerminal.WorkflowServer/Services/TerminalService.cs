using System;
using System.ServiceModel;
using StationTerminal.Common;
using StationTerminal.Contracts;

namespace StationTerminal.WorkflowServer.Services
{
    [ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, ConcurrencyMode = ConcurrencyMode.Multiple, UseSynchronizationContext = false)]
    public sealed class TerminalService : ITerminalService
    {
        private readonly IProductionRepository repository;

        public TerminalService(IProductionRepository repository)
        {
            if (repository == null) throw new ArgumentNullException("repository");
            this.repository = repository;
        }

        public WorkOrderData FindWorkOrder(string barcode)
        {
            return repository.FindWorkOrder(barcode).ToData();
        }

        public bool HasPermission(string badge, string permission)
        {
            return repository.HasPermission(badge, permission);
        }

        public bool IsValidReleaseCode(string workplace, string code)
        {
            return repository.IsValidReleaseCode(workplace, code);
        }

        public void RecordCycle(CycleRecordData record)
        {
            repository.RecordCycle(record.ToModel());
        }

        public void RecordDowntime(DowntimeRecordData record)
        {
            repository.RecordDowntime(record.ToModel());
        }
    }
}
