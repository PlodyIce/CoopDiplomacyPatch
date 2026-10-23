using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// The server's console commands for Diplomacy's civil wars, to try out what of them reaches the
    /// players' games: one starts a rebellion in a kingdom at once, the other ends one as won or lost.
    /// Diplomacy has commands for neither.
    /// </summary>
    internal static class CivilWarCommands
    {
        /// <summary>
        /// coopdiplomacy.start_civil_war, with a kingdom's string id and secession or abdication: the
        /// kingdom's strongest clan that may lead such a faction rises against it at once, with half of
        /// the other clans. Players' clans stay out of it. Needs the game's cheats.
        /// </summary>
        public static string StartCommand(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (!CoopSession.IsServer || Campaign.Current == null) return "Only on a Coop server with a campaign loaded.";
            if (strings == null || strings.Count != 2 || (strings[1] != "secession" && strings[1] != "abdication"))
                return "Format: coopdiplomacy.start_civil_war <kingdom id> <secession|abdication>";
            var kingdom = FindKingdom(strings[0]);
            if (kingdom == null) return $"No kingdom has the id {strings[0]}; coop.debug.kingdom.list lists them.";
            if (RebelFactions.OfRebels(kingdom) != null) return $"{kingdom.Name} is a rebel kingdom itself.";
            if (RebelFactions.Of(kingdom).Any(RebelFactions.AtWar)) return $"{kingdom.Name} is in a civil war already.";

            var secession = strings[1] == "secession";
            var clans = kingdom.Clans
                .Where(clan => !clan.IsEliminated && clan != kingdom.RulingClan && !clan.IsUnderMercenaryService && !clan.IsMinorFaction
                    && clan.Leader != null && !CoopSession.IsPlayer(clan.Leader))
                .OrderByDescending(clan => clan.CurrentTotalStrength)
                .ToList();
            // Diplomacy lets only a clan of tier 4 or more lead a secession.
            var sponsor = clans.FirstOrDefault(clan => !secession || clan.Tier >= 4);
            if (sponsor == null) return $"{kingdom.Name} has no clan that could lead a faction for {strings[1]}.";

            var rebelFaction = Activator.CreateInstance(secession ? RebelFactions.Secession : RebelFactions.Abdication, sponsor);
            RebelFactions.FactionFormed.Invoke(null, new[] { rebelFaction });
            foreach (var clan in clans.Where(clan => clan != sponsor).Take(clans.Count / 2))
                RebelFactions.JoinFaction.Invoke(null, new[] { clan, rebelFaction });
            RebelFactions.RebellionStarted.Invoke(null, new[] { rebelFaction });

            var rebels = RebelFactions.RebelKingdom(rebelFaction);
            if (rebels == null) return $"Diplomacy started no rebellion in {kingdom.Name}; the server's log may say why.";
            var members = RebelFactions.Clans(rebelFaction).Select(clan => clan.StringId).ToList();
            Log.Info($"server: started a civil war in {kingdom.StringId} for {strings[1]}: {rebels.StringId}, {rebels.Name}, led by {sponsor.StringId}, clans {string.Join(", ", members)}");
            return $"{rebels.Name} ({rebels.StringId}) rises against {kingdom.Name} for {strings[1]}: {members.Count} clans, led by {sponsor.Name}.";
        }

        /// <summary>
        /// coopdiplomacy.end_civil_war, with a rebel kingdom's string id and won or lost: ends its civil
        /// war as Diplomacy does once peace is made, with the outcome given rather than read from the
        /// war. Needs the game's cheats.
        /// </summary>
        public static string EndCommand(List<string> strings)
        {
            if (!CampaignCheats.CheckCheatUsage(ref CampaignCheats.ErrorType)) return CampaignCheats.ErrorType;
            if (!CoopSession.IsServer || Campaign.Current == null) return "Only on a Coop server with a campaign loaded.";
            if (strings == null || strings.Count != 2 || (strings[1] != "won" && strings[1] != "lost"))
                return "Format: coopdiplomacy.end_civil_war <rebel kingdom id> <won|lost>";
            var rebels = FindKingdom(strings[0]);
            if (rebels == null) return $"No kingdom has the id {strings[0]}; coop.debug.kingdom.list lists them.";
            var rebelFaction = RebelFactions.OfRebels(rebels);
            if (!RebelFactions.AtWar(rebelFaction)) return $"{rebels.Name} is no rebel kingdom at war.";

            var parent = RebelFactions.Parent(rebelFaction);
            var ruler = parent.Leader;
            (strings[1] == "won" ? RebelFactions.RebellionWon : RebelFactions.RebellionFailed).Invoke(rebelFaction, null);
            // Diplomacy ends a civil war once peace is made; here the end comes first, and peace follows
            // for rebels who have won a realm of their own.
            if (!rebels.IsEliminated && rebels.IsAtWarWith(parent)) MakePeaceAction.Apply(parent, rebels);

            Log.Info($"server: ended the civil war of {rebels.StringId} against {parent.StringId}: the rebels {strings[1]}");
            if (!rebels.IsEliminated) return $"The rebels won: {rebels.StringId} is now {rebels.Name}, at peace with {parent.Name}.";
            if (strings[1] == "lost") return $"The rebels lost: {rebels.StringId} is gone and its clans are back in {parent.Name}.";
            return $"The rebels won: {rebels.StringId} is gone, its clans are back in {parent.Name}, and "
                + (parent.Leader != ruler ? $"{parent.Leader?.Name} rules in place of {ruler?.Name}." : $"{parent.Name} is to choose a new ruler.");
        }

        private static Kingdom FindKingdom(string stringId) => Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);
    }
}
