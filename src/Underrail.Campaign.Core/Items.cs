using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>A game item: its file (the library path that makes one, e.g. currency\sgscredits), its code (what "has item"
    /// and "take item" match, e.g. currency.sgs) and its name.</summary>
    public sealed class ItemInfo
    {
        public string Path, Code, Name;
        /// <summary>The campaign folder of a campaign's own item; null for the game's.</summary>
        public string Campaign;
        /// <summary>For pickers: "SGS Credits — currency.sgs (currency\sgscredits)".</summary>
        public string Label => $"{Name} — {Code} ({Path})";
        public override string ToString() => Label;
    }

    /// <summary>
    /// The game's items (data\Rules\Items\**\*.item, tag I: I:C code, I:N name) and making one: the game's factory, a static
    /// (string library path) → item, builds an item from its definition (as the game's own "give items" jobs hold them).
    /// Campaign items (<see cref="UseCampaigns"/>) come first; the tools make them as the game does, with a library provider
    /// naming their path, after putting their definitions in the game's definition cache (the class with the real name
    /// GetItemDefinition), so the game code the tools run finds them as the plugin's item loader does in the game.
    /// </summary>
    public sealed class Items
    {
        private static readonly Dictionary<string, List<ItemInfo>> Cache = new Dictionary<string, List<ItemInfo>>(StringComparer.OrdinalIgnoreCase);
        private readonly GameRuntime _game;
        private MethodInfo _factory;

        public Items(GameRuntime game) => _game = game;

        public string Folder => System.IO.Path.Combine(_game.DataDirectory, @"Rules\Items");

        private static readonly List<string> CampaignFolders = new List<string>();
        private static List<ItemInfo> _campaignItems;
        /// <summary>Campaign items registered in the game's cache: library path → definition file.</summary>
        private static readonly Dictionary<string, string> Registered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The campaigns whose items the tools list and make (the open campaign first, then those it requires).</summary>
        public static void UseCampaigns(GameRuntime game, IEnumerable<string> campaignFolders)
        {
            lock (Cache)
            {
                CampaignFolders.Clear();
                CampaignFolders.AddRange(campaignFolders.Where(f => f != null).Select(f => System.IO.Path.GetFullPath(f).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase));
                _campaignItems = null;
                foreach (var folder in CampaignFolders)
                    foreach (var id in CampaignItems.Ids(folder))
                        Register(game, CampaignItems.LibraryPath(CampaignItems.Campaign(folder), id), CampaignItems.File(folder, id));
            }
        }

        public static IReadOnlyList<string> Campaigns { get { lock (Cache) return CampaignFolders.ToList(); } }

        /// <summary>Puts a campaign item's definition into the game's definition cache under its library path.</summary>
        internal static void Register(GameRuntime game, string libraryPath, string file)
        {
            lock (Cache)
            {
                var definition = game.Read(file, "I");
                DefinitionCache(game)[libraryPath] = definition;
                Registered[libraryPath] = file;
                _campaignItems = null;
            }
        }

        internal static void Forget(string libraryPath)
        {
            lock (Cache)
            {
                Registered.Remove(libraryPath);
                _cache?.Remove(libraryPath);
                _campaignItems = null;
            }
        }

        private static IDictionary _cache;
        /// <summary>The game's item definition cache: the static Dictionary&lt;string, definition&gt; of the class with GetItemDefinition.</summary>
        private static IDictionary DefinitionCache(GameRuntime game)
        {
            if (_cache != null) return _cache;
            var library = game.Assembly.GetTypes().Single(t => t.GetMethod("GetItemDefinition", BindingFlags.Static | BindingFlags.Public) != null);
            var dictionary = typeof(Dictionary<,>).MakeGenericType(typeof(string), game.TypeForTag("I"));
            return _cache = (IDictionary)library.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .Single(f => f.FieldType == dictionary).GetValue(null);
        }

        /// <summary>The definition file of an item (campaign items first), or null.</summary>
        public static string DefinitionFile(GameRuntime game, string libraryPath)
        {
            lock (Cache)
                if (Registered.TryGetValue(libraryPath, out var file)) return file;
            var gameFile = System.IO.Path.Combine(game.DataDirectory, @"Rules\Items", libraryPath + ".item");
            return File.Exists(gameFile) ? gameFile : null;
        }

        /// <summary>The library paths of every item a data file's objects name (library providers, LIDP:P).</summary>
        public static HashSet<string> PathsNamedIn(object root)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in Ids.Reachable(root))
            {
                var t = o.GetType();
                if (t.IsGenericType && t.GetGenericTypeDefinition().Name == "LibraryItemDefinitionProvider`1" && o.Get("LIDP:P") is string p)
                    result.Add(p);
            }
            return result;
        }

        /// <summary>Every item, by name: the campaigns' (in <see cref="UseCampaigns"/> order), then the game's.</summary>
        public List<ItemInfo> All()
        {
            List<ItemInfo> campaign;
            lock (Cache)
            {
                if (_campaignItems == null)
                {
                    _campaignItems = new List<ItemInfo>();
                    foreach (var folder in CampaignFolders)
                        foreach (var id in CampaignItems.Ids(folder))
                        {
                            try
                            {
                                var item = _game.Read(CampaignItems.File(folder, id), "I");
                                _campaignItems.Add(new ItemInfo { Path = CampaignItems.LibraryPath(CampaignItems.Campaign(folder), id), Code = item.Get("I:C") as string ?? "",
                                    Name = item.Get("I:N") as string ?? "", Campaign = folder });
                            }
                            catch (Exception) { }
                        }
                    _campaignItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                }
                campaign = _campaignItems;
            }
            return campaign.Count == 0 ? GameItems() : campaign.Concat(GameItems()).ToList();
        }

        /// <summary>The game's own items, by name (read once per game folder: about 1500 files).</summary>
        public List<ItemInfo> GameItems()
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(_game.DataDirectory, out var cached)) return cached;
                // In parallel, as the save editor does (the serializer's version context is per thread): ~1500 small files.
                var files = Directory.GetFiles(Folder, "*.item", SearchOption.AllDirectories);
                var read = new ItemInfo[files.Length];
                System.Threading.Tasks.Parallel.For(0, files.Length, i =>
                {
                    try
                    {
                        var item = _game.Read(files[i], "I");
                        read[i] = new ItemInfo
                        {
                            Path = files[i].Substring(Folder.Length + 1, files[i].Length - Folder.Length - 1 - ".item".Length),
                            Code = item.Get("I:C") as string ?? "",
                            Name = item.Get("I:N") as string ?? "",
                        };
                    }
                    catch (Exception) { }
                });
                var list = read.Where(i => i != null).ToList();
                list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                return Cache[_game.DataDirectory] = list;
            }
        }

        /// <summary>The item at a library path or with a code (either works), or null.</summary>
        public ItemInfo Find(string pathOrCode)
            => All().FirstOrDefault(i => string.Equals(i.Path, pathOrCode, StringComparison.OrdinalIgnoreCase))
               ?? All().FirstOrDefault(i => string.Equals(i.Code, pathOrCode, StringComparison.OrdinalIgnoreCase));

        /// <summary>The item a picker entry names: its label, library path or code; null when none matches.</summary>
        public ItemInfo Resolve(string text)
        {
            text = (text ?? "").Trim();
            return All().FirstOrDefault(i => i.Label == text) ?? Find(text);
        }

        /// <summary>Picker entries (labels), by name.</summary>
        public List<string> Labels() => All().Select(i => i.Label).ToList();

        /// <summary>A new item from its library path, <paramref name="stacks"/> of it.</summary>
        public object Make(string path, int stacks)
        {
            string registered = null;
            lock (Cache)
                foreach (var key in Registered.Keys)
                    if (string.Equals(key, path, StringComparison.OrdinalIgnoreCase)) registered = key;
            var item = (registered != null ? MakeCampaignItem(registered) : Factory.Invoke(null, new object[] { path }))
                ?? throw new ArgumentException($"No item {path} (data\\Rules\\Items\\{path}.item).");
            item.SetProp("Stacks", Math.Max(1, stacks));
            return item;
        }

        /// <summary>As the game's factory does: a library provider naming the path (LibraryItemDefinitionProvider&lt;definition type&gt;),
        /// then the instance type the definition type names (the definition base's static (Type) → Type), made with the provider.</summary>
        private object MakeCampaignItem(string path)
        {
            object definition;
            lock (Cache) definition = DefinitionCache(_game)[path];
            var types = _game.Assembly.GetTypes();
            var provider = types.Single(t => t.Name == "LibraryItemDefinitionProvider`1").MakeGenericType(definition.GetType());
            var baseType = _game.TypeForTag("I");
            var instanceTypeOf = baseType.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(m => m.ReturnType == typeof(Type) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(Type) }));
            var instanceType = (Type)instanceTypeOf.Invoke(null, new object[] { definition.GetType() });
            return Activator.CreateInstance(instanceType, Activator.CreateInstance(provider, path));
        }

        /// <summary>The item base type (declares the real names Id, Stacks, DefinitionProvider, IsLibraryItem) and its static (string) factory.</summary>
        public MethodInfo Factory
        {
            get
            {
                if (_factory != null) return _factory;
                var types = _game.Assembly.GetTypes();
                var item = ItemType(types);
                return _factory = types.SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    .Single(m => m.ReturnType == item && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(string) }));
            }
        }

        internal static Type ItemType(Type[] types)
            => types.Single(t => new[] { "Id", "Stacks", "DefinitionProvider", "IsLibraryItem" }.All(p => t.GetProperty(p, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly) != null));
    }
}
