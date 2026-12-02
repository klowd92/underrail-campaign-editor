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

        public static bool IsGameDirectory(string dir) => !string.IsNullOrWhiteSpace(dir) && GameExe(dir) != null;

        /// <summary>
        /// The game's own code to load as a library: underrail.exe when it is the original game, else the original kept beside it
        /// as underrail.exe.backup. UnderRailWorks leaves underrail.exe as it is since Dec 2026; Works 0.0.1 replaced it with its
        /// .NET 10 launcher (a native program, which can't be loaded: BadImageFormatException); UnderRailFixes 1.x patched it to
        /// call UnderrailFix.
        /// Both keep the original as underrail.exe.backup. Right after a game update (before the patcher runs again)
        /// underrail.exe is the new original and the backup the old one, so underrail.exe is preferred whenever it is the
        /// original. Null: no game here.
        /// </summary>
        public static string GameExe(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return null;
            var exe = Path.Combine(dir, "underrail.exe");
            if (IsOriginalGame(exe)) return exe;
            var backup = exe + ".backup";
            if (File.Exists(exe) && IsOriginalGame(backup)) return backup;
            return null;
        }

        /// <summary>A .NET assembly named "underrail" that doesn't call a patcher's DLL (UnderrailFix, UnderRailWorks).</summary>
        public static bool IsOriginalGame(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                if (!string.Equals(System.Reflection.AssemblyName.GetAssemblyName(path).Name, "underrail", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            catch (BadImageFormatException) { return false; }     // native (Works' launcher), or not a program
            catch (FileLoadException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            // A patched exe names the patcher's assembly in its metadata (the assembly references' names are plain text there).
            var bytes = File.ReadAllBytes(path);
            return IndexOf(bytes, "UnderrailFix") < 0 && IndexOf(bytes, "UnderRailWorks") < 0;
        }

        /// <summary>Whether UnderRailWorks is installed in the game folder, in any of its layouts: today all of Works in
        /// &lt;game&gt;\UnderRailWorks and the start files (UnderRailWorks.Start.dll, underrail.exe.config, mscoree.dll) beside
        /// underrail.exe, which stays the original; earlier, its runtime and launcher in the game folder itself (Works 0.0.1 also
        /// put its launcher in place of underrail.exe and kept the original as underrail.exe.backup). Mods are in &lt;game&gt;\Mods
        /// in all of them.</summary>
        public static bool HasWorks(string dir)
            => !string.IsNullOrWhiteSpace(dir) && (File.Exists(Path.Combine(dir, "UnderRailWorks", "UnderRailWorks.dll"))
                || File.Exists(Path.Combine(dir, "UnderRailWorks.Start.dll"))
                || File.Exists(Path.Combine(dir, "UnderRailWorks.dll")) && File.Exists(Path.Combine(dir, "UnderRailLauncher.exe")));

        private static int IndexOf(byte[] bytes, string ascii)
        {
            var pattern = System.Text.Encoding.ASCII.GetBytes(ascii);
            for (int i = 0, last = bytes.Length - pattern.Length; i <= last; i++)
            {
                int j = 0;
                while (j < pattern.Length && bytes[i + j] == pattern[j]) j++;
                if (j == pattern.Length) return i;
            }
            return -1;
        }

        /// <summary>The first game folder (one with the original game, see <see cref="GameExe"/>), or null.</summary>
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
