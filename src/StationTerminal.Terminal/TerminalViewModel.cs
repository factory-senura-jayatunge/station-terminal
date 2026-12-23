using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.Terminal
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return false;
            }

            field = value;
            Raise(name);
            return true;
        }

        protected void Raise(string name)
        {
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(name));
            }
        }
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action execute;
        private readonly Func<bool> canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            this.execute = execute;
            this.canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter)
        {
            return canExecute == null || canExecute();
        }

        public void Execute(object parameter)
        {
            execute();
        }
    }

    internal static class Palette
    {
        public static readonly Brush White = Freeze(Colors.White);
        public static readonly Brush Ink = Freeze(Color.FromRgb(0x26, 0x32, 0x38));
        public static readonly Brush Muted = Freeze(Color.FromRgb(0x90, 0xA4, 0xAE));
        public static readonly Brush NioRed = Freeze(Color.FromRgb(0xC6, 0x28, 0x28));
        public static readonly Brush Downtime = Freeze(Color.FromRgb(0xFF, 0xE0, 0x82));
        public static readonly Brush Released = Freeze(Color.FromRgb(0xE8, 0xF5, 0xE9));
        public static readonly Brush Active = Freeze(Color.FromRgb(0xBB, 0xDE, 0xFB));
        public static readonly Brush Ok = Freeze(Color.FromRgb(0x2E, 0x7D, 0x32));
        public static readonly Brush ErrorBar = Freeze(Color.FromRgb(0xFF, 0xCD, 0xD2));
        public static readonly Brush StatusBar = Freeze(Color.FromRgb(0xEC, 0xEF, 0xF1));
        public static readonly Brush CellEmpty = Freeze(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        public static readonly Brush CellMarked = Freeze(Color.FromArgb(0xD0, 0xE5, 0x39, 0x35));
        public static readonly Brush Transparent = Freeze(Colors.Transparent);

        private static Brush Freeze(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }

    public sealed class StepItem : Observable
    {
        private StepStatus? status;
        private bool active;

        public StepItem(ActivityNode node)
        {
            Id = node.Id;
            Title = node.DisplayTitle;
        }

        public string Id { get; private set; }
        public string Title { get; private set; }

        public string Glyph
        {
            get
            {
                if (active) return "\u25B6";
                if (!status.HasValue) return string.Empty;
                switch (status.Value)
                {
                    case StepStatus.Ok: return "\u2714";
                    case StepStatus.Nio: return "\u2716";
                    case StepStatus.Aborted: return "!";
                    default: return "\u2013";
                }
            }
        }

        public Brush GlyphBrush
        {
            get { return status == StepStatus.Ok ? Palette.Ok : status == StepStatus.Skipped && !active ? Palette.Muted : status.HasValue && !active ? Palette.NioRed : Palette.Ink; }
        }

        public Brush TitleBrush
        {
            get { return status == StepStatus.Skipped && !active ? Palette.Muted : Palette.Ink; }
        }

        public Brush RowBackground
        {
            get { return active ? Palette.Active : Palette.Transparent; }
        }

        public void Update(bool isActive, StepStatus? newStatus)
        {
            active = isActive;
            status = newStatus;
            Raise("Glyph");
            Raise("GlyphBrush");
            Raise("TitleBrush");
            Raise("RowBackground");
        }
    }

    public sealed class OrderField
    {
        public string Label { get; set; }
        public string Value { get; set; }
    }

    public sealed class GridCell : Observable
    {
        private string marked;

        public GridCell(int row, int column, Action<GridCell> toggle)
        {
            Position = ((char)('A' + row)).ToString() + (column + 1);
            ToggleCommand = new RelayCommand(() => toggle(this));
        }

        public string Position { get; private set; }
        public ICommand ToggleCommand { get; private set; }

        public string MarkedDefect
        {
            get { return marked; }
            set
            {
                if (Set(ref marked, value))
                {
                    Raise("Fill");
                    Raise("Label");
                }
            }
        }

        public Brush Fill
        {
            get { return marked == null ? Palette.CellEmpty : Palette.CellMarked; }
        }

        public string Label
        {
            get { return marked == null ? string.Empty : marked.Split(' ')[0]; }
        }
    }

    /// <summary>
    /// The terminal screen. <see cref="WpfOperatorTerminal"/> calls the Show/Ask methods on the UI
    /// thread; operator answers leave through <see cref="Answered"/>.
    /// </summary>
    public sealed class TerminalViewModel : Observable
    {
        private string windowTitle = "Station terminal";
        private string stationLine;
        private string orderLine;
        private string revisionLine;
        private string activityTitle;
        private string prompt;
        private string scanText;
        private string bigText;
        private string statusMessage;
        private string loginLine;
        private string confirmText = "OK";
        private string selectedDefect;
        private string partImageName;
        private string help;
        private bool statusIsError;
        private bool showScanInput;
        private bool showConfirm;
        private bool showOrderDetail;
        private bool showBigText;
        private bool showVisualCheck;
        private Brush centreBackground = Palette.White;
        private Brush centreForeground = Palette.Ink;
        private int gridRows = 1;
        private int gridColumns = 1;

        public TerminalViewModel()
        {
            Steps = new ObservableCollection<StepItem>();
            OrderFields = new ObservableCollection<OrderField>();
            DefectCodes = new ObservableCollection<string>();
            Cells = new ObservableCollection<GridCell>();
            MarkedDefects = new ObservableCollection<string>();
            SubmitScanCommand = new RelayCommand(SubmitScan, () => ShowScanInput && !string.IsNullOrWhiteSpace(ScanText));
            ConfirmCommand = new RelayCommand(() => Answer(new ConfirmAnswer()), () => ShowConfirm);
            VisualOkCommand = new RelayCommand(() => SubmitVisualCheck(), () => ShowVisualCheck && MarkedDefects.Count == 0);
            VisualNioCommand = new RelayCommand(() => SubmitVisualCheck(), () => ShowVisualCheck && MarkedDefects.Count > 0);
            HelpCommand = new RelayCommand(() => ShowStatus(help ?? "Follow the instruction in the middle of the screen.", false));
            StopCommand = new RelayCommand(() => { var handler = StopRequested; if (handler != null) handler(); });
        }

        public event Action<object> Answered;

        public event Action StopRequested;

        public ObservableCollection<StepItem> Steps { get; private set; }
        public ObservableCollection<OrderField> OrderFields { get; private set; }
        public ObservableCollection<string> DefectCodes { get; private set; }
        public ObservableCollection<GridCell> Cells { get; private set; }
        public ObservableCollection<string> MarkedDefects { get; private set; }

        public ICommand SubmitScanCommand { get; private set; }
        public ICommand ConfirmCommand { get; private set; }
        public ICommand VisualOkCommand { get; private set; }
        public ICommand VisualNioCommand { get; private set; }
        public ICommand HelpCommand { get; private set; }
        public ICommand StopCommand { get; private set; }

        public string WindowTitle { get { return windowTitle; } private set { Set(ref windowTitle, value); } }
        public string StationLine { get { return stationLine; } private set { Set(ref stationLine, value); } }
        public string OrderLine { get { return orderLine; } private set { Set(ref orderLine, value); } }
        public string RevisionLine { get { return revisionLine; } private set { Set(ref revisionLine, value); } }
        public string ActivityTitle { get { return activityTitle; } private set { Set(ref activityTitle, value); } }
        public string Prompt { get { return prompt; } private set { Set(ref prompt, value); } }
        public string ScanText { get { return scanText; } set { Set(ref scanText, value); } }
        public string BigText { get { return bigText; } private set { Set(ref bigText, value); } }
        public string StatusMessage { get { return statusMessage; } private set { Set(ref statusMessage, value); } }
        public string LoginLine { get { return loginLine; } set { Set(ref loginLine, value); } }
        public string ConfirmText { get { return confirmText; } private set { Set(ref confirmText, value); } }
        public string SelectedDefect { get { return selectedDefect; } set { Set(ref selectedDefect, value); } }
        public string PartImageName { get { return partImageName; } private set { Set(ref partImageName, value); } }
        public bool ShowScanInput { get { return showScanInput; } private set { Set(ref showScanInput, value); } }
        public bool ShowConfirm { get { return showConfirm; } private set { Set(ref showConfirm, value); } }
        public bool ShowOrderDetail { get { return showOrderDetail; } private set { Set(ref showOrderDetail, value); } }
        public bool ShowBigText { get { return showBigText; } private set { Set(ref showBigText, value); } }
        public bool ShowVisualCheck { get { return showVisualCheck; } private set { Set(ref showVisualCheck, value); } }
        public Brush CentreBackground { get { return centreBackground; } private set { Set(ref centreBackground, value); } }
        public Brush CentreForeground { get { return centreForeground; } private set { Set(ref centreForeground, value); } }
        public int GridRows { get { return gridRows; } private set { Set(ref gridRows, value); } }
        public int GridColumns { get { return gridColumns; } private set { Set(ref gridColumns, value); } }

        public Brush StatusBackground { get { return statusIsError ? Palette.ErrorBar : Palette.StatusBar; } }
        public Brush StatusForeground { get { return statusIsError ? Palette.NioRed : Palette.Ink; } }

        public void BeginCycle(StationDefinition station)
        {
            WindowTitle = station.Workplace + " - " + station.Description;
            StationLine = station.Workplace + "  " + station.Description;
            RevisionLine = "Configuration revision " + station.Revision;
            OrderLine = "No order";
            Steps.Clear();
            foreach (var node in station.Steps())
            {
                Steps.Add(new StepItem(node));
            }

            ClearCentre();
        }

        public void StepStarted(ActivityNode node)
        {
            ClearCentre();
            ActivityTitle = node.DisplayTitle;
            help = node.Definition.Description;
            var item = Steps.FirstOrDefault(s => s.Id == node.Id);
            if (item != null)
            {
                item.Update(true, null);
            }
        }

        public void StepFinished(ActivityNode node, StepOutcome outcome)
        {
            var item = Steps.FirstOrDefault(s => s.Id == node.Id);
            if (item != null)
            {
                item.Update(false, outcome.Status);
            }
        }

        public void OrderLoaded(WorkOrder order)
        {
            OrderLine = order.ProductionNumber + "  |  " + order.PartsGroup + "  |  " + order.SequenceNumber;
            ShowStatus(string.Empty, false);
        }

        public void PresentOrderDetail(WorkOrder order, IList<string> fields)
        {
            OrderFields.Clear();
            foreach (var field in fields)
            {
                OrderFields.Add(new OrderField { Label = Workflow.Runtime.OrderFields.Label(field), Value = Workflow.Runtime.OrderFields.Value(order, field) });
            }

            ShowOrderDetail = true;
        }

        public void PresentScan(ScanRequest request)
        {
            Prompt = request.Prompt;
            ScanText = string.Empty;
            ShowScanInput = true;
        }

        public void PresentConfirm(string text, string buttonText)
        {
            if (!ShowOrderDetail && !ShowBigText)
            {
                BigText = text;
                ShowBigText = true;
            }

            ConfirmText = buttonText;
            ShowConfirm = true;
        }

        public void PresentVisualCheck(VisualCheckRequest request)
        {
            Prompt = request.Prompt;
            PartImageName = "Part image: " + request.Image;
            DefectCodes.Clear();
            foreach (var code in request.Defects)
            {
                DefectCodes.Add(code);
            }

            SelectedDefect = DefectCodes.FirstOrDefault();
            MarkedDefects.Clear();
            Cells.Clear();
            GridRows = request.Rows;
            GridColumns = request.Columns;
            for (var row = 0; row < request.Rows; row++)
            {
                for (var column = 0; column < request.Columns; column++)
                {
                    Cells.Add(new GridCell(row, column, ToggleCell));
                }
            }

            ShowVisualCheck = true;
        }

        public void PresentDowntime(string text)
        {
            CentreBackground = Palette.Downtime;
            BigText = text;
            ShowBigText = true;
        }

        public void PresentMessage(string text)
        {
            BigText = text;
            ShowBigText = true;
        }

        public void CycleFinished(CycleResult result)
        {
            ClearCentre();
            ActivityTitle = result.Outcome == CycleOutcome.IO ? "Part released" : result.Outcome == CycleOutcome.NIO ? "Part not OK" : "Cycle aborted";
            if (result.Outcome == CycleOutcome.NIO)
            {
                CentreBackground = Palette.NioRed;
                CentreForeground = Palette.White;
            }
            else if (result.Outcome == CycleOutcome.IO)
            {
                CentreBackground = Palette.Released;
            }

            if (result.Order != null)
            {
                PresentOrderDetail(result.Order, OrderFieldsAll);
                OrderFields.Add(new OrderField { Label = "Result", Value = result.Outcome.ToString() });
            }

            if (result.Reason != null)
            {
                Prompt = result.Reason;
            }
        }

        public void ShowStatus(string text, bool isError)
        {
            StatusMessage = text;
            statusIsError = isError && !string.IsNullOrEmpty(text);
            Raise("StatusBackground");
            Raise("StatusForeground");
        }

        private static readonly IList<string> OrderFieldsAll = new[] { "sequenceNumber", "productionNumber", "needsTime", "partsGroup" };

        private void ClearCentre()
        {
            ShowScanInput = false;
            ShowConfirm = false;
            ShowOrderDetail = false;
            ShowBigText = false;
            ShowVisualCheck = false;
            Prompt = string.Empty;
            CentreBackground = Palette.White;
            CentreForeground = Palette.Ink;
        }

        private void ToggleCell(GridCell cell)
        {
            if (cell.MarkedDefect != null)
            {
                MarkedDefects.Remove(cell.Position + "  " + cell.MarkedDefect);
                cell.MarkedDefect = null;
            }
            else if (SelectedDefect != null)
            {
                cell.MarkedDefect = SelectedDefect;
                MarkedDefects.Add(cell.Position + "  " + cell.MarkedDefect);
            }

            CommandManager.InvalidateRequerySuggested();
        }

        private void SubmitScan()
        {
            var text = ScanText;
            ScanText = string.Empty;
            ShowScanInput = false;
            Answer(new ScanAnswer(text));
        }

        private void SubmitVisualCheck()
        {
            var result = new VisualCheckResult();
            foreach (var cell in Cells.Where(c => c.MarkedDefect != null))
            {
                result.Defects.Add(new DefectMark { Code = cell.MarkedDefect, Position = cell.Position });
            }

            ShowVisualCheck = false;
            Answer(result);
        }

        private void Answer(object answer)
        {
            ShowConfirm = false;
            var handler = Answered;
            if (handler != null)
            {
                handler(answer);
            }
        }
    }

    public sealed class ScanAnswer
    {
        public ScanAnswer(string text)
        {
            Text = text;
        }

        public string Text { get; private set; }
    }

    public sealed class ConfirmAnswer
    {
    }
}
