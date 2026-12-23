using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace StationTerminal.Workflow.Configuration
{
    /// <summary>One activity in a station's activity tree. Parameters include the catalog defaults.</summary>
    public sealed class ActivityNode
    {
        public ActivityNode()
        {
            Parameters = new Dictionary<string, JToken>(StringComparer.Ordinal);
            Children = new List<ActivityNode>();
        }

        public string Id { get; internal set; }
        public string Type { get; internal set; }
        public string Title { get; internal set; }
        public ActivityTypeDefinition Definition { get; internal set; }

        /// <summary>Parts groups the activity runs for, or null when it always runs.</summary>
        public IList<string> PartsGroups { get; internal set; }

        public IDictionary<string, JToken> Parameters { get; private set; }
        public IList<ActivityNode> Children { get; private set; }
        public ActivityNode Parent { get; internal set; }
        public int Line { get; internal set; }

        /// <summary>The JSON the activity was read from, unchanged (no defaults added).</summary>
        public JObject Source { get; internal set; }

        public string DisplayTitle
        {
            get { return Title ?? (Definition != null ? Definition.Title : Type); }
        }

        public string GetString(string name)
        {
            JToken token;
            return Parameters.TryGetValue(name, out token) && token.Type != JTokenType.Null ? (string)token : null;
        }

        public int GetInt(string name)
        {
            return (int)Require(name);
        }

        public bool GetBool(string name)
        {
            return (bool)Require(name);
        }

        public IList<string> GetList(string name)
        {
            JToken token;
            return Parameters.TryGetValue(name, out token) ? token.Values<string>().ToList() : new List<string>();
        }

        private JToken Require(string name)
        {
            JToken token;
            if (!Parameters.TryGetValue(name, out token))
            {
                throw new InvalidOperationException("Activity '" + Id + "' has no parameter '" + name + "'.");
            }

            return token;
        }
    }

    /// <summary>A workplace's configuration: its PLC tags and its activity tree.</summary>
    public sealed class StationDefinition
    {
        public string Workplace { get; internal set; }
        public string Description { get; internal set; }
        public string Line { get; internal set; }
        public int Revision { get; internal set; }
        public IReadOnlyDictionary<string, string> PlcTags { get; internal set; }
        public IList<ActivityNode> Activities { get; internal set; }
        public string SourcePath { get; internal set; }
        public string DisplayPath { get; internal set; }

        /// <summary>Every activity, containers included, in document order.</summary>
        public IEnumerable<ActivityNode> AllNodes()
        {
            return Activities.SelectMany(Walk);
        }

        /// <summary>The activities that do work (no containers), in the order a cycle meets them.</summary>
        public IEnumerable<ActivityNode> Steps()
        {
            return AllNodes().Where(n => !n.Definition.IsContainer);
        }

        public ActivityNode Find(string id)
        {
            return AllNodes().FirstOrDefault(n => n.Id == id);
        }

        private static IEnumerable<ActivityNode> Walk(ActivityNode node)
        {
            yield return node;
            foreach (var descendant in node.Children.SelectMany(Walk))
            {
                yield return descendant;
            }
        }
    }
}
