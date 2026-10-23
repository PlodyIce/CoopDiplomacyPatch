using System;
using System.Collections.Generic;
using System.Linq;
using Common;
using Common.Messaging;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// The steps of Diplomacy's civil wars, which Diplomacy tells the human player in a dialog. On a
    /// server nobody sees that dialog, so the server tells the players, whose games show it at a calm
    /// moment and redraw the banners on the map once the clans' new colours have arrived.
    /// </summary>
    internal static class CivilWarNotices
    {
        // Coop carries the clans' new colours on its own, maybe after the notice.
        private static readonly int[] RedrawDelaysMs = { 2000, 8000 };

        // The broker keeps only weak references to its subscribers.
        private static readonly Receiver Handlers = new Receiver();

        private static readonly List<(int Due, string[] Kingdoms)> Redraws = new List<(int, string[])>();
        private static bool _readOnlyTold;
        private static bool _redrawFailedLogged;

        public static void Subscribe() => MessageBroker.Instance.Subscribe<CivilWarNotice>(Handlers.OnNotice);

        public static void OnSessionEnded()
        {
            Redraws.Clear();
            _readOnlyTold = false;
        }

        /// <summary>
        /// On the server: tells the players of a step of a civil war. The ruler is the kingdom's before
        /// the step; where it has changed since, the players learn the new one as well.
        /// </summary>
        public static void Tell(CivilWarNoticeKind kind, object rebelFaction, Hero ruler = null)
        {
            var network = CoopSession.Network;
            if (!CoopSession.IsServer || network == null || rebelFaction == null) return;
            try
            {
                var kingdom = RebelFactions.Parent(rebelFaction);
                var rebels = RebelFactions.RebelKingdom(rebelFaction);
                var sponsor = RebelFactions.Sponsor(rebelFaction);
                ruler = ruler ?? kingdom?.Leader;
                var notice = new CivilWarNotice
                {
                    Protocol = MessageTypes.Protocol,
                    Kind = (int)kind,
                    Kingdom = kingdom?.StringId,
                    KingdomName = kingdom?.Name?.ToString(),
                    RebelKingdom = rebels?.StringId,
                    RebelKingdomName = rebels?.Name?.ToString(),
                    Clan = sponsor?.StringId,
                    ClanName = sponsor?.Name?.ToString(),
                    Demand = RebelFactions.Demand(rebelFaction),
                    Faction = RebelFactions.Name(rebelFaction),
                    Ruler = ruler?.StringId,
                    RulerName = ruler?.Name?.ToString(),
                };
                var leader = kingdom?.Leader;
                if (leader != null && leader != ruler)
                {
                    notice.NewRuler = leader.StringId;
                    notice.NewRulerName = leader.Name?.ToString();
                }
                network.SendAll(notice);
                Log.Info($"server: told the players of a civil war in {notice.Kingdom}: {kind}, faction of {notice.Clan}"
                    + (notice.RebelKingdom != null ? ", rebel kingdom " + notice.RebelKingdom : string.Empty)
                    + (notice.NewRuler != null ? ", new ruler " + notice.NewRuler : string.Empty));
            }
            catch (Exception e)
            {
                Log.Error($"server: a step of a civil war ({kind}) could not be told to the players: " + BridgeLoader.Describe(e));
            }
        }

        /// <summary>In a player's game: says that the faction screen only shows the server's factions.</summary>
        public static void TellScreenIsReadOnly(bool always)
        {
            if (!always && _readOnlyTold) return;
            _readOnlyTold = true;
            InformationManager.DisplayMessage(new InformationMessage(PeaceNotice.Text(
                "{=cdp_factions_server}In Coop the server runs the rebel factions; players cannot form, join or lead one.")));
        }

        /// <summary>In a player's game: redraws the banners on the map that are due.</summary>
        public static void Tick()
        {
            if (Redraws.Count == 0 || !CoopSession.IsClient) return;
            var now = Environment.TickCount;
            for (var i = Redraws.Count - 1; i >= 0; i--)
            {
                if (unchecked(now - Redraws[i].Due) < 0) continue;
                var kingdoms = Redraws[i].Kingdoms.Select(FindKingdom).Where(kingdom => kingdom != null).Distinct().ToList();
                Redraws.RemoveAt(i);
                try
                {
                    var redrawn = MapBanners.Redraw(kingdoms);
                    Log.Detail($"client: redrew the banners of {redrawn} settlements of {string.Join(", ", kingdoms.Select(kingdom => kingdom.StringId))}");
                }
                catch (Exception e)
                {
                    if (_redrawFailedLogged) continue;
                    _redrawFailedLogged = true;
                    Log.Warn("client: the banners on the map could not be redrawn after a civil war: " + BridgeLoader.Describe(e));
                }
            }
        }

        private static void Show(CivilWarNotice notice)
        {
            var now = Environment.TickCount;
            foreach (var delay in RedrawDelaysMs)
                Redraws.Add((unchecked(now + delay), new[] { notice.Kingdom, notice.RebelKingdom }));

            var kind = (CivilWarNoticeKind)notice.Kind;
            var kingdom = FindKingdom(notice.Kingdom);
            // As in single player, a new faction concerns only the players of its kingdom.
            if (kind == CivilWarNoticeKind.FactionFormed && (kingdom == null || Clan.PlayerClan?.Kingdom != kingdom))
            {
                Log.Info($"client: a rebel faction of {notice.Clan} formed in {notice.Kingdom}, not the player's kingdom");
                return;
            }

            var kingdomName = (object)kingdom?.Name ?? notice.KingdomName ?? notice.Kingdom;
            var clanName = (object)FindClan(notice.Clan)?.Name ?? notice.ClanName ?? notice.Clan;
            var rulerName = (object)FindHero(notice.Ruler)?.Name ?? notice.RulerName ?? notice.Ruler;
            var newRulerName = (object)FindHero(notice.NewRuler)?.Name ?? notice.NewRulerName ?? notice.NewRuler;
            // The rebels' kingdom has the server's name, and after a secession the name it has taken since.
            var rebelsName = notice.RebelKingdomName ?? (object)FindKingdom(notice.RebelKingdom)?.Name ?? notice.RebelKingdom;
            var demand = notice.Demand == RebelFactions.AbdicationDemand
                ? PeaceNotice.Text("{=cdp_demand_abdication}that {RULER} give up the throne", ("RULER", rulerName))
                : PeaceNotice.Text("{=cdp_demand_secession}that their lands may leave the kingdom");

            string title;
            var lines = new List<string>();
            switch (kind)
            {
                case CivilWarNoticeKind.FactionFormed:
                    title = PeaceNotice.Text("{=cdp_faction_formed_title}A Rebel Faction Forms");
                    lines.Add(PeaceNotice.Text("{=cdp_faction_formed}Clan {CLAN} has formed {FACTION} within {KINGDOM}. They demand {DEMAND}.",
                        ("CLAN", clanName), ("FACTION", notice.Faction), ("KINGDOM", kingdomName), ("DEMAND", demand)));
                    break;
                case CivilWarNoticeKind.Rebellion:
                    title = PeaceNotice.Text("{=cdp_rebellion_title}Civil War");
                    // The rebels' kingdom bears the faction's name.
                    lines.Add(PeaceNotice.Text("{=cdp_rebellion}A civil war has broken out in {KINGDOM}. Led by clan {CLAN}, the rebels have risen as {REBELS} and demand {DEMAND}.",
                        ("KINGDOM", kingdomName), ("CLAN", clanName), ("REBELS", rebelsName), ("DEMAND", demand)));
                    break;
                case CivilWarNoticeKind.Crushed:
                    title = PeaceNotice.Text("{=cdp_crushed_title}Rebellion Crushed");
                    lines.Add(PeaceNotice.Text("{=cdp_crushed}{KINGDOM} has crushed the rebellion of {FACTION}. The rebel clans are back in the kingdom.",
                        ("KINGDOM", kingdomName), ("FACTION", notice.Faction)));
                    break;
                case CivilWarNoticeKind.Seceded:
                    title = PeaceNotice.Text("{=cdp_seceded_title}A New Kingdom");
                    lines.Add(PeaceNotice.Text("{=cdp_seceded}{KINGDOM} has lost its civil war. The rebels keep their lands as a kingdom of their own: {REBELS}.",
                        ("KINGDOM", kingdomName), ("REBELS", rebelsName)));
                    break;
                case CivilWarNoticeKind.Abdicated:
                    title = PeaceNotice.Text("{=cdp_abdicated_title}Abdication");
                    lines.Add(PeaceNotice.Text("{=cdp_abdicated}{KINGDOM} has lost its civil war to {FACTION}. {RULER} gives up the throne, and the rebel clans return to the kingdom.",
                        ("KINGDOM", kingdomName), ("FACTION", notice.Faction), ("RULER", rulerName)));
                    lines.Add(notice.NewRuler != null
                        ? PeaceNotice.Text("{=cdp_new_ruler}{RULER} is the new ruler of {KINGDOM}.", ("RULER", newRulerName), ("KINGDOM", kingdomName))
                        : PeaceNotice.Text("{=cdp_ruler_election}{KINGDOM} will choose a new ruler.", ("KINGDOM", kingdomName)));
                    break;
                case CivilWarNoticeKind.Disbanded:
                    title = PeaceNotice.Text("{=cdp_disbanded_title}Rebel Faction Disbands");
                    lines.Add(PeaceNotice.Text("{=cdp_disbanded}With {RULER} on the throne of {KINGDOM}, {FACTION} has what it demanded and disbands.",
                        ("RULER", rulerName), ("KINGDOM", kingdomName), ("FACTION", notice.Faction)));
                    break;
                default:
                    Log.Warn($"client: a civil war notice of a kind this version does not know, {notice.Kind}");
                    return;
            }

            Notices.Show($"civil war notice {kind} for {notice.Kingdom}", () =>
                InformationManager.ShowInquiry(new InquiryData(title, string.Join("\n\n", lines), true, false,
                    GameTexts.FindText("str_ok").ToString(), null, null, null)));
            Log.Info($"client: civil war in {notice.Kingdom}: {kind}, faction of {notice.Clan}; the player is told");
        }

        private static Kingdom FindKingdom(string stringId) =>
            stringId == null ? null : Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        private static Clan FindClan(string stringId) =>
            stringId == null ? null : Clan.All.FirstOrDefault(clan => clan.StringId == stringId);

        private static Hero FindHero(string stringId) =>
            stringId == null ? null : Hero.AllAliveHeroes.FirstOrDefault(hero => hero.StringId == stringId)
                ?? Hero.DeadOrDisabledHeroes.FirstOrDefault(hero => hero.StringId == stringId);

        // Messages arrive on Coop's network thread; the game's state is only touched on the game thread.
        private sealed class Receiver
        {
            public void OnNotice(MessagePayload<CivilWarNotice> payload)
            {
                if (!CoopSession.IsClient || payload.What == null) return;
                var notice = payload.What;
                GameThread.RunSafe(() =>
                {
                    // A player who has not reached the map yet gets the factions with Diplomacy's state.
                    if (!WarExhaustionSync.MapSeen) return;
                    Show(notice);
                }, context: "CoopDiplomacyPatch: a step of a civil war");
            }
        }
    }
}
