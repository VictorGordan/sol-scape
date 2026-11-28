using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SolScape.Core
{
    /// <summary>Tiny JSON helper on top of the built-in DataContractJsonSerializer (no extra DLLs).</summary>
    public static class Json
    {
        public static T Parse<T>(byte[] bytes) where T : class
        {
            // Editors like Notepad may save a UTF-8 byte-order mark, which the JSON reader rejects.
            int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using (var ms = new MemoryStream(bytes, skip, bytes.Length - skip))
                return new DataContractJsonSerializer(typeof(T)).ReadObject(ms) as T;
        }

        public static T TryRead<T>(string path) where T : class
        {
            try { return File.Exists(path) ? Parse<T>(File.ReadAllBytes(path)) : null; }
            catch (Exception) { return null; }
        }

        public static byte[] ToBytes<T>(T value)
        {
            using (var ms = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(writer, value);
                    writer.Flush();
                }
                return ms.ToArray();
            }
        }

        /// <summary>A deep copy made by a JSON round trip.</summary>
        public static T Clone<T>(T value) where T : class => Parse<T>(ToBytes(value));

        /// <summary>Writes indented JSON atomically (temp file + replace) so a crash never leaves a half-written file.</summary>
        public static void Write<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, ToBytes(value));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        /// <summary>
        /// Copies the top-level keys of the JSON object in <paramref name="fromPath"/> that the one in
        /// <paramref name="targetPath"/> doesn't have; keys it already has are left alone. Works on any JSON object,
        /// so it keeps keys this version doesn't know either. Returns the number of keys added.
        /// </summary>
        public static int FillMissingKeys(string targetPath, string fromPath)
        {
            var target = ReadTree(targetPath);
            var from = ReadTree(fromPath);
            if (!IsObject(target) || !IsObject(from)) return 0;

            var have = new HashSet<string>(target.Root.Elements().Select(KeyOf), StringComparer.Ordinal);
            int added = 0;
            foreach (var e in from.Root.Elements())
            {
                if (have.Contains(KeyOf(e))) continue;
                target.Root.Add(new XElement(e));
                added++;
            }
            if (added == 0) return 0;
            // JSON nulls read back as elements holding "", which the JSON writer refuses: make them truly empty.
            foreach (var n in target.Root.Descendants().Where(e => (string)e.Attribute("type") == "null").ToList())
                n.ReplaceWith(new XElement(n.Name, n.Attributes()));

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
            string tmp = targetPath + ".tmp";
            using (var fs = File.Create(tmp))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), false, true, "  "))
            {
                target.Root.WriteTo(writer);
                writer.Flush();
            }
            File.Replace(tmp, targetPath, null);
            return added;
        }

        /// <summary>JSON as the XML tree of <see cref="JsonReaderWriterFactory"/>; null when missing or unreadable.</summary>
        private static XDocument ReadTree(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var bytes = File.ReadAllBytes(path);
                int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(bytes, skip, bytes.Length - skip, XmlDictionaryReaderQuotas.Max))
                    return XDocument.Load(reader);
            }
            catch (Exception) { return null; }
        }

        private static bool IsObject(XDocument d) => (string)d?.Root?.Attribute("type") == "object";

        /// <summary>The JSON key of an element (keys that aren't valid XML names are stored as &lt;item item="key"&gt;).</summary>
        private static string KeyOf(XElement e) => (string)e.Attribute("item") ?? e.Name.LocalName;
    }
}
