using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Common;
using Common.Messaging;
using CoopDiplomacyPatch.Messages;
using LiteNetLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using static CoopDiplomacyPatch.Bridge.Reflect;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// Offers of peace and of non-aggression pacts to a kingdom ruled by a player. Diplomacy asks the
    /// human player in single player; on a server the ruler is asked in the ruler's own game, once the
    /// ruler is not in a fight. An offer to a ruler who is not online, or who does not answer in time,
    /// is declined. A peace that Diplomacy lets the player only accept is made at once, and the players
    /// are told, as when war exhaustion forces it.
    /// </summary>
    internal static class DiplomacyOffers
    {
        private const int AnswerSeconds = 120;

        // How long an offer waits at most for its window to open, as while its ruler is in a battle.
        private const int HoldMinutes = 15;

        // An answer given in the window's last moment, or a window that opened during a loading
        // screen, still has time.
        private const int GraceSeconds = 10;

        // What DiplomacyPatches patches on the server: how a pact comes about.
        public static MethodInfo PactCosts { get; private set; }
        public static MethodInfo PactMade { get; private set; }

        /// <summary>True while the server makes a pact that a ruler has accepted, which goes through as usual.</summary>
        public static bool MakingAcceptedPact { get; private set; }

        private static MethodInfo _applyPeace;
        private static MethodInfo _isDeclineAvailable;
        private static MethodInfo _hasPeaceProposalCooldown;
        private static PropertyInfo _events;
        private static MethodInfo _peaceProposalDeclined;
        private static MethodInfo _formPact;
        private static MethodInfo _hasPact;

        // The broker keeps only weak references to its subscribers.
        private static readonly Receiver Handlers = new Receiver();

        private static readonly List<Offer> Pending = new List<Offer>();
        private static int _nextOffer;
        private static int _nextCheck;

        // While the server carries out a player's request, which may turn into an offer: who asked,
        // and what came of it.
        private static NetPeer _requester;
        private static int _requestId;
        private static (DiplomacyActionOutcome Outcome, string Reason)? _requestOutcome;

        // In the ruler's game: offers whose window has not opened yet, the windows that are open, and
        // windows of offers the server has closed meanwhile.
        private static readonly List<DiplomacyOffer> Held = new List<DiplomacyOffer>();
        private static readonly Dictionary<int, InquiryData> Open = new Dictionary<int, InquiryData>();
        private static readonly List<InquiryData> Withdrawn = new List<InquiryData>();
        private static FieldInfo _activeInquiry;
        private static bool _activeInquiryBound;

        private sealed class Offer
        {
            public int Id;
            public DiplomacyOfferKind Kind;
            public Kingdom From;
            public Kingdom To;
            public object[] PeaceArguments;
            public NetPeer Ruler;
            public int AskedAt;
            public bool Shown;
            // Until the window opens, when the server stops waiting for it; then, when the time to answer is over.
            public int Deadline;
            public NetPeer Requester;
            public int RequestId;
        }

        /// <summary>Finds everything this part uses in Diplomacy, or fails naming what is missing.</summary>
        public static void Bind(Assembly diplomacy)
        {
            var peace = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction");
            _applyPeace = MethodOf(peace, "ApplyPeace");
            _isDeclineAvailable = MethodOf(peace, "IsDeclineAvailable");
            _hasPeaceProposalCooldown = MethodOf(TypeIn(diplomacy, "Diplomacy.CooldownManager"), "HasPeaceProposalCooldownWithPlayerKingdom");
            var events = TypeIn(diplomacy, "Diplomacy.Events.DiplomacyEvents");
            _events = PropertyOf(events, "Instance");
            _peaceProposalDeclined = MethodOf(events, "OnPeaceProposalSent");
            var pact = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction");
            // Apply is a static method of its generic base class, AbstractDiplomaticAction<FormNonAggressionPactAction>.
            _formPact = pact.BaseType?.GetMethod("Apply", Any) ?? throw Missing("FormNonAggressionPactAction.Apply");
            PactCosts = MethodOf(pact, "AssessCosts");
            PactMade = MethodOf(pact, "ApplyInternal");
            _hasPact = MethodOf(TypeIn(diplomacy, "Diplomacy.DiplomaticAction.DiplomaticAgreementManager"), "HasNonAggressionPact");
        }

        public static void Subscribe()
        {
            MessageBroker.Instance.Subscribe<DiplomacyOffer>(Handlers.OnOffer);
            MessageBroker.Instance.Subscribe<DiplomacyOfferShown>(Handlers.OnShown);
            MessageBroker.Instance.Subscribe<DiplomacyOfferAnswer>(Handlers.OnAnswer);
            MessageBroker.Instance.Subscribe<DiplomacyOfferClosed>(Handlers.OnClosed);
        }

        public static void OnSessionEnded()
        {
            Pending.Clear();
            Held.Clear();
            Open.Clear();
            Withdrawn.Clear();
        }

        /// <summary>
        /// On the server, the offers that are over without an answer; in the ruler's game, the windows
        /// of offers that can open now, and of offers the server has closed.
        /// </summary>
        public static void Tick()
        {
            if (Pending.Count > 0 && CoopSession.IsServer) CheckPending();
            if ((Held.Count > 0 || Withdrawn.Count > 0) && CoopSession.IsClient)
            {
                HideWithdrawn();
                ShowHeld();
            }
        }

        /// <summary>Whether two kingdoms have a non-aggression pact in force.</summary>
        public static bool HasPact(Kingdom kingdom, Kingdom otherKingdom) => (bool)_hasPact.Invoke(null, new object[] { kingdom, otherKingdom, null });

        /// <summary>
        /// On the server: carries out a player's request, which may become an offer to another player;
        /// returns what came of the offer, or null if there was none.
        /// </summary>
        public static (DiplomacyActionOutcome Outcome, string Reason)? WhileRequested(NetPeer requester, int requestId, Action request)
        {
            _requester = requester;
            _requestId = requestId;
            _requestOutcome = null;
            try
            {
                request();
                return _requestOutcome;
            }
            finally
            {
                _requester = null;
                _requestId = 0;
                _requestOutcome = null;
            }
        }

        /// <summary>
        /// On the server, from ApplyPeaceInternal's arguments: a peace offered to a kingdom ruled by a
        /// player, where Diplomacy would ask the human player.
        /// </summary>
        public static void OfferPeace(object[] peaceArguments)
        {
            var from = (Kingdom)WarExhaustion.PeaceArgument(peaceArguments, "kingdomMakingPeace");
            var to = (Kingdom)WarExhaustion.PeaceArgument(peaceArguments, "otherKingdom");
            if (Find(DiplomacyOfferKind.Peace, from, to) != null)
            {
                Report(DiplomacyActionOutcome.Asked, null);
                return;
            }
            // Diplomacy lets the player only accept a peace once the war is lost for the other side.
            if (Member(_isDeclineAvailable.Invoke(null, new object[] { from, to }), "Item1") is false)
            {
                WarExhaustion.AcceptPeace(peaceArguments);
                WarExhaustionSync.TellPeace(peaceArguments);
                Report(DiplomacyActionOutcome.Done, null);
                return;
            }
            if ((bool)_hasPeaceProposalCooldown.Invoke(null, new object[] { from }))
            {
                Log.Info($"server: {from.StringId} proposed peace to {to.StringId} too recently to propose it again");
                Report(DiplomacyActionOutcome.Refused, PeaceNotice.Text("{=cdp_offer_cooldown}{KINGDOM} has proposed peace too recently.", ("KINGDOM", from.Name)));
                return;
            }
            if (!CoopSession.TryGetPeer(to.Leader, out var ruler))
            {
                PeaceDeclined(from);
                Log.Info($"server: {from.StringId} offered peace to {to.StringId}, whose ruler is not online; declined");
                Report(DiplomacyActionOutcome.Refused, RulerAway(to));
                return;
            }
            Ask(new Offer { Kind = DiplomacyOfferKind.Peace, From = from, To = to, PeaceArguments = (object[])peaceArguments.Clone() }, ruler,
                new DiplomacyOffer { Peace = WarExhaustion.DescribePeace(peaceArguments) });
        }

        /// <summary>On the server: a non-aggression pact offered to a kingdom ruled by a player.</summary>
        public static void OfferPact(Kingdom from, Kingdom to)
        {
            if (Find(DiplomacyOfferKind.Pact, from, to) != null)
            {
                Report(DiplomacyActionOutcome.Asked, null);
                return;
            }
            if (!CoopSession.TryGetPeer(to.Leader, out var ruler))
            {
                Log.Info($"server: {from.StringId} offered a non-aggression pact to {to.StringId}, whose ruler is not online; declined");
                Report(DiplomacyActionOutcome.Refused, RulerAway(to));
                return;
            }
            Ask(new Offer { Kind = DiplomacyOfferKind.Pact, From = from, To = to }, ruler,
                new DiplomacyOffer { Days = Convert.ToInt32(DiplomacyManagers.Setting("NonAggressionPactDuration") ?? 0) });
        }

        /// <summary>
        /// The server's console command coopdiplomacy.offer_peace, with two kingdoms' string ids: the
        /// first offers the second peace, as Diplomacy's AI offers it, to try out an offer to a kingdom
        /// ruled by a player. Needs the game's cheats.
        /// </summary>
        public static string OfferPeaceCommand(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (!CoopSession.IsServer || Campaign.Current == null) return "Only on a Coop server with a campaign loaded.";
            if (strings == null || strings.Count != 2) return "Format: coopdiplomacy.offer_peace <kingdom id> <other kingdom id>";
            var from = FindKingdom(strings[0]);
            var to = FindKingdom(strings[1]);
            if (from == null || to == null) return $"No kingdom has the id {(from == null ? strings[0] : strings[1])}; coop.debug.kingdom.list lists them.";
            if (!from.IsAtWarWith(to)) return $"{from.Name} is not at war with {to.Name}.";
            // ApplyPeace(kingdomMakingPeace, otherKingdom, dailyTribute, forcePlayerCharacterCosts, skipPlayerPrompts, skipBasicCosts)
            _applyPeace.Invoke(null, new object[] { from, to, null, false, true, false });
            if (Find(DiplomacyOfferKind.Peace, from, to) != null) return $"{from.Name} offers {to.Name} peace; its ruler has been asked.";
            return from.IsAtWarWith(to) ? $"{from.Name} offered {to.Name} no peace; the server's log says why." : $"{from.Name} and {to.Name} have made peace.";
        }

        /// <summary>The words for an offer to a kingdom whose ruler is not online.</summary>
        public static string RulerAway(Kingdom kingdom) =>
            PeaceNotice.Text("{=cdp_ruler_away}The ruler of {KINGDOM} is not online to answer.", ("KINGDOM", kingdom.Name));

        private static void Ask(Offer offer, NetPeer ruler, DiplomacyOffer message)
        {
            offer.Id = ++_nextOffer;
            offer.Ruler = ruler;
            offer.AskedAt = Environment.TickCount;
            // The time to answer starts when the window opens in the ruler's game.
            offer.Deadline = unchecked(Environment.TickCount + HoldMinutes * 60 * 1000);
            offer.Requester = _requester;
            offer.RequestId = _requestId;
            Pending.Add(offer);
            message.Protocol = MessageTypes.Protocol;
            message.OfferId = offer.Id;
            message.Kind = (int)offer.Kind;
            message.FromKingdom = offer.From.StringId;
            message.ToKingdom = offer.To.StringId;
            message.Seconds = AnswerSeconds;
            CoopSession.Network?.Send(ruler, message);
            Log.Info($"server: {offer.From.StringId} offers {Describe(offer.Kind)} to {offer.To.StringId}; asked its ruler, player {ruler.Id}");
            Report(DiplomacyActionOutcome.Asked, null);
        }

        // The window of an offer has opened in the ruler's game: the time to answer starts.
        private static void Opened(NetPeer peer, DiplomacyOfferShown shown)
        {
            var offer = Pending.FirstOrDefault(pending => pending.Id == shown.OfferId);
            if (offer == null || offer.Ruler?.Id != peer.Id || offer.Shown) return;
            offer.Shown = true;
            offer.Deadline = unchecked(Environment.TickCount + (AnswerSeconds + GraceSeconds) * 1000);
            Log.Info($"server: the ruler of {offer.To.StringId} sees offer {offer.Id} now, {unchecked(Environment.TickCount - offer.AskedAt) / 1000} seconds after it was made, and has {AnswerSeconds} seconds to answer");
        }

        private static void Answer(NetPeer peer, DiplomacyOfferAnswer answer)
        {
            var offer = Pending.FirstOrDefault(pending => pending.Id == answer.OfferId);
            if (offer == null)
            {
                Log.Info($"server: player {peer.Id} answered offer {answer.OfferId}, which is no longer open");
                return;
            }
            if (offer.Ruler?.Id != peer.Id)
            {
                Log.Warn($"server: player {peer.Id} answered offer {answer.OfferId}, which was made to another player; ignored");
                return;
            }
            Pending.Remove(offer);
            if (answer.Accept) Accept(offer);
            else Decline(offer, PeaceNotice.Text("{=cdp_offer_declined}The ruler of {KINGDOM} has declined.", ("KINGDOM", offer.To.Name)));
        }

        // On the server, once a second: an offer is over without an answer when things have changed so
        // that it no longer fits, when its ruler is gone, or when the time is up.
        private static void CheckPending()
        {
            if (unchecked(Environment.TickCount - _nextCheck) < 0) return;
            _nextCheck = unchecked(Environment.TickCount + 1000);
            foreach (var offer in Pending.ToList())
            {
                if (Outdated(offer))
                {
                    Pending.Remove(offer);
                    Log.Info($"server: {Describe(offer.Kind)} of {offer.From.StringId} to {offer.To.StringId} withdrawn, it no longer fits the state of things");
                    Tell(offer, DiplomacyActionOutcome.Refused, Changed());
                    Close(offer);
                    continue;
                }
                string reason;
                if (!CoopSession.TryGetPeer(offer.To.Leader, out var ruler) || ruler.Id != offer.Ruler.Id)
                    reason = RulerAway(offer.To);
                else if (unchecked(Environment.TickCount - offer.Deadline) >= 0)
                    reason = PeaceNotice.Text("{=cdp_offer_unanswered}The ruler of {KINGDOM} did not answer.", ("KINGDOM", offer.To.Name));
                else
                    continue;
                Pending.Remove(offer);
                Decline(offer, reason);
                Close(offer);
            }
        }

        private static void Accept(Offer offer)
        {
            var from = offer.From;
            var to = offer.To;
            if (Outdated(offer))
            {
                Log.Info($"server: the ruler of {to.StringId} accepted {Describe(offer.Kind)} with {from.StringId}, which no longer fits the state of things");
                Tell(offer, DiplomacyActionOutcome.Refused, Changed());
                return;
            }
            if (offer.Kind == DiplomacyOfferKind.Peace)
            {
                WarExhaustion.AcceptPeace(offer.PeaceArguments);
            }
            else
            {
                MakingAcceptedPact = true;
                try
                {
                    // Apply(kingdom, otherKingdom, forcePlayerCharacterCosts, bypassCosts, customDurationInDays, queryPlayer)
                    _formPact.Invoke(null, new object[] { from, to, false, false, null, false });
                }
                finally
                {
                    MakingAcceptedPact = false;
                }
            }
            Log.Info($"server: the ruler of {to.StringId} accepted {Describe(offer.Kind)} with {from.StringId}");
            Tell(offer, DiplomacyActionOutcome.Done, null);
        }

        private static void Decline(Offer offer, string reason)
        {
            // Diplomacy waits a while before the same kingdom proposes peace again.
            if (offer.Kind == DiplomacyOfferKind.Peace) PeaceDeclined(offer.From);
            Log.Info($"server: {Describe(offer.Kind)} of {offer.From.StringId} to {offer.To.StringId} declined: {reason}");
            Tell(offer, DiplomacyActionOutcome.Refused, reason);
        }

        private static void PeaceDeclined(Kingdom from) => _peaceProposalDeclined.Invoke(_events.GetValue(null), new object[] { from });

        // Whether things have changed since the offer was made so that it no longer fits.
        private static bool Outdated(Offer offer) =>
            offer.From.IsEliminated || offer.To.IsEliminated
            || (offer.Kind == DiplomacyOfferKind.Peace ? !offer.From.IsAtWarWith(offer.To) : offer.From.IsAtWarWith(offer.To) || HasPact(offer.From, offer.To));

        private static string Changed() => PeaceNotice.Text("{=cdp_offer_outdated}Things have changed since the offer was made.");

        // To the player whose request became the offer, if one did.
        private static void Tell(Offer offer, DiplomacyActionOutcome outcome, string reason)
        {
            if (offer.Requester == null) return;
            CoopSession.Network?.Send(offer.Requester, new DiplomacyActionResult
            {
                Protocol = MessageTypes.Protocol,
                RequestId = offer.RequestId,
                Outcome = (int)outcome,
                Reason = reason,
            });
        }

        // To the ruler's game, for an offer that is over without the ruler's answer: its window goes, or never opens.
        private static void Close(Offer offer)
        {
            if (offer.Ruler?.ConnectionState != ConnectionState.Connected) return;
            CoopSession.Network?.Send(offer.Ruler, new DiplomacyOfferClosed { Protocol = MessageTypes.Protocol, OfferId = offer.Id });
        }

        private static void Report(DiplomacyActionOutcome outcome, string reason)
        {
            if (_requester != null) _requestOutcome = (outcome, reason);
        }

        private static Offer Find(DiplomacyOfferKind kind, Kingdom from, Kingdom to) =>
            Pending.FirstOrDefault(offer => offer.Kind == kind && offer.From == from && offer.To == to);

        private static string Describe(DiplomacyOfferKind kind) => kind == DiplomacyOfferKind.Peace ? "peace" : "a non-aggression pact";

        // In the ruler's game: an offer waits until its window can open.
        private static void Receive(DiplomacyOffer offer)
        {
            Held.Add(offer);
            ShowHeld();
            if (Held.Contains(offer))
                Log.Info($"client: {offer.FromKingdom} offers {Describe((DiplomacyOfferKind)offer.Kind)} to {offer.ToKingdom}; held until {Waiting() ?? "the next frame"}");
        }

        // What an offer's window waits for, or null if it can open now. It does not open during a
        // fight, which the player could not leave to answer, nor behind a loading screen or another
        // window, where its time would run on unseen.
        private static string Waiting()
        {
            if (!WarExhaustionSync.MapSeen) return "the campaign map is up";
            if (InFight()) return "the player is out of the fight";
            if (TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive) return "the loading screen is gone";
            if (InformationManager.IsAnyInquiryActive()) return "the window on screen is closed";
            return null;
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

        private static void ShowHeld()
        {
            if (Held.Count == 0 || Waiting() != null) return;
            var offer = Held[0];
            Held.RemoveAt(0);
            Show(offer);
        }

        // In the ruler's game: the question Diplomacy would ask in single player. A bar shows the time
        // left; when it runs out, the window closes itself.
        private static void Show(DiplomacyOffer offer)
        {
            var from = FindKingdom(offer.FromKingdom);
            var to = FindKingdom(offer.ToKingdom);
            if (from == null || to == null)
            {
                Log.Warn($"client: an offer from the server names a kingdom this game does not have, {offer.FromKingdom} or {offer.ToKingdom}; declined");
                SendAnswer(offer.OfferId, false);
                return;
            }
            string title;
            var lines = new List<string>();
            if (offer.Kind == (int)DiplomacyOfferKind.Peace)
            {
                title = PeaceNotice.Text("{=cdp_offer_peace_title}Peace Proposal");
                lines.Add(PeaceNotice.Text("{=cdp_offer_peace}{KINGDOM} proposes peace to {OTHER}.", ("KINGDOM", from.Name), ("OTHER", to.Name)));
                if (offer.Peace != null) lines.AddRange(PeaceNotice.Terms(offer.Peace, from, to, offered: true));
            }
            else
            {
                title = PeaceNotice.Text("{=cdp_offer_pact_title}Non-Aggression Pact Proposal");
                lines.Add(PeaceNotice.Text("{=cdp_offer_pact}{KINGDOM} proposes a non-aggression pact to {OTHER}, lasting {DAYS} days.",
                    ("KINGDOM", from.Name), ("OTHER", to.Name), ("DAYS", offer.Days)));
            }
            lines.Add(PeaceNotice.Text("{=cdp_offer_timer}Without an answer before the bar runs out, the offer counts as declined."));
            var inquiry = new InquiryData(title, string.Join("\n\n", lines), true, true,
                PeaceNotice.Text("{=cdp_accept}Accept"), PeaceNotice.Text("{=cdp_decline}Decline"),
                () => Answered(offer, true), () => Answered(offer, false),
                expireTime: offer.Seconds, timeoutAction: () => RanOut(offer, from));
            Open[offer.OfferId] = inquiry;
            InformationManager.ShowInquiry(inquiry);
            CoopSession.Network?.SendAll(new DiplomacyOfferShown { Protocol = MessageTypes.Protocol, OfferId = offer.OfferId });
            Log.Info($"client: {offer.FromKingdom} offers {Describe((DiplomacyOfferKind)offer.Kind)} to {offer.ToKingdom}; asked the player, {offer.Seconds} seconds to answer");
        }

        private static void Answered(DiplomacyOffer offer, bool accept)
        {
            // The server may have closed the offer while its window was open.
            if (!Open.Remove(offer.OfferId))
            {
                Log.Info($"client: the player {(accept ? "accepted" : "declined")} offer {offer.OfferId}, which the server has closed");
                InformationManager.DisplayMessage(new InformationMessage(PeaceNotice.Text("{=cdp_offer_closed}The offer is no longer open.")));
                return;
            }
            SendAnswer(offer.OfferId, accept);
        }

        // The window has closed itself; the server declines the offer once its own time is up.
        private static void RanOut(DiplomacyOffer offer, Kingdom from)
        {
            if (!Open.Remove(offer.OfferId)) return;
            Log.Info($"client: the player did not answer offer {offer.OfferId} in time");
            InformationManager.DisplayMessage(new InformationMessage(PeaceNotice.Text(
                "{=cdp_offer_lapsed}No answer in time: the offer of {KINGDOM} counts as declined.", ("KINGDOM", from.Name))));
        }

        private static void SendAnswer(int offerId, bool accept)
        {
            CoopSession.Network?.SendAll(new DiplomacyOfferAnswer { Protocol = MessageTypes.Protocol, OfferId = offerId, Accept = accept });
            Log.Info($"client: the player {(accept ? "accepted" : "declined")} offer {offerId}");
        }

        // In the ruler's game: the server has closed an offer without the player's answer.
        private static void Closed(DiplomacyOfferClosed closed)
        {
            var held = Held.FindIndex(offer => offer.OfferId == closed.OfferId);
            if (held >= 0)
            {
                Held.RemoveAt(held);
                Log.Info($"client: offer {closed.OfferId} closed by the server before its window opened");
                return;
            }
            if (!Open.TryGetValue(closed.OfferId, out var inquiry)) return;
            Open.Remove(closed.OfferId);
            Withdrawn.Add(inquiry);
            Log.Info($"client: offer {closed.OfferId} closed by the server; its window goes");
            HideWithdrawn();
        }

        // The window of an offer the server has closed goes once it is the one on screen. With no window
        // on screen, none waits behind another either.
        private static void HideWithdrawn()
        {
            if (Withdrawn.Count == 0) return;
            var active = ActiveInquiry();
            if (active != null && Withdrawn.Remove(active)) InformationManager.HideInquiry();
            else if (!InformationManager.IsAnyInquiryActive()) Withdrawn.Clear();
        }

        // The question window on screen, which the game keeps to itself.
        private static InquiryData ActiveInquiry()
        {
            if (!_activeInquiryBound)
            {
                _activeInquiryBound = true;
                _activeInquiry = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly => assembly.GetName().Name == "TaleWorlds.MountAndBlade.GauntletUI")
                    ?.GetType("TaleWorlds.MountAndBlade.GauntletUI.GauntletQueryManager")?.GetField("_activeQueryData", Any);
                if (_activeInquiry == null)
                    Log.Warn("client: the game's question window cannot be looked into; the window of an offer the server has closed stays until its time runs out");
            }
            return _activeInquiry?.GetValue(null) as InquiryData;
        }

        private static Kingdom FindKingdom(string stringId) =>
            stringId == null ? null : Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        // Messages arrive on Coop's network thread; the game's state is only touched on the game thread.
        private sealed class Receiver
        {
            public void OnOffer(MessagePayload<DiplomacyOffer> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var offer = payload.What;
                GameThread.RunSafe(() => Receive(offer), context: "CoopDiplomacyPatch: offer from the server");
            }

            public void OnShown(MessagePayload<DiplomacyOfferShown> payload)
            {
                if (!CoopSession.IsServer || !(payload.Who is NetPeer peer) || payload.What == null) return;
                var shown = payload.What;
                GameThread.RunSafe(() => Opened(peer, shown), context: "CoopDiplomacyPatch: an offer's window opened");
            }

            public void OnAnswer(MessagePayload<DiplomacyOfferAnswer> payload)
            {
                if (!CoopSession.IsServer || !(payload.Who is NetPeer peer) || payload.What == null) return;
                var answer = payload.What;
                GameThread.RunSafe(() => Answer(peer, answer), context: "CoopDiplomacyPatch: answer to an offer");
            }

            public void OnClosed(MessagePayload<DiplomacyOfferClosed> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var closed = payload.What;
                GameThread.RunSafe(() => Closed(closed), context: "CoopDiplomacyPatch: offer closed by the server");
            }
        }
    }
}
