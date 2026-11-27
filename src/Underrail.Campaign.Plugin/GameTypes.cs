using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace Underrail.Campaign.Plugin
{
    /// <summary>
    /// Finds game types and methods without obfuscated names, which change with every game build: by serialization tag
    /// and by signature. Every lookup must match exactly one member, or the patch that needs it is not applied.
    /// </summary>
    internal sealed class GameTypes
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private readonly Dictionary<string, Type> _byTag = new Dictionary<string, Type>();

        public GameTypes(Assembly game)
        {
            Assembly = game;
            Type[] types;
            try { types = game.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
            Types = types;

            // The serialization tag attribute ([eiz("TAG")] in 1.3.1.2): the game's own attribute with one string argument
            // that is used on the most types (about 3,300).
            var counts = new Dictionary<Type, int>();
            var tags = new List<(Type type, Type attribute, string tag)>();
            foreach (var t in types)
            {
                IList<CustomAttributeData> attributes;
                try { attributes = t.GetCustomAttributesData(); }
                catch (Exception) { continue; }
                foreach (var a in attributes)
                {
                    if (a.AttributeType.Assembly != game || a.ConstructorArguments.Count != 1 || !(a.ConstructorArguments[0].Value is string s))
                        continue;
                    counts[a.AttributeType] = counts.TryGetValue(a.AttributeType, out int n) ? n + 1 : 1;
                    tags.Add((t, a.AttributeType, s));
                }
            }
            var tagAttribute = counts.OrderByDescending(kv => kv.Value).First().Key;
            foreach (var (type, attribute, tag) in tags)
                if (attribute == tagAttribute)
                    _byTag[tag] = type;

            Serializer = types.Single(t => t.GetMethod("DeserializeFromBinaryFileCompressed") != null);
            var binderType = types.Single(t => t.BaseType == typeof(SerializationBinder) && t.GetFields(All).Any(f => f.IsStatic && f.FieldType.IsInterface));
            BinderAccessor = binderType.GetMethods(All).Single(m => m.IsStatic && m.ReturnType == binderType && m.GetParameters().Length == 0);
        }

        public Assembly Assembly { get; }
        public IReadOnlyList<Type> Types { get; }

        /// <summary>The game's serializer class (real member names: DeserializeFromBinaryFileCompressed, ...).</summary>
        public Type Serializer { get; }

        /// <summary>Static accessor of the game's serialization binder; valid once the game has started.</summary>
        public MethodInfo BinderAccessor { get; }

        public Type Tag(string tag) => _byTag.TryGetValue(tag, out var t) ? t : throw new TypeLoadException($"No game type is tagged '{tag}'.");

        /// <summary>The single method in <paramref name="types"/> matching the predicate.</summary>
        public static MethodInfo Single(IEnumerable<Type> types, Func<MethodInfo, bool> predicate, string what)
        {
            var found = types.SelectMany(t => t.GetMethods(All)).Where(m => !m.IsAbstract && predicate(m)).ToList();
            if (found.Count != 1)
                throw new MissingMethodException($"{what}: expected one match, found {found.Count} ({string.Join(", ", found.Select(m => m.DeclaringType.Name + "." + m.Name))}).");
            return found[0];
        }

        public static bool Takes(MethodInfo m, params Type[] parameters)
            => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters);

        /// <summary>Reads a game data file with the game's serializer and binder (gzipped or not).</summary>
        public object Read(string path, Type rootType)
        {
            var head = new byte[26];
            using (var f = System.IO.File.OpenRead(path))
                f.Read(head, 0, head.Length);
            bool compressed = head[24] == 0x1f && head[25] == 0x8b;
            var method = Serializer.GetMethod(compressed ? "DeserializeFromBinaryFileCompressed" : "DeserializeFromBinaryFile").MakeGenericMethod(rootType);
            return method.Invoke(null, new object[] { path, BinderAccessor.Invoke(null, null), true });
        }
    }
}
