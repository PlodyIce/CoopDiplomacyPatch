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
        internal static Func<List<string>, string> StartCivilWar;
        internal static Func<List<string>, string> EndCivilWar;

        private const string NotStarted = "CoopDiplomacyPatch has not started; it needs Coop and Diplomacy.";

        [CommandLineFunctionality.CommandLineArgumentFunction("offer_peace", "coopdiplomacy")]
        private static string OfferPeaceCommand(List<string> strings) => OfferPeace?.Invoke(strings) ?? NotStarted;

        [CommandLineFunctionality.CommandLineArgumentFunction("start_civil_war", "coopdiplomacy")]
        private static string StartCivilWarCommand(List<string> strings) => StartCivilWar?.Invoke(strings) ?? NotStarted;

        [CommandLineFunctionality.CommandLineArgumentFunction("end_civil_war", "coopdiplomacy")]
        private static string EndCivilWarCommand(List<string> strings) => EndCivilWar?.Invoke(strings) ?? NotStarted;
    }
}
