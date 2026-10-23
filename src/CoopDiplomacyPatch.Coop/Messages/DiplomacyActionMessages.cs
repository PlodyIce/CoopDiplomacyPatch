using Common.Messaging;
using ProtoBuf;

namespace CoopDiplomacyPatch.Messages
{
    // Coop tells message types apart by a hash of their full name, on both sides:
    // never rename these types or move them to another namespace.

    /// <summary>
    /// A player asks the server to do what one of Diplomacy's buttons does in single player. In the
    /// player's game it would change only that game, as far as Coop let it.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyActionRequest : IEvent
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        /// <summary>Numbers a player's requests, so that the answer finds its request.</summary>
        [ProtoMember(2)]
        public int RequestId { get; set; }

        /// <summary>A <see cref="DiplomacyAction"/>.</summary>
        [ProtoMember(3)]
        public int Action { get; set; }

        /// <summary>The player's kingdom.</summary>
        [ProtoMember(4)]
        public string Kingdom { get; set; }

        /// <summary>The enemy, the ally, the partner of a pact, or the kingdom a fief goes back to.</summary>
        [ProtoMember(5)]
        public string OtherKingdom { get; set; }

        /// <summary>The fief to grant or to hand back.</summary>
        [ProtoMember(6)]
        public string Settlement { get; set; }

        /// <summary>The clan a fief or gold goes to.</summary>
        [ProtoMember(7)]
        public string Clan { get; set; }

        [ProtoMember(8)]
        public int Gold { get; set; }
    }

    /// <summary>The server's answer to a <see cref="DiplomacyActionRequest"/>.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyActionResult : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public int RequestId { get; set; }

        /// <summary>A <see cref="DiplomacyActionOutcome"/>.</summary>
        [ProtoMember(3)]
        public int Outcome { get; set; }

        /// <summary>Why not, in the server's words; Diplomacy's own where it has one.</summary>
        [ProtoMember(4)]
        public string Reason { get; set; }
    }

    /// <summary>The server asks the ruler of a kingdom whether it takes an offer of another kingdom.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyOffer : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public int OfferId { get; set; }

        /// <summary>A <see cref="DiplomacyOfferKind"/>.</summary>
        [ProtoMember(3)]
        public int Kind { get; set; }

        [ProtoMember(4)]
        public string FromKingdom { get; set; }

        [ProtoMember(5)]
        public string ToKingdom { get; set; }

        /// <summary>A peace: what it would cost and give, told as a forced peace is.</summary>
        [ProtoMember(6)]
        public WarExhaustionPeace Peace { get; set; }

        /// <summary>A pact: how many days it would last.</summary>
        [ProtoMember(7)]
        public int Days { get; set; }

        /// <summary>How long the ruler has to answer once the window is open, before the server takes it for a no.</summary>
        [ProtoMember(8)]
        public int Seconds { get; set; }
    }

    /// <summary>
    /// The window of a <see cref="DiplomacyOffer"/> has opened in the ruler's game, which holds it
    /// back during a fight: the time to answer starts.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyOfferShown : IEvent
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public int OfferId { get; set; }
    }

    /// <summary>
    /// The server has closed a <see cref="DiplomacyOffer"/> without the ruler's answer: its window
    /// goes, or never opens.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyOfferClosed : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public int OfferId { get; set; }
    }

    /// <summary>A ruler's answer to a <see cref="DiplomacyOffer"/>.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyOfferAnswer : IEvent
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public int OfferId { get; set; }

        [ProtoMember(3)]
        public bool Accept { get; set; }
    }

    /// <summary>Diplomacy's buttons that the server carries out for a player.</summary>
    internal enum DiplomacyAction
    {
        MakePeace = 1,
        DeclareWar = 2,
        BreakAlliance = 3,
        FormPact = 4,
        ReturnFief = 5,
        GrantFief = 6,
        DonateGold = 7,
    }

    internal enum DiplomacyActionOutcome
    {
        Done = 1,
        Refused = 2,
        /// <summary>The other kingdom is ruled by a player, who has been asked.</summary>
        Asked = 3,
    }

    internal enum DiplomacyOfferKind
    {
        Peace = 1,
        Pact = 2,
    }
}
