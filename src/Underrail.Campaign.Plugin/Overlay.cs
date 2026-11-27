using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Underrail.Campaign.Plugin
{
    /// <summary>
    /// Campaign content folders laid over the game's data folder. Each campaign is &lt;game&gt;\Campaigns\&lt;name&gt;\data\...,
    /// mirroring &lt;game&gt;\data\... . A file in a campaign replaces the game's file of the same relative path, or adds a new one.
    /// Campaigns are searched in name order. No game file is modified.
    /// </summary>
    internal sealed class Overlay
    {
        public Overlay(string gameRoot)
        {
            DataRoot = Path.GetFullPath(Path.Combine(gameRoot, "data")).TrimEnd('\\') + "\\";
            var campaignsRoot = Path.Combine(gameRoot, "Campaigns");
            Campaigns = Directory.Exists(campaignsRoot)
                ? Directory.GetDirectories(campaignsRoot).Where(d => Directory.Exists(Path.Combine(d, "data")))
                    .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
        }

        /// <summary>The game's data folder, with a trailing backslash.</summary>
        public string DataRoot { get; }

        /// <summary>Campaign folders (each holding a data folder).</summary>
        public IReadOnlyList<string> Campaigns { get; }

        /// <summary>The campaign file for a path relative to the data folder (e.g. Maps\Locale\Static\x.uz), or null.</summary>
        public string Find(string relativePath)
        {
            foreach (var campaign in Campaigns)
            {
                var candidate = Path.Combine(campaign, "data", relativePath);
                if (File.Exists(candidate))
                    return candidate;
            }
            return null;
        }

        /// <summary>The campaign file replacing <paramref name="path"/> (a path inside the game's data folder), or <paramref name="path"/> itself.</summary>
        public string Redirect(string path)
        {
            if (string.IsNullOrEmpty(path) || Campaigns.Count == 0)
                return path;
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception) { return path; }
            if (!full.StartsWith(DataRoot, StringComparison.OrdinalIgnoreCase))
                return path;
            return Find(full.Substring(DataRoot.Length)) ?? path;
        }

        /// <summary>Every campaign file matching a pattern in a data subfolder (e.g. Maps\World, *.world).</summary>
        public IEnumerable<string> FindAll(string relativeFolder, string pattern)
        {
            foreach (var campaign in Campaigns)
            {
                var folder = Path.Combine(campaign, "data", relativeFolder);
                if (Directory.Exists(folder))
                    foreach (var file in Directory.GetFiles(folder, pattern).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                        yield return file;
            }
        }
    }
}
