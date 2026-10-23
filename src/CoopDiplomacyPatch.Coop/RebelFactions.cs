using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;
using static CoopDiplomacyPatch.Bridge.Reflect;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// Diplomacy's rebel factions and civil wars, read and written through reflection: the factions
    /// of each kingdom (RebelFactionManager), the rebel kingdoms whose rebellion failed and when each
    /// kingdom last ended a civil war. Also the parts of Diplomacy that form, start and end them, and
    /// its faction screen, for DiplomacyPatches and the console commands.
    /// </summary>
    internal static class RebelFactions
    {
        /// <summary>Diplomacy's RebelDemandType for an abdication; a secession is 0.</summary>
        public const int AbdicationDemand = 1;

        // What DiplomacyPatches patches.

        /// <summary>CreateFactionAction.Apply(rebelFaction): a clan forms a faction.</summary>
        public static MethodInfo FactionFormed { get; private set; }

        /// <summary>StartRebellionAction.Apply(rebelFaction): a faction rises, with a kingdom of its own.</summary>
        public static MethodInfo RebellionStarted { get; private set; }

        /// <summary>RebelFaction.EnforceFailure: the rebellion has failed.</summary>
        public static MethodInfo RebellionFailed { get; private set; }

        /// <summary>RebelFaction.EnforceSuccess: the rebellion has won.</summary>
        public static MethodInfo RebellionWon { get; private set; }

        /// <summary>AbdicationFaction.DestroyFactionBecauseDemandSatisfied: a new ruler has met the faction's demand.</summary>
        public static MethodInfo DemandMet { get; private set; }

        /// <summary>JoinFactionAction.Apply(clan, rebelFaction).</summary>
        public static MethodInfo JoinFaction { get; private set; }

        /// <summary>The faction screen of a kingdom, and each faction in it.</summary>
        public static ConstructorInfo ScreenOpened { get; private set; }
        public static MethodInfo ScreenRefreshed { get; private set; }
        public static MethodInfo FactionRefreshed { get; private set; }

        /// <summary>What a player does there: create, join or leave a faction, start a rebellion, recruit support.</summary>
        public static MethodInfo[] PlayerActions { get; private set; }

        /// <summary>The player's option to recruit a lord for a faction in conversation.</summary>
        public static MethodInfo RecruitmentOffered { get; private set; }

        /// <summary>Diplomacy's addition to the game's abdication of a ruler, which can decide a civil war.</summary>
        public static MethodInfo ThroneAbdicated { get; private set; }

        public static Type Secession { get; private set; }
        public static Type Abdication { get; private set; }
        private static Type _faction;

        private static PropertyInfo _sponsor;
        private static FieldInfo _clans;
        private static PropertyInfo _parent;
        private static PropertyInfo _rebelKingdom;
        private static PropertyInfo _atWar;
        private static PropertyInfo _started;
        private static PropertyInfo _name;
        private static PropertyInfo _fiefOwners;
        private static PropertyInfo _demand;

        private static PropertyInfo _manager;
        private static PropertyInfo _byKingdom;
        private static PropertyInfo _deadRebelKingdoms;
        private static PropertyInfo _lastCivilWar;
        private static MethodInfo _factionsOf;
        private static MethodInfo _factionOfRebels;

        private static PropertyInfo _showCreateFaction;
        private static PropertyInfo[] _factionButtons;

        // In a player's game: the server's rebel factions last taken over.
        private static string _appliedFingerprint;

        /// <summary>Finds everything this part uses in Diplomacy, or fails naming what is missing.</summary>
        public static void Bind(Assembly diplomacy)
        {
            Secession = TypeIn(diplomacy, "Diplomacy.CivilWar.Factions.SecessionFaction");
            Abdication = TypeIn(diplomacy, "Diplomacy.CivilWar.Factions.AbdicationFaction");
            _faction = TypeIn(diplomacy, "Diplomacy.CivilWar.Factions.RebelFaction");
            _sponsor = PropertyOf(_faction, "SponsorClan");
            _clans = FieldOf(_faction, "_participatingClans");
            _parent = PropertyOf(_faction, "ParentKingdom");
            _rebelKingdom = PropertyOf(_faction, "RebelKingdom");
            _atWar = PropertyOf(_faction, "AtWar");
            _started = PropertyOf(_faction, "DateStarted");
            _name = PropertyOf(_faction, "Name");
            _fiefOwners = PropertyOf(_faction, "OriginalFiefOwners");
            _demand = PropertyOf(_faction, "RebelDemandType");
            RebellionFailed = MethodOf(_faction, "EnforceFailure");
            RebellionWon = MethodOf(_faction, "EnforceSuccess");
            DemandMet = MethodOf(Abdication, "DestroyFactionBecauseDemandSatisfied");
            FactionFormed = MethodOf(TypeIn(diplomacy, "Diplomacy.CivilWar.Actions.CreateFactionAction"), "Apply");
            JoinFaction = MethodOf(TypeIn(diplomacy, "Diplomacy.CivilWar.Actions.JoinFactionAction"), "Apply");
            RebellionStarted = MethodOf(TypeIn(diplomacy, "Diplomacy.CivilWar.Actions.StartRebellionAction"), "Apply");

            var manager = TypeIn(diplomacy, "Diplomacy.CivilWar.RebelFactionManager");
            _manager = PropertyOf(manager, "Instance");
            _byKingdom = PropertyOf(manager, "RebelFactions");
            _deadRebelKingdoms = PropertyOf(manager, "DeadRebelKingdoms");
            _lastCivilWar = PropertyOf(manager, "LastCivilWar");
            _factionsOf = MethodOf(manager, "GetRebelFaction");
            _factionOfRebels = MethodOf(manager, "GetRebelFactionForRebelKingdom");

            var screen = TypeIn(diplomacy, "Diplomacy.ViewModel.RebelFactionsVM");
            ScreenOpened = screen.GetConstructors(Any).FirstOrDefault() ?? throw Missing("RebelFactionsVM()");
            ScreenRefreshed = MethodOf(screen, "RefreshValues");
            _showCreateFaction = PropertyOf(screen, "ShouldShowCreateFaction");
            var item = TypeIn(diplomacy, "Diplomacy.ViewModel.RebelFactionItemVM");
            FactionRefreshed = MethodOf(item, "RefreshValues");
            _factionButtons = new[] { "ShouldAllowJoin", "ShouldShowLeave", "ShouldShowStartRebellion", "ShouldAllowStartRebellion", "ShouldShowRecruitSupport" }
                .Select(name => PropertyOf(item, name)).ToArray();
            PlayerActions = new[]
            {
                MethodOf(screen, "OnCreateFaction"), MethodOf(item, "OnJoin"), MethodOf(item, "OnLeave"),
                MethodOf(item, "OnStartRebellion"), MethodOf(item, "OnRecruitSupport"),
            };
            RecruitmentOffered = MethodOf(TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.FactionRecruitmentBehavior"), "RecruitmentOnCondition");
            ThroneAbdicated = MethodOf(TypeIn(diplomacy, "Diplomacy.Patches.RebelKingdomPatches"), "HandleThroneAbdication");
        }

        public static void OnSessionEnded() => _appliedFingerprint = null;

        /// <summary>The rebel factions of a kingdom, at war or not.</summary>
        public static IEnumerable<object> Of(Kingdom kingdom) =>
            kingdom == null || _manager.GetValue(null) == null
                ? Enumerable.Empty<object>()
                : _factionsOf.Invoke(null, new object[] { kingdom }) as IEnumerable<object> ?? Enumerable.Empty<object>();

        /// <summary>The faction whose rebellion a kingdom is, or null.</summary>
        public static object OfRebels(Kingdom kingdom) =>
            kingdom == null || _manager.GetValue(null) == null ? null : _factionOfRebels.Invoke(null, new object[] { kingdom });

        /// <summary>Whether two kingdoms fight a civil war, one being the other's rebellion.</summary>
        public static bool IsCivilWar(Kingdom kingdom, Kingdom otherKingdom) =>
            kingdom != null && otherKingdom != null && (Parent(OfRebels(kingdom)) == otherKingdom || Parent(OfRebels(otherKingdom)) == kingdom);

        public static Kingdom Parent(object rebelFaction) => rebelFaction == null ? null : _parent.GetValue(rebelFaction) as Kingdom;

        public static Kingdom RebelKingdom(object rebelFaction) => rebelFaction == null ? null : _rebelKingdom.GetValue(rebelFaction) as Kingdom;

        public static Clan Sponsor(object rebelFaction) => rebelFaction == null ? null : _sponsor.GetValue(rebelFaction) as Clan;

        public static IEnumerable<Clan> Clans(object rebelFaction) =>
            (rebelFaction == null ? null : _clans.GetValue(rebelFaction) as IEnumerable<Clan>) ?? Enumerable.Empty<Clan>();

        public static bool AtWar(object rebelFaction) => rebelFaction != null && (bool)_atWar.GetValue(rebelFaction);

        public static int Demand(object rebelFaction) => rebelFaction == null ? 0 : Convert.ToInt32(_demand.GetValue(rebelFaction));

        public static bool IsAbdication(object rebelFaction) => Demand(rebelFaction) == AbdicationDemand;

        public static string Name(object rebelFaction) => rebelFaction == null ? null : _name.GetValue(rebelFaction)?.ToString();

        /// <summary>On the server: Diplomacy's rebel factions into the state the players get.</summary>
        public static void Read(DiplomacyState state)
        {
            state.RebelFactions = new List<DiplomacyRebelFactionEntry>();
            state.DeadRebelKingdoms = new List<string>();
            state.LastCivilWar = new List<DiplomacyTimeEntry>();
            var manager = _manager.GetValue(null);
            if (manager == null) return;
            if (_byKingdom.GetValue(manager) is IDictionary byKingdom)
            {
                foreach (DictionaryEntry entry in byKingdom)
                {
                    foreach (var faction in (entry.Value as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>())
                    {
                        if (faction == null) continue;
                        state.RebelFactions.Add(new DiplomacyRebelFactionEntry
                        {
                            Demand = Demand(faction),
                            Kingdom = Parent(faction)?.StringId ?? (entry.Key as Kingdom)?.StringId,
                            RebelKingdom = RebelKingdom(faction)?.StringId,
                            SponsorClan = Sponsor(faction)?.StringId,
                            Clans = Clans(faction).Where(clan => clan != null).Select(clan => clan.StringId).ToList(),
                            Name = Name(faction),
                            AtWar = AtWar(faction),
                            Started = Ticks(_started.GetValue(faction)),
                        });
                    }
                }
            }
            if (_deadRebelKingdoms.GetValue(manager) is IEnumerable dead)
                state.DeadRebelKingdoms.AddRange(dead.OfType<Kingdom>().Select(kingdom => kingdom.StringId));
            if (_lastCivilWar.GetValue(manager) is IDictionary lastCivilWar)
            {
                foreach (DictionaryEntry entry in lastCivilWar)
                {
                    if (entry.Key is Kingdom kingdom) state.LastCivilWar.Add(new DiplomacyTimeEntry { Key = kingdom.StringId, Time = Ticks(entry.Value) });
                }
            }
        }

        /// <summary>
        /// In a player's game: replaces Diplomacy's rebel factions with the server's, built anew as
        /// Diplomacy's own. Returns whether they changed; false as well where Diplomacy has not set
        /// them up in this game.
        /// </summary>
        public static bool Apply(DiplomacyState state, ref int unknown)
        {
            var manager = _manager.GetValue(null);
            if (manager == null || state.RebelFactions == null) return false;
            var fingerprint = Fingerprint(state);
            if (fingerprint == _appliedFingerprint) return false;
            if (!(_byKingdom.GetValue(manager) is IDictionary byKingdom) || !(_deadRebelKingdoms.GetValue(manager) is IList dead)
                || !(_lastCivilWar.GetValue(manager) is IDictionary lastCivilWar))
                return false;

            byKingdom.Clear();
            foreach (var entry in state.RebelFactions)
            {
                var kingdom = FindKingdom(entry.Kingdom);
                var sponsor = FindClan(entry.SponsorClan);
                if (kingdom == null || sponsor == null)
                {
                    unknown++;
                    continue;
                }
                var clans = (entry.Clans ?? new List<string>()).Select(FindClan).Where(clan => clan != null).Distinct().ToList();
                if (!clans.Contains(sponsor)) clans.Insert(0, sponsor);
                // Diplomacy's constructor would take the sponsor's kingdom of now and draw a new name;
                // the faction is the server's, field by field.
                var faction = FormatterServices.GetUninitializedObject(entry.Demand == AbdicationDemand ? Abdication : Secession);
                _sponsor.SetValue(faction, sponsor);
                _clans.SetValue(faction, clans);
                _parent.SetValue(faction, kingdom);
                _rebelKingdom.SetValue(faction, FindKingdom(entry.RebelKingdom));
                _atWar.SetValue(faction, entry.AtWar);
                _started.SetValue(faction, Time(entry.Started));
                _name.SetValue(faction, new TextObject(entry.Name ?? string.Empty));
                _fiefOwners.SetValue(faction, new Dictionary<Town, Clan>());
                if (!(byKingdom[kingdom] is IList list))
                {
                    list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(_faction));
                    byKingdom[kingdom] = list;
                }
                list.Add(faction);
            }

            dead.Clear();
            foreach (var stringId in state.DeadRebelKingdoms ?? new List<string>())
            {
                var kingdom = FindKingdom(stringId);
                if (kingdom == null) unknown++;
                else dead.Add(kingdom);
            }
            lastCivilWar.Clear();
            foreach (var entry in state.LastCivilWar ?? new List<DiplomacyTimeEntry>())
            {
                var kingdom = FindKingdom(entry.Key);
                if (kingdom == null) unknown++;
                else lastCivilWar[kingdom] = Time(entry.Time);
            }
            _appliedFingerprint = fingerprint;
            return true;
        }

        /// <summary>The same text for the same rebel factions, whatever order Diplomacy keeps them in.</summary>
        public static string Fingerprint(DiplomacyState state)
        {
            var text = new StringBuilder();
            foreach (var faction in (state.RebelFactions ?? new List<DiplomacyRebelFactionEntry>())
                         .OrderBy(faction => faction.Kingdom, StringComparer.Ordinal).ThenBy(faction => faction.SponsorClan, StringComparer.Ordinal))
            {
                text.Append(faction.Kingdom).Append(':').Append(faction.Demand).Append(':').Append(faction.SponsorClan).Append(':')
                    .Append(string.Join(",", faction.Clans ?? new List<string>())).Append(':').Append(faction.Name).Append(':')
                    .Append(faction.AtWar).Append(':').Append(faction.RebelKingdom).Append(':').Append(faction.Started).Append(';');
            }
            text.Append('|').Append(string.Join(",", (state.DeadRebelKingdoms ?? new List<string>()).OrderBy(id => id, StringComparer.Ordinal))).Append('|');
            foreach (var time in (state.LastCivilWar ?? new List<DiplomacyTimeEntry>()).OrderBy(time => time.Key, StringComparer.Ordinal))
                text.Append(time.Key).Append('=').Append(time.Time).Append(';');
            return text.ToString();
        }

        /// <summary>For the log: each faction, by kingdom, leader and demand.</summary>
        public static string Describe(DiplomacyState state)
        {
            var factions = state.RebelFactions ?? new List<DiplomacyRebelFactionEntry>();
            return factions.Count == 0
                ? "no rebel factions"
                : "rebel factions " + string.Join(", ", factions.Select(faction =>
                    $"{faction.Kingdom} {faction.SponsorClan} {(faction.Demand == AbdicationDemand ? "abdication" : "secession")}"
                    + (faction.AtWar ? " at war as " + faction.RebelKingdom : string.Empty)));
        }

        /// <summary>In the faction screen of a player's game: no faction to create.</summary>
        public static void HideCreateFaction(object screen) => _showCreateFaction.SetValue(screen, false);

        /// <summary>In the faction screen of a player's game: no faction to join, leave, lead into rebellion or recruit for.</summary>
        public static void HideFactionButtons(object faction)
        {
            foreach (var button in _factionButtons) button.SetValue(faction, false);
        }

        private static Kingdom FindKingdom(string stringId) =>
            stringId == null ? null : Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        private static Clan FindClan(string stringId) =>
            stringId == null ? null : Clan.All.FirstOrDefault(clan => clan.StringId == stringId);
    }
}
