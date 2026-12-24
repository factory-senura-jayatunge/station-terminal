using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Workflow.Configuration
{
    /// <summary>A plant's overlays: the stations that run differently at that plant than in the base release.</summary>
    public sealed class PlantConfig
    {
        public PlantConfig(string name)
        {
            Name = name;
            Stations = new List<PlantStation>();
        }

        public string Name { get; private set; }

        /// <summary>The overlaid stations that passed validation, merged onto their base station.</summary>
        public List<PlantStation> Stations { get; private set; }

        public PlantStation Find(string workplace)
        {
            return Stations.FirstOrDefault(s => s.Workplace == workplace);
        }
    }

    /// <summary>One base station with a plant's overlay applied.</summary>
    public sealed class PlantStation
    {
        public PlantStation()
        {
            Changes = new List<string>();
        }

        public string Plant { get; internal set; }
        public string Workplace { get; internal set; }
        public string OverlayPath { get; internal set; }
        public string OverlayDisplayPath { get; internal set; }

        /// <summary>Why the plant differs, from the overlay's 'note'.</summary>
        public string Note { get; internal set; }

        /// <summary>What the overlay does, one entry per change, for example "removes visual-check".</summary>
        public List<string> Changes { get; private set; }

        /// <summary>The merged station file: the base station with the overlay applied.</summary>
        public JObject Json { get; internal set; }

        public StationDefinition Station { get; internal set; }
        public StationSimulation Simulation { get; internal set; }
        public string SimulationPath { get; internal set; }
        public string SimulationDisplayPath { get; internal set; }

        /// <summary>True when the plant has its own simulated cycles instead of the base station's.</summary>
        public bool HasOwnSimulation { get; internal set; }
    }

    /// <summary>
    /// Applies a plant overlay to a base station file. An overlay names activities by id: it can remove
    /// them, insert new ones before or after an id, change parameters and 'when' conditions, change PLC
    /// tag addresses and the line text. The merged result is validated like any station file.
    /// </summary>
    public static class PlantOverlay
    {
        public static readonly Regex PlantNamePattern = new Regex("^[a-z][a-z0-9-]*$");
        private static readonly string[] OverlayKeys = { "workplace", "note", "line", "remove", "insert", "parameters", "when", "plcTags" };
        private static readonly string[] InsertKeys = { "after", "before", "activity" };

        /// <summary>Returns the merged station, or null when the overlay itself has a problem (added to <paramref name="issues"/>).</summary>
        public static JObject Apply(JObject station, JObject overlay, string displayPath, IList<ValidationIssue> issues, IList<string> changes)
        {
            var before = issues.Count;
            var r = new Reporter(displayPath, issues);
            r.UnknownKeys(overlay, OverlayKeys, "overlay");
            r.String(overlay, "workplace", "overlay", true);
            r.String(overlay, "note", "overlay", true);
            var merged = (JObject)station.DeepClone();

            var line = r.String(overlay, "line", "overlay", false);
            if (line != null)
            {
                merged["line"] = line;
                changes.Add("line is \"" + line + "\"");
            }

            Remove(overlay["remove"], merged, r, changes);
            EditActivities(overlay["parameters"], "parameters", merged, r, changes, SetParameters);
            EditActivities(overlay["when"], "when", merged, r, changes, SetCondition);
            Insert(overlay["insert"], merged, r, changes);
            SetTags(overlay["plcTags"], merged, r, changes);

            return issues.Count == before ? merged : null;
        }

        private static void Remove(JToken token, JObject merged, Reporter r, IList<string> changes)
        {
            if (token == null)
            {
                return;
            }

            var ids = token as JArray;
            if (ids == null || ids.Count == 0 || ids.Any(t => t.Type != JTokenType.String))
            {
                r.Error(token, "overlay: 'remove' is a non-empty list of activity ids, for example [\"visual-check\"]");
                return;
            }

            foreach (var id in ids)
            {
                var activity = Find(merged, (string)id, r, id, "remove");
                if (activity != null)
                {
                    activity.Remove();
                    changes.Add("removes " + (string)id);
                }
            }
        }

        private static void EditActivities(JToken token, string key, JObject merged, Reporter r, IList<string> changes,
            Action<JObject, JProperty, Reporter, IList<string>> edit)
        {
            if (token == null)
            {
                return;
            }

            var byId = token as JObject;
            if (byId == null)
            {
                r.Error(token, "overlay: '" + key + "' maps activity ids to changes, for example { \"visual-check\": { ... } }");
                return;
            }

            foreach (var property in byId.Properties())
            {
                var activity = Find(merged, property.Name, r, property, "change the " + key + " of");
                if (activity != null)
                {
                    edit(activity, property, r, changes);
                }
            }
        }

        private static void SetParameters(JObject activity, JProperty change, Reporter r, IList<string> changes)
        {
            var values = change.Value as JObject;
            if (values == null || !values.Properties().Any())
            {
                r.Error(change.Value, "overlay: parameters of '" + change.Name + "' map parameter names to new values (null goes back to the catalog default)");
                return;
            }

            var parameters = activity["parameters"] as JObject;
            if (parameters == null)
            {
                parameters = new JObject();
                activity["parameters"] = parameters;
            }

            foreach (var value in values.Properties())
            {
                if (value.Value.Type == JTokenType.Null)
                {
                    parameters.Remove(value.Name);
                }
                else
                {
                    parameters[value.Name] = value.Value.DeepClone();
                }
            }

            if (!parameters.Properties().Any())
            {
                activity.Remove("parameters");
            }

            changes.Add("changes " + change.Name + " (" + string.Join(", ", values.Properties().Select(p => p.Name)) + ")");
        }

        private static void SetCondition(JObject activity, JProperty change, Reporter r, IList<string> changes)
        {
            if (change.Value.Type == JTokenType.Null)
            {
                activity.Remove("when");
                changes.Add(change.Name + " runs for every parts group");
                return;
            }

            if (!(change.Value is JObject))
            {
                r.Error(change.Value, "overlay: 'when' of '" + change.Name + "' is a condition such as { \"partsGroup\": [\"1563_FSL\"] }, or null to always run");
                return;
            }

            activity["when"] = change.Value.DeepClone();
            changes.Add("changes when " + change.Name + " runs");
        }

        private static void Insert(JToken token, JObject merged, Reporter r, IList<string> changes)
        {
            if (token == null)
            {
                return;
            }

            var items = token as JArray;
            if (items == null || items.Count == 0)
            {
                r.Error(token, "overlay: 'insert' is a non-empty list of { \"after\": \"<id>\", \"activity\": { ... } }");
                return;
            }

            foreach (var item in items)
            {
                var obj = item as JObject;
                if (obj == null)
                {
                    r.Error(item, "overlay: each insert is { \"after\" or \"before\": \"<id>\", \"activity\": { ... } }");
                    continue;
                }

                r.UnknownKeys(obj, InsertKeys, "overlay insert");
                var after = r.String(obj, "after", "overlay insert", false);
                var beforeId = r.String(obj, "before", "overlay insert", false);
                var activity = obj["activity"] as JObject;
                if ((after == null) == (beforeId == null))
                {
                    r.Error(obj, "overlay insert: give exactly one of 'after' and 'before'");
                    continue;
                }

                if (activity == null)
                {
                    r.Error(obj, "overlay insert: 'activity' is the activity to add, written as in a station file");
                    continue;
                }

                var anchorId = after ?? beforeId;
                var anchor = Find(merged, anchorId, r, obj, "insert next to");
                if (anchor == null)
                {
                    continue;
                }

                var copy = activity.DeepClone();
                if (after != null)
                {
                    anchor.AddAfterSelf(copy);
                }
                else
                {
                    anchor.AddBeforeSelf(copy);
                }

                var id = activity["id"] != null && activity["id"].Type == JTokenType.String ? (string)activity["id"] : "an activity";
                changes.Add("adds " + id + (after != null ? " after " : " before ") + anchorId);
            }
        }

        private static void SetTags(JToken token, JObject merged, Reporter r, IList<string> changes)
        {
            if (token == null)
            {
                return;
            }

            var tags = token as JObject;
            if (tags == null)
            {
                r.Error(token, "overlay: 'plcTags' maps tag names to new addresses (null removes the tag)");
                return;
            }

            var target = merged["plcTags"] as JObject;
            if (target == null)
            {
                target = new JObject();
                merged["plcTags"] = target;
            }

            foreach (var tag in tags.Properties())
            {
                if (tag.Value.Type == JTokenType.Null)
                {
                    target.Remove(tag.Name);
                }
                else
                {
                    target[tag.Name] = tag.Value.DeepClone();
                }
            }

            changes.Add("changes PLC tags " + string.Join(", ", tags.Properties().Select(p => p.Name)));
        }

        private static JObject Find(JObject station, string id, Reporter r, JToken at, string action)
        {
            var found = Activities(station).FirstOrDefault(a => a["id"] != null && a["id"].Type == JTokenType.String && (string)a["id"] == id);
            if (found == null)
            {
                var known = Activities(station).Select(a => a["id"]).Where(t => t != null && t.Type == JTokenType.String).Select(t => (string)t);
                r.Error(at, "overlay: cannot " + action + " '" + id + "': the station has no such activity (it has: " + string.Join(", ", known) + ")");
            }

            return found;
        }

        private static IEnumerable<JObject> Activities(JToken parent)
        {
            var list = parent["activities"] as JArray;
            if (list == null)
            {
                yield break;
            }

            foreach (var activity in list.OfType<JObject>())
            {
                yield return activity;
                foreach (var child in Activities(activity))
                {
                    yield return child;
                }
            }
        }
    }
}
