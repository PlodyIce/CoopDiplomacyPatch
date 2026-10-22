using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BarterSystem.Barterables;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// What changes in Diplomacy. On a dedicated server: no map gauge, no peace that waits for an
    /// answer, and none of its daily decisions for a player's clan or kingdom. In a player's game
    /// during a Coop session: no war exhaustion, pacts, expansionism, cooldowns or civil wars of its
    /// own, since the server's are the ones that count. Anywhere else Diplomacy runs unchanged.
    /// </summary>
    internal static class DiplomacyPatches
    {
        private static readonly HashSet<string> SkippedLogged = new HashSet<string>();
        private static bool _gaugeLogged;
        private static bool _peaceLogged;
        private static bool _fiefSaleLogged;
        private static bool _pactLogged;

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

            foreach (var method in DiplomacyManagers.ServerOnly)
                Patch(harmony, method, prefix: nameof(SkipInPlayersGame));
            foreach (var method in DiplomacyManagers.ClanDecisions)
                Patch(harmony, method, prefix: nameof(NoDecisionsForPlayersClans));
            Patch(harmony, DiplomacyManagers.EnsureRuler, prefix: nameof(NoThroneRepairInPlayersGame));
            Patch(harmony, DiplomacyManagers.FindFiefBuyer, postfix: nameof(NoFiefSaleToPlayersOnServer));
            Patch(harmony, DiplomacyManagers.PactAcceptance, postfix: nameof(NoPactWithPlayersOnServer));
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
        // Likewise it would end civil wars, move clans and count expansionism on its own there.
        private static bool SkipInPlayersGame(MethodBase __originalMethod)
        {
            if (!CoopSession.IsClient) return true;
            var name = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            if (SkippedLogged.Add(name))
                Log.Info($"client: Diplomacy's {name} skipped, the server runs it");
            return false;
        }

        // Once a day Diplomacy decides for each clan whether its kingdom proposes a pact, whether it
        // joins or starts a rebel faction, whether it sells a fief for its corruption. That is the
        // server's to decide, and never for a player's clan: Diplomacy leaves the human player out,
        // but in Coop a player's hero counts as human only while it leads a party.
        private static bool NoDecisionsForPlayersClans(Clan clan, MethodBase __originalMethod)
        {
            if (CoopSession.IsClient) return SkipInPlayersGame(__originalMethod);
            return !(CoopSession.IsServer && CoopSession.IsPlayer(clan?.Leader));
        }

        // Diplomacy gives a kingdom without a living ruler a new one, checking every hour among other
        // times. In a player's game that would crown a clan there alone; the server does it.
        private static bool NoThroneRepairInPlayersGame(Kingdom kingdom, ref bool __result, MethodBase __originalMethod)
        {
            if (!CoopSession.IsClient) return true;
            __result = kingdom != null && !kingdom.IsEliminated && kingdom.Leader != null && kingdom.Leader.IsAlive;
            return SkipInPlayersGame(__originalMethod);
        }

        // Diplomacy's corruption sells a fief of a clan that holds too many to the clan of the same
        // kingdom offering the most gold, which pays at once; the human player never buys. On a
        // server a player's clan would, without being asked, so the fief stays unsold then.
        private static void NoFiefSaleToPlayersOnServer(ref FiefBarterable __result, ref Clan otherClan)
        {
            if (!CoopSession.IsServer || !CoopSession.IsPlayer(otherClan?.Leader)) return;
            if (!_fiefSaleLogged)
            {
                _fiefSaleLogged = true;
                Log.Info($"server: Diplomacy's corruption would have sold a fief to {otherClan.StringId}, a player's clan; it sells none to players");
            }
            __result = null;
            otherClan = null;
        }

        // Diplomacy asks the human player before the AI makes a pact with the player's kingdom. On a
        // server nobody can be asked, so a kingdom ruled by a player takes no pact from the AI.
        private static void NoPactWithPlayersOnServer(Kingdom otherKingdom, ref bool __result)
        {
            if (!__result || !CoopSession.IsServer || !CoopSession.IsPlayer(otherKingdom?.Leader)) return;
            if (!_pactLogged)
            {
                _pactLogged = true;
                Log.Info($"server: the AI considered a non-aggression pact with {otherKingdom.StringId}, ruled by a player; it makes none with players' kingdoms");
            }
            __result = false;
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
