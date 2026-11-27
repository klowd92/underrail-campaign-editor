using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Locale definitions (tag LD1): the game's registry of zones, in data\Maps\World\SouthUnderrail.world (tag WM).
    /// A zone transition only works if its destination zone has a definition. A campaign ships its own definitions in
    /// data\Maps\World\&lt;name&gt;.world; the campaign plugin adds them to the game's list at run time.
    /// </summary>
    public sealed class World
    {
        public const string OfficialWorld = @"Maps\World\SouthUnderrail.world";

        private readonly GameRuntime _game;

        public World(GameRuntime game) => _game = game;

        /// <summary>The game's own locale definitions.</summary>
        public IList ReadOfficialLocales() => Locales(_game.Read(Path.Combine(_game.DataDirectory, OfficialWorld), "WM"));

        public object FindOfficialLocale(string zoneName)
            => ReadOfficialLocales().Cast<object>().FirstOrDefault(l => string.Equals((string)l.Prop("Id"), zoneName, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException($"The game has no locale '{zoneName}'.");

        /// <summary>A new locale definition.</summary>
        /// <param name="zoneName">The zone's name (file name without extension).</param>
        /// <param name="displayName">Shown to the player (e.g. on the save list).</param>
        /// <param name="localeType">Ambience type, e.g. Cave, Metal, Warehouse (see the official definitions).</param>
        /// <param name="music">Music set, e.g. CityStation, Junkyard.</param>
        /// <param name="baseLevel">Area level; scales generated loot and random encounters.</param>
        public object NewLocale(string zoneName, string displayName, string localeType, string music, int baseLevel)
        {
            var locale = Activator.CreateInstance(_game.TypeForTag("LD1"), zoneName, displayName);
            locale.SetProp("LocaleType", localeType);
            locale.SetProp("Music", music);
            locale.SetProp("BaseLevel", baseLevel);
            return locale;
        }

        /// <summary>Writes a .world file holding the given locale definitions.</summary>
        public void Write(string path, IEnumerable<object> locales)
        {
            var world = Activator.CreateInstance(_game.TypeForTag("WM"));
            var list = Locales(world);
            foreach (var l in locales)
                list.Add(l);
            _game.Write(path, "WM", world, compressed: true);
        }

        public static string CampaignWorldPath(string campaignFolder) => Path.Combine(campaignFolder, @"data\Maps\World\campaign.world");

        /// <summary>The campaign's own locale definitions (data\Maps\World\campaign.world), empty if it has none yet.</summary>
        public List<object> ReadCampaignLocales(string campaignFolder)
        {
            var path = CampaignWorldPath(campaignFolder);
            return File.Exists(path) ? Locales(_game.Read(path, "WM")).Cast<object>().ToList() : new List<object>();
        }

        /// <summary>Adds or replaces (by id) a locale definition in the campaign's campaign.world.</summary>
        public void SaveCampaignLocale(string campaignFolder, object locale)
        {
            var id = (string)locale.Prop("Id");
            var locales = ReadCampaignLocales(campaignFolder)
                .Where(l => !string.Equals((string)l.Prop("Id"), id, StringComparison.OrdinalIgnoreCase)).ToList();
            locales.Add(locale);
            Write(CampaignWorldPath(campaignFolder), locales);
        }

        /// <summary>A definition for a new zone copied from <paramref name="sourceZone"/>: the source's ambience, music and level if the game knows it.</summary>
        public object NewLocaleLike(string zoneName, string displayName, string sourceZone)
        {
            var source = ReadOfficialLocales().Cast<object>()
                .FirstOrDefault(l => string.Equals((string)l.Prop("Id"), sourceZone, StringComparison.OrdinalIgnoreCase));
            return source == null
                ? NewLocale(zoneName, displayName, "Cave", null, 1)
                : NewLocale(zoneName, displayName, (string)source.Prop("LocaleType"), (string)source.Prop("Music"), (int)source.Prop("BaseLevel"));
        }

        /// <summary>The world's list of locale definitions (its only List&lt;LD1&gt; field).</summary>
        public IList Locales(object world)
            => (IList)DialogBuilder.FieldOfType(world.GetType(), typeof(List<>).MakeGenericType(_game.TypeForTag("LD1"))).GetValue(world);
    }
}
