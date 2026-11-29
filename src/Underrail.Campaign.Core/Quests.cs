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

    }
}
