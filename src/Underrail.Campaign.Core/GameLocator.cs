using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Finds the Underrail installation: UNDERRAIL_DIR, then Steam (its uninstall entry for the game, every Steam library
    /// listed in libraryfolders.vdf, the default folder), then GOG (Galaxy's and the installer's registry entries, the default
    /// folders). Steam comes first: when both are installed, the Steam copy is used.
    /// </summary>
    public static class GameLocator
    {
        private const string SteamAppId = "250520";
        private const string GogGameId = "1447688349";

        public static bool IsGameDirectory(string dir) => !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "underrail.exe"));

        /// <summary>The first folder holding underrail.exe, or null.</summary>
        public static string Find() => Candidates().FirstOrDefault(IsGameDirectory);

        /// <summary>Every place looked at, in order (for messages).</summary>
        public static IEnumerable<string> Candidates()
        {
            yield return Environment.GetEnvironmentVariable("UNDERRAIL_DIR");

            // Steam.
            yield return ReadRegistry(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + SteamAppId, "InstallLocation");
            foreach (var library in SteamLibraries())
                yield return Path.Combine(library, "steamapps", "common", "Underrail");
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Path.Combine(pf86, "Steam", "steamapps", "common", "Underrail");

            // GOG.
            yield return ReadRegistry(@"SOFTWARE\GOG.com\Games\" + GogGameId, "path");
            yield return ReadRegistry(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + GogGameId + "_is1", "InstallLocation");
            yield return Path.Combine(pf86, "GOG Galaxy", "Games", "UnderRail");
            yield return @"C:\GOG Games\Underrail";
        }

        /// <summary>Steam's library folders: Steam's own folder and every "path" in steamapps\libraryfolders.vdf.</summary>
        public static List<string> SteamLibraries()
        {
            var libraries = new List<string>();
            var steam = ReadRegistry(@"Software\Valve\Steam", "SteamPath") ?? ReadRegistry(@"SOFTWARE\Valve\Steam", "InstallPath");
            if (string.IsNullOrEmpty(steam)) return libraries;
            steam = steam.Replace('/', '\\');
            libraries.Add(steam);
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            try
            {
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch (IOException) { }
            return libraries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string ReadRegistry(string key, string value)
        {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                {
                    try
                    {
                        using (var root = RegistryKey.OpenBaseKey(hive, view))
                        using (var k = root.OpenSubKey(key))
                            if (k?.GetValue(value) is string s && s.Length > 0) return s;
                    }
                    catch (Exception) { }
                }
            return null;
        }
    }
}
