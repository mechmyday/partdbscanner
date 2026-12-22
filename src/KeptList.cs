using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PartDbScanner
{
    /// <summary>
    /// The categories or storage locations of one server, kept in a file next to the program.
    /// Never holds stock or the API token. The file ends in a checksum: one that was cut off or
    /// damaged counts as missing, so it can be written in place.
    /// </summary>
    public sealed class KeptList
    {
        private const string Header = "PartDbScanner list 1";
        private const string End = "end ";

        public List<Choice> Choices;
        public DateTime Loaded; // UTC

        public bool Has(int id)
        {
            foreach (Choice c in Choices) if (c.Id == id) return true;
            return false;
        }

        /// <returns>null if there is no good file for this server</returns>
        public static KeptList Read(string server, string kind)
        {
            try
            {
                if (!File.Exists(Settings.ListFile(kind))) return null;
                string text;
                using (StreamReader r = new StreamReader(Settings.ListFile(kind), Encoding.UTF8)) text = r.ReadToEnd();
                int end = text.LastIndexOf('\n') + 1;
                if (text.Substring(end) != End + Checksum(text.Substring(0, end)))
                {
                    Log.Write("Damaged list file ignored: " + kind);
                    return null;
                }
                string[] lines = text.Substring(0, end).Split('\n');
                if (lines[0] != Header || lines[1] != server) return null;
                KeptList k = new KeptList();
                k.Loaded = new DateTime(long.Parse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture), DateTimeKind.Utc);
                k.Choices = new List<Choice>(lines.Length);
                for (int i = 3; i < lines.Length - 1; i++) // the last one is empty
                {
                    string[] f = lines[i].Split('\t');
                    Choice c = new Choice();
                    c.Id = int.Parse(f[0], NumberStyles.None, CultureInfo.InvariantCulture);
                    c.Iri = f[1];
                    c.Name = f[2];
                    k.Choices.Add(c);
                }
                return k;
            }
            catch (Exception ex)
            {
                Log.Error("list file " + kind, ex); // locked, or the card was removed
                return null;
            }
        }

        public void Write(string server, string kind)
        {
            StringBuilder b = new StringBuilder();
            b.Append(Header).Append('\n').Append(server).Append('\n');
            b.Append(Loaded.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (Choice c in Choices)
                b.Append(c.Id.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(OneLine(c.Iri)).Append('\t').Append(OneLine(c.Name)).Append('\n');
            string text = b.ToString();
            try
            {
                using (StreamWriter w = new StreamWriter(Settings.ListFile(kind), false, Encoding.UTF8)) w.Write(text + End + Checksum(text));
            }
            catch (Exception ex) { Log.Error("list file " + kind, ex); } // it is only loaded again next time
        }

        public static void Delete(string kind)
        {
            try { File.Delete(Settings.ListFile(kind)); }
            catch (Exception ex) { Log.Error("list file " + kind, ex); }
        }

        private static string OneLine(string s)
        {
            return s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        }

        /// <summary>FNV-1a. Finds damage; it is no protection against forgery.</summary>
        private static string Checksum(string s)
        {
            uint h = 2166136261;
            unchecked { foreach (char c in s) h = (h ^ c) * 16777619; }
            return h.ToString("x8", CultureInfo.InvariantCulture);
        }
    }
}