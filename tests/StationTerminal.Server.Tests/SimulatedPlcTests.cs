using System;
using StationTerminal.DeviceServer.Plc;
using StationTerminal.DeviceServer.Services;
using Xunit;

namespace StationTerminal.Server.Tests
{
    public class SimulatedPlcTests
    {
        [Theory]
        [InlineData("coil:100", ModbusArea.Coil, 100, "000101")]
        [InlineData("discrete:101", ModbusArea.DiscreteInput, 101, "100102")]
        [InlineData("input:200", ModbusArea.InputRegister, 200, "300201")]
        [InlineData("holding:0", ModbusArea.HoldingRegister, 0, "400001")]
        public void AddressesParseToTheirAreaAndReference(string text, ModbusArea area, int offset, string reference)
        {
            var address = ModbusAddress.Parse(text);
            Assert.Equal(area, address.Area);
            Assert.Equal(offset, address.Offset);
            Assert.Equal(reference, address.Reference);
            Assert.Equal(text, address.ToString());
        }

        [Theory]
        [InlineData("coil:70000")]
        [InlineData("register:1")]
        [InlineData("coil")]
        public void InvalidAddressesAreRejected(string text)
        {
            Assert.ThrowsAny<Exception>(() => ModbusAddress.Parse(text));
        }

        [Fact]
        public void ClientsCannotWriteInputs()
        {
            var plc = new SimulatedPlc();
            Assert.Throws<InvalidOperationException>(() => plc.WriteFromClient(ModbusAddress.Parse("discrete:1"), 1));
            Assert.Throws<InvalidOperationException>(() => plc.WriteFromClient(ModbusAddress.Parse("input:1"), 1));
            plc.SetFromProcess(ModbusAddress.Parse("input:1"), 2210);
            Assert.Equal(2210, plc.Read(ModbusAddress.Parse("input:1")));
        }

        [Fact]
        public void BitsTakeOnlyZeroOrOne()
        {
            var plc = new SimulatedPlc();
            Assert.Throws<ArgumentOutOfRangeException>(() => plc.WriteFromClient(ModbusAddress.Parse("coil:1"), 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => plc.WriteFromClient(ModbusAddress.Parse("holding:1"), 70000));
        }

        [Fact]
        public void ReleaseIsAcknowledgedByTheSimulatedProgram()
        {
            var service = new DeviceService(new[] { Config.Station("OP9000") });
            Assert.Equal(0, service.ReadTag("OP9000", "ReleaseAck").Value);
            service.WriteTag("OP9000", "Release", 1);
            Assert.Equal(1, service.ReadTag("OP9000", "ReleaseAck").Value);
            service.WriteTag("OP9000", "Release", 0);
            Assert.Equal(0, service.ReadTag("OP9000", "ReleaseAck").Value);
        }

        [Fact]
        public void MeasuredValuesStartInsideTheirLimits()
        {
            var service = new DeviceService(new[] { Config.Station("OP8000") });
            Assert.Equal(21, service.ReadTag("OP8000", "ReclinerTorque").Value);
            Assert.Equal("input:200", service.ReadTag("OP8000", "ReclinerTorque").Address);
        }

        [Fact]
        public void EachWorkplaceHasItsOwnPlc()
        {
            var service = new DeviceService(new[] { Config.Station("OP9000"), Config.Station("OP9100") });
            service.WriteTag("OP9000", "Stop", 1);
            Assert.Equal(1, service.ReadTag("OP9000", "Stop").Value);
            Assert.Equal(0, service.ReadTag("OP9100", "Stop").Value);
        }
    }
}
