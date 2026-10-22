using System;
using Common;
using Common.Network;
using Common.Serialization;
using CoopDiplomacyPatch.Messages;
using GameInterface;
using GameInterface.Services.Heroes.Extensions;
using TaleWorlds.CampaignSystem;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>Whether this game is in a Coop session, and on which side.</summary>
    internal static class CoopSession
    {
        // Kept as object: comparing Autofac's ILifetimeScope itself would need Microsoft.Bcl.AsyncInterfaces to build.
        private static object _container;

        public static bool IsServer => ContainerProvider.TryGetContainer(out _) && ModInformation.IsServer;

        public static bool IsClient => ContainerProvider.TryGetContainer(out _) && !ModInformation.IsServer;

        public static INetwork Network { get; private set; }

        /// <summary>
        /// Whether a hero is a player's, connected or not. Diplomacy asks the game whether a hero is
        /// the human player, which in Coop is only so while the player's hero leads a party.
        /// </summary>
        public static bool IsPlayer(Hero hero) => hero != null && hero.IsPlayerHero();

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
