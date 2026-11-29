using System;
using System.Collections.Generic;

namespace Underrail.Campaign.Runtime
{
    /// <summary>
    /// What the campaign runtime (scripts, weapon-bound abilities, campaign loot and icons) needs from the loader that runs it:
    /// the campaign plugin under BepInEx, or the CampaignRuntime mod under UnderRailWorks. The runtime itself works on the
    /// game's code found by serialization tags and signatures (ScriptLinks, GameTypes), never by scrambled names.
    /// </summary>
    public interface ICampaignHost
    {
        void Info(string message);
        void Warn(string message);
        void Error(string message);
        /// <summary>The campaigns' folders (each with a data folder laid over the game's), in the order the loader reads them.</summary>
        IReadOnlyList<string> Campaigns { get; }
        /// <summary>The game's data folder.</summary>
        string GameData { get; }
        /// <summary>A campaign's file for a path relative to the data folder, or null.</summary>
        string FindData(string relativePath);
        /// <summary>The game's code (serialization tags, its serializer).</summary>
        GameTypes Game { get; }
    }
}
