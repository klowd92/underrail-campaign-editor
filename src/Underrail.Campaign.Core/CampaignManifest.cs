using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Where a game's campaigns live. With UnderRailWorks installed a campaign is a Works mod: &lt;game&gt;\Mods\&lt;id&gt;, which Works
    /// loads (its data folder laid over the game's, its content packs, its zones on the world map). Without it, the campaign
    /// plugin (BepInEx) loads &lt;game&gt;\Campaigns\&lt;name&gt;. Lookups by name try both.
    /// </summary>
    public static class CampaignLocations
    {
        /// <summary>Where new and installed campaigns go in this game folder.</summary>
        public static string Root(string gameDirectory)
            => Path.Combine(gameDirectory, GameLocator.HasWorks(gameDirectory) ? "Mods" : "Campaigns");

        /// <summary>Both places, the one in use first.</summary>
        public static IEnumerable<string> Roots(string gameDirectory)
            => new[] { Root(gameDirectory), Path.Combine(gameDirectory, "Campaigns"), Path.Combine(gameDirectory, "Mods") }
                .Distinct(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every campaign in the game folder (a folder with a data folder; Works' code-only mods aren't campaigns).</summary>
        public static List<string> All(string gameDirectory)
            => Roots(gameDirectory).Where(Directory.Exists)
                .SelectMany(r => Directory.GetDirectories(r).Where(d => Directory.Exists(Path.Combine(d, "data"))).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                .ToList();

        /// <summary>A campaign by folder name or mod id, or null.</summary>
        public static string Find(string gameDirectory, string name)
            => All(gameDirectory).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
               ?? All(gameDirectory).FirstOrDefault(d => string.Equals(CampaignManifest.Id(d), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A campaign's mod.json: what UnderRailWorks needs to load it as a mod (its Mods screen shows the name, version and
    /// description; "requires" orders it after the campaigns it builds on and refuses it without them). Written by ctool pack
    /// and ctool build when the campaign has none; keys already there are kept (an author's version, description...), and
    /// required campaigns are added to "requires", and CampaignRuntime when the campaign's items need it. The campaign plugin
    /// (BepInEx) ignores the file.
    /// </summary>
    public static class CampaignManifest
    {
        public const string FileName = "mod.json";
        /// <summary>mod.json's "works": the lowest UnderRailWorks a campaign needs (Works' versions: 0.0.1, 0.0.2... with "-dev"
        /// before a release). Works' maintainer: "0.0.1-dev" is a minimum, so campaigns keep working on every later Works; raise
        /// it only when the editor starts using a newer Works feature.</summary>
        public const string WorksVersion = "0.0.1-dev";
        /// <summary>What the editor wrote before Dec 2026 (Works' API number then): read by today's Works as "needs Works 0.9 or
        /// later", so <see cref="Ensure"/> replaces it.</summary>
        private const string OldWorksVersion = "0.9";
        private static readonly string[] Order = { "id", "name", "version", "author", "works", "description", "requires" };
        /// <summary>The UnderRailWorks mod that runs the campaign scripts (src/Underrail.Campaign.Works).</summary>
        public const string RuntimeMod = "CampaignRuntime";

        /// <summary>
        /// Whether the campaign needs the CampaignRuntime mod under UnderRailWorks: an item naming a campaign script
        /// (Campaign.Buff, Mount...) or carrying CampaignLoot / CampaignOwnAttacksOff, or campaign icons (data\icons\campaign.iconset).
        /// Not seen here: a weapon that only grants a creature ability (it works without the runtime, with the creature's numbers).
        /// </summary>
        public static bool NeedsRuntime(string campaign)
        {
            var data = Path.Combine(campaign, "data");
            if (File.Exists(Path.Combine(data, @"icons\campaign.iconset"))) return true;
            var items = Path.Combine(data, @"Rules\Items");
            if (!Directory.Exists(items)) return false;
            var markers = new[] { CampaignScripts.Prefix, CampaignScripts.LegacyPrefix, "CampaignLoot", CampaignScripts.OwnAttacksOff }.Select(Encoding.UTF8.GetBytes).ToList();
            foreach (var file in Directory.GetFiles(items, "*.item", SearchOption.AllDirectories))
            {
                byte[] bytes;
                try { bytes = Unpacked(File.ReadAllBytes(file)); } catch (Exception) { continue; }
                if (markers.Any(m => IndexOf(bytes, m) >= 0)) return true;
            }
            return false;
        }

        /// <summary>A data file's bytes uncompressed (a 24-byte header, then gzip when it starts 1f 8b), or as they are.</summary>
        private static byte[] Unpacked(byte[] bytes)
        {
            if (bytes.Length < 26 || bytes[24] != 0x1f || bytes[25] != 0x8b) return bytes;
            using (var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes, 24, bytes.Length - 24), System.IO.Compression.CompressionMode.Decompress))
            using (var m = new MemoryStream()) { gzip.CopyTo(m); return m.ToArray(); }
        }

        private static int IndexOf(byte[] bytes, byte[] pattern)
        {
            for (int i = 0, last = bytes.Length - pattern.Length; i <= last; i++)
            {
                int j = 0;
                while (j < pattern.Length && bytes[i + j] == pattern[j]) j++;
                if (j == pattern.Length) return i;
            }
            return -1;
        }

        public static string FileOf(string campaign) => Path.Combine(campaign, FileName);

        /// <summary>The mod.json's keys, or an empty dictionary when there is none.</summary>
        public static Dictionary<string, object> Read(string campaign)
        {
            var file = FileOf(campaign);
            if (!File.Exists(file)) return new Dictionary<string, object>();
            return new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file)) as Dictionary<string, object>
                ?? throw new FormatException(FileName + " must be a JSON object { ... }.");
        }

        /// <summary>The campaign's mod id: mod.json's "id", else one made from the folder name.</summary>
        public static string Id(string campaign) => CampaignQuests.ModIdOf(campaign);

        /// <summary>A valid Works mod id from a name: letters, digits, '.', '_' and '-' (others dropped).</summary>
        public static string IdFrom(string name) => CampaignQuests.IdFrom(name);

        /// <summary>What is wrong with the campaign's mod.json (nothing when it has none: packaging writes it).</summary>
        public static List<string> Problems(string campaign)
        {
            var problems = new List<string>();
            Dictionary<string, object> m;
            try { m = Read(campaign); }
            catch (Exception ex) { problems.Add("can't be read: " + ex.Message); return problems; }
            if (m.Count == 0) return problems;
            string Str(string k) => m.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
            var id = Str("id");
            if (string.IsNullOrWhiteSpace(id)) problems.Add("has no \"id\"");
            else if (!Regex.IsMatch(id, @"^[A-Za-z0-9._-]+$")) problems.Add($"id \"{id}\": letters, digits, '.', '_' and '-' only (UnderRailWorks refuses the mod)");
            // A version like 1.2.0, with an optional suffix after '-' or '+' (Works ignores it: "0.0.1-dev").
            foreach (var k in new[] { "version", "works" })
                if (Str(k) != null && !Regex.IsMatch(Str(k), @"^\d+(\.\d+){0,3}([-+][0-9A-Za-z.-]+)?$")) problems.Add($"{k} \"{Str(k)}\" isn't a version like 1.2.0");
            if (m.TryGetValue("requires", out var r) && r != null && !(r is object[])) problems.Add("\"requires\" must be a list [ ... ]");
            return problems;
        }

        /// <summary>
        /// Writes mod.json, keeping what is there and filling in what's missing: id and name from the folder, version 1.0.0,
        /// the Works API version, a description (<paramref name="description"/>, else a line saying what it is), and every
        /// campaign in <paramref name="requires"/> (by its own id) in "requires". Returns the file.
        /// </summary>
        public static string Ensure(string campaign, IEnumerable<string> requires = null, string description = null)
        {
            var m = Read(campaign);
            var folder = Path.GetFileName(Path.GetFullPath(campaign).TrimEnd('\\', '/'));
            void Default(string key, object value) { if (!m.TryGetValue(key, out var v) || v == null || v is string s && s.Trim().Length == 0) m[key] = value; }
            Default("id", IdFrom(folder));
            Default("name", folder);
            Default("version", "1.0.0");
            Default("works", WorksVersion);
            if (m["works"] is string w && w.Trim() == OldWorksVersion) m["works"] = WorksVersion;     // the old API number, now a minimum
            Default("description", string.IsNullOrWhiteSpace(description) ? "A campaign for UnderRail, made with the UnderRail campaign editor." : description.Trim());
            var list = (m.TryGetValue("requires", out var r) && r is object[] old ? old.Select(o => Convert.ToString(o, CultureInfo.InvariantCulture)) : Enumerable.Empty<string>()).ToList();
            // "Other", "Other >= 1.2", "Other@1.2": the id is the part before a space, '@' or '>'.
            string IdOf(string dependency) => Regex.Match(dependency ?? "", @"^[^\s@>=<]+").Value;
            var needed = (requires ?? Enumerable.Empty<string>()).Select(Id).ToList();
            // CampaignRuntime is the tools' to manage: required while the items need it, taken out when they no longer do.
            if (NeedsRuntime(campaign)) needed.Add(RuntimeMod);
            else list.RemoveAll(d => string.Equals(IdOf(d), RuntimeMod, StringComparison.OrdinalIgnoreCase));
            foreach (var id in needed)
                if (!list.Any(d => string.Equals(IdOf(d), id, StringComparison.OrdinalIgnoreCase))) list.Add(id);
            if (list.Count > 0) m["requires"] = list.ToArray(); else m.Remove("requires");
            var file = FileOf(campaign);
            Directory.CreateDirectory(campaign);
            File.WriteAllText(file, Write(m), new UTF8Encoding(false));
            return file;
        }

        /// <summary>One key per line, Works' keys first in the usual order, then the rest as they were.</summary>
        private static string Write(Dictionary<string, object> m)
        {
            var serializer = new JavaScriptSerializer();
            string Json(object v) => serializer.Serialize(v).Replace("\\u0027", "'").Replace("\\u003c", "<").Replace("\\u003e", ">").Replace("\\u0026", "&");
            var keys = Order.Where(m.ContainsKey).Concat(m.Keys.Where(k => !Order.Contains(k))).ToList();
            var sb = new StringBuilder("{\r\n");
            for (int i = 0; i < keys.Count; i++)
                sb.Append("  ").Append(Json(keys[i])).Append(": ").Append(Json(m[keys[i]])).Append(i < keys.Count - 1 ? ",\r\n" : "\r\n");
            return sb.Append("}\r\n").ToString();
        }
    }
}
