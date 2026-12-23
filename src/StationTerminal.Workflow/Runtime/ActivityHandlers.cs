using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;

namespace StationTerminal.Workflow.Runtime
{
    /// <summary>Carries out one activity type. Parameters come from the station file, already validated against the catalog.</summary>
    public interface IActivityHandler
    {
        string ActivityType { get; }

        StepOutcome Execute(ActivityNode node, CycleContext context);
    }

    public sealed class ActivityHandlerRegistry
    {
        private readonly Dictionary<string, IActivityHandler> handlers = new Dictionary<string, IActivityHandler>(StringComparer.Ordinal);

        public IEnumerable<string> ActivityTypes
        {
            get { return handlers.Keys; }
        }

        public static ActivityHandlerRegistry CreateDefault()
        {
            var registry = new ActivityHandlerRegistry();
            registry.Register(new ScanWorkOrderHandler());
            registry.Register(new ShowOrderDetailHandler());
            registry.Register(new ScanContinueHandler());
            registry.Register(new VisualCheckHandler());
            registry.Register(new CheckWorkerPermissionHandler());
            registry.Register(new DowntimeHandlingHandler());
            registry.Register(new ReleasePartHandler());
            registry.Register(new CheckPlcValueHandler());
            registry.Register(new ShowTextHandler());
            return registry;
        }

        public void Register(IActivityHandler handler)
        {
            handlers[handler.ActivityType] = handler;
        }

        public IActivityHandler Get(string activityType)
        {
            IActivityHandler handler;
            if (!handlers.TryGetValue(activityType, out handler))
            {
                throw new InvalidOperationException("No handler for activity type '" + activityType + "'.");
            }

            return handler;
        }
    }

    /// <summary>Labels and values for the order fields a station can show.</summary>
    public static class OrderFields
    {
        public static readonly string[] All = { "sequenceNumber", "productionNumber", "needsTime", "partsGroup", "model" };

        public static string Label(string field)
        {
            switch (field)
            {
                case "sequenceNumber": return "Sequence number";
                case "productionNumber": return "Production number";
                case "needsTime": return "Needed by";
                case "partsGroup": return "Parts group";
                case "model": return "Model";
                default: return field;
            }
        }

        public static string Value(WorkOrder order, string field)
        {
            switch (field)
            {
                case "sequenceNumber": return order.SequenceNumber;
                case "productionNumber": return order.ProductionNumber;
                case "needsTime": return order.NeedsTime.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                case "partsGroup": return order.PartsGroup;
                case "model": return order.Model;
                default: return string.Empty;
            }
        }
    }

    internal sealed class ScanWorkOrderHandler : IActivityHandler
    {
        public string ActivityType { get { return "ScanWorkOrder"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var pattern = new Regex(node.GetString("barcodePattern"));
            var attempts = node.GetInt("maxAttempts");
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                var code = context.Terminal.RequestScan(new ScanRequest(ScanKind.WorkOrder, node.GetString("prompt")));
                if (string.IsNullOrWhiteSpace(code))
                {
                    return StepOutcome.Aborted("no work order scanned");
                }

                code = code.Trim();
                if (!pattern.IsMatch(code))
                {
                    context.Terminal.ShowError(code + " is not a work order for " + context.Station.Workplace);
                    continue;
                }

                var order = context.Repository.FindWorkOrder(code);
                if (order == null)
                {
                    context.Terminal.ShowError("Work order " + code + " not found");
                    continue;
                }

                context.Order = order;
                context.Terminal.OrderLoaded(order);
                return StepOutcome.Ok(order.Barcode + ", parts group " + order.PartsGroup);
            }

            return StepOutcome.Aborted("no valid work order after " + attempts + " scans");
        }
    }

    internal sealed class ShowOrderDetailHandler : IActivityHandler
    {
        public string ActivityType { get { return "ShowOrderDetail"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var fields = node.GetList("fields");
            context.Terminal.ShowOrderDetail(context.Order, fields);
            if (node.GetBool("requireConfirm") && !context.Terminal.RequestConfirm("Confirm the order details"))
            {
                return StepOutcome.Aborted("order details not confirmed");
            }

            return StepOutcome.Ok("showed " + string.Join(", ", fields));
        }
    }

    internal sealed class ScanContinueHandler : IActivityHandler
    {
        public string ActivityType { get { return "ScanContinue"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var expected = node.GetString("continueCode");
            var attempts = node.GetInt("maxAttempts");
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                var code = context.Terminal.RequestScan(new ScanRequest(ScanKind.Continue, node.GetString("prompt"), expected));
                if (code == null)
                {
                    return StepOutcome.Aborted("continue not scanned");
                }

                if (string.Equals(code.Trim(), expected, StringComparison.Ordinal))
                {
                    return StepOutcome.Ok("continue scanned");
                }

                context.Terminal.ShowError("Scan the continue code to go on");
            }

            return StepOutcome.Aborted("no continue code after " + attempts + " scans");
        }
    }

    internal sealed class VisualCheckHandler : IActivityHandler
    {
        private static readonly Regex PositionPattern = new Regex("^([A-Z])([0-9]{1,2})$");

