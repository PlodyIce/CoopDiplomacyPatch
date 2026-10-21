using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// What changes in Diplomacy. On a dedicated server: no map gauge, and no peace that waits for
    /// an answer. In a player's game during a Coop session: no war exhaustion of its own, since the
    /// server's is the one that counts. Anywhere else Diplomacy runs unchanged.
    /// </summary>
    internal static class DiplomacyPatches
    {
        private static readonly HashSet<string> SkippedLogged = new HashSet<string>();
        private static bool _gaugeLogged;
        private static bool _peaceLogged;

        public static void Apply(Harmony harmony)
        {
            Patch(harmony, WarExhaustion.AddUIElements, prefix: nameof(LeaveOutMapGaugeOnServer));
            Patch(harmony, WarExhaustion.ApplyPeaceInternal, prefix: nameof(AcceptPeaceOnServer));

            foreach (var method in new[] { WarExhaustion.UpdateDaily, WarExhaustion.ProcessWarExhaustion, WarExhaustion.AddWarExhaustion, WarExhaustion.OnAfterSaveLoaded })
                Patch(harmony, method, prefix: nameof(SkipInPlayersGame));

            foreach (var method in new[] { WarExhaustion.AddWarExhaustion, WarExhaustion.RegisterWarExhaustion, WarExhaustion.ClearWarExhaustion, WarExhaustion.OnAfterSaveLoaded })
                Patch(harmony, method, postfix: nameof(NoteChangeOnServer));
        }

        private static void Patch(Harmony harmony, MethodBase original, string prefix = null, string postfix = null) =>
            harmony.Patch(original, prefix: Own(prefix), postfix: Own(postfix));

        private static HarmonyMethod Own(string name) =>
            name == null ? null : new HarmonyMethod(typeof(DiplomacyPatches).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));

        // Diplomacy adds its war exhaustion gauge to the map screen from a campaign tick, and stops
        // trying once that worked. A server has no map screen, so it failed on every tick there.
        private static bool LeaveOutMapGaugeOnServer(object __instance)
        {
            if (!Runtime.IsDedicatedServer) return true;
            CampaignEvents.TickEvent.ClearListeners(__instance);
            if (!_gaugeLogged)
            {
                _gaugeLogged = true;
                Log.Info("server: war exhaustion runs without its map gauge, a server has no map screen");
            }
            return false;
        }

        // Where Diplomacy would first ask the player, the server makes the peace straight away,
        // as between kingdoms of the AI: nobody can answer a dialog on a server. In Coop the
        // kingdoms of players are kingdoms of the AI to the server in any case.
        private static bool AcceptPeaceOnServer(object[] __args)
        {
            if (!Runtime.IsDedicatedServer) return true;
            if (!_peaceLogged)
            {
                _peaceLogged = true;
                Log.Info("server: peace from Diplomacy is made without asking, a server has nobody to ask");
            }
            try
            {
                WarExhaustion.AcceptPeace(__args);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
            return false;
        }

        // In a player's game, Diplomacy would count war exhaustion from what that game sees, which
        // in Coop is not every battle, and force a peace there that Coop refuses, every day again.
        private static bool SkipInPlayersGame(MethodBase __originalMethod)
        {
            if (!CoopSession.IsClient) return true;
            if (SkippedLogged.Add(__originalMethod.Name))
                Log.Info($"client: Diplomacy's {__originalMethod.Name} skipped, war exhaustion comes from the server");
            return false;
        }

        private static void NoteChangeOnServer()
        {
            if (CoopSession.IsServer) WarExhaustionSync.MarkChanged();
        }
    }
}
