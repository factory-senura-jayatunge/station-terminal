using System;
using System.IO;
using System.Linq;
using System.ServiceModel;
using StationTerminal.Common;
using StationTerminal.Contracts;
using StationTerminal.Data;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Simulation;
using StationTerminal.WorkflowServer.Hosting;
using StationTerminal.WorkflowServer.Services;

namespace StationTerminal.WorkflowServer
{
    /// <summary>
    /// StationTerminal.WorkflowServer.exe --replay [--root DIR]
    ///     Replays every station's simulated cycles on Windows Workflow Foundation.
    /// StationTerminal.WorkflowServer.exe [--sql CONNECTION] [--address net.tcp://localhost:8702/terminal] [--root DIR]
    ///     Serves production data to terminals; without --sql it serves the simulation data.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var root = Option(args, "--root") ?? ConfigLocator.FindRepositoryRoot(AppDomain.CurrentDomain.BaseDirectory) ?? ConfigLocator.FindRepositoryRoot(Directory.GetCurrentDirectory());
            if (root == null)
            {
                Console.Error.WriteLine("Cannot find config/catalog; pass --root.");
                return 2;
            }

            var set = StationConfigSet.Load(root);
            foreach (var issue in set.Issues)
            {
                Console.Error.WriteLine("ERROR " + issue);
            }

            if (args.Contains("--replay"))
            {
                var replayer = new CycleReplayer(new WorkflowCycleHost());
                var passed = set.Issues.Count == 0;
                foreach (var station in set.Stations.Where(s => set.Simulations.ContainsKey(s.Workplace)))
                {
                    var replay = replayer.Replay(station, set.Simulations[station.Workplace]);
                    Console.WriteLine(replay.Format());
                    passed &= replay.Passed;
                }

                Console.WriteLine(passed ? "PASSED on Windows Workflow Foundation." : "FAILED.");
                return passed ? 0 : 1;
            }

            var sql = Option(args, "--sql");
            IProductionRepository repository = sql != null ? (IProductionRepository)new SqlProductionRepository(sql) : DemoData(set);
            var address = Option(args, "--address") ?? DefaultAddresses.TerminalService;
            using (var host = new ServiceHost(new TerminalService(repository)))
            {
                host.AddServiceEndpoint(typeof(ITerminalService), new NetTcpBinding(SecurityMode.None), address);
                host.Open();
                Console.WriteLine("Workflow server on " + address + (sql != null ? " (SQL Server)" : " (simulation data)") + ". Press Enter to stop.");
                Console.ReadLine();
            }

            return 0;
        }

        private static InMemoryProductionRepository DemoData(StationConfigSet set)
        {
            var repository = new InMemoryProductionRepository();
            foreach (var simulation in set.Simulations.Values)
            {
                var part = InMemoryProductionRepository.FromSimulation(simulation);
                foreach (var order in simulation.Orders)
                {
                    repository.AddOrder(part.FindWorkOrder(order.Barcode));
                }

                foreach (var worker in simulation.Workers)
                {
                    repository.AddWorker(worker.Badge, worker.Permissions);
                }

                foreach (var code in simulation.ReleaseCodes)
                {
                    repository.AddReleaseCode(simulation.Workplace, code);
                }
            }

            return repository;
        }

        private static string Option(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
