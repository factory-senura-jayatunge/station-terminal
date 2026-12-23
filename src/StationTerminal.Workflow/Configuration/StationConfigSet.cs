using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Workflow.Configuration
{
    /// <summary>
    /// Everything under config/: the activity catalog, the base station files, the plant overlay
    /// folder and the simulated cycles, loaded and validated together.
    /// </summary>
    public sealed class StationConfigSet
    {
        private StationConfigSet(string root)
        {
            Root = root;
            Stations = new List<StationDefinition>();
            Simulations = new Dictionary<string, StationSimulation>(StringComparer.Ordinal);
            Issues = new List<ValidationIssue>();
        }

        public string Root { get; private set; }
        public ActivityCatalog Catalog { get; private set; }

        /// <summary>The station files that passed validation.</summary>
        public List<StationDefinition> Stations { get; private set; }

        public int StationFileCount { get; private set; }
        public Dictionary<string, StationSimulation> Simulations { get; private set; }
        public List<ValidationIssue> Issues { get; private set; }

        public static string CatalogFolder(string root) { return Path.Combine(root, "config", "catalog"); }
        public static string BaseStationsFolder(string root) { return Path.Combine(root, "config", "stations", "base"); }
        public static string PlantsFolder(string root) { return Path.Combine(root, "config", "stations", "plants"); }
        public static string SimulationFolder(string root) { return Path.Combine(root, "config", "simulation"); }

        public static ActivityCatalog LoadCatalog(string root, IList<ValidationIssue> issues)
        {
            return ActivityCatalog.Load(CatalogFolder(root), "config/catalog", issues);
        }

        public static StationConfigSet Load(string root)
        {
            var set = new StationConfigSet(root);
            set.Catalog = LoadCatalog(root, set.Issues);

            var stationFiles = Directory.Exists(BaseStationsFolder(root))
                ? Directory.GetFiles(BaseStationsFolder(root), "*.json").OrderBy(p => p, StringComparer.Ordinal).ToList()
                : new List<string>();
            set.StationFileCount = stationFiles.Count;
            if (stationFiles.Count == 0)
            {
                set.Issues.Add(new ValidationIssue("config/stations/base", 0, "no station files found"));
            }

            foreach (var path in stationFiles)
            {
                var workplace = Path.GetFileNameWithoutExtension(path);
                var station = StationLoader.Load(path, "config/stations/base/" + Path.GetFileName(path), set.Catalog, set.Issues);
                var simulationPath = Path.Combine(SimulationFolder(root), workplace + ".json");
                var simulationDisplay = "config/simulation/" + workplace + ".json";
                if (!File.Exists(simulationPath))
                {
                    set.Issues.Add(new ValidationIssue(simulationDisplay, 0, "missing: every station needs simulated cycles"));
                }

                if (station == null)
                {
                    continue;
                }

                set.Stations.Add(station);
                if (File.Exists(simulationPath))
                {
                    var simulation = SimulationLoader.Load(simulationPath, simulationDisplay, station, set.Issues);
                    if (simulation != null)
                    {
                        set.Simulations[workplace] = simulation;
                    }
                }
            }

            if (Directory.Exists(SimulationFolder(root)))
            {
                var known = new HashSet<string>(stationFiles.Select(Path.GetFileNameWithoutExtension), StringComparer.Ordinal);
                foreach (var path in Directory.GetFiles(SimulationFolder(root), "*.json").Where(p => !known.Contains(Path.GetFileNameWithoutExtension(p))))
                {
                    set.Issues.Add(new ValidationIssue("config/simulation/" + Path.GetFileName(path), 0, "no station file config/stations/base/" + Path.GetFileName(path)));
                }
            }

            if (Directory.Exists(PlantsFolder(root)))
            {
                foreach (var path in Directory.GetFiles(PlantsFolder(root), "*.json", SearchOption.AllDirectories))
                {
                    var display = "config/stations/plants/" + path.Substring(PlantsFolder(root).Length + 1).Replace('\\', '/');
                    set.Issues.Add(new ValidationIssue(display, 0, "plant overlays are not supported yet; see config/stations/plants/README.md"));
                }
            }

            return set;
        }
    }
}
