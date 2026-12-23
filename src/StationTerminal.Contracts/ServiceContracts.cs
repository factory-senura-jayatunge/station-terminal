using System;
using System.Runtime.Serialization;
using System.ServiceModel;

namespace StationTerminal.Contracts
{
    public static class ServiceNamespaces
    {
        public const string Devices = "urn:station-terminal:devices:v1";
        public const string Terminal = "urn:station-terminal:terminal:v1";
    }

    public static class DefaultAddresses
    {
        public const string DeviceService = "net.tcp://localhost:8701/devices";
        public const string TerminalService = "net.tcp://localhost:8702/terminal";
    }

    /// <summary>PLC access for terminals, served by the device server. Tags are named per workplace (plcTags in the station file).</summary>
    [ServiceContract(Namespace = ServiceNamespaces.Devices)]
    public interface IDeviceService
    {
        [OperationContract]
        [FaultContract(typeof(DeviceFault))]
        TagValue ReadTag(string workplace, string tag);

        [OperationContract]
        [FaultContract(typeof(DeviceFault))]
        void WriteTag(string workplace, string tag, int value);

        [OperationContract]
        [FaultContract(typeof(DeviceFault))]
        string[] ListTags(string workplace);
    }

    /// <summary>Production data for terminals, served by the workflow server from SQL Server.</summary>
    [ServiceContract(Namespace = ServiceNamespaces.Terminal)]
    public interface ITerminalService
    {
        [OperationContract]
        WorkOrderData FindWorkOrder(string barcode);

        [OperationContract]
        bool HasPermission(string badge, string permission);

        [OperationContract]
        bool IsValidReleaseCode(string workplace, string code);

        [OperationContract]
        void RecordCycle(CycleRecordData record);

        [OperationContract]
        void RecordDowntime(DowntimeRecordData record);
    }

    [DataContract(Namespace = ServiceNamespaces.Devices)]
    public sealed class TagValue
    {
        [DataMember] public string Workplace { get; set; }
        [DataMember] public string Tag { get; set; }
        [DataMember] public string Address { get; set; }
        [DataMember] public int Value { get; set; }
        [DataMember] public DateTime TimestampUtc { get; set; }
    }

    [DataContract(Namespace = ServiceNamespaces.Devices)]
    public sealed class DeviceFault
    {
        [DataMember] public string Message { get; set; }
    }

    [DataContract(Namespace = ServiceNamespaces.Terminal)]
    public sealed class WorkOrderData
    {
        [DataMember] public string Barcode { get; set; }
        [DataMember] public string SequenceNumber { get; set; }
        [DataMember] public string ProductionNumber { get; set; }
        [DataMember] public DateTime NeedsTime { get; set; }
        [DataMember] public string PartsGroup { get; set; }
        [DataMember] public string Model { get; set; }
    }

    [DataContract(Namespace = ServiceNamespaces.Terminal)]
    public sealed class CycleRecordData
    {
        [DataMember] public string Workplace { get; set; }
        [DataMember] public int StationRevision { get; set; }
        [DataMember] public string OrderBarcode { get; set; }
        [DataMember] public string WorkerBadge { get; set; }
        [DataMember] public string Result { get; set; }
        [DataMember] public DateTime StartedUtc { get; set; }
        [DataMember] public DateTime FinishedUtc { get; set; }
        [DataMember] public StepRecordData[] Steps { get; set; }
    }

    [DataContract(Namespace = ServiceNamespaces.Terminal)]
    public sealed class StepRecordData
    {
        [DataMember] public string StepId { get; set; }
        [DataMember] public string ActivityType { get; set; }
        [DataMember] public string Status { get; set; }
        [DataMember] public string Message { get; set; }
    }

    [DataContract(Namespace = ServiceNamespaces.Terminal)]
    public sealed class DowntimeRecordData
    {
        [DataMember] public string Workplace { get; set; }
        [DataMember] public string OrderBarcode { get; set; }
        [DataMember] public DateTime StartedUtc { get; set; }
        [DataMember] public DateTime ReleasedUtc { get; set; }
        [DataMember] public int ReleaseAttempts { get; set; }
    }
}
