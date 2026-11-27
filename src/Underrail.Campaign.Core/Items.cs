using System;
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
        /// <summary>For pickers: "SGS Credits — currency.sgs (currency\sgscredits)".</summary>
        public string Label => $"{Name} — {Code} ({Path})";
        public override string ToString() => Label;
    }

    /// <summary>
    /// The game's items (data\Rules\Items\**\*.item, tag I: I:C code, I:N name) and making one: the game's factory, a static
    /// (string library path) → item, builds an item from its definition (as the game's own "give items" jobs hold them).
    /// </summary>
    public sealed class Items
    {
        private static readonly Dictionary<string, List<ItemInfo>> Cache = new Dictionary<string, List<ItemInfo>>(StringComparer.OrdinalIgnoreCase);
        private readonly GameRuntime _game;
        private MethodInfo _factory;

        public Items(GameRuntime game) => _game = game;

        public string Folder => System.IO.Path.Combine(_game.DataDirectory, @"Rules\Items");

        /// <summary>Every item, by name (read once per game folder: about 1500 files).</summary>
        public List<ItemInfo> All()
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
            var item = Factory.Invoke(null, new object[] { path }) ?? throw new ArgumentException($"No item {path} (data\\Rules\\Items\\{path}.item).");
            item.SetProp("Stacks", Math.Max(1, stacks));
            return item;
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
