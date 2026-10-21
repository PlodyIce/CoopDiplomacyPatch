using System;
using System.IO;

namespace CoopDiplomacyPatch
{
    /// <summary>
    /// Writes to Documents\Mount and Blade II Bannerlord\Configs\ModLogs\CoopDiplomacyPatch-&lt;role&gt;.log,
    /// beside the logs of Diplomacy and ButterLib. The previous run's log is kept as .previous.log.
    /// On a dedicated server, everything but <see cref="Detail"/> also goes to the console, and
    /// with it to the server's log.
    /// </summary>
    internal static class Log
    {
        private static readonly object Gate = new object();
        private static string _path;
        private static bool _resolved;

        public static void Info(string message) => Write("INF", message, console: true);

        public static void Warn(string message) => Write("WRN", message, console: true);

        public static void Error(string message) => Write("ERR", message, console: true);

        /// <summary>Only to the file: what happens too often for the server's log.</summary>
        public static void Detail(string message) => Write("DBG", message, console: false);

        private static void Write(string level, string message, bool console)
        {
            if (console && Runtime.IsDedicatedServer)
            {
                try { Console.WriteLine("[CoopDiplomacyPatch] " + message); }
                catch { /* a closed console must not break the game */ }
            }
            lock (Gate)
            {
                try
                {
                    var path = ResolvePath();
                    if (path != null)
                        File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
                }
                catch { /* neither must a log file that cannot be written */ }
            }
        }

        private static string ResolvePath()
        {
            if (_resolved) return _path;
            _resolved = true;
            try
            {
                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                var directory = Path.Combine(documents, "Mount and Blade II Bannerlord", "Configs", "ModLogs");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, $"CoopDiplomacyPatch-{Runtime.Role}.log");
                if (File.Exists(path))
                {
                    File.Copy(path, Path.Combine(directory, $"CoopDiplomacyPatch-{Runtime.Role}.previous.log"), overwrite: true);
                    File.Delete(path);
                }
                _path = path;
            }
            catch
            {
                _path = null;
            }
            return _path;
        }
    }
}
