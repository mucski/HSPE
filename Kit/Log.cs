using System;
using System.IO;

namespace HSPE.Kit
{
    // Writes to the shared log file Plugins/Logs/HSPlugins.debug.log, and only when
    // Plugins/Logs/enabled.txt exists. Create that file to turn logging on.
    // (Debug.Log from HSPE doesn't reach output_log.txt on this setup - use this.)
    internal static class Log
    {
        private const string PluginName = "HSPE";
        private const string LogDir = "Plugins/Logs";
        private const string LogPath = LogDir + "/HSPlugins.debug.log";
        private const string EnabledMarker = LogDir + "/enabled.txt";

        public static void Write(string message)
        {
            try
            {
                if (!File.Exists(EnabledMarker)) return;
                Directory.CreateDirectory(LogDir);
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  [" + PluginName + "]  " + message + Environment.NewLine);
            }
            catch { }
        }
    }
}
