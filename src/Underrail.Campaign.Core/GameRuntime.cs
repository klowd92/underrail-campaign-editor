using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// The game (underrail.exe) loaded as a library: its type resolver, serializer and data model version.
    /// Files are read and written by the game's own serializer, so they are exactly what the game would write.
    /// Adapted from the save editor's GameRuntime (github.com/klowd92/underrail-save-editor).
    /// </summary>
    public sealed class GameRuntime
    {
        public const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private static readonly object Gate = new object();
        private static GameRuntime _current;

        private readonly Type _serializer;
        private readonly FieldInfo _versionField;
        private readonly Dictionary<string, Type> _tagCache = new Dictionary<string, Type>();

        private GameRuntime(string gameDirectory)
        {
            GameDirectory = gameDirectory;
            // underrail.exe, or the original kept as underrail.exe.backup when UnderRailWorks (or UnderRailFixes 1.x) is installed.
            var exe = GameLocator.GameExe(gameDirectory)
                ?? throw new FileNotFoundException("The original underrail.exe was not found in the game directory (nor underrail.exe.backup, where UnderRailWorks keeps it).", Path.Combine(gameDirectory, "underrail.exe"));
            GameExe = exe;

            // The game resolves its own DLLs (SFML, Galaxy, ...) relative to its folder.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveFromGameDirectory;
            Directory.SetCurrentDirectory(gameDirectory);

            Assembly = Assembly.LoadFrom(exe);
            Type[] types;
            try { types = Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
            Types = types;

            Binder = BootstrapTypeResolver();

            // Data model version = major * 10^10 + minor. The class holding it is the static class with the 10^10 multiplier;
            // its public long is the version the game writes into every file it saves.
            var versionType = Types.Single(t => t.IsAbstract && t.IsSealed && t.GetFields(All).Any(f =>
                f.IsStatic && !f.IsPublic && !f.IsLiteral && f.FieldType == typeof(long) && (long)f.GetValue(null) == 10000000000L));
            _versionField = versionType.GetFields(All).Single(f => f.IsStatic && f.IsPublic && f.FieldType == typeof(long));
            if (DataModelVersion % 10000000000L == 0)
                throw new InvalidOperationException("The game's data model version was not initialized; refusing to write files the game would misread.");

            _serializer = Types.Single(t => t.GetMethod("DeserializeFromBinaryFileCompressed") != null);
        }

        /// <summary>Loads the game assembly once per process.</summary>
        public static GameRuntime Load(string gameDirectory)
        {
            lock (Gate)
            {
                gameDirectory = Path.GetFullPath(gameDirectory);
                if (_current == null)
                    _current = new GameRuntime(gameDirectory);
                else if (!string.Equals(_current.GameDirectory, gameDirectory, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The game is already loaded from '{_current.GameDirectory}'.");
                return _current;
            }
        }

        /// <summary>The game folder from UNDERRAIL_DIR, else the GOG and Steam default locations.</summary>
        /// <summary>The game folder (see <see cref="GameLocator"/>: UNDERRAIL_DIR, then Steam, then GOG).</summary>
        public static string LocateGame()
            => GameLocator.Find() ?? throw new DirectoryNotFoundException(
                "Underrail was not found in the usual places (Steam libraries, GOG Galaxy, GOG installer). Set the environment variable UNDERRAIL_DIR to the game folder (the one with underrail.exe).");

        public string GameDirectory { get; }
        /// <summary>The file the game's code was loaded from: underrail.exe, or underrail.exe.backup (UnderRailWorks installed).</summary>
        public string GameExe { get; }
        public string DataDirectory => Path.Combine(GameDirectory, "data");
        public Assembly Assembly { get; }
        public IReadOnlyList<Type> Types { get; }
        public SerializationBinder Binder { get; }
        public long DataModelVersion => (long)_versionField.GetValue(null);

        /// <summary>Resolves a serialization tag ("Z", "ZL", "DM", ...) to the game type, through the game's own binder.</summary>
        public Type TypeForTag(string tag)
        {
            lock (_tagCache)
            {
                if (!_tagCache.TryGetValue(tag, out var type))
                {
                    type = Binder.BindToType("X", tag) ?? throw new TypeLoadException($"The game has no type tagged '{tag}'.");
                    _tagCache[tag] = type;
                }
                return type;
            }
        }

        /// <summary>Reads a data file with the game's serializer. Gzipped files are detected from the header.</summary>
        public object Read(string path, string rootTag)
        {
            var method = _serializer.GetMethod(IsCompressed(path) ? "DeserializeFromBinaryFileCompressed" : "DeserializeFromBinaryFile")
                .MakeGenericMethod(TypeForTag(rootTag));
            return Invoke(method, null, path, Binder, true);
        }

        /// <summary>Writes a data file with the game's serializer and the current data model version.</summary>
        public void Write(string path, string rootTag, object graph, bool compressed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var method = _serializer.GetMethod(compressed ? "SerializeToBinaryFileCompressed" : "SerializeToBinaryFile")
                .MakeGenericMethod(TypeForTag(rootTag));
            Invoke(method, null, path, graph, Binder, DataModelVersion, true);
        }

        /// <summary>Data files are a 24-byte header followed by the stream, gzipped when it starts with 1f 8b.</summary>
        public static bool IsCompressed(string path)
        {
            var head = new byte[26];
            using (var f = File.OpenRead(path))
                if (f.Read(head, 0, head.Length) < head.Length)
                    return false;
            return head[24] == 0x1f && head[25] == 0x8b;
        }

        /// <summary>Deep copy with the game's serializer, as the game itself clones entities.</summary>
        public object Clone(object graph, string rootTag)
        {
            var method = _serializer.GetMethod("Clone").MakeGenericMethod(TypeForTag(rootTag));
            return Invoke(method, null, graph);
        }

        public static object Invoke(MethodBase method, object target, params object[] args)
        {
            try { return method.Invoke(target, args); }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private Assembly ResolveFromGameDirectory(object sender, ResolveEventArgs e)
        {
            var name = new AssemblyName(e.Name).Name;
            // The game itself (asked for by name, e.g. by type names in data): the copy already loaded. Its file may be
            // underrail.exe.backup, and underrail.exe may be UnderRailWorks' native launcher.
            if (Assembly != null && string.Equals(name, Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
                return Assembly;
            foreach (var ext in new[] { ".dll", ".exe" })
            {
                var path = Path.Combine(GameDirectory, name + ext);
                if (File.Exists(path))
                    return Assembly.LoadFrom(path);
            }
            return null;
        }

        /// <summary>
        /// Mirrors what the game does at startup before it touches any data file: create its assembly resolver,
        /// build the tag-to-type map (this also sets the current data model version) and hand it to the binder.
        /// </summary>
        private SerializationBinder BootstrapTypeResolver()
        {
            var binderType = Types.Single(t => t.BaseType == typeof(SerializationBinder) && t.GetFields(All).Any(f => f.IsStatic && f.FieldType.IsInterface));
            var resolverField = binderType.GetFields(All).Single(f => f.IsStatic && f.FieldType.IsInterface);
            var resolverType = Types.First(t => resolverField.FieldType.IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null);
            var root = resolverType;
            while (root.BaseType != typeof(object))
                root = root.BaseType;

            var resolver = Activator.CreateInstance(resolverType);
            var methods = root.GetMethods(All).Where(m => m.IsPublic && m.ReturnType == typeof(void)).ToList();
            foreach (var setter in methods.Where(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(bool)))
                Invoke(setter, resolver, true);
            Invoke(methods.First(m => m.IsVirtual && m.GetParameters().Length == 0), resolver);
            Invoke(methods.Single(m => !m.IsVirtual && m.GetParameters().Length == 0), resolver); // builds the type map
            resolverField.SetValue(null, resolver);

            var registerService = Types.Select(t => t.GetMethod("RegisterService", BindingFlags.Public | BindingFlags.Static))
                .Single(m => m != null && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            Invoke(registerService.MakeGenericMethod(resolverField.FieldType), null, resolver);

            // The game window registers itself as the "host" service; code that loads definitions only needs the content root.
            var hostService = Types.Single(t => t.IsInterface && t.GetMethod("get_TargetElapsedTime") != null);
            Invoke(registerService.MakeGenericMethod(hostService), null, new HostServiceStub(hostService, DataDirectory).GetTransparentProxy());

            var accessor = binderType.GetMethods(All).Single(m => m.IsStatic && m.ReturnType == binderType && m.GetParameters().Length == 0);
            return (SerializationBinder)accessor.Invoke(null, null);
        }
    }
}
