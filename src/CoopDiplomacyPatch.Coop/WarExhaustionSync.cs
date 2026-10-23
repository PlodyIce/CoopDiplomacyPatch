using System;
using System.Collections.Generic;
using Common;
using Common.Messaging;
using CoopDiplomacyPatch.Messages;
using LiteNetLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// The server sends its war exhaustion to every player whenever it changes, and to a player
    /// who asks for it. A player asks once the campaign map is up, and again every few seconds
    /// until the answer has arrived. A peace that war exhaustion forced is told to all players;
    /// those of the two kingdoms see it. The single events of a war, the war report's tooltips,
    /// go only to a player who opens the report.
    /// </summary>
    internal static class WarExhaustionSync
    {
        // Diplomacy changes every war at once on a new day; this gathers such a burst into one message.
        private const int SendDelayMs = 500;
        private const int RequestRetryMs = 5000;

        // The broker keeps only weak references to its subscribers.
        private static readonly Receiver Handlers = new Receiver();

        private static bool _changed;
        private static int _changedAt;
        private static int _sent;

        private static bool _mapSeen;
        private static bool _received;
        private static int _requests;
        private static int _nextRequest;
        private static bool _offLogged;

        // The war report open in a player's game, and the PairKey of its war.
        private static WeakReference _warReport;
        private static string _warReportPair;

        /// <summary>In a player's game: whether the campaign map has come up in this session.</summary>
        internal static bool MapSeen => _mapSeen;

        public static void Subscribe()
        {
            MessageBroker.Instance.Subscribe<WarExhaustionRequest>(Handlers.OnRequest);
            MessageBroker.Instance.Subscribe<WarExhaustionState>(Handlers.OnState);
            MessageBroker.Instance.Subscribe<WarExhaustionEventsRequest>(Handlers.OnEventsRequest);
            MessageBroker.Instance.Subscribe<WarExhaustionEvents>(Handlers.OnEvents);
            MessageBroker.Instance.Subscribe<WarExhaustionPeace>(Handlers.OnPeace);
        }

        public static void MarkChanged()
        {
            if (_changed) return;
            _changed = true;
            _changedAt = Environment.TickCount;
        }

        // The server's first message goes out once Diplomacy has set up war exhaustion after the
        // campaign loaded (OnAfterSaveLoaded), not before, when it would still say there is none.
        public static void OnSessionStarted()
        {
            _mapSeen = false;
            _received = false;
            _requests = 0;
            _nextRequest = Environment.TickCount;
        }

        public static void OnSessionEnded()
        {
            _changed = false;
            _mapSeen = false;
            _received = false;
            _warReport = null;
            WarExhaustion.Forget();
        }

        /// <summary>
        /// In a player's game, when Diplomacy has opened the war report: unless this game has the
        /// server's current events of the war, it asks for them and refreshes the report once they
        /// are here. Until then the report shows the server's rows without tooltips.
        /// </summary>
        public static void OnWarReportOpened(object report, Kingdom opposingKingdom)
        {
            var kingdom = Clan.PlayerClan?.Kingdom;
            var network = CoopSession.Network;
            if (!CoopSession.IsClient || network == null || kingdom == null || opposingKingdom == null) return;
            _warReport = new WeakReference(report);
            _warReportPair = WarExhaustion.PairKey(kingdom.StringId, opposingKingdom.StringId);
            if (WarExhaustion.HasCurrentEvents(kingdom, opposingKingdom)) return;
            network.SendAll(new WarExhaustionEventsRequest { Protocol = MessageTypes.Protocol, Kingdom1 = kingdom.StringId, Kingdom2 = opposingKingdom.StringId });
            Log.Info($"client: asked the server for the events of the war of {kingdom.StringId} and {opposingKingdom.StringId}, for the war report");
        }

        public static void OnWarReportClosed(object report)
        {
            if (ReferenceEquals(_warReport?.Target, report)) _warReport = null;
        }

        public static void Tick()
        {
            if (CoopSession.IsServer) SendIfChanged();
            else if (CoopSession.IsClient) RequestUntilReceived();
        }

        /// <summary>On the server, from ApplyPeaceInternal's arguments: tells all players about a peace war exhaustion forced.</summary>
        public static void TellPeace(object[] applyPeaceInternalArguments)
        {
            var network = CoopSession.Network;
            if (!CoopSession.IsServer || network == null) return;
            try
            {
                var peace = WarExhaustion.DescribePeace(applyPeaceInternalArguments);
                network.SendAll(peace);
                Log.Info($"server: war exhaustion made {peace.KingdomMakingPeace} make peace with {peace.OtherKingdom}" + (peace.IsTie ? " in a tie" : string.Empty) + "; players told");
            }
            catch (Exception e)
            {
                Log.Error("server: a peace from war exhaustion could not be told to the players: " + BridgeLoader.Describe(e));
            }
        }

        private static void SendIfChanged()
        {
            if (!_changed || unchecked(Environment.TickCount - _changedAt) < SendDelayMs) return;
            // Nothing to send before the server's campaign is loaded; the change waits for it.
            var network = CoopSession.Network;
            if (network == null || Campaign.Current == null) return;
            _changed = false;
            var state = Snapshot();
            network.SendAll(state);
            if (_sent++ == 0)
                Log.Info($"server: sent war exhaustion of {state.Pairs.Count} wars to the players, and will again whenever it changes");
            Log.Detail($"server: sent {Describe(state.Pairs)}");
        }

        private static void RequestUntilReceived()
        {
            if (!_mapSeen)
            {
                if (Campaign.Current == null || !(Game.Current?.GameStateManager?.ActiveState is MapState)) return;
                _mapSeen = true;
            }
            if (_received || unchecked(Environment.TickCount - _nextRequest) < 0) return;
            var network = CoopSession.Network;
            if (network == null) return;
            _nextRequest = unchecked(Environment.TickCount + RequestRetryMs);
            _requests++;
            network.SendAll(new WarExhaustionRequest { Protocol = MessageTypes.Protocol });
            Log.Info($"client: asked the server for its war exhaustion (attempt {_requests})");
        }

        private static WarExhaustionState Snapshot() =>
            new WarExhaustionState { Protocol = MessageTypes.Protocol, Pairs = WarExhaustion.Read() };

        private static string Describe(List<WarExhaustionPair> pairs) =>
            pairs.Count == 0 ? "no wars" : string.Join("; ", pairs.ConvertAll(p =>
                $"{p.Kingdom1} {p.Value1:0.##} / {p.Kingdom2} {p.Value2:0.##}" + (p.Victor != 0 ? $" victor {p.Victor}" : string.Empty)));

        // Messages arrive on Coop's network thread; the game's state is only touched on the game thread.
        private sealed class Receiver
        {
            public void OnRequest(MessagePayload<WarExhaustionRequest> payload)
            {
                if (!CoopSession.IsServer || !(payload.Who is NetPeer peer)) return;
                GameThread.RunSafe(() =>
                {
                    var network = CoopSession.Network;
                    if (network == null || Campaign.Current == null) return;
                    var state = Snapshot();
                    network.Send(peer, state);
                    Log.Info($"server: sent war exhaustion of {state.Pairs.Count} wars to player {peer.Id} on request");
                    DiplomacyStateSync.SendTo(peer);
                }, context: "CoopDiplomacyPatch: war exhaustion request");
            }

            public void OnState(MessagePayload<WarExhaustionState> payload)
            {
                if (!CoopSession.IsClient) return;
                var pairs = payload.What?.Pairs ?? new List<WarExhaustionPair>();
                GameThread.RunSafe(() =>
                {
                    // Before the campaign map has come up the game may still be loading; it asks itself then.
                    if (!_mapSeen) return;
                    var applied = WarExhaustion.Apply(pairs, out var unknown);
                    if (applied < 0)
                    {
                        if (!_offLogged)
                        {
                            _offLogged = true;
                            Log.Warn("client: war exhaustion is switched off in this game's Diplomacy settings, so the server's values cannot be shown");
                        }
                        _received = true;
                        return;
                    }
                    if (unknown > 0)
                        Log.Warn($"client: {unknown} wars from the server name kingdoms this game does not have");
                    if (!_received)
                    {
                        Log.Info($"client: took over the server's war exhaustion of {applied} wars");
                        var kingdom = Clan.PlayerClan?.Kingdom;
                        Log.Info(kingdom == null
                            ? "client: the player's clan is in no kingdom, so Diplomacy's map gauge has nothing to show"
                            : $"client: the player's kingdom is {kingdom.StringId}; its wars: {Describe(pairs.FindAll(p => p.Kingdom1 == kingdom.StringId || p.Kingdom2 == kingdom.StringId))}");
                    }
                    Log.Detail($"client: took over {Describe(pairs)}");
                    _received = true;
                }, context: "CoopDiplomacyPatch: war exhaustion from the server");
            }

            public void OnEventsRequest(MessagePayload<WarExhaustionEventsRequest> payload)
            {
                if (!CoopSession.IsServer || !(payload.Who is NetPeer peer) || payload.What == null) return;
                var request = payload.What;
                GameThread.RunSafe(() =>
                {
                    var network = CoopSession.Network;
                    if (network == null || Campaign.Current == null) return;
                    var reply = WarExhaustion.ReadEvents(request.Kingdom1, request.Kingdom2);
                    network.Send(peer, reply);
                    Log.Info(reply.HasEvents
                        ? $"server: sent {reply.Events.Count} events of the war of {reply.Kingdom1} and {reply.Kingdom2} to player {peer.Id}"
                        : $"server: player {peer.Id} asked for the events of the war of {request.Kingdom1} and {request.Kingdom2}; Diplomacy keeps none for it");
                }, context: "CoopDiplomacyPatch: war events request");
            }

            public void OnEvents(MessagePayload<WarExhaustionEvents> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var reply = payload.What;
                GameThread.RunSafe(() =>
                {
                    if (!_mapSeen) return;
                    if (!WarExhaustion.ApplyEvents(reply, out var pairKey))
                    {
                        if (!reply.HasEvents)
                            Log.Info($"client: the server keeps no events of the war of {reply.Kingdom1} and {reply.Kingdom2}, so the war report has no tooltips");
                        return;
                    }
                    Log.Info($"client: took over {reply.Events?.Count ?? 0} events of the war of {reply.Kingdom1} and {reply.Kingdom2}");
                    if (pairKey == _warReportPair && _warReport?.Target is ViewModel report)
                        report.RefreshValues();
                }, context: "CoopDiplomacyPatch: war events from the server");
            }

            public void OnPeace(MessagePayload<WarExhaustionPeace> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var peace = payload.What;
                GameThread.RunSafe(() =>
                {
                    if (!_mapSeen) return;
                    var concerned = PeaceNotice.ShowIfConcerned(peace);
                    Log.Info($"client: war exhaustion made {peace.KingdomMakingPeace} make peace with {peace.OtherKingdom}" + (concerned ? "; the player is told" : string.Empty));
                }, context: "CoopDiplomacyPatch: peace from war exhaustion");
            }
        }
    }
}
