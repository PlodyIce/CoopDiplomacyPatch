using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Common;
using Common.Messaging;
using CoopDiplomacyPatch.Messages;
using LiteNetLib;
using TaleWorlds.CampaignSystem;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// The server sends what Diplomacy keeps besides war exhaustion, its pacts, expansionism,
    /// cooldowns and rebel factions, to every player whenever it has changed, and to a player who
    /// joins, along with the war exhaustion. It looks once a second: those change rarely, and in many
    /// places of Diplomacy.
    /// </summary>
    internal static class DiplomacyStateSync
    {
        private const int CheckIntervalMs = 1000;

        // The broker keeps only weak references to its subscribers.
        private static readonly Receiver Handlers = new Receiver();

        private static int _nextCheck;
        private static string _sentFingerprint;
        private static int _sent;
        private static bool _applied;
        private static bool _unsetLogged;

        public static void Subscribe() => MessageBroker.Instance.Subscribe<DiplomacyState>(Handlers.OnState);

        public static void OnSessionStarted()
        {
            _sentFingerprint = null;
            _applied = false;
        }

        public static void OnSessionEnded()
        {
            _sentFingerprint = null;
            _applied = false;
        }

        public static void Tick()
        {
            if (!CoopSession.IsServer || unchecked(Environment.TickCount - _nextCheck) < 0) return;
            _nextCheck = unchecked(Environment.TickCount + CheckIntervalMs);
            var network = CoopSession.Network;
            if (network == null || Campaign.Current == null) return;
            var state = DiplomacyManagers.Read();
            if (state == null) return;
            var fingerprint = Fingerprint(state);
            if (fingerprint == _sentFingerprint) return;
            _sentFingerprint = fingerprint;
            network.SendAll(state);
            if (_sent++ == 0)
                Log.Info($"server: sent Diplomacy's pacts, expansionism and cooldowns to the players, and will again whenever they change: {DiplomacyManagers.Describe(state)}");
            Log.Detail($"server: sent {DiplomacyManagers.Describe(state)}");
        }

        /// <summary>On the server: sends Diplomacy's state to a player who has just asked for the war exhaustion.</summary>
        public static void SendTo(NetPeer peer)
        {
            var network = CoopSession.Network;
            var state = network == null || Campaign.Current == null ? null : DiplomacyManagers.Read();
            if (state == null) return;
            network.Send(peer, state);
            Log.Info($"server: sent Diplomacy's pacts, expansionism and cooldowns to player {peer.Id}");
        }

        // The same text for the same state, whatever order Diplomacy keeps it in.
        private static string Fingerprint(DiplomacyState state)
        {
            var text = new StringBuilder();
            foreach (var pact in (state.Pacts ?? new List<DiplomacyPactEntry>()).OrderBy(pact => pact.Kingdom1, StringComparer.Ordinal).ThenBy(pact => pact.Kingdom2, StringComparer.Ordinal).ThenBy(pact => pact.Start))
                text.Append(pact.Kingdom1).Append('+').Append(pact.Kingdom2).Append(' ').Append(pact.Start).Append('-').Append(pact.End).Append(';');
            text.Append('|');
            foreach (var value in (state.Expansionism ?? new List<DiplomacyValueEntry>()).OrderBy(value => value.Key, StringComparer.Ordinal))
                text.Append(value.Key).Append('=').Append(value.Value.ToString("R", CultureInfo.InvariantCulture)).Append(';');
            foreach (var times in new[] { state.AllianceFormed, state.FiefReturned, state.PeaceProposed })
            {
                text.Append('|');
                foreach (var time in (times ?? new List<DiplomacyTimeEntry>()).OrderBy(time => time.Key, StringComparer.Ordinal))
                    text.Append(time.Key).Append('=').Append(time.Time).Append(';');
            }
            text.Append('|').Append(RebelFactions.Fingerprint(state));
            return text.ToString();
        }

        // Messages arrive on Coop's network thread; the game's state is only touched on the game thread.
        private sealed class Receiver
        {
            public void OnState(MessagePayload<DiplomacyState> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var state = payload.What;
                GameThread.RunSafe(() =>
                {
                    // Before the campaign map has come up the game may still be loading; the state
                    // comes again with the war exhaustion it asks for then.
                    if (!WarExhaustionSync.MapSeen) return;
                    if (!DiplomacyManagers.Apply(state, quiet: !_applied, out var unknown, out var pactsChanged, out var factionsChanged))
                    {
                        if (!_unsetLogged)
                        {
                            _unsetLogged = true;
                            Log.Warn("client: Diplomacy has not set up its pacts and expansionism in this game, so the server's cannot be shown");
                        }
                        return;
                    }
                    if (unknown > 0)
                        Log.Warn($"client: Diplomacy's state from the server names {unknown} kingdoms, factions or settlements this game does not have");
                    if (!_applied)
                        Log.Info($"client: took over Diplomacy's pacts, expansionism and cooldowns from the server: {DiplomacyManagers.Describe(state)}");
                    else if (factionsChanged)
                        Log.Info($"client: took over the server's {RebelFactions.Describe(state)}");
                    Log.Detail($"client: took over {DiplomacyManagers.Describe(state)}");
                    _applied = true;
                    // A pact's buttons in the open diplomacy panel follow the pacts, and the kingdoms
                    // listed there whether they are rebels.
                    if (pactsChanged || factionsChanged) RulerActions.RefreshDiplomacyPanel();
                }, context: "CoopDiplomacyPatch: Diplomacy's state from the server");
            }
        }
    }
}
