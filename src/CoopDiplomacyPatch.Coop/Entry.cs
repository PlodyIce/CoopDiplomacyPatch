using System;
using System.Reflection;
using Common;
using HarmonyLib;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>Started by <c>BridgeLoader</c> once Coop and Diplomacy are both loaded.</summary>
    public static class Entry
    {
        /// <summary>Binds to Diplomacy, patches it and listens for messages; returns what to run every frame.</summary>
        public static Action Start(Assembly diplomacy)
        {
            Reflect.BindGame();
            WarExhaustion.Bind(diplomacy);
            DiplomacyManagers.Bind(diplomacy);
            RulerActions.Bind(diplomacy);
            DiplomacyOffers.Bind(diplomacy);
            RebelFactions.Bind(diplomacy);
            DiplomacyPatches.Apply(new Harmony("coopdiplomacypatch"));
            WarExhaustionSync.Subscribe();
            DiplomacyStateSync.Subscribe();
            RulerActions.Subscribe();
            DiplomacyOffers.Subscribe();
            CivilWarNotices.Subscribe();
            ConsoleCommands.OfferPeace = DiplomacyOffers.OfferPeaceCommand;
            ConsoleCommands.StartCivilWar = CivilWarCommands.StartCommand;
            ConsoleCommands.EndCivilWar = CivilWarCommands.EndCommand;
            Log.Info($"started with {diplomacy.GetName().Name} and Coop {ModInformation.BuildVersion}");
            return Tick;
        }

        private static void Tick()
        {
            CoopSession.Poll();
            WarExhaustionSync.Tick();
            DiplomacyStateSync.Tick();
            DiplomacyOffers.Tick();
            Notices.Tick();
            CivilWarNotices.Tick();
        }
    }
}
