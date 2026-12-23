using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace StationTerminal.Workflow.Configuration
{
    public enum ParameterKind
    {
        String,
        Int,
        Bool,
        Regex,
        Tag,
        Choice,
        StringList,
        ChoiceList,
    }

    public sealed class ParameterDefinition
    {
        public string Name { get; internal set; }
        public ParameterKind Kind { get; internal set; }
        public bool Required { get; internal set; }
        public JToken Default { get; internal set; }
        public string Description { get; internal set; }
        public int? Min { get; internal set; }
        public int? Max { get; internal set; }
        public IList<string> Values { get; internal set; }
    }

    /// <summary>An activity type from the catalog: what it does and which parameters it takes.</summary>
    public sealed class ActivityTypeDefinition
    {
        public string Type { get; internal set; }
        public string Title { get; internal set; }
        public string Description { get; internal set; }

        /// <summary>Holds child activities instead of doing work itself.</summary>
        public bool IsContainer { get; internal set; }

        /// <summary>Needs a scanned work order earlier in the cycle.</summary>
        public bool RequiresOrder { get; internal set; }

        /// <summary>Loads the work order that later activities and conditions use.</summary>
        public bool ProvidesOrder { get; internal set; }

        /// <summary>Can end the cycle with NIO (part not OK).</summary>
        public bool CanReportNio { get; internal set; }

        public int? MaxPerStation { get; internal set; }
        public IList<ParameterDefinition> Parameters { get; internal set; }

        public ParameterDefinition FindParameter(string name)
        {
            return Parameters.FirstOrDefault(p => p.Name == name);
        }
    }

    /// <summary>The activity types a station may use, loaded from config/catalog/*.json (one file per type).</summary>
    public sealed class ActivityCatalog
    {
        private static readonly string[] ActivityKeys =
        {
            "type", "title", "description", "container", "requiresOrder", "providesOrder", "canReportNio", "maxPerStation", "parameters",
        };

        private static readonly string[] ParameterKeys = { "kind", "required", "default", "description", "min", "max", "values" };

        private static readonly Dictionary<string, ParameterKind> KindNames = new Dictionary<string, ParameterKind>(StringComparer.Ordinal)
        {
            { "string", ParameterKind.String },
            { "int", ParameterKind.Int },
            { "bool", ParameterKind.Bool },
            { "regex", ParameterKind.Regex },
            { "tag", ParameterKind.Tag },
            { "choice", ParameterKind.Choice },
            { "stringList", ParameterKind.StringList },
            { "choiceList", ParameterKind.ChoiceList },
        };

        private readonly Dictionary<string, ActivityTypeDefinition> types;

        public ActivityCatalog(IEnumerable<ActivityTypeDefinition> types)
        {
            this.types = types.ToDictionary(t => t.Type, StringComparer.Ordinal);
        }

        public IEnumerable<ActivityTypeDefinition> Types
        {
            get { return types.Values.OrderBy(t => t.Type, StringComparer.Ordinal); }
        }

        public ActivityTypeDefinition Find(string type)
        {
            ActivityTypeDefinition definition;
            return type != null && types.TryGetValue(type, out definition) ? definition : null;
        }

        public static ActivityCatalog Load(string directory, string displayDirectory, IList<ValidationIssue> issues)
        {
            var definitions = new List<ActivityTypeDefinition>();
            if (!Directory.Exists(directory))
            {
                issues.Add(new ValidationIssue(displayDirectory, 0, "activity catalog folder not found"));
                return new ActivityCatalog(definitions);
            }

            foreach (var path in Directory.GetFiles(directory, "*.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                var display = displayDirectory + "/" + Path.GetFileName(path);
                var root = JsonFile.LoadObject(path, display, issues);
                if (root == null)
                {
                    continue;
                }

                var definition = Parse(root, Path.GetFileNameWithoutExtension(path), new Reporter(display, issues));
                if (definition != null)
                {
                    definitions.Add(definition);
                }
            }

            if (definitions.Count == 0)
            {
                issues.Add(new ValidationIssue(displayDirectory, 0, "the activity catalog is empty"));
            }

            return new ActivityCatalog(definitions);
        }

        private static ActivityTypeDefinition Parse(JObject root, string fileName, Reporter r)
        {
            r.UnknownKeys(root, ActivityKeys, "catalog entry");
            var type = r.String(root, "type", "catalog entry", true);
            if (type != null && type != fileName)
            {
                r.Error(root["type"], "catalog entry: type '" + type + "' must match the file name " + fileName + ".json");
            }

            var definition = new ActivityTypeDefinition
            {
                Type = type,
                Title = r.String(root, "title", "catalog entry", true),
                Description = r.String(root, "description", "catalog entry", true),
                IsContainer = r.Bool(root, "container", "catalog entry"),
                RequiresOrder = r.Bool(root, "requiresOrder", "catalog entry"),
                ProvidesOrder = r.Bool(root, "providesOrder", "catalog entry"),
                CanReportNio = r.Bool(root, "canReportNio", "catalog entry"),
                MaxPerStation = r.Int(root, "maxPerStation", "catalog entry", false),
                Parameters = new List<ParameterDefinition>(),
            };

            var parameters = root["parameters"];
            if (parameters != null && !(parameters is JObject))
            {
                r.Error(parameters, "catalog entry: 'parameters' must be an object");
            }
            else if (parameters != null)
            {
                foreach (var property in ((JObject)parameters).Properties())
                {
                    var parameter = ParseParameter(property, type, r);
                    if (parameter != null)
                    {
                        definition.Parameters.Add(parameter);
                    }
                }
            }

            return type == null ? null : definition;
        }

        private static ParameterDefinition ParseParameter(JProperty property, string type, Reporter r)
        {
            var where = "parameter '" + property.Name + "' of " + type;
            var obj = property.Value as JObject;
            if (obj == null)
            {
                r.Error(property, where + ": expected an object");
                return null;
            }

            r.UnknownKeys(obj, ParameterKeys, where);
            var kindName = r.String(obj, "kind", where, true);
            ParameterKind kind;
            if (kindName == null)
            {
                return null;
            }

            if (!KindNames.TryGetValue(kindName, out kind))
            {
                r.Error(obj["kind"], where + ": unknown kind '" + kindName + "'; kinds: " + string.Join(", ", KindNames.Keys));
                return null;
            }

            var parameter = new ParameterDefinition
            {
                Name = property.Name,
                Kind = kind,
                Required = r.Bool(obj, "required", where),
                Default = obj["default"],
                Description = r.String(obj, "description", where, true),
                Min = r.Int(obj, "min", where, false),
                Max = r.Int(obj, "max", where, false),
            };

            var values = obj["values"] as JArray;
            if (values != null)
            {
                parameter.Values = values.Select(v => (string)v).ToList();
            }

            if ((kind == ParameterKind.Choice || kind == ParameterKind.ChoiceList) && parameter.Values == null)
            {
                r.Error(obj, where + ": a choice parameter needs 'values'");
            }

            if (parameter.Required && parameter.Default != null)
            {
                r.Error(obj["default"], where + ": a required parameter cannot have a default");
            }

            if (parameter.Default != null)
            {
                var problem = ParameterChecker.Check(parameter, parameter.Default, null);
                if (problem != null)
                {
                    r.Error(obj["default"], where + ": default " + problem);
                }
            }

            return parameter;
        }
    }
}
