using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace StationTerminal.Workflow.Configuration
{
    internal static class JsonFile
    {
        private static readonly JsonLoadSettings Settings = new JsonLoadSettings
        {
            LineInfoHandling = LineInfoHandling.Load,
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
            CommentHandling = CommentHandling.Ignore,
        };

        public static JObject LoadObject(string path, string displayPath, IList<ValidationIssue> issues)
        {
            try
            {
                return ParseObject(File.ReadAllText(path), displayPath, issues);
            }
            catch (IOException ex)
            {
                issues.Add(new ValidationIssue(displayPath, 0, "cannot read the file: " + ex.Message));
                return null;
            }
        }

        public static JObject ParseObject(string json, string displayPath, IList<ValidationIssue> issues)
        {
            try
            {
                using (var reader = new JsonTextReader(new StringReader(json)))
                {
                    var token = JToken.ReadFrom(reader, Settings);
                    var obj = token as JObject;
                    if (obj == null)
                    {
                        issues.Add(new ValidationIssue(displayPath, Line(token), "expected a JSON object"));
                    }

                    return obj;
                }
            }
            catch (JsonReaderException ex)
            {
                issues.Add(new ValidationIssue(displayPath, ex.LineNumber, "invalid JSON: " + ex.Message));
                return null;
            }
        }

        public static int Line(JToken token)
        {
            var info = token as IJsonLineInfo;
            return info != null && info.HasLineInfo() ? info.LineNumber : 0;
        }
    }

    /// <summary>Collects issues for one file and reads typed values with a consistent message style.</summary>
    internal sealed class Reporter
    {
        private readonly string file;
        private readonly IList<ValidationIssue> issues;

        public Reporter(string file, IList<ValidationIssue> issues)
        {
            this.file = file;
            this.issues = issues;
        }

        public void Error(JToken at, string message)
        {
            issues.Add(new ValidationIssue(file, at == null ? 0 : JsonFile.Line(at), message));
        }

        public void UnknownKeys(JObject obj, string[] allowed, string where)
        {
            foreach (var property in obj.Properties())
            {
                if (Array.IndexOf(allowed, property.Name) < 0)
                {
                    Error(property, where + ": unknown key '" + property.Name + "'; allowed keys: " + string.Join(", ", allowed));
                }
            }
        }

        public string String(JObject obj, string key, string where, bool required)
        {
            var token = obj[key];
            if (token == null)
            {
                if (required)
                {
                    Error(obj, where + ": '" + key + "' is missing");
                }

                return null;
            }

            if (token.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)token))
            {
                Error(token, where + ": '" + key + "' must be a non-empty text");
                return null;
            }

            return (string)token;
        }

        public bool Bool(JObject obj, string key, string where)
        {
            var token = obj[key];
            if (token == null)
            {
                return false;
            }

            if (token.Type != JTokenType.Boolean)
            {
                Error(token, where + ": '" + key + "' must be true or false");
                return false;
            }

            return (bool)token;
        }

        public int? Int(JObject obj, string key, string where, bool required)
        {
            var token = obj[key];
            if (token == null)
            {
                if (required)
                {
                    Error(obj, where + ": '" + key + "' is missing");
                }

                return null;
            }

            if (token.Type != JTokenType.Integer)
            {
                Error(token, where + ": '" + key + "' must be a whole number");
                return null;
            }

            return (int)token;
        }
    }
}
