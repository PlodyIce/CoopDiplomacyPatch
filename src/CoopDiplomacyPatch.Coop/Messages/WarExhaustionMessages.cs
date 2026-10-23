using System;
using System.Collections.Generic;
using Common.Messaging;
using ProtoBuf;

namespace CoopDiplomacyPatch.Messages
{
    // Coop tells message types apart by a hash of their full name, on both sides:
    // never rename these types or move them to another namespace.

    /// <summary>A player asks the server for its war exhaustion, once the player's campaign map is up.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionRequest : IEvent
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }
    }

    /// <summary>The server's war exhaustion of every war. It replaces what a player's game has.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionState : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public List<WarExhaustionPair> Pairs { get; set; }
    }

    /// <summary>
    /// One war as Diplomacy records it. Kingdom 1 is the kingdom the server keeps first,
    /// so values, victor, rates and breakdown read from its side.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionPair
    {
        [ProtoMember(1)]
        public string Kingdom1 { get; set; }

        [ProtoMember(2)]
        public string Kingdom2 { get; set; }

        [ProtoMember(3)]
        public float Value1 { get; set; }

        [ProtoMember(4)]
        public float Value2 { get; set; }

        /// <summary>Diplomacy's VictoriousFactionType: 0 none, 1 kingdom 1, 2 kingdom 2, 3 both.</summary>
        [ProtoMember(5)]
        public int Victor { get; set; }

        /// <summary>Diplomacy's ActiveQuestState, which only story mode sets.</summary>
        [ProtoMember(6)]
        public int QuestState { get; set; }

        [ProtoMember(7)]
        public bool HasRates { get; set; }

        [ProtoMember(8)]
        public float Rate1 { get; set; }

        [ProtoMember(9)]
        public float Rate2 { get; set; }

        /// <summary>The rows of the war report: where the exhaustion came from.</summary>
        [ProtoMember(10)]
        public List<WarExhaustionBreakdownEntry> Breakdown { get; set; }

        /// <summary>
        /// A fingerprint of Diplomacy's list of single events of this war, 0 without a list. A
        /// player's game compares it with the one of the events it fetched for the war report.
        /// </summary>
        [ProtoMember(11)]
        public int EventsVersion { get; set; }
    }

    /// <summary>One row of the war report, as Diplomacy's WarExhaustionBreakdown has it, without the list of events.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionBreakdownEntry
    {
        /// <summary>Diplomacy's WarExhaustionType: casualties, raids, sieges, war duration and so on.</summary>
        [ProtoMember(1)]
        public int Type { get; set; }

        [ProtoMember(2)]
        public int Count1 { get; set; }

        [ProtoMember(3)]
        public int Count2 { get; set; }

        [ProtoMember(4)]
        public float Exhaustion1 { get; set; }

        [ProtoMember(5)]
        public float Exhaustion2 { get; set; }
    }

    /// <summary>A player asks the server for the single events of one war, when the war report opens.</summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionEventsRequest : IEvent
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public string Kingdom1 { get; set; }

        [ProtoMember(3)]
        public string Kingdom2 { get; set; }
    }

    /// <summary>
    /// The single events of one war, which Diplomacy shows as the tooltips of the war report's rows.
    /// Kingdom 1 is the kingdom the server keeps first, so the events read from its side.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionEvents : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        [ProtoMember(2)]
        public string Kingdom1 { get; set; }

        [ProtoMember(3)]
        public string Kingdom2 { get; set; }

        /// <summary>False when the server keeps no list of events for this war, or could not send it.</summary>
        [ProtoMember(4)]
        public bool HasEvents { get; set; }

        /// <summary>The fingerprint of the list, as <see cref="WarExhaustionPair.EventsVersion"/> names it.</summary>
        [ProtoMember(5)]
        public int Version { get; set; }

        [ProtoMember(6)]
        public List<WarExhaustionEventEntry> Events { get; set; }
    }

    /// <summary>
    /// One of Diplomacy's event records. Which fields are set depends on the kind; names are the
    /// server's texts, settlements, heroes and kingdoms their string ids.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionEventEntry
    {
        /// <summary>A <see cref="WarExhaustionEventKind"/>.</summary>
        [ProtoMember(1)]
        public int Kind { get; set; }

        /// <summary>In CampaignTime ticks.</summary>
        [ProtoMember(2)]
        public long Date { get; set; }

        [ProtoMember(3)]
        public int Value1 { get; set; }

        [ProtoMember(4)]
        public float Exhaustion1 { get; set; }

        [ProtoMember(5)]
        public int Value2 { get; set; }

        [ProtoMember(6)]
        public float Exhaustion2 { get; set; }

        /// <summary>The name of side 1's party or kingdom, or the one name of an event that has only one.</summary>
        [ProtoMember(7)]
        public string Name1 { get; set; }

        [ProtoMember(8)]
        public string Name2 { get; set; }

        /// <summary>The settlement, the raided village's settlement or the hero of the event.</summary>
        [ProtoMember(9)]
        public string ObjectId { get; set; }

        /// <summary>An occupation's two kingdoms, as Diplomacy stored them.</summary>
        [ProtoMember(10)]
        public string Kingdom1 { get; set; }

        [ProtoMember(11)]
        public string Kingdom2 { get; set; }

        /// <summary>Days of war: whether side 1 is occupied.</summary>
        [ProtoMember(12)]
        public bool Occupied1 { get; set; }

        [ProtoMember(13)]
        public bool Occupied2 { get; set; }

        [ProtoMember(14)]
        public bool DiminishingReturns { get; set; }

        /// <summary>Summed-up casualties: the date the sum ends, in CampaignTime ticks.</summary>
        [ProtoMember(15)]
        public long EndDate { get; set; }

        /// <summary>A hero's death: the game's KillCharacterActionDetail.</summary>
        [ProtoMember(16)]
        public int DeathDetail { get; set; }
    }

    /// <summary>Diplomacy's kinds of event records, as <see cref="WarExhaustionEventEntry.Kind"/> sends them.</summary>
    internal enum WarExhaustionEventKind
    {
        Daily = 1,
        SummaryCasualty = 2,
        BattleCasualty = 3,
        CaravanRaid = 4,
        Raid = 5,
        Siege = 6,
        HeroImprisoned = 7,
        HeroPerished = 8,
        Occupied = 9,
        Divine = 10,
    }

    /// <summary>
    /// War exhaustion made a kingdom end a war. The server has made the peace already;
    /// this tells the players of both kingdoms what Diplomacy would have shown in a dialog.
    /// </summary>
    [ProtoContract(SkipConstructor = true)]
    public sealed class WarExhaustionPeace : IServerToClientCommand
    {
        [ProtoMember(1)]
        public int Protocol { get; set; }

        /// <summary>The exhausted kingdom, which made the peace; in a tie, either.</summary>
        [ProtoMember(2)]
        public string KingdomMakingPeace { get; set; }

        [ProtoMember(3)]
        public string OtherKingdom { get; set; }

        [ProtoMember(4)]
        public bool IsTie { get; set; }

        [ProtoMember(5)]
        public int Gold { get; set; }

        [ProtoMember(6)]
        public int Influence { get; set; }

        /// <summary>War reparations, from the kingdom making peace to the other when positive, the other way when negative.</summary>
        [ProtoMember(7)]
        public int Reparations { get; set; }

        /// <summary>Daily tribute, from the kingdom making peace to the other when positive, the other way when negative.</summary>
        [ProtoMember(8)]
        public int DailyTribute { get; set; }

        /// <summary>String ids of the settlements given back to the other kingdom.</summary>
        [ProtoMember(9)]
        public List<string> FiefsReturned { get; set; }

        [ProtoMember(10)]
        public bool KingdomMakingPeaceDestroyed { get; set; }

        [ProtoMember(11)]
        public bool OtherKingdomDestroyed { get; set; }
    }

    internal static class MessageTypes
    {
        public const int Protocol = 7;

        public static readonly Type[] All =
        {
            typeof(WarExhaustionRequest), typeof(WarExhaustionState), typeof(WarExhaustionPair),
            typeof(WarExhaustionBreakdownEntry), typeof(WarExhaustionEventsRequest), typeof(WarExhaustionEvents),
            typeof(WarExhaustionEventEntry), typeof(WarExhaustionPeace),
            typeof(DiplomacyState), typeof(DiplomacyPactEntry), typeof(DiplomacyValueEntry), typeof(DiplomacyTimeEntry),
            typeof(DiplomacyRebelFactionEntry),
            typeof(DiplomacyActionRequest), typeof(DiplomacyActionResult), typeof(DiplomacyOffer), typeof(DiplomacyOfferAnswer),
            typeof(DiplomacyOfferShown), typeof(DiplomacyOfferClosed),
            typeof(CivilWarNotice),
        };
    }
}
