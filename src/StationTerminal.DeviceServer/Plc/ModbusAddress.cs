using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace StationTerminal.DeviceServer.Plc
{
    public enum ModbusArea
    {
        Coil,
        DiscreteInput,
        InputRegister,
        HoldingRegister,
    }

    /// <summary>A Modbus data address such as coil:100 (coils and holding registers are writable, the others are read-only).</summary>
    public struct ModbusAddress : IEquatable<ModbusAddress>
    {
        private static readonly Regex Pattern = new Regex("^(coil|discrete|input|holding):([0-9]{1,5})$");

        public ModbusAddress(ModbusArea area, int offset)
        {
            if (offset < 0 || offset > 65535)
            {
                throw new ArgumentOutOfRangeException("offset", offset, "Modbus offsets are 0 to 65535.");
            }

            Area = area;
            Offset = offset;
        }

        public ModbusArea Area { get; private set; }
        public int Offset { get; private set; }

        public bool IsBit
        {
            get { return Area == ModbusArea.Coil || Area == ModbusArea.DiscreteInput; }
        }

        public bool IsWritableByClient
        {
            get { return Area == ModbusArea.Coil || Area == ModbusArea.HoldingRegister; }
        }

        /// <summary>Six-digit reference as shown in PLC tools: 0xxxxx coils, 1xxxxx inputs, 3xxxxx input registers, 4xxxxx holding registers.</summary>
        public string Reference
        {
            get
            {
                var prefix = Area == ModbusArea.Coil ? 0 : Area == ModbusArea.DiscreteInput ? 1 : Area == ModbusArea.InputRegister ? 3 : 4;
                return prefix.ToString(CultureInfo.InvariantCulture) + (Offset + 1).ToString("D5", CultureInfo.InvariantCulture);
            }
        }

        public static ModbusAddress Parse(string text)
        {
            var match = Pattern.Match(text ?? string.Empty);
            if (!match.Success)
            {
                throw new FormatException("'" + text + "' is not an address like coil:100, discrete:5, input:30 or holding:40.");
            }

            ModbusArea area;
            switch (match.Groups[1].Value)
            {
                case "coil": area = ModbusArea.Coil; break;
                case "discrete": area = ModbusArea.DiscreteInput; break;
                case "input": area = ModbusArea.InputRegister; break;
                default: area = ModbusArea.HoldingRegister; break;
            }

            return new ModbusAddress(area, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        public bool Equals(ModbusAddress other)
        {
            return Area == other.Area && Offset == other.Offset;
        }

        public override bool Equals(object obj)
        {
            return obj is ModbusAddress && Equals((ModbusAddress)obj);
        }

        public override int GetHashCode()
        {
            return ((int)Area * 65536) + Offset;
        }

        public override string ToString()
        {
            var name = Area == ModbusArea.Coil ? "coil" : Area == ModbusArea.DiscreteInput ? "discrete" : Area == ModbusArea.InputRegister ? "input" : "holding";
            return name + ":" + Offset.ToString(CultureInfo.InvariantCulture);
        }
    }
}
