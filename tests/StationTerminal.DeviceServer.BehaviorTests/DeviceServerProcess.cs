using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.ServiceModel;
using System.Threading;
using StationTerminal.Common;
using StationTerminal.Contracts;

namespace StationTerminal.DeviceServer.BehaviorTests
{
    /// <summary>
    /// One running device server process, started from the build output of one target framework,
    /// with a client binding identical to the operator terminal's (NetTcpBinding, SecurityMode.None).
    /// </summary>
    internal sealed class DeviceServerProcess : IDisposable
    {
        private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(30);

        private readonly Process process;
        private readonly List<string> output = new List<string>();
        private readonly List<string> errors = new List<string>();
        private readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        private readonly List<ChannelFactory<IDeviceService>> factories = new List<ChannelFactory<IDeviceService>>();

        private DeviceServerProcess(string targetFramework, string configRoot)
        {
            Address = "net.tcp://localhost:" + FreePort() + "/devices";
            var start = StartInfo(targetFramework);
            start.Arguments = (start.Arguments + " --root \"" + configRoot + "\" --address " + Address).Trim();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;

            process = new Process { StartInfo = start };
            process.OutputDataReceived += (sender, e) => Collect(output, e.Data, true);
            process.ErrorDataReceived += (sender, e) => Collect(errors, e.Data, false);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (!ready.Wait(StartTimeout) || process.HasExited)
            {
                Dispose();
                throw new InvalidOperationException("The " + targetFramework + " device server did not start.\nstdout:\n" + string.Join("\n", OutputLines) + "\nstderr:\n" + string.Join("\n", ErrorLines));
            }
        }

        public string Address { get; private set; }

        public string[] OutputLines
        {
            get { lock (output) { return output.ToArray(); } }
        }

        public string[] ErrorLines
        {
            get { lock (errors) { return errors.ToArray(); } }
        }

        /// <summary>The server builds to test: those listed in the project file that can run on this OS.</summary>
        public static IEnumerable<object[]> Builds()
        {
            var listed = Metadata("DeviceServerTargetFrameworks").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            return listed.Select(t => t.Trim()).Where(t => windows || !t.StartsWith("net4", StringComparison.Ordinal)).Select(t => new object[] { t });
        }

        public static DeviceServerProcess Start(string targetFramework, string configRoot)
        {
            return new DeviceServerProcess(targetFramework, configRoot);
        }

        /// <summary>A new channel, as the terminal creates for every call.</summary>
        public IDeviceService Connect()
        {
            var factory = new ChannelFactory<IDeviceService>(new NetTcpBinding(SecurityMode.None), new EndpointAddress(Address));
            lock (factories)
            {
                factories.Add(factory);
            }

            return factory.CreateChannel();
        }

        /// <summary>Presses Enter, as an operator would, and returns the exit code.</summary>
        public int Stop()
        {
            CloseFactories();
            process.StandardInput.WriteLine();
            if (!process.WaitForExit((int)StopTimeout.TotalMilliseconds))
            {
                throw new TimeoutException("The device server did not stop within " + StopTimeout.TotalSeconds + " s of Enter.");
            }

            // Drains the asynchronous output readers.
            process.WaitForExit();
            return process.ExitCode;
        }

        public void Dispose()
        {
            CloseFactories();
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(10000);
                }
            }
            catch (InvalidOperationException)
            {
            }

            process.Dispose();
        }

        private void Collect(List<string> lines, string line, bool isOutput)
        {
            if (line == null)
            {
                return;
            }

            lock (lines)
            {
                lines.Add(line);
            }

            if (isOutput && line.StartsWith("Device server on ", StringComparison.Ordinal))
            {
                ready.Set();
            }
        }

        private void CloseFactories()
        {
            lock (factories)
            {
                foreach (var factory in factories)
                {
                    try
                    {
                        factory.Close();
                    }
                    catch (CommunicationException)
                    {
                        factory.Abort();
                    }
                    catch (TimeoutException)
                    {
                        factory.Abort();
                    }
                }

                factories.Clear();
            }
        }

        private static ProcessStartInfo StartInfo(string targetFramework)
        {
            var root = ConfigLocator.FindRepositoryRoot(AppDomain.CurrentDomain.BaseDirectory);
            if (root == null)
            {
                throw new InvalidOperationException("config/catalog not found above " + AppDomain.CurrentDomain.BaseDirectory);
            }

            var folder = Path.Combine(root, "src", "StationTerminal.DeviceServer", "bin", Metadata("Configuration"), targetFramework);
            var exe = Path.Combine(folder, "StationTerminal.DeviceServer.exe");
            var dll = Path.Combine(folder, "StationTerminal.DeviceServer.dll");
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && File.Exists(exe))
            {
                return new ProcessStartInfo(exe);
            }

            if (File.Exists(dll) && !targetFramework.StartsWith("net4", StringComparison.Ordinal))
            {
                var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
                return new ProcessStartInfo(string.IsNullOrEmpty(host) ? "dotnet" : host, "\"" + dll + "\"");
            }

            throw new FileNotFoundException("No " + targetFramework + " build of the device server in " + folder + "; build the solution first.");
        }

        private static string Metadata(string key)
        {
            var attribute = typeof(DeviceServerProcess).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key);
            return attribute.Value;
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
