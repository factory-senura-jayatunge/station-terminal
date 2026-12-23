using System;
using System.IO;
using System.Linq;
using System.ServiceModel;
using StationTerminal.Common;
using StationTerminal.Contracts;
using StationTerminal.DeviceServer.Services;
using StationTerminal.Workflow.Configuration;

namespace StationTerminal.DeviceServer
{
    /// <summary>
    /// StationTerminal.DeviceServer.exe [--root DIR] [--address net.tcp://localhost:8701/devices]
    /// Serves the PLC tags of every valid station in config/stations/base.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var root = Option(args, "--root") ?? ConfigLocator.FindRepositoryRoot(AppDomain.CurrentDomain.BaseDirectory) ?? ConfigLocator.FindRepositoryRoot(Directory.GetCurrentDirectory());
            var address = Option(args, "--address") ?? DefaultAddresses.DeviceService;
            if (root == null)
            {
                Console.Error.WriteLine("Cannot find config/catalog; pass --root.");
                return 2;
            }

            var set = StationConfigSet.Load(root);
            foreach (var issue in set.Issues)
            {
                Console.Error.WriteLine("WARNING " + issue);
            }

            var service = new DeviceService(set.Stations);
            using (var host = new ServiceHost(service))
            {
                host.AddServiceEndpoint(typeof(IDeviceService), new NetTcpBinding(SecurityMode.None), address);
                host.Open();
                Console.WriteLine("Device server on " + address + " for " + string.Join(", ", set.Stations.Select(s => s.Workplace)) + ". Press Enter to stop.");
                Console.ReadLine();
            }

            return 0;
        }

        private static string Option(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
