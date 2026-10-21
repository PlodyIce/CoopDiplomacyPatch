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
    /// so values, victor and rates read from its side.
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
    }

    internal static class MessageTypes
    {
        public const int Protocol = 1;

        public static readonly Type[] All = { typeof(WarExhaustionRequest), typeof(WarExhaustionState), typeof(WarExhaustionPair) };
    }
}
