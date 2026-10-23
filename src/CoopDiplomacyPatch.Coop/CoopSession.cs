using System;
using Common;
using Common.Network;
using Common.Serialization;
using CoopDiplomacyPatch.Messages;
using GameInterface;
using GameInterface.Services.Heroes.Extensions;
using GameInterface.Services.ObjectManager;
using GameInterface.Services.Players;
using LiteNetLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>Whether this game is in a Coop session, and on which side; and who the players are.</summary>
    internal static class CoopSession
    {
        // Kept as object: comparing Autofac's ILifetimeScope itself would need Microsoft.Bcl.AsyncInterfaces to build.
        private static object _container;

        // Coop's own way to run code for one player on the server, as for the player's quests.
        private static readonly Type SubstitutionScope =
            Type.GetType("GameInterface.Services.Heroes.Patches.MainHeroSubstitutionScope, GameInterface", throwOnError: false);

        public static bool IsServer => ContainerProvider.TryGetContainer(out _) && ModInformation.IsServer;

        public static bool IsClient => ContainerProvider.TryGetContainer(out _) && !ModInformation.IsServer;

        public static INetwork Network { get; private set; }

        /// <summary>
        /// Whether a hero is a player's, connected or not. Diplomacy asks the game whether a hero is
        /// the human player, which in Coop is only so while the player's hero leads a party.
        /// </summary>
        public static bool IsPlayer(Hero hero) => hero != null && hero.IsPlayerHero();

        /// <summary>On the server: the hero and party of the player behind a connection.</summary>
        public static bool TryGetPlayer(NetPeer peer, out Hero hero, out MobileParty party)
        {
            hero = null;
            party = null;
            if (peer == null || !ContainerProvider.TryResolve(out IPlayerManager players) || !ContainerProvider.TryResolve(out IObjectManager objects)
                || !players.TryGetPlayer(peer, out var player) || !objects.TryGetObject(player.HeroId, out hero))
                return false;
            objects.TryGetObject(player.MobilePartyId, out party);
            return true;
        }

        /// <summary>On the server: the connection of the player a hero belongs to, while that player is online.</summary>
        public static bool TryGetPeer(Hero hero, out NetPeer peer)
        {
            peer = null;
            if (hero == null || !ContainerProvider.TryResolve(out IPlayerManager players) || !ContainerProvider.TryResolve(out IObjectManager objects))
                return false;
            foreach (var player in players.Players)
            {
                if (objects.TryGetObject(player.HeroId, out Hero playerHero) && playerHero == hero)
                    return players.IsConnected(player) && players.TryGetPeer(player.ControllerId, out peer);
            }
            return false;
        }

        /// <summary>
        /// On the server: until disposed, the game takes a player's hero, clan and party for its own
        /// player, which is how Diplomacy's actions know who acts and who pays. Null if this version
        /// of Coop has no such scope.
        /// </summary>
        public static IDisposable AsPlayer(Hero hero, MobileParty party) =>
            SubstitutionScope == null ? null : (IDisposable)Activator.CreateInstance(SubstitutionScope, hero, party);

        /// <summary>Coop builds a container for every session and drops it when the session ends.</summary>
        public static void Poll()
        {
            ContainerProvider.TryGetContainer(out var scope);
            object container = scope;
            if (ReferenceEquals(container, _container)) return;

            if (_container != null)
            {
                Log.Info("Coop session ended");
                WarExhaustionSync.OnSessionEnded();
                DiplomacyStateSync.OnSessionEnded();
                RulerActions.OnSessionEnded();
                DiplomacyOffers.OnSessionEnded();
                RebelFactions.OnSessionEnded();
                CivilWarNotices.OnSessionEnded();
                Notices.OnSessionEnded();
            }
            _container = container;
            Network = null;
            if (container == null) return;

            if (ContainerProvider.TryResolve(out INetwork network))
                Network = network;
            // Coop finds message types by scanning the loaded libraries when a session
            // starts. Registering them as well covers a session that started first.
            try
            {
                if (ContainerProvider.TryResolve(out ISerializableTypeMapper mapper))
                    mapper.AddTypes(MessageTypes.All);
            }
            catch (Exception e)
            {
                Log.Error("could not register the message types with Coop: " + e.Message);
            }
            Log.Info("Coop session started as " + (ModInformation.IsServer ? "server" : "client"));
            WarExhaustionSync.OnSessionStarted();
            DiplomacyStateSync.OnSessionStarted();
        }
    }
}
