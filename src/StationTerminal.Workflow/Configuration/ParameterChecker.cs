using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace StationTerminal.Workflow.Configuration
{
    internal static class ParameterChecker
    {
        /// <param name="tags">The station's PLC tags, or null to skip the tag check (catalog defaults).</param>
        /// <returns>Null when the value fits the parameter, otherwise what is wrong with it.</returns>
        public static string Check(ParameterDefinition parameter, JToken value, IReadOnlyDictionary<string, string> tags)
        {
            switch (parameter.Kind)
            {
                case ParameterKind.String:
                    return IsText(value) ? null : "expected a non-empty text";

                case ParameterKind.Int:
                    {
                        if (value.Type != JTokenType.Integer)
                        {
                            return "expected a whole number";
                        }

                        var number = (long)value;
                        if (parameter.Min.HasValue && number < parameter.Min.Value)
                        {
                            return "must be at least " + parameter.Min.Value;
                        }

                        if (parameter.Max.HasValue && number > parameter.Max.Value)
                        {
                            return "must be at most " + parameter.Max.Value;
                        }

                        return null;
                    }

                case ParameterKind.Bool:
                    return value.Type == JTokenType.Boolean ? null : "expected true or false";

                case ParameterKind.Regex:
                    {
                        if (!IsText(value))
                        {
                            return "expected a regular expression";
                        }

                        try
                        {
                            new Regex((string)value);
                            return null;
                        }
                        catch (ArgumentException ex)
                        {
                            return "is not a valid regular expression: " + ex.Message;
                        }
                    }

                case ParameterKind.Tag:
                    {
                        if (!IsText(value))
                        {
                            return "expected a PLC tag name";
                        }

                        var tag = (string)value;
                        if (tags == null || tags.ContainsKey(tag))
                        {
                            return null;
                        }

                        return tags.Count == 0
                            ? "unknown PLC tag '" + tag + "'; this station declares no plcTags"
                            : "unknown PLC tag '" + tag + "'; this station declares: " + string.Join(", ", tags.Keys);
                    }

                case ParameterKind.Choice:
                    {
                        if (!IsText(value))
                        {
                            return "expected one of: " + string.Join(", ", parameter.Values);
                        }

                        return parameter.Values.Contains((string)value)
                            ? null
                            : "'" + (string)value + "' is not one of: " + string.Join(", ", parameter.Values);
                    }

                case ParameterKind.StringList:
                case ParameterKind.ChoiceList:
                    {
                        var array = value as JArray;
                        if (array == null || array.Count == 0)
                        {
                            return "expected a non-empty list of texts";
                        }

                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var item in array)
                        {
                            if (!IsText(item))
                            {
                                return "expected a non-empty list of texts";
                            }

                            var text = (string)item;
                            if (!seen.Add(text))
                            {
                                return "lists '" + text + "' twice";
                            }

                            if (parameter.Kind == ParameterKind.ChoiceList && !parameter.Values.Contains(text))
                            {
                                return "'" + text + "' is not one of: " + string.Join(", ", parameter.Values);
                            }
                        }

                        return null;
                    }

                default:
                    return "has an unsupported kind";
            }
        }

        private static bool IsText(JToken value)
        {
            return value.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)value);
        }
    }
}
