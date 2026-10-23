using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// What a player of either kingdom learns when war exhaustion ended its war. In single player
    /// Diplomacy says so in a dialog before it makes the peace; in Coop the server has made the
    /// peace already, so the dialog only informs.
    /// </summary>
    internal static class PeaceNotice
    {
        /// <summary>
        /// Shows the peace to a player of one of the two kingdoms, at a calm moment; returns whether
        /// the player is concerned.
        /// </summary>
        public static bool ShowIfConcerned(WarExhaustionPeace peace)
        {
            var player = Clan.PlayerClan?.Kingdom;
            var making = Find(peace.KingdomMakingPeace);
            var other = Find(peace.OtherKingdom);
            if (player == null || making == null || other == null || (player != making && player != other))
                return false;

            var lines = new List<string>
            {
                Text(peace.IsTie
                        ? "{=cdp_peace_tie}{KINGDOM} and {OTHER} are both exhausted by the war and have made peace."
                        : "{=cdp_peace_exhausted}{KINGDOM} is exhausted by the war and has had to make peace with {OTHER}.",
                    ("KINGDOM", making.Name), ("OTHER", other.Name)),
            };
            lines.AddRange(Terms(peace, making, other));

            var title = Text(player == making && !peace.IsTie ? "{=cdp_peace_title_forced}Forced Peace" : "{=cdp_peace_title}Peace");
            Notices.Show($"the peace of {peace.KingdomMakingPeace} and {peace.OtherKingdom}", () =>
                InformationManager.ShowInquiry(new InquiryData(title, string.Join("\n\n", lines), true, false,
                    GameTexts.FindText("str_ok").ToString(), null, null, null)));
            return true;
        }

        /// <summary>
        /// What a peace costs and gives, a line each: gold and influence, reparations, tribute, fiefs,
        /// kingdoms that are no more. Told as done, or as it would be for a peace on offer.
        /// </summary>
        public static List<string> Terms(WarExhaustionPeace peace, Kingdom making, Kingdom other, bool offered = false)
        {
            var lines = new List<string>();
            if (peace.Gold > 0 || peace.Influence > 0)
                lines.Add(Text(offered
                        ? "{=cdp_offer_cost}Peace would cost {KINGDOM} {GOLD} gold and {INFLUENCE} influence."
                        : "{=cdp_peace_cost}Making peace cost {KINGDOM} {GOLD} gold and {INFLUENCE} influence.",
                    ("KINGDOM", making.Name), ("GOLD", peace.Gold), ("INFLUENCE", peace.Influence)));
            if (peace.Reparations != 0)
                lines.Add(Payment(offered
                    ? "{=cdp_offer_reparations}{PAYER} would pay {RECEIVER} {GOLD} gold in war reparations."
                    : "{=cdp_peace_reparations}{PAYER} paid {RECEIVER} {GOLD} gold in war reparations.", making, other, peace.Reparations));
            if (peace.DailyTribute != 0)
                lines.Add(Payment(offered
                    ? "{=cdp_offer_tribute}{PAYER} would pay {RECEIVER} a tribute of {GOLD} gold a day."
                    : "{=cdp_peace_tribute}{PAYER} pays {RECEIVER} a tribute of {GOLD} gold a day.", making, other, peace.DailyTribute));
            var fiefs = (peace.FiefsReturned ?? new List<string>()).Select(Settlement.Find).Where(fief => fief != null).Select(fief => fief.Name.ToString()).ToList();
            if (fiefs.Count > 0)
                lines.Add(Text(offered
                        ? "{=cdp_offer_fiefs}{KINGDOM} would give back to {OTHER}: {FIEFS}."
                        : "{=cdp_peace_fiefs}{KINGDOM} has given back to {OTHER}: {FIEFS}.",
                    ("KINGDOM", making.Name), ("OTHER", other.Name), ("FIEFS", string.Join(", ", fiefs))));
            var destroyed = offered ? "{=cdp_offer_destroyed}{KINGDOM} would be no more." : "{=cdp_peace_destroyed}{KINGDOM} is no more.";
            if (peace.KingdomMakingPeaceDestroyed)
                lines.Add(Text(destroyed, ("KINGDOM", making.Name)));
            if (peace.OtherKingdomDestroyed)
                lines.Add(Text(destroyed, ("KINGDOM", other.Name)));
            return lines;
        }

        // A positive amount goes from the kingdom making peace to the other, a negative one back.
        private static string Payment(string text, Kingdom making, Kingdom other, int amount) =>
            Text(text, ("PAYER", amount > 0 ? making.Name : other.Name), ("RECEIVER", amount > 0 ? other.Name : making.Name), ("GOLD", Math.Abs(amount)));

        private static Kingdom Find(string stringId) => Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        /// <summary>A text of this patch with its variables, in the player's language where there is a translation.</summary>
        internal static string Text(string text, params (string Name, object Value)[] variables)
        {
            var textObject = new TextObject(text);
            foreach (var (name, value) in variables)
            {
                switch (value)
                {
                    case TextObject nested: textObject.SetTextVariable(name, nested); break;
                    // Amounts reach six figures; grouped as the player's system writes numbers.
                    case int number: textObject.SetTextVariable(name, number.ToString("N0", CultureInfo.CurrentCulture)); break;
                    default: textObject.SetTextVariable(name, value?.ToString() ?? string.Empty); break;
                }
            }
            return textObject.ToString();
        }
    }
}
