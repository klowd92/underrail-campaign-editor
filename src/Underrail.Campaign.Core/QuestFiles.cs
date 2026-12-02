using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

// The quest file's format, without the game: compiled into the tools and the campaign plugin (one reader for both).
namespace Underrail.Campaign.Core
{
    /// <summary>A campaign quest: what the plugin registers with the game when it starts.</summary>
    public sealed class Quest
    {
        /// <summary>The name dialogs and triggers start / complete / fail it by (one word; unique among all quests).</summary>
        public string Name { get; set; } = "";
        /// <summary>The journal heading it is listed under (the game's are places: "Core City", "Junkyard").</summary>
        public string Group { get; set; } = "";
        /// <summary>Experience on completion with classic experience, and with oddity (the game: 50–10000 classic, 0–10 oddity).</summary>
        public int ClassicXp { get; set; }
        public int OddityXp { get; set; }
        /// <summary>The journal text. Say what to do and where, as the game does: "Find Marta's ring in the old well."</summary>
        public string Journal { get; set; } = "";

        public Quest Clone() => (Quest)MemberwiseClone();
        public override string ToString() => Name;
    }

    /// <summary>
    /// A campaign's quests: &lt;campaign&gt;\content\quests.json, in UnderRailWorks' content-pack format, which both loaders read:
    /// <c>{ "quests": [ { "id": ..., "group": ..., "text": ..., "xp": ..., "oddityXp": ... } ] }</c> (id = <see cref="Quest.Name"/>,
    /// text = <see cref="Quest.Journal"/>, xp = classic, oddityXp = oddity). The game registers its quests in code at start-up;
    /// the loader (UnderRailWorks, or the campaign plugin under BepInEx) adds these to that list and their journal texts to
    /// the journal's. Campaigns made before Dec 2026 have data\Quests\quests.json (a list of {Name, Group, ClassicXp,
    /// OddityXp, Journal}): still read; saving writes the new file and removes the old one.
    /// </summary>
    public static partial class CampaignQuests
    {
        public const string RelativeFile = @"content\quests.json";
        /// <summary>Where campaigns kept their quests before they were in the content-pack format.</summary>
        public const string LegacyFile = @"data\Quests\quests.json";

        public static string FileOf(string campaignFolder) => Path.Combine(campaignFolder, RelativeFile);
        public static string LegacyFileOf(string campaignFolder) => Path.Combine(campaignFolder, LegacyFile);

        /// <summary>The file a campaign's quests are read from: the content-pack file, else the old one; null: none.</summary>
        public static string SourceOf(string campaignFolder)
            => File.Exists(FileOf(campaignFolder)) ? FileOf(campaignFolder) : File.Exists(LegacyFileOf(campaignFolder)) ? LegacyFileOf(campaignFolder) : null;

        public static List<Quest> Load(string campaignFolder)
        {
            var file = SourceOf(campaignFolder);
            return file != null ? Parse(File.ReadAllText(file)) : new List<Quest>();
        }

        /// <summary>Either format: a content pack (an object with "quests") or the old list.</summary>
        public static List<Quest> Parse(string json)
        {
            var root = new JavaScriptSerializer().DeserializeObject(json);
            if (root is Dictionary<string, object> pack)
            {
                if (!pack.TryGetValue("quests", out var section) || section == null) return new List<Quest>();
                var entries = section as object[] ?? throw new FormatException("\"quests\" must be a JSON list.");
                return entries.OfType<Dictionary<string, object>>().Select(d => new Quest
                {
                    Name = Text(d, "id"),
                    Group = Text(d, "group"),
                    ClassicXp = Number(d, "xp"),
                    OddityXp = Number(d, "oddityXp"),
                    Journal = Text(d, "text"),
                }).Where(q => q.Name.Length > 0).ToList();
            }
            var list = root as object[] ?? throw new FormatException("The quest file must be a content pack ({ \"quests\": [...] }) or a JSON list.");
            return list.OfType<Dictionary<string, object>>().Select(d => new Quest
            {
                Name = Text(d, "Name"),
                Group = Text(d, "Group"),
                ClassicXp = Number(d, "ClassicXp"),
                OddityXp = Number(d, "OddityXp"),
                Journal = Text(d, "Journal"),
            }).Where(q => q.Name.Length > 0).ToList();
        }

