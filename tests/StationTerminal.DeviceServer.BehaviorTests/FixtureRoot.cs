using System;
using System.IO;
using StationTerminal.Common;

namespace StationTerminal.DeviceServer.BehaviorTests
{
    /// <summary>
    /// A config root for the server under test: the repository's activity catalog plus the stations in
    /// Fixtures/ (TS1000 and TS2000 valid, TS3000 invalid), so the tests do not depend on plant stations.
    /// </summary>
    internal static class FixtureRoot
    {
        private static readonly Lazy<string> Lazy = new Lazy<string>(Create);

        public static string Path
        {
            get { return Lazy.Value; }
        }

        private static string Create()
        {
            var repository = ConfigLocator.FindRepositoryRoot(AppDomain.CurrentDomain.BaseDirectory);
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "device-server-behavior-" + Guid.NewGuid().ToString("N"));
            var catalog = System.IO.Path.Combine(root, "config", "catalog");
            var stations = System.IO.Path.Combine(root, "config", "stations", "base");
            Directory.CreateDirectory(catalog);
            Directory.CreateDirectory(stations);
            foreach (var file in Directory.GetFiles(System.IO.Path.Combine(repository, "config", "catalog"), "*.json"))
            {
                File.Copy(file, System.IO.Path.Combine(catalog, System.IO.Path.GetFileName(file)));
            }

            foreach (var file in Directory.GetFiles(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures"), "*.json"))
            {
                File.Copy(file, System.IO.Path.Combine(stations, System.IO.Path.GetFileName(file)));
            }

            return root;
        }
    }
}
