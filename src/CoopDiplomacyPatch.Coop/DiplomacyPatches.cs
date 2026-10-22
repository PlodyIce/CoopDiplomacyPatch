using System;
using System.Collections;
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

        // Above zero while Diplomacy checks, once a day, which wars war exhaustion ends.
        private static int _exhaustionPeaceCheck;

        public static void Apply(Harmony harmony)
        {
            Patch(harmony, WarExhaustion.AddUIElements, prefix: nameof(LeaveOutMapGaugeOnServer));
            Patch(harmony, WarExhaustion.ApplyPeaceInternal, prefix: nameof(AcceptPeaceOnServer));
            Patch(harmony, WarExhaustion.ProcessWarExhaustion, prefix: nameof(BeginExhaustionPeaceCheck), finalizer: nameof(EndExhaustionPeaceCheck));

            foreach (var method in new[] { WarExhaustion.UpdateDaily, WarExhaustion.ProcessWarExhaustion, WarExhaustion.AddWarExhaustion, WarExhaustion.OnAfterSaveLoaded })
                Patch(harmony, method, prefix: nameof(SkipInPlayersGame));

            foreach (var method in new[] { WarExhaustion.AddWarExhaustion, WarExhaustion.RegisterWarExhaustion, WarExhaustion.ClearWarExhaustion, WarExhaustion.OnAfterSaveLoaded })
                Patch(harmony, method, postfix: nameof(NoteChangeOnServer));

            Patch(harmony, WarExhaustion.GetWarExhaustionBreakdown, postfix: nameof(ServerRowsInPlayersGame));
            Patch(harmony, WarExhaustion.WarReportConstructor, postfix: nameof(FetchEventsInPlayersGame));
            Patch(harmony, WarExhaustion.WarReportClosed, prefix: nameof(ForgetClosedWarReport));
        }

        private static void Patch(Harmony harmony, MethodBase original, string prefix = null, string postfix = null, string finalizer = null) =>
            harmony.Patch(original, prefix: Own(prefix), postfix: Own(postfix), finalizer: Own(finalizer));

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
        // kingdoms of players are kingdoms of the AI to the server in any case. A peace that
        // war exhaustion forced is then told to the players, who would have seen a dialog.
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
            if (_exhaustionPeaceCheck > 0)
                WarExhaustionSync.TellPeace(__args);
            return false;
        }

        private static void BeginExhaustionPeaceCheck()
        {
            if (Runtime.IsDedicatedServer) _exhaustionPeaceCheck++;
        }

        private static Exception EndExhaustionPeaceCheck(Exception __exception)
        {
            if (Runtime.IsDedicatedServer && _exhaustionPeaceCheck > 0) _exhaustionPeaceCheck--;
            return __exception;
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

        // The rows of the war report come from the server as well.
        private static void ServerRowsInPlayersGame(object __result, Kingdom kingdom1, Kingdom kingdom2)
        {
            if (CoopSession.IsClient && __result is IList report)
                WarExhaustion.ReplaceBreakdown(report, kingdom1, kingdom2);
        }

        // Diplomacy shows the single events behind a row of the war report as its tooltip. In a
        // player's game they come from the server, asked for when the report opens.
        private static void FetchEventsInPlayersGame(object __instance, Kingdom opposingKingdom)
        {
            if (CoopSession.IsClient) WarExhaustionSync.OnWarReportOpened(__instance, opposingKingdom);
        }

        private static void ForgetClosedWarReport(object __instance) => WarExhaustionSync.OnWarReportClosed(__instance);
    }
}
