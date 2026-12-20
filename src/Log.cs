using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace PartDbScanner
{
    /// <summary>
    /// Writes log.txt next to the program. Made to be shared: the API token is
    /// removed from every line. A failing log never disturbs the app.
    /// </summary>
    public static class Log
    {
        public const int MaxBytes = 256 * 1024;
        private static readonly object Sync = new object();
        private static string _token = "";

        /// <summary>Text that must never be written.</summary>
        public static string Token { set { lock (Sync) _token = value; } }

        public static void Start()
        {
            Write("---- start, version " + Assembly.GetExecutingAssembly().GetName().Version
                + ", " + Environment.OSVersion + ", .NET " + Environment.Version);
        }

        public static void Write(string text)
        {
            lock (Sync)
            {
                try
                {
                    FileInfo f = new FileInfo(Settings.LogFile);
                    if (f.Exists && f.Length > MaxBytes)
                    {
                        // Keep one older file, so the log stays small
                        File.Delete(Settings.OldLogFile);
                        File.Move(Settings.LogFile, Settings.OldLogFile);
                    }
                    // Opened and closed for each line, so nothing is lost in a crash
                    using (StreamWriter w = new StreamWriter(Settings.LogFile, true, Encoding.UTF8))
                        w.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + Clean(text));
                }
                catch (Exception) { } // card full, removed or write-protected
            }
        }

        public static void Error(string what, Exception ex)
        {
            // Windows Mobile often has no message texts, so add the numeric codes
            string code = "";
            SocketException socket = ex as SocketException;
            if (socket != null) code = " [socket error " + socket.ErrorCode + "]";
            WebException web = ex as WebException;
            if (web != null) code = " [" + web.Status + "]";
            Write("ERROR " + what + code + ": " + ex);
        }

        private static string Clean(string text)
        {
            if (_token.Length > 0) text = text.Replace(_token, "(token)");
            // Also one that was scanned into the wrong field
            text = Regex.Replace(text, "tcp_[A-Za-z0-9]+", "(token)");
            StringBuilder b = new StringBuilder();
            foreach (char c in text)
            {
                // Shows the separators in supplier labels
                if (c < ' ' && c != '\r' && c != '\n' && c != '\t') b.Append("<").Append(((int)c).ToString("X2")).Append(">");
                else b.Append(c);
            }
            return b.ToString();
        }

        /// <summary>The beginning of a long text.</summary>
        public static string Short(string s)
        {
            return s.Length <= 300 ? s : s.Substring(0, 300) + "... (" + s.Length + " characters)";
        }
    }
}
