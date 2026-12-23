using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Terminal
{
    /// <summary>
    /// Replays simulated cycles on the real screen and saves a PNG whenever the operator is asked
    /// for something and at the end of each cycle. CI runs it so reviewers see the terminal.
    /// </summary>
    public sealed class ScreenshotTour
    {
        private static readonly string[] Workplaces = { "OP9000", "OP9100" };
        private readonly StationConfigSet set;
        private readonly string folder;

        public ScreenshotTour(StationConfigSet set, string folder)
        {
            this.set = set;
            this.folder = folder;
        }

        public void Run(Application app)
        {
            Directory.CreateDirectory(folder);
            var viewModel = new TerminalViewModel { LoginLine = "Worker B-1001   |   demo mode, simulated PLC" };
            var window = new MainWindow { DataContext = viewModel, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, ShowActivated = false };
            app.MainWindow = window;
            window.Show();
            var dispatcher = app.Dispatcher;
            var log = new List<string>();

            Task.Run(() =>
            {
                var exitCode = 0;
                try
                {
                    foreach (var workplace in Workplaces)
                    {
                        var station = set.Stations.Single(s => s.Workplace == workplace);
                        var simulation = set.Simulations[workplace];
                        var repository = InMemoryProductionRepository.FromSimulation(simulation);
                        var number = 0;
                        foreach (var cycle in simulation.Cycles)
                        {
                            number++;
                            var worker = cycle.Worker ?? "B-1001";
                            dispatcher.Invoke(() => viewModel.LoginLine = "Worker " + worker + "   |   demo mode, simulated PLC");
                            var terminal = new CapturingTerminal(new WpfOperatorTerminal(viewModel, dispatcher, CancellationToken.None), new ScriptedOperator(cycle), window, dispatcher, folder, workplace + "-cycle" + number);
                            var result = new StationRunner().RunCycle(station, terminal, new SimulatedDeviceGateway(station.PlcTags, cycle.Plc, cycle.AutoAck), repository, new SimulatedClock());
                            terminal.Capture("result");
                            log.Add(workplace + " cycle " + number + " (" + cycle.Name + "): " + result.Outcome + ", " + string.Join(", ", result.ExecutedStepIds));
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.Add("FAILED: " + ex);
                    exitCode = 1;
                }

                File.WriteAllLines(Path.Combine(folder, "tour.log"), log);
                dispatcher.Invoke(() => app.Shutdown(exitCode));
            });
        }

        private sealed class CapturingTerminal : IOperatorTerminal
        {
            private readonly WpfOperatorTerminal screen;
            private readonly ScriptedOperator script;
            private readonly Window window;
            private readonly Dispatcher dispatcher;
            private readonly string folder;
            private readonly string prefix;
            private string currentStep = "start";
            private int shot;

            public CapturingTerminal(WpfOperatorTerminal screen, ScriptedOperator script, Window window, Dispatcher dispatcher, string folder, string prefix)
            {
                this.screen = screen;
                this.script = script;
                this.window = window;
                this.dispatcher = dispatcher;
                this.folder = folder;
                this.prefix = prefix;
            }

            public void CycleStarted(StationDefinition station) { screen.CycleStarted(station); }
            public void StepFinished(ActivityNode node, StepOutcome outcome) { screen.StepFinished(node, outcome); }
            public void OrderLoaded(WorkOrder order) { screen.OrderLoaded(order); }
            public void ShowOrderDetail(WorkOrder order, IList<string> fields) { screen.ShowOrderDetail(order, fields); }
            public void ShowMessage(string text) { screen.ShowMessage(text); }
            public void ShowError(string text) { screen.ShowError(text); }
            public void CycleFinished(CycleResult result) { screen.CycleFinished(result); }

            public void StepStarted(ActivityNode node)
            {
                currentStep = node.Id;
                screen.StepStarted(node);
            }

            public void ShowDowntime(string text)
            {
                screen.ShowDowntime(text);
            }

            public string RequestScan(ScanRequest request)
            {
                screen.PresentScan(request);
                var answer = script.RequestScan(request);
                dispatcher.Invoke(() => screen.ViewModel.ScanText = answer);
                Capture(currentStep);
                return answer;
            }

            public bool RequestConfirm(string prompt)
            {
                screen.PresentConfirm(prompt);
                Capture(currentStep);
                return script.RequestConfirm(prompt);
            }

            public VisualCheckResult RequestVisualCheck(VisualCheckRequest request)
            {
                screen.PresentVisualCheck(request);
                var answer = script.RequestVisualCheck(request);
                dispatcher.Invoke(() =>
                {
                    foreach (var mark in answer.Defects)
                    {
                        screen.ViewModel.SelectedDefect = mark.Code;
                        var cell = screen.ViewModel.Cells.First(c => c.Position == mark.Position);
                        cell.ToggleCommand.Execute(null);
                    }
                });
                Capture(currentStep);
                return answer;
            }

            public void Capture(string name)
            {
                shot++;
                var path = Path.Combine(folder, prefix + "-" + shot.ToString("00", CultureInfo.InvariantCulture) + "-" + name + ".png");
                dispatcher.Invoke(() =>
                {
                    window.UpdateLayout();
                    var content = (FrameworkElement)window.Content;
                    var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var stream = File.Create(path))
                    {
                        encoder.Save(stream);
                    }
                }, DispatcherPriority.ContextIdle);
            }
        }
    }
}
