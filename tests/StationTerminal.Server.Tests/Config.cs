using System;
using System.Collections.Generic;
using System.Linq;
using StationTerminal.Common;
using StationTerminal.Workflow.Configuration;
using Xunit;

namespace StationTerminal.Server.Tests
{
    internal static class Config
    {
        private static readonly Lazy<StationConfigSet> Lazy = new Lazy<StationConfigSet>(() =>
        {
            var root = ConfigLocator.FindRepositoryRoot(AppDomain.CurrentDomain.BaseDirectory);
            Assert.True(root != null, "config/catalog not found above " + AppDomain.CurrentDomain.BaseDirectory);
            var set = StationConfigSet.Load(root);
            Assert.True(set.Issues.Count == 0, string.Join(Environment.NewLine, set.Issues));
            return set;
        });

        public static StationConfigSet Set
        {
            get { return Lazy.Value; }
        }

        public static StationDefinition Station(string workplace)
        {
            return Set.Stations.Single(s => s.Workplace == workplace);
        }

        public static IEnumerable<object[]> Workplaces()
        {
            return Set.Stations.Select(s => new object[] { s.Workplace });
        }
    }
}
