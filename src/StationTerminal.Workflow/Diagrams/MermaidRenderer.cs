using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using StationTerminal.Workflow.Configuration;

namespace StationTerminal.Workflow.Diagrams
{
    /// <summary>
    /// Draws a station's workflow as a Mermaid flowchart, for pull request descriptions and reviews by
    /// process experts. Conditions become decisions, NIO-capable checks get an edge to the NIO end.
    /// </summary>
    public static class MermaidRenderer
    {
        public const string AddedClass = "added";
        public const string ChangedClass = "changed";

        /// <param name="nodeClasses">Optional class per activity id (<see cref="AddedClass"/>, <see cref="ChangedClass"/>) to highlight it.</param>
        public static string Render(StationDefinition station, IDictionary<string, string> nodeClasses = null)
        {
            var writer = new Writer(nodeClasses ?? new Dictionary<string, string>());
            return writer.Render(station);
        }

        private sealed class Pending
        {
            public Pending(string from, string label)
            {
                From = from;
                Label = label;
            }

            public string From { get; private set; }
            public string Label { get; private set; }
        }

        private sealed class Writer
        {
            private readonly IDictionary<string, string> nodeClasses;
            private readonly StringBuilder declarations = new StringBuilder();
            private readonly StringBuilder edges = new StringBuilder();
            private readonly Dictionary<string, List<string>> classMembers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            private bool usesNio;
            private int number;

            public Writer(IDictionary<string, string> nodeClasses)
            {
                this.nodeClasses = nodeClasses;
            }

            public string Render(StationDefinition station)
            {
                declarations.AppendLine("    start([\"" + Escape(station.Workplace + ": cycle start") + "\"])");
                var pending = new List<Pending> { new Pending("start", null) };
                foreach (var node in station.Activities)
                {
                    pending = RenderNode(node, pending, "    ");
                }

                declarations.AppendLine("    done([\"Part released\"])");
                Connect(pending, "done");
                if (usesNio)
                {
                    declarations.AppendLine("    nio([\"NIO: part to rework\"])");
                    AddClass("nio", "nio");
                }

                var text = new StringBuilder();
                text.AppendLine("flowchart TD");
                text.Append(declarations);
                text.Append(edges);
                text.AppendLine("    classDef nio fill:#c62828,stroke:#8e0000,color:#ffffff");
                text.AppendLine("    classDef " + AddedClass + " fill:#e8f5e9,stroke:#2e7d32,stroke-width:3px");
                text.AppendLine("    classDef " + ChangedClass + " fill:#fff8e1,stroke:#f9a825,stroke-width:3px");
                foreach (var pair in classMembers.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    text.AppendLine("    class " + string.Join(",", pair.Value) + " " + pair.Key);
                }

                return text.ToString();
            }

            private List<Pending> RenderNode(ActivityNode node, List<Pending> pending, string indent)
            {
                string highlight;
                nodeClasses.TryGetValue(node.Id, out highlight);
                if (node.PartsGroups == null)
                {
                    return RenderBody(node, pending, indent, highlight);
                }

                var decision = "c_" + Id(node);
                var groups = string.Join(", ", node.PartsGroups);
                declarations.AppendLine(indent + decision + "{\"" + Escape("Parts group " + (node.PartsGroups.Count > 1 ? "in " : string.Empty) + groups + "?") + "\"}");
                if (highlight != null)
                {
                    AddClass(decision, highlight);
                }

                Connect(pending, decision);
                var after = RenderBody(node, new List<Pending> { new Pending(decision, "yes") }, indent, highlight);
                after.Add(new Pending(decision, "no"));
                return after;
            }