        public string ActivityType { get { return "VisualCheck"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var request = new VisualCheckRequest
            {
                Prompt = node.GetString("prompt"),
                Image = node.GetString("image"),
                Rows = node.GetInt("gridRows"),
                Columns = node.GetInt("gridColumns"),
                Defects = node.GetList("defects"),
            };

            var result = context.Terminal.RequestVisualCheck(request);
            if (result == null)
            {
                return StepOutcome.Aborted("visual check not finished");
            }

            foreach (var mark in result.Defects)
            {
                if (!request.Defects.Contains(mark.Code))
                {
                    return StepOutcome.Aborted("unknown defect '" + mark.Code + "'; this check knows: " + string.Join(", ", request.Defects));
                }

                var match = PositionPattern.Match(mark.Position ?? string.Empty);
                if (!match.Success || match.Groups[1].Value[0] - 'A' >= request.Rows || int.Parse(match.Groups[2].Value) < 1 || int.Parse(match.Groups[2].Value) > request.Columns)
                {
                    return StepOutcome.Aborted("defect position '" + mark.Position + "' is outside the " + request.Rows + " x " + request.Columns + " grid");
                }
            }

            if (result.Defects.Count == 0)
            {
                return StepOutcome.Ok("no defects");
            }

            var found = string.Join(", ", result.Defects.Select(d => d.ToString()));
            return node.GetBool("nioOnDefect") ? StepOutcome.Nio("defects: " + found) : StepOutcome.Ok("defects recorded: " + found);
        }
    }

    internal sealed class CheckWorkerPermissionHandler : IActivityHandler
    {
        public string ActivityType { get { return "CheckWorkerPermission"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var permission = node.GetString("permission");
            var attempts = node.GetInt("maxAttempts");
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                var badge = context.Terminal.RequestScan(new ScanRequest(ScanKind.Badge, node.GetString("prompt")));
                if (string.IsNullOrWhiteSpace(badge))
                {
                    return StepOutcome.Aborted("no badge scanned");
                }

                badge = badge.Trim();
                if (context.Repository.HasPermission(badge, permission))
                {
                    context.WorkerBadge = badge;
                    return StepOutcome.Ok(badge + " has permission " + permission);
                }

                context.Terminal.ShowError(badge + " does not have permission " + permission);
            }

            return StepOutcome.Aborted("no worker with permission " + permission + " after " + attempts + " scans");
        }
    }

    internal sealed class DowntimeHandlingHandler : IActivityHandler
    {
        public string ActivityType { get { return "DowntimeHandling"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var stopTag = node.GetString("stopTag");
            if (context.Devices.Read(stopTag) == 0)
            {
                return StepOutcome.Ok("no stop signal");
            }

            var started = context.Clock.UtcNow;
            context.Terminal.ShowDowntime(node.GetString("text"));
            var attempts = node.GetInt("maxAttempts");
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                var code = context.Terminal.RequestScan(new ScanRequest(ScanKind.ReleaseCode, node.GetString("prompt")));
                if (code == null)
                {
                    return StepOutcome.Aborted("downtime not released");
                }

                if (!context.Repository.IsValidReleaseCode(context.Station.Workplace, code.Trim()))
                {
                    context.Terminal.ShowError("Wrong release code");
                    continue;
                }

                if (node.GetBool("clearStopTag"))
                {
                    context.Devices.Write(stopTag, 0);
                }

                context.Repository.RecordDowntime(new DowntimeRecord
                {
                    Workplace = context.Station.Workplace,
                    OrderBarcode = context.Order != null ? context.Order.Barcode : null,
                    StartedUtc = started,
                    ReleasedUtc = context.Clock.UtcNow,
                    ReleaseAttempts = attempt,
                });
                return StepOutcome.Ok("stop signal; released with a release code after " + attempt + (attempt == 1 ? " attempt" : " attempts"));
            }

            return StepOutcome.Aborted("downtime not released after " + attempts + " release codes");
        }
    }

    internal sealed class ReleasePartHandler : IActivityHandler
    {
        private const int PollMilliseconds = 100;

        public string ActivityType { get { return "ReleasePart"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var releaseTag = node.GetString("releaseTag");
            var ackTag = node.GetString("ackTag");
            context.Devices.Write(releaseTag, 1);
            if (ackTag == null)
            {
                return StepOutcome.Ok(releaseTag + " set");
            }

            var timeout = node.GetInt("timeoutMs");
            for (var waited = 0; ; waited += PollMilliseconds)
            {
                if (context.Devices.Read(ackTag) != 0)
                {
                    context.Devices.Write(releaseTag, 0);
                    return StepOutcome.Ok(releaseTag + " set, PLC acknowledged on " + ackTag);
                }

                if (waited >= timeout)
                {
                    context.Devices.Write(releaseTag, 0);
                    return StepOutcome.Aborted("PLC did not acknowledge on " + ackTag + " within " + timeout + " ms");
                }

                context.Clock.Sleep(PollMilliseconds);
            }
        }
    }

    internal sealed class CheckPlcValueHandler : IActivityHandler
    {
        public string ActivityType { get { return "CheckPlcValue"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var tag = node.GetString("tag");
            var min = node.GetInt("min");
            var max = node.GetInt("max");
            var unit = node.GetString("unit");
            var value = context.Devices.Read(tag);
            var shown = value + (string.IsNullOrEmpty(unit) ? string.Empty : " " + unit);
            if (min > max)
            {
                return StepOutcome.Aborted("min " + min + " is above max " + max);
            }

            return value >= min && value <= max
                ? StepOutcome.Ok(tag + " = " + shown + ", within " + min + ".." + max)
                : StepOutcome.Nio(tag + " = " + shown + ", outside " + min + ".." + max);
        }
    }

    internal sealed class ShowTextHandler : IActivityHandler
    {
        public string ActivityType { get { return "ShowText"; } }

        public StepOutcome Execute(ActivityNode node, CycleContext context)
        {
            var text = node.GetString("text");
            context.Terminal.ShowMessage(text);
            if (node.GetBool("requireConfirm") && !context.Terminal.RequestConfirm(text))
            {
                return StepOutcome.Aborted("text not confirmed");
            }

            return StepOutcome.Ok("showed the text");
        }
    }
}
