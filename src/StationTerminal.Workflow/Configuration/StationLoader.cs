using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace StationTerminal.Workflow.Configuration
{
    /// <summary>
    /// Reads a station file and checks it against the activity catalog. A station with any issue
    /// is not returned, so nothing runs a configuration that failed validation.
    /// </summary>
    public static class StationLoader
    {
        private static readonly Regex WorkplacePattern = new Regex("^[A-Z]{2}[0-9]{3,5}$");
        private static readonly Regex IdPattern = new Regex("^[a-z][a-z0-9-]*$");
        private static readonly Regex TagNamePattern = new Regex("^[A-Za-z][A-Za-z0-9]*$");
        private static readonly Regex AddressPattern = new Regex("^(coil|discrete|input|holding):([0-9]{1,5})$");
        private static readonly string[] StationKeys = { "workplace", "description", "line", "revision", "plcTags", "activities" };
        private static readonly string[] NodeKeys = { "id", "type", "title", "when", "parameters", "activities" };
        private static readonly string[] ConditionKeys = { "partsGroup" };

        /// <param name="requireFileNameMatch">False for a copy outside config/stations, such as the previous revision of a file.</param>
        public static StationDefinition Load(string path, string displayPath, ActivityCatalog catalog, IList<ValidationIssue> issues, bool requireFileNameMatch = true)
        {
            var root = JsonFile.LoadObject(path, displayPath, issues);
            if (root == null)
            {
                return null;
            }

            var expected = requireFileNameMatch ? Path.GetFileNameWithoutExtension(path) : null;
            return Parse(root, expected, path, displayPath, catalog, issues);
        }

        public static StationDefinition ParseText(string json, string displayPath, ActivityCatalog catalog, IList<ValidationIssue> issues)
        {
            var root = JsonFile.ParseObject(json, displayPath, issues);
            return root == null ? null : Parse(root, null, null, displayPath, catalog, issues);
        }

        internal static StationDefinition ParseObject(JObject root, string expectedWorkplace, string displayPath, ActivityCatalog catalog, IList<ValidationIssue> issues)
        {
            return Parse(root, expectedWorkplace, null, displayPath, catalog, issues);
        }

        private static StationDefinition Parse(JObject root, string expectedWorkplace, string path, string displayPath, ActivityCatalog catalog, IList<ValidationIssue> issues)
        {
            var before = issues.Count;
            var r = new Reporter(displayPath, issues);
            r.UnknownKeys(root, StationKeys, "station");

            var station = new StationDefinition { SourcePath = path, DisplayPath = displayPath };
            station.Workplace = r.String(root, "workplace", "station", true);
            if (station.Workplace != null && !WorkplacePattern.IsMatch(station.Workplace))
            {
                r.Error(root["workplace"], "station: workplace '" + station.Workplace + "' should look like OP9000 (two capitals and 3 to 5 digits)");
            }
            else if (station.Workplace != null && expectedWorkplace != null && station.Workplace != expectedWorkplace)
            {
                r.Error(root["workplace"], "station: workplace '" + station.Workplace + "' does not match the file name " + expectedWorkplace + ".json");
            }

            station.Description = r.String(root, "description", "station", true);
            station.Line = r.String(root, "line", "station", false);
            var revision = r.Int(root, "revision", "station", true);
            if (revision.HasValue && revision.Value < 1)
            {
                r.Error(root["revision"], "station: 'revision' starts at 1");
            }

            station.Revision = revision ?? 0;
            station.PlcTags = ParseTags(root["plcTags"], r);

            var walk = new Walk(catalog, station, r);
            var activities = root["activities"];
            if (activities == null)
            {
                r.Error(root, "station: 'activities' is missing");
                station.Activities = new List<ActivityNode>();
            }
            else
            {
                station.Activities = walk.ParseList(activities, null, "station");
            }

            return issues.Count == before ? station : null;
        }

        private static IReadOnlyDictionary<string, string> ParseTags(JToken token, Reporter r)
        {
            var tags = new Dictionary<string, string>(StringComparer.Ordinal);
            if (token == null)
            {
                return tags;
            }

            var obj = token as JObject;
            if (obj == null)
            {
                r.Error(token, "station: 'plcTags' maps tag names to addresses, for example \"Stop\": \"coil:100\"");
                return tags;
            }

            foreach (var property in obj.Properties())
            {
                if (!TagNamePattern.IsMatch(property.Name))
                {
                    r.Error(property, "PLC tag '" + property.Name + "': names are letters and digits and start with a letter");
                    continue;
                }

                var address = property.Value.Type == JTokenType.String ? (string)property.Value : null;
                var match = address == null ? null : AddressPattern.Match(address);
                if (match == null || !match.Success || int.Parse(match.Groups[2].Value) > 65535)
                {
                    r.Error(property.Value, "PLC tag '" + property.Name + "': the address is coil:, discrete:, input: or holding: followed by 0 to 65535");
                    continue;
                }

                tags[property.Name] = address;
            }

            return tags;
        }

        private sealed class Walk
        {
            private readonly ActivityCatalog catalog;
            private readonly StationDefinition station;
            private readonly Reporter r;
            private readonly Dictionary<string, int> idLines = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> typeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            private bool orderScanned;

            public Walk(ActivityCatalog catalog, StationDefinition station, Reporter r)
            {
                this.catalog = catalog;
                this.station = station;
                this.r = r;
            }

            public IList<ActivityNode> ParseList(JToken token, ActivityNode parent, string where)
            {
                var list = new List<ActivityNode>();
                var array = token as JArray;
                if (array == null || array.Count == 0)
                {
                    r.Error(token, where + ": 'activities' must be a non-empty list");
                    return list;
                }

                foreach (var item in array)
                {
                    var node = ParseNode(item, parent, where);
                    if (node != null)
                    {
                        list.Add(node);
                    }
                }

                return list;
            }

            private ActivityNode ParseNode(JToken token, ActivityNode parent, string where)
            {
                var obj = token as JObject;
                if (obj == null)
                {
                    r.Error(token, where + ": each activity is an object with id, type and parameters");
                    return null;
                }

                var label = "activity";
                var id = r.String(obj, "id", label, true);
                if (id != null)
                {
                    label = "activity '" + id + "'";
                    int firstLine;
                    if (!IdPattern.IsMatch(id))
                    {
                        r.Error(obj["id"], label + ": ids are lower-case letters, digits and dashes, for example scan-order");
                    }
                    else if (idLines.TryGetValue(id, out firstLine))
                    {
                        r.Error(obj["id"], label + ": the id is already used on line " + firstLine);
                    }
                    else
                    {
                        idLines[id] = JsonFile.Line(obj);
                    }
                }

                r.UnknownKeys(obj, NodeKeys, label);
                var node = new ActivityNode { Id = id, Parent = parent, Line = JsonFile.Line(obj), Source = obj };
                node.Type = r.String(obj, "type", label, true);
                node.Title = r.String(obj, "title", label, false);
                node.Definition = catalog.Find(node.Type);
                if (node.Type != null && node.Definition == null)
                {
                    r.Error(obj["type"], label + ": unknown activity type '" + node.Type + "'; the catalog has: "
                        + string.Join(", ", catalog.Types.Select(t => t.Type)));
                }

                ParseCondition(obj["when"], node, label);

                if (node.Definition == null)
                {
                    return null;
                }

                CountType(node.Definition, obj, label);
                if (node.Definition.RequiresOrder && !orderScanned)
                {
                    r.Error(obj, label + ": " + node.Type + " needs a work order, so an activity that scans the order must come before it");
                }

                ParseParameters(obj["parameters"], node, label);

                if (node.Definition.IsContainer)
                {
                    var children = obj["activities"];
                    if (children == null)
                    {
                        r.Error(obj, label + ": a " + node.Type + " needs 'activities'");
                    }
                    else
                    {
                        foreach (var child in ParseList(children, node, label))
                        {
                            node.Children.Add(child);
                        }
                    }
                }
                else if (obj["activities"] != null)
                {
                    r.Error(obj["activities"], label + ": only container activities (such as Sequence) hold other activities");
                }

                if (node.Definition.ProvidesOrder)
                {
                    orderScanned = true;
                }

                return node;
            }

            private void ParseCondition(JToken token, ActivityNode node, string label)
            {
                if (token == null)
                {
                    return;
                }

                var obj = token as JObject;
                if (obj == null)
                {
                    r.Error(token, label + ": 'when' is an object, for example { \"partsGroup\": [\"1563_FSL\"] }");
                    return;
                }

                r.UnknownKeys(obj, ConditionKeys, label + " 'when'");
                var groups = obj["partsGroup"] as JArray;
                if (groups == null || groups.Count == 0 || groups.Any(g => g.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)g)))
                {
                    r.Error(obj, label + ": 'when.partsGroup' must be a non-empty list of parts groups");
                    return;
                }

                if (!orderScanned)
                {
                    r.Error(token, label + ": a 'when' condition reads the work order, so an activity that scans the order must come before it");
                }

                node.PartsGroups = groups.Select(g => (string)g).ToList();
            }

            private void ParseParameters(JToken token, ActivityNode node, string label)
            {
                var definition = node.Definition;
                var given = token as JObject;
                if (token != null && given == null)
                {
                    r.Error(token, label + ": 'parameters' must be an object");
                }

                if (given != null)
                {
                    foreach (var property in given.Properties())
                    {
                        var parameter = definition.FindParameter(property.Name);
                        if (parameter == null)
                        {
                            var known = definition.Parameters.Count == 0 ? "none" : string.Join(", ", definition.Parameters.Select(p => p.Name));
                            r.Error(property, label + ": unknown parameter '" + property.Name + "'; " + definition.Type + " takes: " + known);
                            continue;
                        }

                        var problem = ParameterChecker.Check(parameter, property.Value, station.PlcTags);
                        if (problem != null)
                        {
                            r.Error(property.Value, label + ": parameter '" + property.Name + "' " + problem);
                            continue;
                        }

                        node.Parameters[property.Name] = property.Value;
                    }
                }

                foreach (var parameter in definition.Parameters)
                {
                    if (given != null && given[parameter.Name] != null)
                    {
                        continue;
                    }

                    if (parameter.Required)
                    {
                        r.Error(given ?? token ?? node.Source, label + ": " + definition.Type + " needs the parameter '" + parameter.Name + "' (" + parameter.Description + ")");
                    }
                    else if (parameter.Default != null)
                    {
                        node.Parameters[parameter.Name] = parameter.Default;
                    }
                }
            }

            private void CountType(ActivityTypeDefinition definition, JObject obj, string label)
            {
                int count;
                typeCounts.TryGetValue(definition.Type, out count);
                typeCounts[definition.Type] = ++count;
                if (definition.MaxPerStation.HasValue && count > definition.MaxPerStation.Value)
                {
                    r.Error(obj, label + ": a station has at most " + definition.MaxPerStation.Value + " " + definition.Type + " activity");
                }
            }
        }
    }
}
