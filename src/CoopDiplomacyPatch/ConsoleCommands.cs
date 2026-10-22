using System;
using System.Collections.Generic;
using TaleWorlds.Library;

namespace CoopDiplomacyPatch
{
    /// <summary>
    /// The patch's commands on a server's console. The game collects them from the submodule's
    /// library when it starts, before the part that works with Coop and Diplomacy is loaded; that
    /// part supplies what they do once it has started.
    /// </summary>
    internal static class ConsoleCommands
    {
        internal static Func<List<string>, string> OfferPeace;

        [CommandLineFunctionality.CommandLineArgumentFunction("offer_peace", "coopdiplomacy")]
        private static string OfferPeaceCommand(List<string> strings) =>
            OfferPeace?.Invoke(strings) ?? "CoopDiplomacyPatch has not started; it needs Coop and Diplomacy.";
    }
}
