using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using StationTerminal.Common;
using StationTerminal.Terminal.Services;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Terminal
{
    /// <summary>
    /// StationTerminal.Terminal.exe [--workplace OP9000] [--root DIR] [--server HOST] [--screenshots DIR]
    /// Without --server the terminal runs on the station's simulation data and a simulated PLC.
    /// With --screenshots it replays the simulated cycles of OP9000 and OP9100 and saves a PNG at each operator prompt.
    /// </summary>
    public partial class App : Application
    {
        private readonly CancellationTokenSource closing = new CancellationTokenSource();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var args = e.Args;
            var root = Option(args, "--root") ?? ConfigLocator.FindRepositoryRoot(AppDomain.CurrentDomain.BaseDirectory) ?? ConfigLocator.FindRepositoryRoot(Directory.GetCurrentDirectory());
            if (root == null)
            {
                MessageBox.Show("Cannot find the station configuration (config/catalog). Start with --root <repository folder>.", "Station terminal");
                Shutdown(2);
                return;
            }

            var set = StationConfigSet.Load(root);
            var screenshots = Option(args, "--screenshots");
            if (screenshots != null)
            {
                var tour = new ScreenshotTour(set, Path.GetFullPath(screenshots));
                tour.Run(this);
                return;
            }

            var workplace = Option(args, "--workplace") ?? "OP9000";
            var station = set.Stations.FirstOrDefault(s => s.Workplace == workplace);
            if (station == null)
            {
                var problems = string.Join(Environment.NewLine, set.Issues.Select(i => i.ToString()).Take(10));
                MessageBox.Show("Station " + workplace + " has no valid configuration." + Environment.NewLine + problems, "Station terminal");
                Shutdown(1);
                return;
            }

            var viewModel = new TerminalViewModel();
            var window = new MainWindow { DataContext = viewModel };
            MainWindow = window;
            window.Closed += (sender, args2) => closing.Cancel();
            window.Show();

            IProductionRepository repository;
            IDeviceGateway devices;
            string worker;
            var server = Option(args, "--server");
            if (server != null)
            {
                repository = new TerminalServiceRepository(server);
                devices = new DeviceServiceGateway(server, workplace);
                worker = Option(args, "--worker") ?? Environment.UserName;
            }
            else
            {
                StationSimulation simulation;
                set.Simulations.TryGetValue(workplace, out simulation);
                repository = simulation != null ? InMemoryProductionRepository.FromSimulation(simulation) : new InMemoryProductionRepository();
                devices = DemoPlc.For(station);
                worker = simulation != null && simulation.Cycles.Count > 0 ? simulation.Cycles[0].Worker : "B-1001";
            }

            viewModel.LoginLine = "Worker " + worker + "   |   " + (server ?? "demo mode, simulated PLC");
            var terminal = new WpfOperatorTerminal(viewModel, Dispatcher, closing.Token);
            var stopTag = station.Steps().Where(n => n.Type == "DowntimeHandling").Select(n => n.GetString("stopTag")).FirstOrDefault();
            viewModel.StopRequested += () => RequestStop(devices, stopTag, viewModel);

            Task.Run(() => RunCycles(station, terminal, devices, repository));
        }

        private void RunCycles(StationDefinition station, WpfOperatorTerminal terminal, IDeviceGateway devices, IProductionRepository repository)
        {
            var runner = new StationRunner();
            try
            {
                while (!closing.IsCancellationRequested)
                {
                    var result = runner.RunCycle(station, terminal, devices, repository, new SystemClock());
                    terminal.WaitBeforeNextCycle(result);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => MessageBox.Show(ex.ToString(), "Station terminal stopped"));
            }
        }

        private static void RequestStop(IDeviceGateway devices, string stopTag, TerminalViewModel viewModel)
        {
            if (stopTag == null)
            {
                viewModel.ShowStatus("This station has no downtime handling configured.", true);
                return;
            }

            try
            {
                devices.Write(stopTag, 1);
                viewModel.ShowStatus("Stop requested. The downtime screen opens before the next step.", false);
            }
            catch (Exception ex)
            {
                viewModel.ShowStatus("Stop failed: " + ex.Message, true);
            }
        }

        private static string Option(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
