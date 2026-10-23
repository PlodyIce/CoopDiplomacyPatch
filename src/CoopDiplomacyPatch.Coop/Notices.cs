using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// In a player's game, the patch's windows wait for a calm moment: not during a fight, which the
    /// player could not leave to read them, nor behind a loading screen or another window.
    /// </summary>
    internal static class Notices
    {
        private static readonly Queue<(string What, Action Show)> Pending = new Queue<(string, Action)>();

        public static void OnSessionEnded() => Pending.Clear();

        /// <summary>What a window waits for, or null if it can open now.</summary>
        public static string WaitsFor()
        {
            if (!WarExhaustionSync.MapSeen) return "the campaign map is up";
            if (InFight()) return "the player is out of the fight";
            if (TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive) return "the loading screen is gone";
            if (InformationManager.IsAnyInquiryActive()) return "the window on screen is closed";
            return null;
        }

        /// <summary>Opens a window as soon as the moment is calm, after those asked for earlier.</summary>
        public static void Show(string what, Action show)
        {
            Pending.Enqueue((what, show));
            Tick();
            if (Pending.Count > 0) Log.Info($"client: {what}, held until {WaitsFor() ?? "the next frame"}");
        }

        /// <summary>Opens the next window waiting, if the moment is calm.</summary>
        public static void Tick()
        {
            if (Pending.Count == 0 || WaitsFor() != null) return;
            Pending.Dequeue().Show();
        }

        // A battle or a siege, a hideout, a tournament or a duel.
        private static bool InFight()
        {
            switch (TaleWorlds.MountAndBlade.Mission.Current?.Mode)
            {
                case MissionMode.Battle:
                case MissionMode.Deployment:
                case MissionMode.Stealth:
                case MissionMode.Tournament:
                case MissionMode.Duel:
                    return true;
                default:
                    return false;
            }
        }
    }
}
