using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// The other layers a zone can have in the game besides its _L1: story layers (<c>&lt;zone&gt;_l2.uzl</c>, <c>_l3</c>,
    /// <c>_L2_junk</c>, autolayers...) that the game's scripts and jobs (GENILIZ) import into layer 1 when the story gets there,
    /// and a save's own copy of layer 1 (<c>lmaps\&lt;zone&gt;_l1.uzl</c> in its bulk store), which replaces the zone's _L1 file
    /// once the save has visited the zone and holds whatever was imported or changed since.
    /// </summary>
    public static class ZoneLayers
    {
        /// <summary>The game's folder of zone files.</summary>
        public static string GameFolder(GameRuntime game) => Path.Combine(game.DataDirectory, @"Maps\Locale\Static");

        /// <summary>
        /// The game's layer files of <paramref name="zone"/> other than its _L1 (story layers), by path. Files of another zone
        /// whose name starts the same way (cc1 and cc1_x) are left out.
        /// </summary>
        public static List<string> StoryLayers(GameRuntime game, string zone)
        {
            var folder = GameFolder(game);
            if (string.IsNullOrEmpty(zone) || zone.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || zone.IndexOfAny(new[] { '*', '?' }) >= 0
                || !Directory.Exists(folder)) return new List<string>();
            var zones = new HashSet<string>(Directory.GetFiles(folder, "*.uz").Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            bool Ours(string stem)
            {
                // The longest zone name the file starts with (followed by '_') owns it.
                for (int i = stem.LastIndexOf('_'); i > 0; i = stem.LastIndexOf('_', i - 1))
                    if (zones.Contains(stem.Substring(0, i)))
                        return string.Equals(stem.Substring(0, i), zone, StringComparison.OrdinalIgnoreCase);
                return false;
            }
            return Directory.GetFiles(folder, zone + "_*.uzl")
                .Where(p => !string.Equals(Path.GetFileNameWithoutExtension(p), zone + "_L1", StringComparison.OrdinalIgnoreCase))
                .Where(p => Ours(Path.GetFileNameWithoutExtension(p)))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The entities a layer holds for an area (none if the layer has nothing for it).</summary>
        public static List<object> AreaEntities(object layer, object area)
        {
            if (layer == null) return new List<object>();
            var areaId = area.Get("E2:I");
            var areaLayer = layer.Get("ZL:AL").Items().FirstOrDefault(al => Equals(al.Prop("AreaId"), areaId));
            return areaLayer == null ? new List<object>() : areaLayer.Prop("Entities").Items().ToList();
        }

        /// <summary>Story layers read, by path (they never change).</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> Read
            = new System.Collections.Concurrent.ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The story layers of a zone, read (unreadable ones left out).</summary>
        public static List<(string Name, object Layer)> ReadStoryLayers(GameRuntime game, string zone)
        {
            var result = new List<(string, object)>();
            foreach (var path in StoryLayers(game, zone))
            {
                try { result.Add((Path.GetFileNameWithoutExtension(path), Read.GetOrAdd(path, p => game.Read(p, "ZL")))); }
                catch (Exception) { }
            }
            return result;
        }

        /// <summary>
        /// Copies a save's own layer 1 of <paramref name="zone"/> out of its bulk store (bulk.map: name → chunk, start, length;
        /// chunkN.dat: the files one after another) into <paramref name="outPath"/>. False if the save hasn't visited the zone.
        /// </summary>
        public static bool ExtractSaveLayer(GameRuntime game, string saveFolder, string zone, string outPath)
        {
            var map = game.Read(Path.Combine(saveFolder, "bulk.map"), "BSM");
            var entries = (System.Collections.IDictionary)map.Get("BSM:I");
            var key = @"lmaps\" + zone + "_l1.uzl";
            object item = null;
            foreach (System.Collections.DictionaryEntry e in entries)
                if (string.Equals((string)e.Key, key, StringComparison.OrdinalIgnoreCase)) item = e.Value;
            if (item == null) return false;
            int chunk = Convert.ToInt32(item.Get("BSII:C"));
            long start = Convert.ToInt64(item.Get("BSII:S")), length = Convert.ToInt64(item.Get("BSII:L"));
            var bytes = new byte[length];
            using (var f = File.OpenRead(Path.Combine(saveFolder, $"chunk{chunk}.dat")))
            {
                f.Seek(start, SeekOrigin.Begin);
                for (int read = 0; read < length;)
                {
                    int n = f.Read(bytes, read, (int)(length - read));
                    if (n <= 0) throw new EndOfStreamException($"{saveFolder}: chunk{chunk}.dat ends inside {key}.");
                    read += n;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            File.WriteAllBytes(outPath, bytes);
            return true;
        }

        /// <summary>A save's own layer 1 of a zone, read (through a temporary file), or null if the save hasn't visited it.</summary>
        public static object ReadSaveLayer(GameRuntime game, string saveFolder, string zone)
        {
            var temp = Path.Combine(Path.GetTempPath(), $"ucampaign_{Guid.NewGuid():N}_{zone}_L1.uzl");
            try { return ExtractSaveLayer(game, saveFolder, zone, temp) ? game.Read(temp, "ZL") : null; }
            finally { try { File.Delete(temp); } catch (IOException) { } }
        }
    }
}
