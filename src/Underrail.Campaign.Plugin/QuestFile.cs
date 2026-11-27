using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Underrail.Campaign.Plugin
{
    /// <summary>A campaign quest from data\Quests\*.json (written by the editors; see Core's CampaignQuests).</summary>
    internal sealed class QuestFile
    {
        public string Name, Group, Journal, File;
        public int ClassicXp, OddityXp;

        /// <summary>Every campaign's quests, in campaign order; a broken file is logged and skipped.</summary>
        public static List<QuestFile> All(Overlay overlay)
        {
            var result = new List<QuestFile>();
            foreach (var file in overlay.FindAll("Quests", "*.json"))
            {
                try
                {
                    foreach (var d in ((object[])new JavaScriptSerializer().DeserializeObject(System.IO.File.ReadAllText(file))).OfType<Dictionary<string, object>>())
                    {
                        string Text(string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Trim() : "";
                        int Number(string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
                        var q = new QuestFile { Name = Text("Name"), Group = Text("Group"), Journal = Text("Journal"), ClassicXp = Number("ClassicXp"), OddityXp = Number("OddityXp"), File = file };
                        if (q.Name.Length > 0) result.Add(q);
                    }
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
