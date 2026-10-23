using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using CoopDiplomacyPatch.Messages;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.BarterSystem.Barterables;
using TaleWorlds.Localization;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// What changes in Diplomacy. On a dedicated server: no map gauge, no peace that waits for an
    /// answer, none of its daily decisions for a player's clan or kingdom, and the steps of civil wars
    /// told to the players. In a player's game during a Coop session: no war exhaustion, pacts,
    /// expansionism, cooldowns or civil wars of its own, since the server's are the ones that count,
    /// and a faction screen that only shows them. Anywhere else Diplomacy runs unchanged.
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
            Patch(harmony, DiplomacyManagers.PactAcceptance, postfix: nameof(PactsWithPlayersAskTheRuler));
            foreach (var method in new[] { DiplomacyOffers.PactCosts, DiplomacyOffers.PactMade })
                Patch(harmony, method, prefix: nameof(OfferPactToPlayersOnServer));

            Patch(harmony, RulerActions.PeaceButton, prefix: nameof(MakePeaceThroughServer));
            Patch(harmony, RulerActions.WarOrAllianceButton, prefix: nameof(DeclareWarOrEndAllianceThroughServer));
            Patch(harmony, RulerActions.PactButton, prefix: nameof(FormPactThroughServer));
            Patch(harmony, RulerActions.ReturnFiefButton, prefix: nameof(ReturnFiefThroughServer));
            Patch(harmony, RulerActions.GrantFiefButton, prefix: nameof(GrantFiefThroughServer));
            Patch(harmony, RulerActions.DonateGoldButton, prefix: nameof(DonateGoldThroughServer));
            Patch(harmony, RulerActions.MessengerButton, prefix: nameof(NoMessengerInPlayersGame));
            Patch(harmony, RulerActions.MessengerAvailability, postfix: nameof(NoMessengerAvailableInPlayersGame));
            Patch(harmony, RulerActions.DiplomacyPanelOpened, postfix: nameof(RememberDiplomacyPanel));
            Patch(harmony, RulerActions.DiplomacyPanelClosed, prefix: nameof(ForgetDiplomacyPanel));

            Patch(harmony, RebelFactions.FactionFormed, postfix: nameof(TellFactionFormed));
            Patch(harmony, RebelFactions.RebellionStarted, postfix: nameof(TellRebellion));
            Patch(harmony, RebelFactions.RebellionFailed, postfix: nameof(TellRebellionCrushed));
            Patch(harmony, RebelFactions.RebellionWon, prefix: nameof(RememberRuler), postfix: nameof(TellRebellionWon));
            Patch(harmony, RebelFactions.DemandMet, postfix: nameof(TellFactionDisbanded));
            Patch(harmony, RebelFactions.ScreenOpened, postfix: nameof(TellFactionScreenIsReadOnly));
            Patch(harmony, RebelFactions.ScreenRefreshed, postfix: nameof(NoFactionToCreateInPlayersGame));
            Patch(harmony, RebelFactions.FactionRefreshed, postfix: nameof(NoFactionButtonsInPlayersGame));
            foreach (var method in RebelFactions.PlayerActions)
                Patch(harmony, method, prefix: nameof(NoFactionActionInPlayersGame));
            Patch(harmony, RebelFactions.RecruitmentOffered, postfix: nameof(NoRecruitmentInPlayersGame));
            Patch(harmony, RebelFactions.ThroneAbdicated, prefix: nameof(SkipInPlayersGame));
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

        // Diplomacy shows the human player a dialog about a peace: a notice when war exhaustion forces
        // it on the player's kingdom, a proposal the player may decline when another kingdom offers
        // it. Nobody can answer a dialog on a server. A peace offered to a kingdom ruled by a player is
        // put to its ruler in the ruler's game; any other is made straight away, and a peace that war
        // exhaustion forced is told to the players, who would have seen a dialog.
        private static bool AcceptPeaceOnServer(object[] __args)
        {
            if (!Runtime.IsDedicatedServer) return true;
            if (!_peaceLogged)
            {
                _peaceLogged = true;
                Log.Info("server: peace from Diplomacy is made without a dialog, except where a player rules the kingdom it is offered to");
            }
            var making = WarExhaustion.PeaceArgument(__args, "kingdomMakingPeace") as Kingdom;
            var other = WarExhaustion.PeaceArgument(__args, "otherKingdom") as Kingdom;
            var forced = CoopSession.IsPlayer(making?.Leader) && WarExhaustion.PeaceArgument(__args, "skipPlayerPrompts") is false;
            if (!forced && CoopSession.IsServer && CoopSession.IsPlayer(other?.Leader))
            {
                DiplomacyOffers.OfferPeace(__args);
                return false;
            }
            // A civil war's end is told by its own notice, and the peace ends the rebel faction.
            var civilWar = RebelFactions.IsCivilWar(making, other);
            try
            {
                WarExhaustion.AcceptPeace(__args);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
            if (_exhaustionPeaceCheck > 0 && !civilWar)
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

        // Diplomacy asks the human player before a pact with the player's kingdom, rather than judging
        // whether that kingdom would want it. On a server its ruler is asked, while online; a kingdom
        // whose ruler is not takes no pact.
        private static void PactsWithPlayersAskTheRuler(Kingdom otherKingdom, ref bool __result, ref TextObject textObject)
        {
            if (!CoopSession.IsServer || !CoopSession.IsPlayer(otherKingdom?.Leader)) return;
            if (CoopSession.TryGetPeer(otherKingdom.Leader, out _))
            {
                __result = true;
                textObject = null;
                return;
            }
            if (!_pactLogged)
            {
                _pactLogged = true;
                Log.Info($"server: a non-aggression pact with {otherKingdom.StringId} was considered while its ruler, a player, is not online; it takes none then");
            }
            __result = false;
            textObject = new TextObject(DiplomacyOffers.RulerAway(otherKingdom));
        }

        // Diplomacy's AI makes a pact with the human player's kingdom only once the player has accepted
        // it. On a server the pact with a kingdom ruled by a player is offered to its ruler, without
        // its costs yet, and made when the ruler accepts.
        private static bool OfferPactToPlayersOnServer(Kingdom proposingKingdom, Kingdom otherKingdom, MethodBase __originalMethod)
        {
            if (!CoopSession.IsServer || DiplomacyOffers.MakingAcceptedPact || !CoopSession.IsPlayer(otherKingdom?.Leader)) return true;
            if (__originalMethod.Name == DiplomacyOffers.PactMade.Name) DiplomacyOffers.OfferPact(proposingKingdom, otherKingdom);
            return false;
        }

        // Diplomacy's buttons act in the player's game, where Coop refuses the change or keeps it to that
        // game alone. In a Coop session they ask the server, which acts for everyone.
        private static bool MakePeaceThroughServer(object __instance)
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.AskForPeace(__instance);
            return false;
        }

        private static bool DeclareWarOrEndAllianceThroughServer(object __instance)
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.AskForWarOrAllianceEnd(__instance);
            return false;
        }

        private static bool FormPactThroughServer(object __instance)
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.AskForPact(__instance);
            return false;
        }

        private static bool ReturnFiefThroughServer(object __instance)
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.AskToReturnFief(__instance);
            return false;
        }

        private static bool GrantFiefThroughServer(object __instance)
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.AskToGrantFief(__instance);
            return false;
        }

        private static bool DonateGoldThroughServer(object __instance)
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.AskToDonateGold(__instance);
            return false;
        }

        // A messenger travels to a hero and opens a conversation there, which in Coop the player's game
        // cannot hold with a hero the server runs.
        private static bool NoMessengerInPlayersGame()
        {
            if (!CoopSession.IsClient) return true;
            RulerActions.TellNoMessengers();
            return false;
        }

        private static void NoMessengerAvailableInPlayersGame(object __instance)
        {
            if (CoopSession.IsClient) RulerActions.TurnOffMessenger(__instance);
        }

        // The diplomacy panel, refreshed when the server's answer or pacts arrive.
        private static void RememberDiplomacyPanel(object __instance) => RulerActions.OnDiplomacyPanelOpened(__instance);

        private static void ForgetDiplomacyPanel(object __instance) => RulerActions.OnDiplomacyPanelClosed(__instance);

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

        // Diplomacy tells the human player of each step of a civil war in a dialog, which on a server
        // nobody sees. The server tells the players instead.
        private static void TellFactionFormed(object rebelFaction) => CivilWarNotices.Tell(CivilWarNoticeKind.FactionFormed, rebelFaction);

        private static void TellRebellion(object rebelFaction)
        {
            // Diplomacy starts none for a faction whose sponsor is gone.
            if (RebelFactions.RebelKingdom(rebelFaction) != null) CivilWarNotices.Tell(CivilWarNoticeKind.Rebellion, rebelFaction);
        }

        private static void TellRebellionCrushed(object __instance) => CivilWarNotices.Tell(CivilWarNoticeKind.Crushed, __instance);

        // An abdication that wins has the kingdom choose a new ruler, at once where no player votes.
        private static void RememberRuler(object __instance, out Hero __state) => __state = RebelFactions.Parent(__instance)?.Leader;

        private static void TellRebellionWon(object __instance, Hero __state) =>
            CivilWarNotices.Tell(RebelFactions.IsAbdication(__instance) ? CivilWarNoticeKind.Abdicated : CivilWarNoticeKind.Seceded, __instance, __state);

        private static void TellFactionDisbanded(object __instance) => CivilWarNotices.Tell(CivilWarNoticeKind.Disbanded, __instance);

        // Diplomacy's faction screen lets the player form, join, leave and lead rebel factions and
        // recruit lords for them. In a player's game that would change that game alone, and starting
        // a rebellion would create a kingdom there; in Coop the server runs the factions, and the
        // screen only shows them.
        private static void TellFactionScreenIsReadOnly()
        {
            if (CoopSession.IsClient) CivilWarNotices.TellScreenIsReadOnly(always: false);
        }

        private static void NoFactionToCreateInPlayersGame(object __instance)
        {
            if (CoopSession.IsClient) RebelFactions.HideCreateFaction(__instance);
        }

        private static void NoFactionButtonsInPlayersGame(object __instance)
        {
            if (CoopSession.IsClient) RebelFactions.HideFactionButtons(__instance);
        }

        private static bool NoFactionActionInPlayersGame()
        {
            if (!CoopSession.IsClient) return true;
            CivilWarNotices.TellScreenIsReadOnly(always: true);
            return false;
        }

        // Recruiting a lord for a faction is a conversation, which in Coop the player's game cannot
        // hold with a hero the server runs, and joining would change that game alone.
        private static void NoRecruitmentInPlayersGame(ref bool __result)
        {
            if (CoopSession.IsClient) __result = false;
        }
    }
}
