using System;
using System.ServiceModel;
using StationTerminal.Common;
using StationTerminal.Contracts;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Terminal.Services
{
    /// <summary>Production data from the workflow server over WCF.</summary>
    public sealed class TerminalServiceRepository : IProductionRepository
    {
        private readonly ChannelFactory<ITerminalService> factory;

        public TerminalServiceRepository(string host)
        {
            factory = new ChannelFactory<ITerminalService>(new NetTcpBinding(SecurityMode.None), DefaultAddresses.TerminalService.Replace("localhost", host));
        }

        public WorkOrder FindWorkOrder(string barcode) { return Call(s => s.FindWorkOrder(barcode)).ToModel(); }
        public bool HasPermission(string badge, string permission) { return Call(s => s.HasPermission(badge, permission)); }
        public bool IsValidReleaseCode(string workplace, string code) { return Call(s => s.IsValidReleaseCode(workplace, code)); }
        public void RecordCycle(CycleRecord record) { Call(s => { s.RecordCycle(record.ToData()); return true; }); }
        public void RecordDowntime(DowntimeRecord record) { Call(s => { s.RecordDowntime(record.ToData()); return true; }); }

        private T Call<T>(Func<ITerminalService, T> call)
        {
            return ServiceCall.Invoke(factory, call);
        }
    }

    /// <summary>PLC tags from the device server over WCF.</summary>
    public sealed class DeviceServiceGateway : IDeviceGateway
    {
        private readonly ChannelFactory<IDeviceService> factory;
        private readonly string workplace;

        public DeviceServiceGateway(string host, string workplace)
        {
            this.workplace = workplace;
            factory = new ChannelFactory<IDeviceService>(new NetTcpBinding(SecurityMode.None), DefaultAddresses.DeviceService.Replace("localhost", host));
        }

        public int Read(string tag) { return ServiceCall.Invoke(factory, s => s.ReadTag(workplace, tag).Value); }
        public void Write(string tag, int value) { ServiceCall.Invoke(factory, s => { s.WriteTag(workplace, tag, value); return true; }); }
    }

    internal static class ServiceCall
    {
        public static T Invoke<TService, T>(ChannelFactory<TService> factory, Func<TService, T> call)
        {
            var channel = factory.CreateChannel();
            var communication = (ICommunicationObject)channel;
            try
            {
                var result = call(channel);
                communication.Close();
                return result;
            }
            catch
            {
                communication.Abort();
                throw;
            }
        }
    }

    /// <summary>The simulated PLC for demo mode: handshakes answer and measured values sit inside their limits.</summary>
    public static class DemoPlc
    {
        public static SimulatedDeviceGateway For(StationDefinition station)
        {
            var gateway = new SimulatedDeviceGateway(station.PlcTags, null, true);
            foreach (var node in station.Steps())
            {
                if (node.Type == "CheckPlcValue")
                {
                    gateway.Set(node.GetString("tag"), (node.GetInt("min") + node.GetInt("max")) / 2);
                }
            }

            return gateway;
        }
    }
}
