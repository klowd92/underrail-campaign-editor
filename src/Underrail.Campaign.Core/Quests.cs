using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>A campaign's quests next to the game's (the file format: QuestFiles.cs).</summary>
    public static partial class CampaignQuests
    {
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

        /// <summary>Quest names to offer in pickers: the campaign's first, by their names in the game (<see cref="GameName"/>:
        /// what dialogs and triggers should write), then the game's.</summary>
        public static List<string> Names(GameRuntime game, string campaignFolder)
        {
            var own = string.IsNullOrEmpty(campaignFolder) ? new List<Quest>() : SafeLoad(campaignFolder);
            return own.Select(q => GameName(campaignFolder, q.Name)).Concat(GameQuests(game).Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Whether a quest of this name exists in the campaign or the game: the campaign's by its name in the game or,
        /// as campaigns made before Dec 2026 name them, by its plain name.</summary>
        public static bool Exists(GameRuntime game, string campaignFolder, string name)
            => !string.IsNullOrEmpty(name) && (Names(game, campaignFolder).Contains(name, StringComparer.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(campaignFolder) && SafeLoad(campaignFolder).Any(q => string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Whether a name is one of the campaign's quests by its plain name (not its name in the game).</summary>
        public static bool IsPlainName(string campaignFolder, string name)
            => !string.IsNullOrEmpty(name) && name.IndexOf('.') < 0 && !string.IsNullOrEmpty(campaignFolder)
               && SafeLoad(campaignFolder).Any(q => string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>A quest named in a campaign's data, as the data should name it: a plain name that is one of these campaigns'
        /// quests becomes its name in the game (<see cref="GameName"/>, with the quest's own case); anything else (a game quest,
        /// a full name) stays as written.</summary>
        public static string Resolve(IEnumerable<string> campaignFolders, string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf('.') >= 0) return name;
            foreach (var c in campaignFolders)
            {
                var q = SafeLoad(c).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (q != null) return GameName(c, q.Name);
            }
            return name;
        }

        private static readonly Dictionary<string, Dictionary<string, string>> _gameQuests = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static List<Quest> SafeLoad(string campaignFolder)
        {
            try { return Load(campaignFolder); }
            catch (Exception) { return new List<Quest>(); }
        }

    }
}
