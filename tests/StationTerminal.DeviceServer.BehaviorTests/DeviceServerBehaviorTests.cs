using System;
using System.Linq;
using System.ServiceModel;
using System.Threading.Tasks;
using StationTerminal.Contracts;
using Xunit;

namespace StationTerminal.DeviceServer.BehaviorTests
{
    /// <summary>
    /// Pins what the device server does today, as seen by a terminal: startup and shutdown, tag lists,
    /// values, the simulated PLC program, and the exact text of every fault. Each test runs once per
    /// server build (see DeviceServerProcess.Builds) against a fresh server process.
    /// </summary>
    public class DeviceServerBehaviorTests
    {
        [Theory]
        [MemberData(nameof(Builds))]
        public void StartsWithTheValidStationsWarnsAboutTheRestAndStopsOnEnter(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                Assert.Equal(0, server.Stop());
                Assert.Equal(new[] { "Device server on " + server.Address + " for TS1000, TS2000. Press Enter to stop." }, server.OutputLines);
                Assert.Equal(
                    new[]
                    {
                        "WARNING config/simulation/TS1000.json: missing: every station needs simulated cycles",
                        "WARNING config/simulation/TS2000.json: missing: every station needs simulated cycles",
                        "WARNING config/stations/base/TS3000.json:2: station: workplace 'TS3001' does not match the file name TS3000.json",
                        "WARNING config/simulation/TS3000.json: missing: every station needs simulated cycles",
                    },
                    server.ErrorLines);
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void ListsEachWorkplacesTagsInOrdinalOrder(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                Assert.Equal(new[] { "Release", "ReleaseAck", "Stop", "Torque" }, client.ListTags("TS1000"));
                Assert.Equal(new[] { "Current", "Recipe", "RecipeAck", "Release", "ReleaseAck", "Stop" }, client.ListTags("TS2000"));
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void ReadsReturnWorkplaceTagAddressValueAndAUtcTimestamp(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                var before = DateTime.UtcNow.AddSeconds(-2);
                var stop = client.ReadTag("TS1000", "Stop");
                var after = DateTime.UtcNow.AddSeconds(2);

                Assert.Equal("TS1000", stop.Workplace);
                Assert.Equal("Stop", stop.Tag);
                Assert.Equal("coil:100", stop.Address);
                Assert.Equal(0, stop.Value);
                Assert.Equal(DateTimeKind.Utc, stop.TimestampUtc.Kind);
                Assert.InRange(stop.TimestampUtc, before, after);

                Assert.Equal("discrete:101", client.ReadTag("TS1000", "ReleaseAck").Address);
                Assert.Equal("input:200", client.ReadTag("TS1000", "Torque").Address);
                Assert.Equal("input:300", client.ReadTag("TS2000", "Current").Address);
                Assert.Equal("holding:40", client.ReadTag("TS2000", "Recipe").Address);
                Assert.Equal("coil:41", client.ReadTag("TS2000", "RecipeAck").Address);
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void MeasuredValuesStartInTheMiddleOfTheirLimitsAndEverythingElseAtZero(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                Assert.Equal(21, client.ReadTag("TS1000", "Torque").Value);
                // (1800 + 2601) / 2 in whole numbers; the check sits inside a Sequence.
                Assert.Equal(2200, client.ReadTag("TS2000", "Current").Value);
                foreach (var tag in new[] { "Stop", "Release", "ReleaseAck" })
                {
                    Assert.Equal(0, client.ReadTag("TS1000", tag).Value);
                }

                foreach (var tag in new[] { "Stop", "Release", "ReleaseAck", "Recipe", "RecipeAck" })
                {
                    Assert.Equal(0, client.ReadTag("TS2000", tag).Value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void AckTagsFollowTheirTag(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                client.WriteTag("TS1000", "Release", 1);
                Assert.Equal(1, client.ReadTag("TS1000", "Release").Value);
                Assert.Equal(1, client.ReadTag("TS1000", "ReleaseAck").Value);
                client.WriteTag("TS1000", "Release", 0);
                Assert.Equal(0, client.ReadTag("TS1000", "ReleaseAck").Value);

                // A register's acknowledgement is 1 for any non-zero value.
                client.WriteTag("TS2000", "Recipe", 500);
                Assert.Equal(500, client.ReadTag("TS2000", "Recipe").Value);
                Assert.Equal(1, client.ReadTag("TS2000", "RecipeAck").Value);
                client.WriteTag("TS2000", "Recipe", 65535);
                Assert.Equal(65535, client.ReadTag("TS2000", "Recipe").Value);
                client.WriteTag("TS2000", "Recipe", 0);
                Assert.Equal(0, client.ReadTag("TS2000", "RecipeAck").Value);

                // Clients may write an Ack coil directly; nothing echoes back.
                client.WriteTag("TS2000", "RecipeAck", 1);
                Assert.Equal(1, client.ReadTag("TS2000", "RecipeAck").Value);
                Assert.Equal(0, client.ReadTag("TS2000", "Recipe").Value);
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void EachWorkplaceHasItsOwnPlc(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                client.WriteTag("TS1000", "Stop", 1);
                Assert.Equal(1, client.ReadTag("TS1000", "Stop").Value);
                Assert.Equal(0, client.ReadTag("TS2000", "Stop").Value);
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void WritesToInputsAreRejectedAndLeaveTheValue(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                AssertFault("TS1000.ReleaseAck: discrete:101 is read-only for clients; only coils and holding registers can be written.", () => client.WriteTag("TS1000", "ReleaseAck", 1));
                AssertFault("TS1000.ReleaseAck: discrete:101 is read-only for clients; only coils and holding registers can be written.", () => client.WriteTag("TS1000", "ReleaseAck", 5));
                AssertFault("TS1000.Torque: input:200 is read-only for clients; only coils and holding registers can be written.", () => client.WriteTag("TS1000", "Torque", 0));
                Assert.Equal(0, client.ReadTag("TS1000", "ReleaseAck").Value);
                Assert.Equal(21, client.ReadTag("TS1000", "Torque").Value);
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void OutOfRangeValuesAreRejectedAndLeaveTheValue(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                client.WriteTag("TS2000", "Recipe", 7);
                AssertFault("TS1000.Stop: coil:100 is a bit; write 0 or 1.\nParameter name: value\nActual value was 2.", () => client.WriteTag("TS1000", "Stop", 2));
                AssertFault("TS1000.Stop: coil:100 is a bit; write 0 or 1.\nParameter name: value\nActual value was -1.", () => client.WriteTag("TS1000", "Stop", -1));
                AssertFault("TS2000.Recipe: holding:40 is a 16-bit register; write 0 to 65535.\nParameter name: value\nActual value was 65536.", () => client.WriteTag("TS2000", "Recipe", 65536));
                AssertFault("TS2000.Recipe: holding:40 is a 16-bit register; write 0 to 65535.\nParameter name: value\nActual value was -1.", () => client.WriteTag("TS2000", "Recipe", -1));
                Assert.Equal(0, client.ReadTag("TS1000", "Stop").Value);
                Assert.Equal(7, client.ReadTag("TS2000", "Recipe").Value);
                Assert.Equal(1, client.ReadTag("TS2000", "RecipeAck").Value);
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void UnknownWorkplacesAndTagsAreRejected(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                AssertFault("Unknown workplace 'TS9999'.", () => client.ReadTag("TS9999", "Stop"));
                AssertFault("Unknown workplace 'TS9999'.", () => client.WriteTag("TS9999", "Stop", 1));
                AssertFault("Unknown workplace 'TS9999'.", () => client.ListTags("TS9999"));
                AssertFault("Unknown workplace ''.", () => client.ReadTag(null, "Stop"));
                AssertFault("Unknown workplace ''.", () => client.ListTags(null));
                AssertFault("Unknown workplace 'ts1000'.", () => client.ReadTag("ts1000", "Stop"));
                AssertFault("Unknown workplace 'TS3000'.", () => client.ListTags("TS3000"));
                AssertFault("Unknown workplace 'TS3001'.", () => client.ListTags("TS3001"));

                AssertFault("Workplace TS1000 has no PLC tag 'Missing'.", () => client.ReadTag("TS1000", "Missing"));
                AssertFault("Workplace TS1000 has no PLC tag 'Missing'.", () => client.WriteTag("TS1000", "Missing", 1));
                AssertFault("Workplace TS1000 has no PLC tag 'stop'.", () => client.ReadTag("TS1000", "stop"));
                AssertFault("Workplace TS1000 has no PLC tag ''.", () => client.ReadTag("TS1000", null));
                AssertFault("Workplace TS1000 has no PLC tag 'Recipe'.", () => client.ReadTag("TS1000", "Recipe"));
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public void AFaultLeavesTheChannelUsable(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var client = server.Connect();
                AssertFault("Workplace TS1000 has no PLC tag 'Missing'.", () => client.ReadTag("TS1000", "Missing"));
                Assert.Equal(CommunicationState.Opened, ((ICommunicationObject)client).State);
                client.WriteTag("TS1000", "Release", 1);
                Assert.Equal(1, client.ReadTag("TS1000", "ReleaseAck").Value);
                ((ICommunicationObject)client).Close();
            }
        }

        [Theory]
        [MemberData(nameof(Builds))]
        public async Task ParallelTerminalsAreServedConsistently(string build)
        {
            using (var server = DeviceServerProcess.Start(build, FixtureRoot.Path))
            {
                var workplaces = new[] { "TS1000", "TS2000" };
                var terminals = Enumerable.Range(0, 8).Select(n => Task.Run(() =>
                {
                    var workplace = workplaces[n % 2];
                    for (var i = 0; i < 25; i++)
                    {
                        // Like the terminal: a new channel per call, closed afterwards.
                        var write = server.Connect();
                        write.WriteTag(workplace, "Release", i % 2);
                        ((ICommunicationObject)write).Close();
                        var read = server.Connect();
                        var ack = read.ReadTag(workplace, "ReleaseAck").Value;
                        ((ICommunicationObject)read).Close();
                        Assert.InRange(ack, 0, 1);
                    }
                })).ToArray();
                await Task.WhenAll(terminals);

                var client = server.Connect();
                foreach (var workplace in workplaces)
                {
                    client.WriteTag(workplace, "Release", 1);
                    Assert.Equal(1, client.ReadTag(workplace, "ReleaseAck").Value);
                }

                Assert.Equal(0, server.Stop());
            }
        }

        public static TheoryData<string> Builds()
        {
            var data = new TheoryData<string>();
            foreach (var build in DeviceServerProcess.Builds())
            {
                data.Add((string)build[0]);
            }

            return data;
        }

        private static void AssertFault(string expected, Action call)
        {
            var fault = Assert.Throws<FaultException<DeviceFault>>(call);
            Assert.Equal(expected, Normalize(fault.Detail.Message));
            Assert.Equal(expected, Normalize(fault.Reason.ToString()));
        }

        // The server's newlines follow its OS; the text is what is pinned.
        private static string Normalize(string text)
        {
            return text == null ? null : text.Replace("\r\n", "\n");
        }
    }
}
