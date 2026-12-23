using System.IO;

namespace StationTerminal.Common
{
    public static class ConfigLocator
    {
        /// <summary>
        /// Walks up from <paramref name="startDirectory"/> to the folder that holds config/catalog,
        /// so tools and tests find the station configuration from their build output folder.
        /// </summary>
        /// <returns>The repository root, or null when none is found.</returns>
        public static string FindRepositoryRoot(string startDirectory)
        {
            var dir = new DirectoryInfo(startDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "config", "catalog")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            return null;
        }
    }
}
