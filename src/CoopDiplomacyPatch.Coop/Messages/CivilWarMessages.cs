using Common.Messaging;
using ProtoBuf;

namespace CoopDiplomacyPatch.Messages
{
    // Coop tells message types apart by a hash of their full name, on both sides:
    // never rename these types or move them to another namespace.

    /// <summary>
    /// A step of one of Diplomacy's civil wars on the server, which the players read as Diplomacy
    /// tells the human player in single player. Kingdoms, clans and heroes are named by their string
    /// ids, with their names on the server for a game that does not know them.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class CivilWarNotice : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        /// <summary>A <see cref="CivilWarNoticeKind"/>.</summary>
        [ProtoMember(2)]
        public int Kind { get; set; }

        /// <summary>The kingdom the faction rises against.</summary>
        [ProtoMember(3)]
        public string Kingdom { get; set; }

        [ProtoMember(4)]
        public string KingdomName { get; set; }

        /// <summary>The kingdom of the rebels, once they have risen.</summary>
        [ProtoMember(5)]
        public string RebelKingdom { get; set; }

        /// <summary>Its name now: after a secession that has won, the name of the new kingdom.</summary>
        [ProtoMember(6)]
        public string RebelKingdomName { get; set; }

        /// <summary>The clan that leads the faction.</summary>
        [ProtoMember(7)]
        public string Clan { get; set; }

        [ProtoMember(8)]
        public string ClanName { get; set; }

        /// <summary>Diplomacy's RebelDemandType: 0 secession, 1 abdication.</summary>
        [ProtoMember(9)]
        public int Demand { get; set; }

        /// <summary>The faction's name, which the server drew at random, in the server's language.</summary>
        [ProtoMember(10)]
        public string Faction { get; set; }

        /// <summary>The kingdom's ruler before this step, whose abdication a faction may demand.</summary>
        [ProtoMember(11)]
        public string Ruler { get; set; }

        [ProtoMember(12)]
        public string RulerName { get; set; }

        /// <summary>Its ruler after this step, if it has changed.</summary>
        [ProtoMember(13)]
        public string NewRuler { get; set; }

        [ProtoMember(14)]
        public string NewRulerName { get; set; }
    }

    internal enum CivilWarNoticeKind
    {
        /// <summary>A clan has formed a rebel faction; told to the players of its kingdom.</summary>
        FactionFormed = 1,
        /// <summary>The faction has risen and has a kingdom of its own, at war with the old one.</summary>
        Rebellion = 2,
        /// <summary>The rebellion has failed; its clans are back in the kingdom.</summary>
        Crushed = 3,
        /// <summary>A secession has won; the rebels keep their kingdom.</summary>
        Seceded = 4,
        /// <summary>An abdication has won; the ruler gives up the throne and the kingdom chooses another.</summary>
        Abdicated = 5,
        /// <summary>A new ruler has met an abdication faction's demand, which disbands.</summary>
        Disbanded = 6,
    }
}
