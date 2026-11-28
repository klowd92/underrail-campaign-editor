using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Underrail.Campaign.Core
{
    /// <summary>
    /// Gives copied content new ids. A zone made from an existing one would otherwise share the original's zone, area,
    /// entity and character ids (Guids), which the game may key state on.
    /// </summary>
    public static class Ids
    {
        /// <summary>Every Guid reachable from the roots through instance fields (the objects' full state).</summary>
        public static HashSet<Guid> Collect(params object[] roots)
        {
            var found = new HashSet<Guid>();
            var visited = new HashSet<object>(ReferenceComparer.Instance);
            var stack = new Stack<object>(roots);
            while (stack.Count > 0)
            {
                var obj = stack.Pop();
                if (obj == null)
                    continue;
                if (obj is Guid g)
                {
                    if (g != Guid.Empty) found.Add(g);
                    continue;
                }
                var type = obj.GetType();
                if (type.IsPrimitive || type.IsEnum || obj is string || obj is decimal || obj is DateTime || obj is TimeSpan
                    || obj is MemberInfo || obj is Delegate || obj is Assembly || obj is Module || obj is IntPtr || obj is Pointer)
                    continue;
                if (!type.IsValueType && !visited.Add(obj))
                    continue;
                if (obj is Array array)
                {
                    if (!type.GetElementType().IsPrimitive)
                        foreach (var item in array)
                            stack.Push(item);
                    continue;
                }
                for (var t = type; t != null; t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!f.FieldType.IsPointer)
                            stack.Push(f.GetValue(obj));
            }
            return found;
        }

        /// <summary>Every object reachable from the roots through instance fields (not strings, primitives or enums).</summary>
        public static IEnumerable<object> Reachable(params object[] roots)
        {
            var visited = new HashSet<object>(ReferenceComparer.Instance);
            var stack = new Stack<object>(roots);
            while (stack.Count > 0)
            {
                var obj = stack.Pop();
                if (obj == null) continue;
                var type = obj.GetType();
                if (type.IsPrimitive || type.IsEnum || obj is string || obj is decimal || obj is DateTime || obj is TimeSpan || obj is Guid
                    || obj is MemberInfo || obj is Delegate || obj is Assembly || obj is Module || obj is IntPtr || obj is Pointer)
                    continue;
                if (!type.IsValueType && !visited.Add(obj)) continue;
                yield return obj;
                if (obj is Array array)
                {
                    if (!type.GetElementType().IsPrimitive)
                        foreach (var item in array) stack.Push(item);
                    continue;
                }
                for (var t = type; t != null; t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (!f.FieldType.IsPointer) stack.Push(f.GetValue(obj));
            }
        }

        /// <summary>A fresh Guid for each id.</summary>
        public static Dictionary<Guid, Guid> NewIds(IEnumerable<Guid> ids)
        {
            var map = new Dictionary<Guid, Guid>();
            foreach (var id in ids)
                map[id] = Guid.NewGuid();
            return map;
        }

        /// <summary>
        /// Replaces ids inside a data file written by the game's serializer. BinaryFormatter stores a Guid as its fields
        /// _a.._k in order, which is exactly Guid.ToByteArray(), so every stored Guid is its 16 bytes in a row.
        /// Returns the number of replacements.
        /// </summary>
        public static int RemapFile(string path, IReadOnlyDictionary<Guid, Guid> map)
        {
            const int header = 24;
            var bytes = File.ReadAllBytes(path);
            bool compressed = bytes.Length > header + 1 && bytes[header] == 0x1f && bytes[header + 1] == 0x8b;
            var body = compressed ? Gunzip(bytes, header) : Slice(bytes, header);

            int count = 0;
            var probe = new byte[16];
            for (int i = 0; i + 16 <= body.Length; i++)
            {
                Buffer.BlockCopy(body, i, probe, 0, 16);
                if (map.TryGetValue(new Guid(probe), out var replacement))
                {
                    Buffer.BlockCopy(replacement.ToByteArray(), 0, body, i, 16);
                    count++;
                    i += 15;
                }
            }

            using (var output = new MemoryStream())
            {
                output.Write(bytes, 0, header);
                if (compressed)
                    using (var gz = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
                        gz.Write(body, 0, body.Length);
                else
                    output.Write(body, 0, body.Length);
                File.WriteAllBytes(path, output.ToArray());
            }
            return count;
        }

        private static byte[] Gunzip(byte[] bytes, int offset)
        {
            using (var input = new MemoryStream(bytes, offset, bytes.Length - offset))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                return output.ToArray();
            }
        }

        private static byte[] Slice(byte[] bytes, int offset)
        {
            var result = new byte[bytes.Length - offset];
            Buffer.BlockCopy(bytes, offset, result, 0, result.Length);
            return result;
        }

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
