using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StationTerminal.Workflow.Simulation;

namespace StationTerminal.Workflow.Configuration
{
    /// <summary>
    /// Everything under config/: the activity catalog, the base station files, the plant overlays
    /// and the simulated cycles, loaded and validated together.
    /// </summary>
    public sealed class StationConfigSet
    {
        private StationConfigSet(string root)
        {
            Root = root;
            Stations = new List<StationDefinition>();
            Simulations = new Dictionary<string, StationSimulation>(StringComparer.Ordinal);
            Issues = new List<ValidationIssue>();
            Plants = new List<PlantConfig>();
        }

        public string Root { get; private set; }
        public ActivityCatalog Catalog { get; private set; }

        /// <summary>The station files that passed validation.</summary>
        public List<StationDefinition> Stations { get; private set; }

        public int StationFileCount { get; private set; }
        public Dictionary<string, StationSimulation> Simulations { get; private set; }
        public List<ValidationIssue> Issues { get; private set; }

        /// <summary>Plants with overlays in config/stations/plants; a plant without a folder runs the base release.</summary>
        public List<PlantConfig> Plants { get; private set; }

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

            LoadPlants(set);
            return set;
        }

        public PlantConfig FindPlant(string name)
        {
            return Plants.FirstOrDefault(p => p.Name == name);
        }

        private static void LoadPlants(StationConfigSet set)
        {
            var folder = PlantsFolder(set.Root);
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (var path in Directory.GetFiles(folder, "*.json"))
            {
                set.Issues.Add(new ValidationIssue("config/stations/plants/" + Path.GetFileName(path), 0,
                    "an overlay goes in its plant's folder, for example config/stations/plants/plant-b/" + Path.GetFileName(path)));
            }

            foreach (var dir in Directory.GetDirectories(folder).OrderBy(p => p, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(dir);
                var display = "config/stations/plants/" + name;
                if (!PlantOverlay.PlantNamePattern.IsMatch(name))
                {
                    set.Issues.Add(new ValidationIssue(display, 0, "plant folder names are lower-case letters, digits and dashes, for example plant-b"));
                    continue;
                }

                var plant = new PlantConfig(name);
                set.Plants.Add(plant);
                var overlays = Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.Ordinal).ToList();
                foreach (var path in overlays)
                {
                    LoadPlantStation(set, plant, dir, path);
                }

                var workplaces = new HashSet<string>(overlays.Select(Path.GetFileNameWithoutExtension), StringComparer.Ordinal);
                var simulationFolder = Path.Combine(dir, "simulation");
                foreach (var path in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories).Where(p => Path.GetDirectoryName(p) != dir))
                {
                    var fileDisplay = display + "/" + path.Substring(dir.Length + 1).Replace('\\', '/');
                    if (Path.GetDirectoryName(path) != simulationFolder)
                    {
                        set.Issues.Add(new ValidationIssue(fileDisplay, 0, "a plant folder holds <workplace>.json overlays and simulation/<workplace>.json, nothing else"));
                    }
                    else if (!workplaces.Contains(Path.GetFileNameWithoutExtension(path)))
                    {
                        set.Issues.Add(new ValidationIssue(fileDisplay, 0, "no overlay " + display + "/" + Path.GetFileName(path) + "; plant simulated cycles belong to an overlaid station"));
                    }
                }
            }
        }

        private static void LoadPlantStation(StationConfigSet set, PlantConfig plant, string dir, string path)
        {
            var workplace = Path.GetFileNameWithoutExtension(path);
            var display = "config/stations/plants/" + plant.Name + "/" + Path.GetFileName(path);
            var baseDisplay = "config/stations/base/" + workplace + ".json";
            var overlay = JsonFile.LoadObject(path, display, set.Issues);
            if (overlay == null)
            {
                return;
            }

            var declared = overlay["workplace"];
            if (declared != null && declared.Type == Newtonsoft.Json.Linq.JTokenType.String && (string)declared != workplace)
            {
                set.Issues.Add(new ValidationIssue(display, JsonFile.Line(declared), "overlay: workplace '" + (string)declared + "' does not match the file name " + workplace + ".json"));
                return;
            }

            var basePath = Path.Combine(BaseStationsFolder(set.Root), workplace + ".json");
            if (!File.Exists(basePath))
            {
                set.Issues.Add(new ValidationIssue(display, 0, "overlay: there is no base station " + baseDisplay + " to apply it to"));
                return;
            }

            if (set.Stations.All(s => s.Workplace != workplace))
            {
                set.Issues.Add(new ValidationIssue(display, 0, "overlay: cannot be checked until " + baseDisplay + " is valid"));
                return;
            }

            var baseJson = JsonFile.LoadObject(basePath, baseDisplay, set.Issues);
            if (baseJson == null)
            {
                return;
            }

            var result = new PlantStation { Plant = plant.Name, Workplace = workplace, OverlayPath = path, OverlayDisplayPath = display };
            var merged = PlantOverlay.Apply(baseJson, overlay, display, set.Issues, result.Changes);
            if (merged == null)
            {
                return;
            }

            var mergedIssues = new List<ValidationIssue>();
            var station = StationLoader.ParseObject(merged, workplace, display, set.Catalog, mergedIssues);
            foreach (var issue in mergedIssues)
            {
                set.Issues.Add(new ValidationIssue(display, 0, "after applying the overlay to " + baseDisplay + ": " + issue.Message));
            }

            if (station == null)
            {
                return;
            }

            result.Note = (string)overlay["note"];
            result.Json = merged;
            result.Station = station;

            var ownSimulation = Path.Combine(dir, "simulation", workplace + ".json");
            if (File.Exists(ownSimulation))
            {
                result.HasOwnSimulation = true;
                result.SimulationPath = ownSimulation;
                result.SimulationDisplayPath = "config/stations/plants/" + plant.Name + "/simulation/" + workplace + ".json";
                result.Simulation = SimulationLoader.Load(ownSimulation, result.SimulationDisplayPath, station, set.Issues);
            }
            else if (File.Exists(Path.Combine(SimulationFolder(set.Root), workplace + ".json")))
            {
                result.SimulationPath = Path.Combine(SimulationFolder(set.Root), workplace + ".json");
                result.SimulationDisplayPath = "config/simulation/" + workplace + ".json";
                var simulationIssues = new List<ValidationIssue>();
                result.Simulation = SimulationLoader.Load(result.SimulationPath, result.SimulationDisplayPath, station, simulationIssues);
                foreach (var issue in simulationIssues)
                {
                    set.Issues.Add(new ValidationIssue(display, 0, "the base simulation " + result.SimulationDisplayPath + " does not fit plant " + plant.Name
                        + " (" + issue.Message + "); add config/stations/plants/" + plant.Name + "/simulation/" + workplace + ".json"));
                }
            }

            if (result.Simulation != null)
            {
                plant.Stations.Add(result);
            }
        }
    }
}