        /// <summary>Saves the list as a content pack, one quest per line (easy to read and diff); removes the old file.</summary>
        public static void Save(string campaignFolder, IEnumerable<Quest> quests)
        {
            var problem = quests.Select(Problem).FirstOrDefault(p => p != null);
            if (problem != null) throw new ArgumentException(problem);
            var dupe = quests.GroupBy(q => q.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dupe != null) throw new ArgumentException($"Two quests are named {dupe.Key}.");
            var serializer = new JavaScriptSerializer();
            // JavaScriptSerializer escapes ' < > & as \u00xx: valid, but hard to read in a file people and agents edit.
            string Json(string text) => serializer.Serialize(text ?? "").Replace("\\u0027", "'").Replace("\\u003c", "<").Replace("\\u003e", ">").Replace("\\u0026", "&");
            var sb = new StringBuilder("{\r\n  \"quests\": [\r\n");
            var items = quests.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                var q = items[i];
                sb.Append("    {\"id\": ").Append(Json(q.Name)).Append(", \"group\": ").Append(Json(q.Group))
                  .Append(", \"xp\": ").Append(q.ClassicXp.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"oddityXp\": ").Append(q.OddityXp.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"text\": ").Append(Json(q.Journal)).Append(i < items.Count - 1 ? "},\r\n" : "}\r\n");
            }
            sb.Append("  ]\r\n}\r\n");
            var file = FileOf(campaignFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            // The old file holds the same quests: only one place keeps them.
            var legacy = LegacyFileOf(campaignFolder);
            if (File.Exists(legacy))
            {
                File.Delete(legacy);
                var folder = Path.GetDirectoryName(legacy);
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
        }

        /// <summary>
        /// A campaign quest's name in the game: &lt;mod id lower-cased&gt;.&lt;quest name&gt; ("mycampaign.find_crate"). UnderRailWorks
        /// stores a campaign's quests so, and its maintainer asks campaigns' own data (dialogs, triggers, usable objects, items)
        /// to name them so: the case matters, as the game completes and fails a quest by its exact name. The campaign plugin
        /// registers the same name. Plain names ("find_crate", campaigns made before Dec 2026) still work in both loaders,
        /// except where one is also a game quest's.
        /// </summary>
        public static string GameName(string campaignFolder, string questName) => ModIdOf(campaignFolder).ToLowerInvariant() + "." + questName;

        /// <summary>A campaign's mod id, as UnderRailWorks knows it: mod.json's "id", else one made from the folder name (what
        /// ctool pack and build write into mod.json when there is none).</summary>
        public static string ModIdOf(string campaignFolder)
        {
            try
            {
                var file = Path.Combine(campaignFolder, "mod.json");
                if (File.Exists(file) && new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file)) is Dictionary<string, object> m
                    && m.TryGetValue("id", out var id) && id is string s && s.Trim().Length > 0)
                    return s.Trim();
            }
            catch (Exception) { }
            return IdFrom(Path.GetFileName(Path.GetFullPath(campaignFolder).TrimEnd('\\', '/')));
        }

        /// <summary>A valid UnderRailWorks mod id from a name: letters, digits, '.', '_' and '-' (others dropped).</summary>
        public static string IdFrom(string name)
        {
            var id = new string((name ?? "").Where(c => char.IsLetterOrDigit(c) && c < 128 || c == '.' || c == '_' || c == '-').ToArray());
            return id.Length > 0 ? id : "Campaign";
        }

        /// <summary>What is wrong with a quest, or null.</summary>
        public static string Problem(Quest q)
        {
            if (string.IsNullOrWhiteSpace(q.Name)) return "A quest has no name.";
            if (q.Name.Any(c => !(char.IsLetterOrDigit(c) || c == '_'))) return $"Quest name '{q.Name}': letters, digits and _ only.";
            if (string.IsNullOrWhiteSpace(q.Journal)) return $"Quest {q.Name} has no journal text (the journal shows ???? without one).";
            if (q.ClassicXp < 0 || q.OddityXp < 0) return $"Quest {q.Name}: experience can't be negative.";
            return null;
        }

        private static string Text(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Trim() : "";
        private static int Number(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
    }
}
