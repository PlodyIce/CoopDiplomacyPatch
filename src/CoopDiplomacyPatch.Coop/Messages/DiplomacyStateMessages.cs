using System.Collections.Generic;
using Common.Messaging;
using ProtoBuf;

namespace CoopDiplomacyPatch.Messages
{
    // Coop tells message types apart by a hash of their full name, on both sides:
    // never rename these types or move them to another namespace.

    /// <summary>
    /// What Diplomacy keeps besides war exhaustion: its non-aggression pacts, the expansionism of
    /// kingdoms, its cooldowns and its rebel factions. It replaces what a player's game has.
    /// Kingdoms, clans and settlements are named by their string ids, times in CampaignTime ticks.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyState : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        /// <summary>The pacts in force; Diplomacy keeps ended ones as well, which are left out.</summary>
        [ProtoMember(2)]
        public List<DiplomacyPactEntry> Pacts { get; set; }

        /// <summary>By the string id of the kingdom, or of another faction Diplomacy counts.</summary>
        [ProtoMember(3)]
        public List<DiplomacyValueEntry> Expansionism { get; set; }

        /// <summary>When two kingdoms last formed an alliance, under Diplomacy's key of their two string ids.</summary>
        [ProtoMember(4)]
        public List<DiplomacyTimeEntry> AllianceFormed { get; set; }

        /// <summary>When a fief was last handed back, by the settlement's string id.</summary>
        [ProtoMember(5)]
        public List<DiplomacyTimeEntry> FiefReturned { get; set; }

        /// <summary>When a kingdom last had a proposal of peace turned down, by the kingdom's string id.</summary>
        [ProtoMember(6)]
        public List<DiplomacyTimeEntry> PeaceProposed { get; set; }

        /// <summary>The rebel factions of every kingdom, those at war included.</summary>
        [ProtoMember(7)]
        public List<DiplomacyRebelFactionEntry> RebelFactions { get; set; }

        /// <summary>Rebel kingdoms whose rebellion has failed, which Diplomacy still counts as rebels.</summary>
        [ProtoMember(8)]
        public List<string> DeadRebelKingdoms { get; set; }

        /// <summary>When a kingdom last ended a civil war, by the kingdom's string id.</summary>
        [ProtoMember(9)]
        public List<DiplomacyTimeEntry> LastCivilWar { get; set; }
    }

    /// <summary>One of Diplomacy's rebel factions, as its kingdom screen lists it.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyRebelFactionEntry
    {
        /// <summary>Diplomacy's RebelDemandType: 0 secession, 1 abdication.</summary>
        [ProtoMember(1)]
        public int Demand { get; set; }

        /// <summary>The kingdom the faction rises against.</summary>
        [ProtoMember(2)]
        public string Kingdom { get; set; }

        /// <summary>The kingdom of the rebels once they have risen; null before.</summary>
        [ProtoMember(3)]
        public string RebelKingdom { get; set; }

        [ProtoMember(4)]
        public string SponsorClan { get; set; }

        /// <summary>Every clan of the faction, its sponsor first.</summary>
        [ProtoMember(5)]
        public List<string> Clans { get; set; }

        /// <summary>The faction's name, which the server drew at random, in the server's language.</summary>
        [ProtoMember(6)]
        public string Name { get; set; }

        [ProtoMember(7)]
        public bool AtWar { get; set; }

        [ProtoMember(8)]
        public long Started { get; set; }
    }

    /// <summary>A non-aggression pact between two kingdoms.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyPactEntry
    {
        [ProtoMember(1)]
        public string Kingdom1 { get; set; }

        [ProtoMember(2)]
        public string Kingdom2 { get; set; }

        [ProtoMember(3)]
        public long Start { get; set; }

        [ProtoMember(4)]
        public long End { get; set; }
    }

    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyValueEntry
    {
        [ProtoMember(1)]
        public string Key { get; set; }

        [ProtoMember(2)]
        public float Value { get; set; }
    }

    [ProtoContract(SkipConstructor = true)]
    public sealed class DiplomacyTimeEntry
    {
        [ProtoMember(1)]
        public string Key { get; set; }

        [ProtoMember(2)]
        public long Time { get; set; }
    }
}
