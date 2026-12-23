using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.Terminal
{
    /// <summary>
    /// Connects the cycle (running on a worker thread) to the screen: updates go to the UI thread,
    /// requests block until the operator answers on screen.
    /// </summary>
    public sealed class WpfOperatorTerminal : IOperatorTerminal
    {
        private readonly TerminalViewModel viewModel;
        private readonly Dispatcher dispatcher;
        private readonly CancellationToken cancellation;
        private readonly BlockingCollection<object> answers = new BlockingCollection<object>();

        public WpfOperatorTerminal(TerminalViewModel viewModel, Dispatcher dispatcher, CancellationToken cancellation)
        {
            this.viewModel = viewModel;
            this.dispatcher = dispatcher;
            this.cancellation = cancellation;
            viewModel.Answered += answer => answers.Add(answer);
        }

        public TerminalViewModel ViewModel
        {
            get { return viewModel; }
        }

        public void CycleStarted(StationDefinition station) { Ui(() => viewModel.BeginCycle(station)); }
        public void StepStarted(ActivityNode node) { Ui(() => viewModel.StepStarted(node)); }
        public void StepFinished(ActivityNode node, StepOutcome outcome) { Ui(() => viewModel.StepFinished(node, outcome)); }
        public void OrderLoaded(WorkOrder order) { Ui(() => viewModel.OrderLoaded(order)); }
        public void ShowOrderDetail(WorkOrder order, IList<string> fields) { Ui(() => viewModel.PresentOrderDetail(order, fields)); }
        public void ShowDowntime(string text) { Ui(() => viewModel.PresentDowntime(text)); }
        public void ShowMessage(string text) { Ui(() => viewModel.PresentMessage(text)); }
        public void ShowError(string text) { Ui(() => viewModel.ShowStatus(text, true)); }
        public void CycleFinished(CycleResult result) { Ui(() => viewModel.CycleFinished(result)); }

        public void PresentScan(ScanRequest request) { Ui(() => viewModel.PresentScan(request)); }
        public void PresentConfirm(string prompt) { Ui(() => viewModel.PresentConfirm(prompt, "OK")); }
        public void PresentVisualCheck(VisualCheckRequest request) { Ui(() => viewModel.PresentVisualCheck(request)); }

        public string RequestScan(ScanRequest request)
        {
            PresentScan(request);
            return Wait<ScanAnswer>().Text;
        }

        public bool RequestConfirm(string prompt)
        {
            PresentConfirm(prompt);
            Wait<ConfirmAnswer>();
            return true;
        }

        public VisualCheckResult RequestVisualCheck(VisualCheckRequest request)
        {
            PresentVisualCheck(request);
            return Wait<VisualCheckResult>();
        }

        /// <summary>Keeps the result on screen: briefly after a released part, until confirmed after NIO or an abort.</summary>
        public void WaitBeforeNextCycle(CycleResult result)
        {
            if (result.Outcome == CycleOutcome.IO)
            {
                cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
                cancellation.ThrowIfCancellationRequested();
                return;
            }

            Ui(() => viewModel.PresentConfirm(string.Empty, "Next part"));
            Wait<ConfirmAnswer>();
        }

        private T Wait<T>() where T : class
        {
            while (true)
            {
                var answer = answers.Take(cancellation) as T;
                if (answer != null)
                {
                    return answer;
                }
            }
        }

        private void Ui(Action action)
        {
            cancellation.ThrowIfCancellationRequested();
            dispatcher.Invoke(action);
        }
    }
}
