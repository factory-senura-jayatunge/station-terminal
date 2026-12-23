using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using StationTerminal.Workflow.Configuration;
using StationTerminal.Workflow.Runtime;

namespace StationTerminal.Workflow.Simulation
{
    public static class SimulationLoader
    {
        public static StationSimulation Load(string path, string displayPath, StationDefinition station, IList<ValidationIssue> issues)
        {
            StationSimulation simulation;
            try
            {
                simulation = Deserialize(File.ReadAllText(path));
            }
            catch (JsonException ex)
            {
                var line = ex is JsonReaderException ? ((JsonReaderException)ex).LineNumber
                    : ex is JsonSerializationException ? ((JsonSerializationException)ex).LineNumber : 0;
                issues.Add(new ValidationIssue(displayPath, line, ex.Message));
                return null;
            }
            catch (IOException ex)
            {
                issues.Add(new ValidationIssue(displayPath, 0, "cannot read the file: " + ex.Message));
                return null;
            }

            return Check(simulation, displayPath, station, issues) ? simulation : null;
        }

        public static StationSimulation Deserialize(string json)
        {
            var settings = new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error };
            var simulation = JsonConvert.DeserializeObject<StationSimulation>(json, settings);
            if (simulation == null)
            {
                throw new JsonSerializationException("the file is empty");
            }

            return simulation;
        }

        public static bool Check(StationSimulation simulation, string displayPath, StationDefinition station, IList<ValidationIssue> issues)
        {
            var before = issues.Count;
            Action<string> error = message => issues.Add(new ValidationIssue(displayPath, 0, message));

            if (simulation.Workplace != station.Workplace)
            {
                error("workplace '" + simulation.Workplace + "' does not match the station " + station.Workplace);
            }

            foreach (var duplicate in simulation.Orders.GroupBy(o => o.Barcode).Where(g => g.Count() > 1))
            {
                error("order " + duplicate.Key + " is listed twice");
            }

            if (simulation.Cycles.Count == 0)
            {
                error("no cycles; add at least one simulated cycle");
            }

            var stepIds = new HashSet<string>(station.Steps().Select(s => s.Id), StringComparer.Ordinal);
            var badges = new HashSet<string>(simulation.Workers.Select(w => w.Badge), StringComparer.Ordinal);
            var index = 0;
            foreach (var cycle in simulation.Cycles)
            {
                index++;
                var where = "cycle " + index + (string.IsNullOrWhiteSpace(cycle.Name) ? string.Empty : " (" + cycle.Name + ")");
                if (string.IsNullOrWhiteSpace(cycle.Name))
                {
                    error(where + ": 'name' is missing");
                }

                if (cycle.Scans == null || cycle.Scans.WorkOrder.Count == 0)
                {
                    error(where + ": scans.workOrder needs at least one barcode");
                }

                if (cycle.Worker != null && !badges.Contains(cycle.Worker))
                {
                    error(where + ": worker " + cycle.Worker + " is not in 'workers'");
                }

                foreach (var tag in cycle.Plc.Keys.Where(t => !station.PlcTags.ContainsKey(t)))
                {
                    error(where + ": unknown PLC tag '" + tag + "'; the station declares: " + string.Join(", ", station.PlcTags.Keys));
                }

                if (cycle.Expect == null)
                {
                    error(where + ": 'expect' is missing; say which steps run and the result");
                    continue;
                }

                CycleOutcome outcome;
                if (!Enum.TryParse(cycle.Expect.Result, false, out outcome))
                {
                    error(where + ": expect.result is IO, NIO or Aborted");
                }

                foreach (var id in cycle.Expect.Steps.Where(s => !stepIds.Contains(s)))
                {
                    error(where + ": expect.steps names '" + id + "', which is not an activity of " + station.Workplace);
                }
            }

            return issues.Count == before;
        }
    }
}