            private List<Pending> RenderBody(ActivityNode node, List<Pending> pending, string indent, string highlight)
            {
                if (node.Definition.IsContainer)
                {
                    declarations.AppendLine(indent + "subgraph " + Id(node) + " [\"" + Escape(node.DisplayTitle) + "\"]");
                    declarations.AppendLine(indent + "    direction TB");
                    foreach (var child in node.Children)
                    {
                        pending = RenderNode(child, pending, indent + "    ");
                    }

                    declarations.AppendLine(indent + "end");
                    return pending;
                }

                number++;
                var id = Id(node);
                var label = number + ". " + node.DisplayTitle + "<br/>" + node.Type + Detail(node);
                declarations.AppendLine(indent + id + "[\"" + Escape(label) + "\"]");
                if (highlight != null)
                {
                    AddClass(id, highlight);
                }

                Connect(pending, id);
                if (node.Definition.CanReportNio)
                {
                    usesNio = true;
                    edges.AppendLine("    " + id + " -. NIO .-> nio");
                }

                return new List<Pending> { new Pending(id, null) };
            }

            private static string Detail(ActivityNode node)
            {
                switch (node.Type)
                {
                    case "CheckWorkerPermission": return ": " + node.GetString("permission");
                    case "CheckPlcValue": return ": " + node.GetString("tag") + " " + node.GetInt("min") + ".." + node.GetInt("max") + " " + node.GetString("unit");
                    case "DowntimeHandling": return ": " + node.GetString("stopTag") + ", release code";
                    case "ReleasePart": return ": " + node.GetString("releaseTag");
                    default: return string.Empty;
                }
            }

            private void Connect(IEnumerable<Pending> pending, string to)
            {
                foreach (var from in pending)
                {
                    edges.AppendLine(from.Label == null
                        ? "    " + from.From + " --> " + to
                        : "    " + from.From + " -- " + from.Label + " --> " + to);
                }
            }

            private void AddClass(string id, string cssClass)
            {
                List<string> members;
                if (!classMembers.TryGetValue(cssClass, out members))
                {
                    members = new List<string>();
                    classMembers[cssClass] = members;
                }

                members.Add(id);
            }

            private static string Id(ActivityNode node)
            {
                return "s_" + node.Id.Replace('-', '_');
            }

            private static string Escape(string text)
            {
                return text.Replace("\"", "#quot;").TrimEnd();
            }
        }
    }

    /// <summary>Which activities a new revision of a station adds, changes or removes.</summary>
    public sealed class StationDiff
    {
        private StationDiff()
        {
            Added = new List<string>();
            Changed = new List<string>();
            Removed = new List<string>();
        }

        public List<string> Added { get; private set; }
        public List<string> Changed { get; private set; }
        public List<string> Removed { get; private set; }

        public static StationDiff Compare(StationDefinition before, StationDefinition after)
        {
            var diff = new StationDiff();
            var old = before.AllNodes().ToDictionary(n => n.Id, StringComparer.Ordinal);
            var current = after.AllNodes().ToDictionary(n => n.Id, StringComparer.Ordinal);
            foreach (var node in after.AllNodes())
            {
                ActivityNode previous;
                if (!old.TryGetValue(node.Id, out previous))
                {
                    diff.Added.Add(node.Id);
                }
                else if (!Same(previous, node))
                {
                    diff.Changed.Add(node.Id);
                }
            }

            diff.Removed.AddRange(before.AllNodes().Where(n => !current.ContainsKey(n.Id)).Select(n => n.Id));
            return diff;
        }

        public IDictionary<string, string> NodeClasses()
        {
            var classes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var id in Added) classes[id] = MermaidRenderer.AddedClass;
            foreach (var id in Changed) classes[id] = MermaidRenderer.ChangedClass;
            return classes;
        }

        private static bool Same(ActivityNode a, ActivityNode b)
        {
            var parentA = a.Parent == null ? null : a.Parent.Id;
            var parentB = b.Parent == null ? null : b.Parent.Id;
            if (a.Type != b.Type || a.Title != b.Title || parentA != parentB)
            {
                return false;
            }

            var groupsA = a.PartsGroups == null ? string.Empty : string.Join("|", a.PartsGroups);
            var groupsB = b.PartsGroups == null ? string.Empty : string.Join("|", b.PartsGroups);
            if (groupsA != groupsB || a.Parameters.Count != b.Parameters.Count)
            {
                return false;
            }

            foreach (var pair in a.Parameters)
            {
                Newtonsoft.Json.Linq.JToken other;
                if (!b.Parameters.TryGetValue(pair.Key, out other) || !Newtonsoft.Json.Linq.JToken.DeepEquals(pair.Value, other))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
