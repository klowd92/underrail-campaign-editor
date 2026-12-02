using System;
using System.Collections.Generic;
using Underrail.Campaign.Core;

namespace Underrail.Campaign.Plugin
{
    /// <summary>A campaign quest from &lt;campaign&gt;\content\quests.json (UnderRailWorks' content-pack format, which Works reads
    /// too), or from an older campaign's data\Quests\quests.json; read by the tools' own reader (Core's QuestFiles.cs).</summary>
    internal sealed class QuestFile
    {
        /// <summary>Name: as the quest file has it ("find_crate"); FullName: its name in the game ("mycampaign.find_crate").</summary>
        public string Name, FullName, Group, Journal, File;
        public int ClassicXp, OddityXp;

        /// <summary>Every campaign's quests, in campaign order; a broken file is logged and skipped.</summary>
        public static List<QuestFile> All(Overlay overlay)
        {
            var result = new List<QuestFile>();
            foreach (var campaign in overlay.Campaigns)
            {
                var file = CampaignQuests.SourceOf(campaign);
                if (file == null) continue;
                try
                {
                    foreach (var q in CampaignQuests.Load(campaign))
                        result.Add(new QuestFile { Name = q.Name, FullName = CampaignQuests.GameName(campaign, q.Name), Group = q.Group, Journal = q.Journal, ClassicXp = q.ClassicXp, OddityXp = q.OddityXp, File = file });
                }
                catch (Exception ex)
                {
                    CampaignPlugin.Logger.LogError($"Could not read quests from {file}: {ex.Message}");
                }
            }
            return result;
        }
    }
}
