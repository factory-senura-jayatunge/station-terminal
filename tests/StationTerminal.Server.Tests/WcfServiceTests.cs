using System;
using System.ServiceModel;
using StationTerminal.Contracts;
using StationTerminal.DeviceServer.Services;
using StationTerminal.Workflow.Simulation;
using StationTerminal.WorkflowServer.Services;
using Xunit;

namespace StationTerminal.Server.Tests
{
    /// <summary>The WCF contracts work end to end over named pipes (no network or admin rights needed).</summary>
    public class WcfServiceTests
    {
        [Fact]
        public void DeviceServiceReadsAndWritesTagsOverWcf()
        {
            var address = "net.pipe://localhost/station-terminal-tests/" + Guid.NewGuid().ToString("N");
            using (var host = new ServiceHost(new DeviceService(new[] { Config.Station("OP9000") })))
            {
                host.AddServiceEndpoint(typeof(IDeviceService), new NetNamedPipeBinding(), address);
                host.Open();
                var factory = new ChannelFactory<IDeviceService>(new NetNamedPipeBinding(), address);
                var client = factory.CreateChannel();

                Assert.Equal(new[] { "Release", "ReleaseAck", "Stop" }, client.ListTags("OP9000"));
                client.WriteTag("OP9000", "Release", 1);
                Assert.Equal(1, client.ReadTag("OP9000", "ReleaseAck").Value);

                var fault = Assert.Throws<FaultException<DeviceFault>>(() => client.WriteTag("OP9000", "ReleaseAck", 0));
                Assert.Contains("read-only", fault.Detail.Message);
                var unknown = Assert.Throws<FaultException<DeviceFault>>(() => client.ReadTag("OP9000", "Missing"));
                Assert.Contains("no PLC tag 'Missing'", unknown.Detail.Message);

                ((ICommunicationObject)client).Close();
                factory.Close();
            }
        }

        [Fact]
        public void TerminalServiceServesProductionDataOverWcf()
        {
            var repository = InMemoryProductionRepository.FromSimulation(Config.Set.Simulations["OP9000"]);
            var address = "net.pipe://localhost/station-terminal-tests/" + Guid.NewGuid().ToString("N");
            using (var host = new ServiceHost(new TerminalService(repository)))
            {
                host.AddServiceEndpoint(typeof(ITerminalService), new NetNamedPipeBinding(), address);
                host.Open();
                var factory = new ChannelFactory<ITerminalService>(new NetNamedPipeBinding(), address);
                var client = factory.CreateChannel();

                Assert.Equal("1563_FSL", client.FindWorkOrder("WO40012345-1563_FSL").PartsGroup);
                Assert.Null(client.FindWorkOrder("WO00000000-0000_FSL"));
                Assert.True(client.HasPermission("B-1001", "quality-release"));
                Assert.False(client.HasPermission("B-1002", "quality-release"));
                Assert.True(client.IsValidReleaseCode("OP9000", "4711"));
                Assert.False(client.IsValidReleaseCode("OP9000", "0000"));

                client.RecordCycle(new CycleRecordData { Workplace = "OP9000", Result = "IO", Steps = new[] { new StepRecordData { StepId = "scan-order", ActivityType = "ScanWorkOrder", Status = "Ok" } } });
                var recorded = Assert.Single(repository.Cycles);
                Assert.Equal("scan-order", Assert.Single(recorded.Steps).StepId);

                ((ICommunicationObject)client).Close();
                factory.Close();
            }
        }
    }
}
