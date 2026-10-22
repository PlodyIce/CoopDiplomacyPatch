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
    /// human player in single player; on a server the ruler is asked in the ruler's own game. An
    /// offer to a ruler who is not online, or who does not answer in time, is declined. A peace that
    /// Diplomacy lets the player only accept is made at once, and the players are told, as when war
    /// exhaustion forces it.
    /// </summary>
    internal static class DiplomacyOffers
    {
        private const int AnswerSeconds = 120;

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

        // While the server carries out a player's request, which may turn into an offer: who asked,
        // and what came of it.
        private static NetPeer _requester;
        private static int _requestId;
        private static (DiplomacyActionOutcome Outcome, string Reason)? _requestOutcome;

        private sealed class Offer
        {
            public int Id;
            public DiplomacyOfferKind Kind;
            public Kingdom From;
            public Kingdom To;
            public object[] PeaceArguments;
            public NetPeer Ruler;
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
            MessageBroker.Instance.Subscribe<DiplomacyOfferAnswer>(Handlers.OnAnswer);
        }

        public static void OnSessionEnded() => Pending.Clear();

        /// <summary>On the server: an offer whose ruler has not answered in time is declined.</summary>
        public static void Tick()
        {
            if (Pending.Count == 0 || !CoopSession.IsServer) return;
            foreach (var offer in Pending.Where(offer => unchecked(Environment.TickCount - offer.Deadline) >= 0).ToList())
            {
                Pending.Remove(offer);
                Decline(offer, PeaceNotice.Text("{=cdp_offer_unanswered}The ruler of {KINGDOM} did not answer.", ("KINGDOM", offer.To.Name)));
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
            offer.Deadline = unchecked(Environment.TickCount + AnswerSeconds * 1000);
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

        private static void Accept(Offer offer)
        {
            var from = offer.From;
            var to = offer.To;
            if (from.IsEliminated || to.IsEliminated
                || (offer.Kind == DiplomacyOfferKind.Peace ? !from.IsAtWarWith(to) : from.IsAtWarWith(to) || HasPact(from, to)))
            {
                Log.Info($"server: the ruler of {to.StringId} accepted {Describe(offer.Kind)} with {from.StringId}, which no longer fits the state of things");
                Tell(offer, DiplomacyActionOutcome.Refused, PeaceNotice.Text("{=cdp_offer_outdated}Things have changed since the offer was made."));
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

        private static void Report(DiplomacyActionOutcome outcome, string reason)
        {
            if (_requester != null) _requestOutcome = (outcome, reason);
        }

        private static Offer Find(DiplomacyOfferKind kind, Kingdom from, Kingdom to) =>
            Pending.FirstOrDefault(offer => offer.Kind == kind && offer.From == from && offer.To == to);

        private static string Describe(DiplomacyOfferKind kind) => kind == DiplomacyOfferKind.Peace ? "peace" : "a non-aggression pact";

        // In the ruler's game: the question Diplomacy would ask in single player.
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
            lines.Add(PeaceNotice.Text("{=cdp_offer_time}Without an answer within {SECONDS} seconds, the server takes it for a no.", ("SECONDS", offer.Seconds)));
            InformationManager.ShowInquiry(new InquiryData(title, string.Join("\n\n", lines), true, true,
                PeaceNotice.Text("{=cdp_accept}Accept"), PeaceNotice.Text("{=cdp_decline}Decline"),
                () => SendAnswer(offer.OfferId, true), () => SendAnswer(offer.OfferId, false)));
            Log.Info($"client: {offer.FromKingdom} offers {Describe((DiplomacyOfferKind)offer.Kind)} to {offer.ToKingdom}; asked the player");
        }

        private static void SendAnswer(int offerId, bool accept)
        {
            CoopSession.Network?.SendAll(new DiplomacyOfferAnswer { Protocol = MessageTypes.Protocol, OfferId = offerId, Accept = accept });
            Log.Info($"client: the player {(accept ? "accepted" : "declined")} offer {offerId}");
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
                GameThread.RunSafe(() => Show(offer), context: "CoopDiplomacyPatch: offer from the server");
            }

            public void OnAnswer(MessagePayload<DiplomacyOfferAnswer> payload)
            {
                if (!CoopSession.IsServer || !(payload.Who is NetPeer peer) || payload.What == null) return;
                var answer = payload.What;
                GameThread.RunSafe(() => Answer(peer, answer), context: "CoopDiplomacyPatch: answer to an offer");
            }
        }
    }
}
