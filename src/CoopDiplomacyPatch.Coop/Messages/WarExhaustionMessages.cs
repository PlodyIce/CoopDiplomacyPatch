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
        public const int Protocol = 2;

        public static readonly Type[] All =
        {
            typeof(WarExhaustionRequest), typeof(WarExhaustionState), typeof(WarExhaustionPair),
            typeof(WarExhaustionBreakdownEntry), typeof(WarExhaustionPeace),
        };
    }
}
