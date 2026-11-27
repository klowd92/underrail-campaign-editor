using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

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
    /// A campaign's quests: &lt;campaign&gt;\data\Quests\quests.json, a JSON list of <see cref="Quest"/>. The game registers its
    /// quests in code at start-up; the plugin adds these to that list (a quest with a game quest's name replaces it) and their
    /// journal texts to the journal's texts (data\Knowledge\quests.k).
    /// </summary>
    public static class CampaignQuests
    {
        public const string RelativeFile = @"data\Quests\quests.json";

        public static string FileOf(string campaignFolder) => Path.Combine(campaignFolder, RelativeFile);

        public static List<Quest> Load(string campaignFolder)
        {
            var file = FileOf(campaignFolder);
            return File.Exists(file) ? Parse(File.ReadAllText(file)) : new List<Quest>();
        }

        public static List<Quest> Parse(string json)
        {
            var list = new JavaScriptSerializer().DeserializeObject(json) as object[] ?? throw new FormatException("The quest file must be a JSON list.");
            return list.OfType<Dictionary<string, object>>().Select(d => new Quest
            {
                Name = Text(d, "Name"),
                Group = Text(d, "Group"),
                ClassicXp = Number(d, "ClassicXp"),
                OddityXp = Number(d, "OddityXp"),
                Journal = Text(d, "Journal"),
            }).Where(q => q.Name.Length > 0).ToList();
        }

        /// <summary>Saves the list, one quest per line (easy to read and diff).</summary>
        public static void Save(string campaignFolder, IEnumerable<Quest> quests)
        {
            var problem = quests.Select(Problem).FirstOrDefault(p => p != null);
            if (problem != null) throw new ArgumentException(problem);
            var dupe = quests.GroupBy(q => q.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dupe != null) throw new ArgumentException($"Two quests are named {dupe.Key}.");
            var serializer = new JavaScriptSerializer();
            // JavaScriptSerializer escapes ' < > & as \u00xx: valid, but hard to read in a file people and agents edit.
            string Json(string text) => serializer.Serialize(text ?? "").Replace("\\u0027", "'").Replace("\\u003c", "<").Replace("\\u003e", ">").Replace("\\u0026", "&");
            var sb = new StringBuilder("[\r\n");
            var items = quests.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                var q = items[i];
                sb.Append("  {\"Name\": ").Append(Json(q.Name)).Append(", \"Group\": ").Append(Json(q.Group))
                  .Append(", \"ClassicXp\": ").Append(q.ClassicXp.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"OddityXp\": ").Append(q.OddityXp.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"Journal\": ").Append(Json(q.Journal)).Append(i < items.Count - 1 ? "},\r\n" : "}\r\n");
            }
            sb.Append("]\r\n");
            var file = FileOf(campaignFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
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

        /// <summary>The game's quest names with their journal texts (from data\Knowledge\quests.k; names are lower case there,
        /// and quest names are matched ignoring case).</summary>
        public static Dictionary<string, string> GameQuests(GameRuntime game)
        {
            lock (_gameQuests)
                if (_gameQuests.TryGetValue(game.DataDirectory, out var cached)) return cached;
            var file = Path.Combine(game.DataDirectory, "Knowledge", "quests.k");
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            lock (_gameQuests) _gameQuests[game.DataDirectory] = result;
            if (!File.Exists(file)) return result;
            var item = game.Read(file, "KI");
            var texts = item.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Select(f => f.GetValue(item)).OfType<IDictionary<string, string>>().FirstOrDefault();
            if (texts != null) foreach (var kv in texts) result[kv.Key] = kv.Value;
            return result;
        }

        /// <summary>Quest names to offer in pickers: the campaign's first, then the game's.</summary>
        public static List<string> Names(GameRuntime game, string campaignFolder)
        {
            var own = string.IsNullOrEmpty(campaignFolder) ? new List<Quest>() : SafeLoad(campaignFolder);
            return own.Select(q => q.Name).Concat(GameQuests(game).Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Whether a quest of this name exists in the campaign or the game.</summary>
        public static bool Exists(GameRuntime game, string campaignFolder, string name)
            => !string.IsNullOrEmpty(name) && Names(game, campaignFolder).Contains(name, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, Dictionary<string, string>> _gameQuests = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static List<Quest> SafeLoad(string campaignFolder)
        {
            try { return Load(campaignFolder); }
            catch (Exception) { return new List<Quest>(); }
        }

        private static string Text(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Trim() : "";
        private static int Number(Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
    }
}
