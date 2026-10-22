using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Common;
using Common.Messaging;
using CoopDiplomacyPatch.Messages;
using LiteNetLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using static CoopDiplomacyPatch.Bridge.Reflect;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// Diplomacy's buttons in a Coop session: a ruler's peace, war, alliance's end, pact and fief
    /// handed back, and granting fiefs and donating gold. In single player they act in the player's
    /// game. Here the player's game asks the server, which checks that the player may, checks
    /// Diplomacy's own conditions against its state and carries the action out as Diplomacy does,
    /// with the player taken for the game's own player. Coop brings the peace, the war, the fief or
    /// the gold to every player. A peace or a pact with a kingdom ruled by a player is offered to its
    /// ruler instead. Messengers cannot be sent in Coop.
    /// </summary>
    internal static class RulerActions
    {
        // What DiplomacyPatches patches in a player's game.
        public static MethodInfo PeaceButton { get; private set; }
        public static MethodInfo WarOrAllianceButton { get; private set; }
        public static MethodInfo PactButton { get; private set; }
        public static MethodInfo ReturnFiefButton { get; private set; }
        public static MethodInfo GrantFiefButton { get; private set; }
        public static MethodInfo DonateGoldButton { get; private set; }
        public static MethodInfo MessengerButton { get; private set; }
        public static MethodInfo MessengerAvailability { get; private set; }
        public static ConstructorInfo DiplomacyPanelOpened { get; private set; }
        public static MethodInfo DiplomacyPanelClosed { get; private set; }

        // In a player's game: the kingdom screen's diplomacy panel while it is open. In single player
        // the buttons change the game at once and Diplomacy refreshes the panel; here the change comes
        // later, from the server.
        private static WeakReference _diplomacyPanel;

        private static FieldInfo _peaceKingdom;
        private static FieldInfo _peaceOther;
        private static FieldInfo _truceKingdom;
        private static FieldInfo _truceOther;
        private static FieldInfo _returnKingdom;
        private static FieldInfo _returnClose;
        private static FieldInfo _grantHero;
        private static FieldInfo _grantClose;
        private static FieldInfo _donateClan;
        private static FieldInfo _donateClose;
        private static PropertyInfo _donateAmount;
        private static ConstructorInfo _donateDialog;
        private static PropertyInfo _messengerAvailable;
        private static PropertyInfo _messengerHint;
        private static MethodInfo _hint;

        private static MethodInfo _applyPeace;
        private static MethodInfo _declareWarCost;
        private static MethodInfo _formPact;
        private static MethodInfo _canReturnFief;
        private static MethodInfo _returnFief;
        private static MethodInfo _canGrantFief;
        private static MethodInfo _grantFief;
        private static (object Instance, MethodInfo Exceptions) _peaceConditions;
        private static (object Instance, MethodInfo Exceptions) _warConditions;
        private static (object Instance, MethodInfo Exceptions) _pactConditions;

        // The broker keeps only weak references to its subscribers.
        private static readonly Receiver Handlers = new Receiver();

        // In a player's game: the requests not answered yet, by id.
        private static readonly Dictionary<int, DiplomacyActionRequest> Asked = new Dictionary<int, DiplomacyActionRequest>();
        private static int _nextRequest;

        /// <summary>Finds everything this part uses in Diplomacy, or fails naming what is missing.</summary>
        public static void Bind(Assembly diplomacy)
        {
            var war = TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomWarItemVMMixin");
            PeaceButton = MethodOf(war, "ExecuteDirectAction");
            _peaceKingdom = FieldOf(war, "_faction1");
            _peaceOther = FieldOf(war, "_faction2");
            var truce = TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomTruceItemVMMixin");
            WarOrAllianceButton = MethodOf(truce, "ExecuteDirectAction");
            PactButton = MethodOf(truce, "ProposeNonAggressionPact");
            _truceKingdom = FieldOf(truce, "_faction1");
            _truceOther = FieldOf(truce, "_faction2");
            var returnFief = TypeIn(diplomacy, "Diplomacy.ViewModel.ReturnFiefVM");
            ReturnFiefButton = MethodOf(returnFief, "OnGrantFief");
            _returnKingdom = FieldOf(returnFief, "_targetKingdom");
            _returnClose = FieldOf(returnFief, "_onComplete");
            var grantFief = TypeIn(diplomacy, "Diplomacy.ViewModel.GrantFiefVM");
            GrantFiefButton = MethodOf(grantFief, "OnGrantFief");
            _grantHero = FieldOf(grantFief, "_targetHero");
            _grantClose = FieldOf(grantFief, "_onComplete");
            var donateGold = TypeIn(diplomacy, "Diplomacy.ViewModel.DonateGoldVM");
            DonateGoldButton = MethodOf(donateGold, "ExecutePropose");
            _donateClan = FieldOf(donateGold, "_clan");
            _donateClose = FieldOf(donateGold, "_onFinalize");
            _donateAmount = PropertyOf(donateGold, "IntValue");
            _donateDialog = donateGold.GetConstructor(Any, null, new[] { typeof(Clan), typeof(Action) }, null) ?? throw Missing("DonateGoldVM(Clan, Action)");
            var heroPage = TypeIn(diplomacy, "Diplomacy.ViewModelMixin.EncyclopediaHeroPageVMMixin");
            MessengerButton = MethodOf(heroPage, "SendMessenger");
            MessengerAvailability = MethodOf(heroPage, "UpdateIsMessengerAvailable");
            _messengerAvailable = PropertyOf(heroPage, "IsMessengerAvailable");
            _messengerHint = PropertyOf(heroPage, "SendMessengerHint");
            _hint = MethodOf(TypeIn(diplomacy, "Diplomacy.Compat").GetNestedType("HintViewModel", Any) ?? throw Missing("Compat.HintViewModel"), "Create");
            var panel = TypeIn(diplomacy, "Diplomacy.ViewModelMixin.KingdomDiplomacyVMMixin");
            DiplomacyPanelOpened = panel.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault()
                ?? throw Missing("KingdomDiplomacyVMMixin's constructor");
            DiplomacyPanelClosed = MethodOf(panel, "OnFinalize");

            _applyPeace = MethodOf(TypeIn(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction"), "ApplyPeace");
            _declareWarCost = MethodOf(TypeIn(diplomacy, "Diplomacy.Costs.DiplomacyCostCalculator"), "DetermineCostForDeclaringWar");
            // Apply is a static method of the generic base class, AbstractDiplomaticAction<FormNonAggressionPactAction>.
            _formPact = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction").BaseType?.GetMethod("Apply", Any)
                ?? throw Missing("FormNonAggressionPactAction.Apply");
            var returnAction = TypeIn(diplomacy, "Diplomacy.Actions.ReturnFiefAction");
            _canReturnFief = MethodOf(returnAction, "CanReturnFief");
            _returnFief = MethodOf(returnAction, "Apply");
            var grantAction = TypeIn(diplomacy, "Diplomacy.Actions.GrantFiefAction");
            _canGrantFief = MethodOf(grantAction, "CanGrantFief");
            _grantFief = MethodOf(grantAction, "Apply");
            _peaceConditions = ConditionsOf(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.MakePeaceConditions");
            _warConditions = ConditionsOf(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.DeclareWarConditions");
            _pactConditions = ConditionsOf(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPact.NonAggressionPactConditions");
        }

        // Diplomacy's conditions for a button: a singleton of a generic base class, listing the reasons against.
        private static (object, MethodInfo) ConditionsOf(Assembly diplomacy, string name)
        {
            var type = TypeIn(diplomacy, name);
            var evaluator = type.BaseType ?? throw Missing(name + "'s base class");
            var exceptions = evaluator.GetMethod("CanApplyExceptions", Any, null, new[] { typeof(Kingdom), typeof(Kingdom), typeof(bool), typeof(bool) }, null)
                ?? throw Missing(type.Name + ".CanApplyExceptions(Kingdom, Kingdom, bool, bool)");
            return (PropertyOf(evaluator, "Instance").GetValue(null), exceptions);
        }

        public static void Subscribe()
        {
            MessageBroker.Instance.Subscribe<DiplomacyActionRequest>(Handlers.OnRequest);
            MessageBroker.Instance.Subscribe<DiplomacyActionResult>(Handlers.OnResult);
        }

        public static void OnSessionEnded() => Asked.Clear();

        // In a player's game: the buttons, which ask the server instead of acting there.

        public static void AskForPeace(object button) =>
            Ask(DiplomacyAction.MakePeace, _peaceKingdom.GetValue(button) as Kingdom, _peaceOther.GetValue(button) as Kingdom);

        public static void AskForWarOrAllianceEnd(object button)
        {
            // One button: Break Alliance with an ally, Declare War otherwise.
            var allied = Member(Member(button, "ViewModel"), "HasAlliance") is true;
            Ask(allied ? DiplomacyAction.BreakAlliance : DiplomacyAction.DeclareWar, _truceKingdom.GetValue(button) as Kingdom, _truceOther.GetValue(button) as Kingdom);
        }

        public static void AskForPact(object button) =>
            Ask(DiplomacyAction.FormPact, _truceKingdom.GetValue(button) as Kingdom, _truceOther.GetValue(button) as Kingdom);

        public static void AskToReturnFief(object dialog)
        {
            var settlement = Member(Member(dialog, "SelectedSettlementItem"), "Settlement") as Settlement;
            Ask(DiplomacyAction.ReturnFief, Clan.PlayerClan?.Kingdom, _returnKingdom.GetValue(dialog) as Kingdom, settlement);
            (_returnClose.GetValue(dialog) as Action)?.Invoke();
        }

        public static void AskToGrantFief(object dialog)
        {
            var settlement = Member(Member(dialog, "SelectedSettlementItem"), "Settlement") as Settlement;
            Ask(DiplomacyAction.GrantFief, Clan.PlayerClan?.Kingdom, null, settlement, (_grantHero.GetValue(dialog) as Hero)?.Clan);
            (_grantClose.GetValue(dialog) as Action)?.Invoke();
        }

        public static void AskToDonateGold(object dialog)
        {
            Ask(DiplomacyAction.DonateGold, Clan.PlayerClan?.Kingdom, null, null, _donateClan.GetValue(dialog) as Clan, (int)_donateAmount.GetValue(dialog));
            (_donateClose.GetValue(dialog) as Action)?.Invoke();
        }

        /// <summary>In a player's game: the encyclopedia's Send Messenger button stays off, saying why.</summary>
        public static void TurnOffMessenger(object heroPage)
        {
            _messengerAvailable.SetValue(heroPage, false);
            _messengerHint.SetValue(heroPage, _hint.Invoke(null, new object[] { new TextObject(NoMessengers) }));
        }

        public static void TellNoMessengers() => InformationManager.DisplayMessage(new InformationMessage(new TextObject(NoMessengers).ToString()));

        public static void OnDiplomacyPanelOpened(object panel) => _diplomacyPanel = new WeakReference(panel);

        public static void OnDiplomacyPanelClosed(object panel)
        {
            if (ReferenceEquals(_diplomacyPanel?.Target, panel)) _diplomacyPanel = null;
        }

        /// <summary>Rebuilds the open diplomacy panel from this game's state, as Diplomacy does after a war or peace.</summary>
        public static void RefreshDiplomacyPanel() => (Member(_diplomacyPanel?.Target, "ViewModel") as ViewModel)?.RefreshValues();

        // A messenger travels to a hero and opens a conversation there, which only the server's game could hold.
        private const string NoMessengers = "{=cdp_no_messengers}Messengers cannot be sent in Coop.";

        private static void Ask(DiplomacyAction action, Kingdom kingdom, Kingdom other, Settlement settlement = null, Clan clan = null, int gold = 0)
        {
            var network = CoopSession.Network;
            if (network == null) return;
            var request = new DiplomacyActionRequest
            {
                Protocol = MessageTypes.Protocol,
                RequestId = ++_nextRequest,
                Action = (int)action,
                Kingdom = kingdom?.StringId,
                OtherKingdom = other?.StringId,
                Settlement = settlement?.StringId,
                Clan = clan?.StringId,
                Gold = gold,
            };
            Asked[request.RequestId] = request;
            network.SendAll(request);
            Log.Info($"client: asked the server to {Describe(request)}");
        }

        private static void ShowResult(DiplomacyActionResult result)
        {
            if (!Asked.TryGetValue(result.RequestId, out var request)) return;
            var outcome = (DiplomacyActionOutcome)result.Outcome;
            // A request that became an offer to another player is answered again once that player has answered.
            if (outcome != DiplomacyActionOutcome.Asked) Asked.Remove(result.RequestId);
            Log.Info($"client: the server answered the request to {Describe(request)}: {outcome}" + (result.Reason != null ? $", {result.Reason}" : string.Empty));

            var kingdom = FindKingdom(request.Kingdom);
            var other = FindKingdom(request.OtherKingdom);
            switch (outcome)
            {
                case DiplomacyActionOutcome.Refused:
                    InformationManager.ShowInquiry(new InquiryData(PeaceNotice.Text("{=cdp_refused_title}Not Possible"),
                        result.Reason ?? PeaceNotice.Text("{=cdp_refused}The server did not do it."), true, false,
                        GameTexts.FindText("str_ok").ToString(), null, null, null));
                    return;
                case DiplomacyActionOutcome.Asked:
                    if (other != null)
                        Say(PeaceNotice.Text("{=cdp_asked}The ruler of {KINGDOM} has been asked.", ("KINGDOM", other.Name)));
                    return;
            }
            // Peace, war and pacts show themselves, as in single player; an alliance's end comes
            // without the event Diplomacy refreshes the panel on.
            RefreshDiplomacyPanel();
            var settlement = request.Settlement == null ? null : Settlement.Find(request.Settlement);
            var clan = FindClan(request.Clan);
            switch ((DiplomacyAction)request.Action)
            {
                case DiplomacyAction.BreakAlliance when kingdom != null && other != null:
                    Say(PeaceNotice.Text("{=cdp_alliance_ended}{KINGDOM} has broken its alliance with {OTHER}.", ("KINGDOM", kingdom.Name), ("OTHER", other.Name)));
                    break;
                case DiplomacyAction.ReturnFief when settlement != null && other != null:
                    Say(PeaceNotice.Text("{=cdp_fief_returned}{SETTLEMENT} has been handed back to {KINGDOM}.", ("SETTLEMENT", settlement.Name), ("KINGDOM", other.Name)));
                    break;
                case DiplomacyAction.GrantFief when settlement != null && clan != null:
                    Say(PeaceNotice.Text("{=cdp_fief_granted}{SETTLEMENT} has been granted to {CLAN}.", ("SETTLEMENT", settlement.Name), ("CLAN", clan.Name)));
                    break;
                case DiplomacyAction.DonateGold when clan != null:
                    Say(PeaceNotice.Text("{=cdp_gold_donated}{CLAN} has received {GOLD} gold.", ("CLAN", clan.Name), ("GOLD", request.Gold)));
                    break;
            }
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));

        // On the server: what a player asked for, carried out as Diplomacy does it for the player.
        private static DiplomacyActionResult Carry(NetPeer peer, DiplomacyActionRequest request)
        {
            var result = new DiplomacyActionResult { Protocol = MessageTypes.Protocol, RequestId = request.RequestId, Outcome = (int)DiplomacyActionOutcome.Refused };
            if (!CoopSession.TryGetPlayer(peer, out var hero, out var party))
            {
                result.Reason = PeaceNotice.Text("{=cdp_unknown_player}The server does not know your hero.");
                return result;
            }
            try
            {
                using (var asPlayer = CoopSession.AsPlayer(hero, party))
                {
                    var (outcome, reason) = asPlayer == null
                        ? (DiplomacyActionOutcome.Refused, PeaceNotice.Text("{=cdp_unsupported}This version of Coop does not let the server act for a player."))
                        : Carry(peer, request, hero);
                    result.Outcome = (int)outcome;
                    result.Reason = reason;
                }
            }
            catch (Exception e)
            {
                Log.Error($"server: the request of player {peer.Id} to {Describe(request)} failed: {BridgeLoader.Describe(e)}");
                result.Outcome = (int)DiplomacyActionOutcome.Refused;
                result.Reason = PeaceNotice.Text("{=cdp_failed}It failed on the server; its log says why.");
            }
            return result;
        }

        private static (DiplomacyActionOutcome, string) Carry(NetPeer peer, DiplomacyActionRequest request, Hero hero)
        {
            var kingdom = FindKingdom(request.Kingdom);
            var other = FindKingdom(request.OtherKingdom);
            var settlement = request.Settlement == null ? null : Settlement.Find(request.Settlement);
            var clan = FindClan(request.Clan);
            if (kingdom == null || hero.Clan?.Kingdom != kingdom)
                return Refused("{=cdp_not_your_kingdom}You can act for your own kingdom only.");

            switch ((DiplomacyAction)request.Action)
            {
                case DiplomacyAction.MakePeace:
                    if (!MayActFor(hero, kingdom)) return NotRuler(kingdom);
                    if (other == null || !kingdom.IsAtWarWith(other)) return Refused("{=cdp_not_at_war}Your kingdom is not at war with it.");
                    if (FirstReason(_peaceConditions, kingdom, other) is string peaceReason) return (DiplomacyActionOutcome.Refused, peaceReason);
                    // ApplyPeace(kingdomMakingPeace, otherKingdom, dailyTribute, forcePlayerCharacterCosts, skipPlayerPrompts, skipBasicCosts),
                    // which offers the peace to the other ruler if that is a player.
                    var offered = DiplomacyOffers.WhileRequested(peer, request.RequestId,
                        () => _applyPeace.Invoke(null, new object[] { kingdom, other, null, true, true, false }));
                    return offered ?? (kingdom.IsAtWarWith(other) ? Refused("{=cdp_refused}The server did not do it.") : Done);

                case DiplomacyAction.DeclareWar:
                    if (!MayActFor(hero, kingdom)) return NotRuler(kingdom);
                    if (other == null || kingdom.IsAtWarWith(other)) return Refused("{=cdp_at_war}Your kingdom is at war with it already.");
                    if (FirstReason(_warConditions, kingdom, other) is string warReason) return (DiplomacyActionOutcome.Refused, warReason);
                    var cost = _declareWarCost.Invoke(null, new object[] { kingdom, true });
                    cost.GetType().GetMethod("ApplyCost", Type.EmptyTypes)?.Invoke(cost, null);
                    DeclareWarAction.ApplyByKingdomDecision(kingdom, other);
                    return Done;

                case DiplomacyAction.BreakAlliance:
                    if (!MayActFor(hero, kingdom)) return NotRuler(kingdom);
                    if (other == null || !kingdom.IsAllyWith(other)) return Refused("{=cdp_not_allied}Your kingdom is not allied with it.");
                    Campaign.Current.GetCampaignBehavior<AllianceCampaignBehavior>().EndAlliance(kingdom, other);
                    return Done;

                case DiplomacyAction.FormPact:
                    if (!MayActFor(hero, kingdom)) return NotRuler(kingdom);
                    if (other == null) return Refused("{=cdp_refused}The server did not do it.");
                    if (FirstReason(_pactConditions, kingdom, other) is string pactReason) return (DiplomacyActionOutcome.Refused, pactReason);
                    if (CoopSession.IsPlayer(other.Leader))
                        return DiplomacyOffers.WhileRequested(peer, request.RequestId, () => DiplomacyOffers.OfferPact(kingdom, other))
                            ?? Refused("{=cdp_refused}The server did not do it.");
                    // Apply(kingdom, otherKingdom, forcePlayerCharacterCosts, bypassCosts, customDurationInDays, queryPlayer)
                    _formPact.Invoke(null, new object[] { kingdom, other, true, false, null, true });
                    return DiplomacyOffers.HasPact(kingdom, other) ? Done : Refused("{=cdp_refused}The server did not do it.");

                case DiplomacyAction.ReturnFief:
                    if (kingdom.Leader != hero) return NotRuler(kingdom);
                    if (settlement == null || other == null) return Refused("{=cdp_refused}The server did not do it.");
                    var returnArguments = new object[] { settlement, other, null };
                    if (!(bool)_canReturnFief.Invoke(null, returnArguments))
                        return (DiplomacyActionOutcome.Refused, returnArguments[2] as string ?? PeaceNotice.Text("{=cdp_refused}The server did not do it."));
                    _returnFief.Invoke(null, new object[] { settlement, other });
                    return Done;

                case DiplomacyAction.GrantFief:
                    if (kingdom.Leader != hero) return NotRuler(kingdom);
                    if (settlement == null || clan == null || settlement.OwnerClan != hero.Clan || clan.Kingdom != kingdom)
                        return Refused("{=cdp_refused}The server did not do it.");
                    var grantArguments = new object[] { clan, null };
                    if (!(bool)_canGrantFief.Invoke(null, grantArguments))
                        return (DiplomacyActionOutcome.Refused, grantArguments[1] as string ?? PeaceNotice.Text("{=cdp_refused}The server did not do it."));
                    _grantFief.Invoke(null, new object[] { settlement, clan });
                    return Done;

                case DiplomacyAction.DonateGold:
                    if (clan == null || clan == hero.Clan || clan.Kingdom != kingdom) return Refused("{=cdp_refused}The server did not do it.");
                    if (request.Gold <= 0 || request.Gold > hero.Gold) return Refused("{=cdp_no_gold}You do not have that much gold.");
                    // Diplomacy's dialog does it all, with the relation and traits it brings.
                    var dialog = _donateDialog.Invoke(new object[] { clan, (Action)(() => { }) });
                    _donateAmount.SetValue(dialog, request.Gold);
                    DonateGoldButton.Invoke(dialog, null);
                    return Done;
            }
            return Refused("{=cdp_refused}The server did not do it.");
        }

        private static (DiplomacyActionOutcome, string) Done => (DiplomacyActionOutcome.Done, null);

        private static (DiplomacyActionOutcome, string) Refused(string text) => (DiplomacyActionOutcome.Refused, PeaceNotice.Text(text));

        private static (DiplomacyActionOutcome, string) NotRuler(Kingdom kingdom) =>
            (DiplomacyActionOutcome.Refused, PeaceNotice.Text("{=cdp_not_ruler}Only the ruler of {KINGDOM} can do that.", ("KINGDOM", kingdom.Name)));

        // The ruler, or with Diplomacy's option for it, any clan of the kingdom.
        private static bool MayActFor(Hero hero, Kingdom kingdom) =>
            kingdom.Leader == hero || (DiplomacyManagers.Setting("PlayerDiplomacyControl") is true && hero.Clan?.Kingdom == kingdom);

        // Diplomacy's first reason against it, from the conditions its button checks, or null.
        private static string FirstReason((object Instance, MethodInfo Exceptions) conditions, Kingdom kingdom, Kingdom other) =>
            (conditions.Exceptions.Invoke(conditions.Instance, new object[] { kingdom, other, true, false }) as IEnumerable)?
                .OfType<TextObject>().FirstOrDefault()?.ToString();

        private static string Describe(DiplomacyActionRequest request)
        {
            switch ((DiplomacyAction)request.Action)
            {
                case DiplomacyAction.MakePeace: return $"make peace between {request.Kingdom} and {request.OtherKingdom}";
                case DiplomacyAction.DeclareWar: return $"declare war from {request.Kingdom} on {request.OtherKingdom}";
                case DiplomacyAction.BreakAlliance: return $"end the alliance of {request.Kingdom} with {request.OtherKingdom}";
                case DiplomacyAction.FormPact: return $"form a non-aggression pact between {request.Kingdom} and {request.OtherKingdom}";
                case DiplomacyAction.ReturnFief: return $"hand {request.Settlement} back to {request.OtherKingdom}";
                case DiplomacyAction.GrantFief: return $"grant {request.Settlement} to {request.Clan}";
                case DiplomacyAction.DonateGold: return $"give {request.Gold} gold to {request.Clan}";
                default: return $"do action {request.Action}";
            }
        }

        private static Kingdom FindKingdom(string stringId) =>
            stringId == null ? null : Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        private static Clan FindClan(string stringId) =>
            stringId == null ? null : Clan.All.FirstOrDefault(clan => clan.StringId == stringId);

        // Messages arrive on Coop's network thread; the game's state is only touched on the game thread.
        private sealed class Receiver
        {
            public void OnRequest(MessagePayload<DiplomacyActionRequest> payload)
            {
                if (!CoopSession.IsServer || !(payload.Who is NetPeer peer) || payload.What == null) return;
                var request = payload.What;
                GameThread.RunSafe(() =>
                {
                    if (Campaign.Current == null) return;
                    Log.Info($"server: player {peer.Id} asks to {Describe(request)}");
                    var result = Carry(peer, request);
                    CoopSession.Network?.Send(peer, result);
                    Log.Info($"server: {(DiplomacyActionOutcome)result.Outcome}" + (result.Reason != null ? $": {result.Reason}" : string.Empty));
                }, context: "CoopDiplomacyPatch: a player's request");
            }

            public void OnResult(MessagePayload<DiplomacyActionResult> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var result = payload.What;
                GameThread.RunSafe(() => ShowResult(result), context: "CoopDiplomacyPatch: the server's answer to a request");
            }
        }
    }
}
