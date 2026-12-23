namespace StationTerminal.Common
{
    /// <summary>
    /// Production data the workflow needs: work orders, worker permissions, release codes,
    /// and where cycle results go. Production uses SQL Server (StationTerminal.Data);
    /// tests and the simulator use an in-memory implementation.
    /// </summary>
    public interface IProductionRepository
    {
        /// <returns>The order, or null when no order has this barcode.</returns>
        WorkOrder FindWorkOrder(string barcode);

        bool HasPermission(string badge, string permission);

        bool IsValidReleaseCode(string workplace, string code);

        void RecordCycle(CycleRecord record);

        void RecordDowntime(DowntimeRecord record);
    }
}
