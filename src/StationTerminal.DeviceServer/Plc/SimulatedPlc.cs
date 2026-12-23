using System;
using System.Collections.Generic;

namespace StationTerminal.DeviceServer.Plc
{
    /// <summary>
    /// A PLC in memory with the four Modbus areas. Clients (terminals) may write coils and holding
    /// registers; the process side (sensors, measurements, the PLC program) may set anything.
    /// </summary>
    public sealed class SimulatedPlc
    {
        private readonly object gate = new object();
        private readonly Dictionary<ModbusAddress, int> memory = new Dictionary<ModbusAddress, int>();
        private readonly Dictionary<ModbusAddress, ModbusAddress> echoes = new Dictionary<ModbusAddress, ModbusAddress>();

        public int Read(ModbusAddress address)
        {
            lock (gate)
            {
                int value;
                return memory.TryGetValue(address, out value) ? value : 0;
            }
        }

        public void WriteFromClient(ModbusAddress address, int value)
        {
            if (!address.IsWritableByClient)
            {
                throw new InvalidOperationException(address + " is read-only for clients; only coils and holding registers can be written.");
            }

            Store(address, value);
        }

        public void SetFromProcess(ModbusAddress address, int value)
        {
            Store(address, value);
        }

        /// <summary>Part of the simulated PLC program: <paramref name="target"/> follows <paramref name="source"/> (1 when it is non-zero).</summary>
        public void AddEcho(ModbusAddress source, ModbusAddress target)
        {
            lock (gate)
            {
                echoes[source] = target;
            }
        }

        private void Store(ModbusAddress address, int value)
        {
            if (address.IsBit && value != 0 && value != 1)
            {
                throw new ArgumentOutOfRangeException("value", value, address + " is a bit; write 0 or 1.");
            }

            if (!address.IsBit && (value < 0 || value > 65535))
            {
                throw new ArgumentOutOfRangeException("value", value, address + " is a 16-bit register; write 0 to 65535.");
            }

            lock (gate)
            {
                memory[address] = value;
                ModbusAddress target;
                if (echoes.TryGetValue(address, out target))
                {
                    memory[target] = value != 0 ? 1 : 0;
                }
            }
        }
    }
}
