using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Underrail.Campaign.Core
{
    /// <summary>A store's shipment (MS1, the game's MerchandiseShipment): a name, fixed items (MS1:SI), random items rolled by
    /// generators (MS1:DI), an optional condition (MS1:C: when it arrives) and "remove old merchandise" (MS1:ROM).</summary>
    public sealed class Shipment
    {
        internal Shipment(StoreDocument store, object data) { Store = store; Data = data; }

        public StoreDocument Store { get; }
        public object Data { get; }
        public string Name { get => (string)Data.Get("MS1:N") ?? ""; set => Data.Set("MS1:N", value); }
        public bool ReplacesOld { get => (bool)Data.Get("MS1:ROM"); set => Data.Set("MS1:ROM", value); }
        public object Condition { get => Data.Get("MS1:C"); set => Data.Set("MS1:C", value); }

        private object Container
        {
            get
            {
                var c = Data.Get("MS1:SI");
                if (c == null) { c = Activator.CreateInstance(Store.Game.TypeForTag("IC")); Data.Set("MS1:SI", c); }
                return c;
            }
        }

        public List<GearItem> Items => ItemContainer.Items(Container, Store.ItemType).Select(i => NpcGear.Wrap(i, null)).ToList();
        public void Add(string itemPath, int stacks) => ItemContainer.Add(Container, Store.ItemType, new Items(Store.Game).Make(itemPath, stacks));
        public void Remove(GearItem item) => ItemContainer.Remove(Container, Store.ItemType, item.Item);

        public List<RandomGear> Random
            => ((IEnumerable)Data.Get("MS1:DI")?.Get("IOS:O") ?? new object[0]).Cast<object>()
                .Select(e => new RandomGear { Entry = e, Words = NpcGear.DescribeEntry(Store.Game, e) }).ToList();
        public void RemoveRandom(RandomGear entry) => ((IList)Data.Get("MS1:DI").Get("IOS:O")).Remove(entry.Entry);

        public override string ToString() => Name;
    }

    /// <summary>
    /// A store (data\Rules\stores\&lt;name&gt;.store, tag S1, read and written gzipped as the game does): shipments, the currencies
    /// it takes (S1:C), restock time in game minutes (S1:RP), and what it buys (S1:TD trade demand: item categories). A merchant
    /// is a placed NPC with the merchant aspect (MEA1) naming the store, and a dialog answer that starts trading (SBA).
    /// </summary>
    public sealed class StoreDocument
    {
        public const string Folder = @"Rules\stores";

        private StoreDocument(GameRuntime game, object store)
        {
            Game = game;
            Store = store;
            ItemType = Core.Items.ItemType(game.Assembly.GetTypes());
        }

        public GameRuntime Game { get; }
        public object Store { get; }
        internal Type ItemType { get; }

        public static StoreDocument Open(GameRuntime game, string file) => new StoreDocument(game, game.Read(file, "S1"));

        /// <summary>A new store from a game store (its currencies, restock time and what it buys), with one empty shipment.</summary>
        public static StoreDocument NewFrom(GameRuntime game, string templateFile)
        {
            var doc = Open(game, templateFile);
            var list = (IList)doc.Store.Get("S1:S");
            list.Clear();
            doc.AddShipment("Stock");
            return doc;
        }

        public List<Shipment> Shipments => ((IEnumerable)Store.Get("S1:S")).Cast<object>().Select(s => new Shipment(this, s)).ToList();

        public Shipment AddShipment(string name)
        {
            var s = Activator.CreateInstance(Game.TypeForTag("MS1"));
            s.Set("MS1:N", name);
            s.Set("MS1:SI", Activator.CreateInstance(Game.TypeForTag("IC")));
            ((IList)Store.Get("S1:S")).Add(s);
            return new Shipment(this, s);
        }

        public void RemoveShipment(Shipment shipment) => ((IList)Store.Get("S1:S")).Remove(shipment.Data);

        /// <summary>Item codes of the currencies the store takes (currency.sgs, currency.sc...).</summary>
        public List<string> Currencies => ((IEnumerable)Store.Get("S1:C") ?? new string[0]).Cast<string>().ToList();

        /// <summary>Game minutes until the stock is renewed (null: never).</summary>
        public int? RestockMinutes { get => Store.Get("S1:RP") as int?; set => Store.Set("S1:RP", value); }

        /// <summary>What the store buys, in words: item categories (TDY: Category, AlwaysInclude, UnlimitedDemand, MinDemand...).</summary>
        public List<string> Buys => ((IEnumerable)Store.Get("S1:TD") ?? new object[0]).Cast<object>().Select(t =>
            $"{t.Prop("Category")}" + ((bool)t.Prop("UnlimitedDemand") ? ", any amount" : $", {t.Prop("MinDemand")} or more") + ((bool)t.Prop("AlwaysInclude") ? ", always" : "")).ToList();

        /// <summary>Writes the store gzipped (the game's loader reads stores compressed only), then reads it back.</summary>
        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + ".tmp";
            Game.Write(temp, "S1", Store, compressed: true);
            Game.Read(temp, "S1");
            if (File.Exists(file)) File.Delete(file);
            File.Move(temp, file);
        }

        // ----- Where stores are -----

        public static string GameFolder(GameRuntime game) => Path.Combine(game.DataDirectory, Folder);
        public static string CampaignFile(string campaignFolder, string name) => Path.Combine(campaignFolder, "data", Folder, name + ".store");

        /// <summary>Store names: the campaign's first, then the game's (75).</summary>
        public static List<string> Names(GameRuntime game, string campaignFolder)
            => CampaignNames(campaignFolder).Concat(Names(GameFolder(game))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        public static List<string> CampaignNames(string campaignFolder)
            => string.IsNullOrEmpty(campaignFolder) ? new List<string>() : Names(Path.Combine(campaignFolder, "data", Folder));

        public static bool Exists(GameRuntime game, string campaignFolder, string name)
            => !string.IsNullOrEmpty(name) && Names(game, campaignFolder).Contains(name, StringComparer.OrdinalIgnoreCase);

        /// <summary>The file for a store name: the campaign's, else the game's, else null.</summary>
        public static string FileOf(GameRuntime game, string campaignFolder, string name)
            => new[] { string.IsNullOrEmpty(campaignFolder) ? null : CampaignFile(campaignFolder, name), Path.Combine(GameFolder(game), name + ".store") }
                .FirstOrDefault(f => f != null && File.Exists(f));

        private static List<string> Names(string folder)
            => !Directory.Exists(folder) ? new List<string>()
                : Directory.GetFiles(folder, "*.store").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Merchants: the merchant aspect (MEA1, keyed by its own type) on a placed NPC, naming its store.</summary>
    public static class Merchants
    {
        /// <summary>A campaign NPC palette item's store (only the campaign tools read it; the map editor sets the aspect).</summary>
        public const string StoreProperty = "CampaignStore";

        /// <summary>Makes a placed creature a merchant of <paramref name="store"/> (null or empty: not a merchant).</summary>
        public static void SetStore(GameRuntime game, object entity, string store)
        {
            var type = game.TypeForTag("MEA1");
            var aspects = entity.Prop("Aspects");
            var aspect = aspects.Items().FirstOrDefault(type.IsInstanceOfType);
            if (string.IsNullOrWhiteSpace(store))
            {
                if (aspect != null)
                {
                    var remove = entity.GetType().GetMethods().FirstOrDefault(m => m.Name == "RemoveAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                    if (remove != null) GameRuntime.Invoke(remove.MakeGenericMethod(type), entity);
                }
                return;
            }
            if (aspect == null)
            {
                aspect = Activator.CreateInstance(type, entity);
                var setAspect = entity.GetType().GetMethods().Single(m => m.Name == "SetAspect" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
                GameRuntime.Invoke(setAspect.MakeGenericMethod(type), entity, aspect);
            }
            aspect.Set("MEA1:S", store.Trim());
        }

        public static string StoreOf(GameRuntime game, object entity)
            => entity.Prop("Aspects").Items().FirstOrDefault(game.TypeForTag("MEA1").IsInstanceOfType)?.Get("MEA1:S") as string;
    }
}
