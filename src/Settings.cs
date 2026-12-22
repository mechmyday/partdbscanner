using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace PartDbScanner
{
    /// <summary>Server address and token, kept in settings.txt next to the program.</summary>
    public sealed class Settings
    {
        public string Url = "";
        public string Token = "";

        public bool Complete { get { return Url.Length > 0 && Token.Length > 0; } }

        public static string RootsFile { get { return Path.Combine(Folder, "roots.pem"); } }

        public static string LogFile { get { return Path.Combine(Folder, "log.txt"); } }
        public static string OldLogFile { get { return Path.Combine(Folder, "log-old.txt"); } }

        /// <param name="kind">as in the API, for example categories</param>
        public static string ListFile(string kind) { return Path.Combine(Folder, "list-" + kind + ".txt"); }

        private static string FilePath { get { return Path.Combine(Folder, "settings.txt"); } }

        private static string Folder
        {
            get
            {
                // On the device CodeBase is a plain path; on a PC it is a file:/// URL
                string exe = Assembly.GetExecutingAssembly().GetName().CodeBase;
                if (exe.StartsWith("file:///")) exe = exe.Substring(8).Replace('/', '\\');
                return Path.GetDirectoryName(exe);
            }
        }

        public const string SetupPrefix = "PARTDB-SETUP";

        /// <summary>
        /// Reads a setup code, "PARTDB-SETUP address token", as tools\SetupCode.exe makes them.
        /// One line, so that the scanner sends no Enter in the middle. Null if it is not one.
        /// </summary>
        public static Settings FromSetupCode(string text)
        {
            Match m = Regex.Match(text.Trim(), "^" + SetupPrefix + @" +(https?://\S+) +(\S+)$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            Settings s = new Settings();
            s.Url = m.Groups[1].Value;
            s.Token = m.Groups[2].Value;
            return s;
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            if (!File.Exists(FilePath)) return s;
            using (StreamReader r = new StreamReader(FilePath, Encoding.UTF8))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.StartsWith("url=")) s.Url = line.Substring(4).Trim();
                    if (line.StartsWith("token=")) s.Token = line.Substring(6).Trim();
                }
            }
            return s;
        }

        public void Save()
        {
            using (StreamWriter w = new StreamWriter(FilePath, false, Encoding.UTF8))
            {
                w.WriteLine("url=" + Url);
                w.WriteLine("token=" + Token);
            }
        }
    }
}
