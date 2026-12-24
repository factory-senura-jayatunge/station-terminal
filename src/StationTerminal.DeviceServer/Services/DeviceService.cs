using System;
using System.Collections.Generic;
using System.Linq;
using StationTerminal.Contracts;
using StationTerminal.DeviceServer.Plc;
using StationTerminal.Workflow.Configuration;
#if NETFRAMEWORK
using System.ServiceModel;
#else
using CoreWCF;
#endif

namespace StationTerminal.DeviceServer.Services
{
    /// <summary>Serves each workplace's PLC tags by name over WCF.</summary>
    // Without UseSynchronizationContext = false, a host opened on a UI or test-runner thread queues every call
    // onto that thread's context, and a caller blocked on the same context deadlocks.
#if NETFRAMEWORK
    [ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, ConcurrencyMode = ConcurrencyMode.Multiple, UseSynchronizationContext = false)]
#else
    // CoreWCF never dispatches onto a synchronization context, so there is nothing to opt out of.
    [ServiceBehavior(InstanceContextMode = InstanceContextMode.Single, ConcurrencyMode = ConcurrencyMode.Multiple)]
#endif
    public sealed class DeviceService : IDeviceService
    {
        private readonly Dictionary<string, Station> stations = new Dictionary<string, Station>(StringComparer.Ordinal);

        public DeviceService(IEnumerable<StationDefinition> definitions)
        {
            foreach (var definition in definitions)
            {
                var station = new Station(definition);
                stations[definition.Workplace] = station;
            }
        }

        /// <summary>The simulated PLC of a workplace, for the process side and for tests.</summary>
        public SimulatedPlc PlcFor(string workplace)
        {
            return Find(workplace).Plc;
        }

        public TagValue ReadTag(string workplace, string tag)
        {
            var station = Find(workplace);
            var address = station.Resolve(tag);
            return new TagValue
            {
                Workplace = workplace,
                Tag = tag,
                Address = address.ToString(),
                Value = station.Plc.Read(address),
                TimestampUtc = DateTime.UtcNow,
            };
        }

        public void WriteTag(string workplace, string tag, int value)
        {
            var station = Find(workplace);
            var address = station.Resolve(tag);
            try
            {
                station.Plc.WriteFromClient(address, value);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentOutOfRangeException)
            {
                throw Fault(workplace + "." + tag + ": " + FaultText(ex));
            }
        }

        public string[] ListTags(string workplace)
        {
            return Find(workplace).Tags.Keys.OrderBy(t => t, StringComparer.Ordinal).ToArray();
        }

        private Station Find(string workplace)
        {
            Station station;
            if (workplace == null || !stations.TryGetValue(workplace, out station))
            {
                throw Fault("Unknown workplace '" + workplace + "'.");
            }

            return station;
        }

        /// <summary>
        /// The exception text as .NET Framework writes it. .NET 8 puts an ArgumentOutOfRangeException's parameter
        /// at the end of the first line, " (Parameter 'value')", where .NET Framework adds a "Parameter name: value"
        /// line. Terminals receive this text in the fault, so it keeps the .NET Framework form.
        /// </summary>
        private static string FaultText(Exception ex)
        {
#if NETFRAMEWORK
            return ex.Message;
#else
            var range = ex as ArgumentOutOfRangeException;
            var suffix = range == null || range.ParamName == null ? null : " (Parameter '" + range.ParamName + "')";
            var at = suffix == null ? -1 : ex.Message.IndexOf(suffix, StringComparison.Ordinal);
            if (at < 0)
            {
                return ex.Message;
            }

            return ex.Message.Substring(0, at) + Environment.NewLine + "Parameter name: " + range.ParamName + ex.Message.Substring(at + suffix.Length);
#endif
        }

        private static FaultException<DeviceFault> Fault(string message)
        {
            return new FaultException<DeviceFault>(new DeviceFault { Message = message }, message);
        }

        private sealed class Station
        {
            public Station(StationDefinition definition)
            {
                Workplace = definition.Workplace;
                Plc = new SimulatedPlc();
                Tags = definition.PlcTags.ToDictionary(p => p.Key, p => ModbusAddress.Parse(p.Value), StringComparer.Ordinal);
                SimulatedProgram.Load(definition, Plc, Tags);
            }

            public string Workplace { get; private set; }
            public SimulatedPlc Plc { get; private set; }
            public Dictionary<string, ModbusAddress> Tags { get; private set; }

            public ModbusAddress Resolve(string tag)
            {
                ModbusAddress address;
                if (tag == null || !Tags.TryGetValue(tag, out address))
                {
                    throw Fault("Workplace " + Workplace + " has no PLC tag '" + tag + "'.");
                }

                return address;
            }
        }
    }

    /// <summary>
    /// What the simulated PLC does on its own: &lt;Tag&gt;Ack follows &lt;Tag&gt; (handshakes such as
    /// Release/ReleaseAck), and each value a CheckPlcValue activity reads starts in the middle of its limits.
    /// </summary>
    public static class SimulatedProgram
    {
        public static void Load(StationDefinition definition, SimulatedPlc plc, IDictionary<string, ModbusAddress> tags)
        {
            foreach (var pair in tags)
            {
                ModbusAddress ack;
                if (tags.TryGetValue(pair.Key + "Ack", out ack))
                {
                    plc.AddEcho(pair.Value, ack);
                }
            }

            foreach (var node in definition.Steps().Where(n => n.Type == "CheckPlcValue"))
            {
                ModbusAddress address;
                if (tags.TryGetValue(node.GetString("tag"), out address))
                {
                    plc.SetFromProcess(address, (node.GetInt("min") + node.GetInt("max")) / 2);
                }
            }
        }
    }
}
