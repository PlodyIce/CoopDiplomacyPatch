using System;

namespace CoopDiplomacyPatch
{
    internal static class Runtime
    {
        public static readonly string Version = typeof(Runtime).Assembly.GetName().Version.ToString(3);

        /// <summary>
        /// True in the process of a dedicated server, which has no map screen and
        /// nobody at it to answer a dialog. Known from the start, before any Coop session.
        /// </summary>
        public static readonly bool IsDedicatedServer = DetectDedicatedServer();

        public static string Role => IsDedicatedServer ? "server" : "client";

        private static bool DetectDedicatedServer()
        {
            var commandLine = Environment.CommandLine ?? string.Empty;
            if (commandLine.IndexOf("/dedicatedcustomserver", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            var baseDirectory = AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
            return baseDirectory.IndexOf("Win64_Shipping_Server", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
