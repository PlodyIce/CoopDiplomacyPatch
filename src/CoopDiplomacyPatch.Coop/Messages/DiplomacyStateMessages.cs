using System.Collections.Generic;
using Common.Messaging;
using ProtoBuf;

namespace CoopDiplomacyPatch.Messages
{
    // Coop tells message types apart by a hash of their full name, on both sides:
    // never rename these types or move them to another namespace.

    /// <summary>
    /// What Diplomacy keeps besides war exhaustion: its non-aggression pacts, the expansionism of
    /// kingdoms and its cooldowns. It replaces what a player's game has. Kingdoms and settlements
    /// are named by their string ids, times in CampaignTime ticks.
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
