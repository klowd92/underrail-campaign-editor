using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// The game's character bodies: the names a character definition and a creature aspect use (CEA:M: "scavle3", "rb", "mt",
    /// "rathound") and the sprite complex each one is drawn with (Creatures\scavle3, Creatures\pl_rb, Creatures\pl_mt...).
    /// Most bodies are drawn by the complex of the same name; people in armor use the player's layered sprites (pl_*), animals
    /// and machines other names. The game keeps this in a static table filled in code (no data file): a static
    /// Dictionary&lt;string, T&gt; whose T holds per-state animation speeds (Dictionary&lt;CharacterState, float?&gt;); T's sprite
    /// complex field is the string field equal to the key for most bodies.
    /// </summary>
    public sealed class CharacterBodies
    {
        private readonly Dictionary<string, string> _complex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public CharacterBodies(GameRuntime game)
        {
            var state = game.Types.Single(t => t.Name == "CharacterState" && t.IsEnum);
            var speeds = typeof(Dictionary<,>).MakeGenericType(state, typeof(float?));
            bool IsBody(Type t) => t.IsClass && t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(f => f.FieldType == speeds);
            var table = game.Types
                .SelectMany(t => t.IsGenericTypeDefinition ? Enumerable.Empty<FieldInfo>() : t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                    && f.FieldType.GetGenericArguments()[0] == typeof(string) && IsBody(f.FieldType.GetGenericArguments()[1]))
                .ToList();
            if (table.Count != 1) throw new MissingMemberException($"the game's body table: {table.Count} static Dictionary<string, (body)> fields, expected 1");
            var entries = new List<DictionaryEntry>();
            var walk = ((IDictionary)table[0].GetValue(null)).GetEnumerator();   // IDictionaryEnumerator: DictionaryEntry items
            while (walk.MoveNext()) if (walk.Value != null) entries.Add(walk.Entry);
            if (entries.Count == 0) throw new MissingMemberException("the game's body table is empty");
            var name = table[0].FieldType.GetGenericArguments()[1].GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => f.FieldType == typeof(string))
                .OrderByDescending(f => entries.Count(e => string.Equals((string)f.GetValue(e.Value), (string)e.Key, StringComparison.OrdinalIgnoreCase)))
                .First();
            foreach (var e in entries)
            {
                var complex = (string)name.GetValue(e.Value);
                _complex[(string)e.Key] = string.IsNullOrEmpty(complex) ? (string)e.Key : complex;
            }
        }

        /// <summary>Every body name the game knows, sorted.</summary>
        public List<string> Names => _complex.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        public bool Contains(string body) => body != null && _complex.ContainsKey(body);

        /// <summary>The sprite complex a body is drawn with (below Creatures\); the name itself for a body the table doesn't hold.</summary>
        public string SpriteComplex(string body) => body != null && _complex.TryGetValue(body, out var c) ? c : body;
    }
}
