using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using static CoopDiplomacyPatch.Bridge.Reflect;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// What Diplomacy keeps besides war exhaustion, read and written through reflection: its
    /// non-aggression pacts (DiplomaticAgreementManager, listed per pair of kingdoms, ended pacts
    /// kept), the expansionism of kingdoms (ExpansionismManager) and its cooldowns
    /// (CooldownManager); its rebel factions through RebelFactions. Also the parts of Diplomacy that
    /// change it, for DiplomacyPatches.
    /// </summary>
    internal static class DiplomacyManagers
    {
        // What DiplomacyPatches patches.

        /// <summary>Diplomacy's own logic that a player's game leaves to the server.</summary>
        public static MethodInfo[] ServerOnly { get; private set; }

        /// <summary>Diplomacy's daily decisions for a clan: the server's, and never for a player's clan.</summary>
        public static MethodInfo[] ClanDecisions { get; private set; }

        public static MethodInfo EnsureRuler { get; private set; }
        public static MethodInfo FindFiefBuyer { get; private set; }
        public static MethodInfo PactAcceptance { get; private set; }

        private static PropertyInfo _agreementManager;
        private static FieldInfo _agreements;
        private static MethodInfo _registerAgreement;
        private static PropertyInfo _startDate;
        private static PropertyInfo _endDate;
        private static PropertyInfo _factions;
        private static PropertyInfo _faction1;
        private static PropertyInfo _faction2;
        private static MethodInfo _isExpired;
        private static MethodInfo _expire;
        private static Type _pactType;
        private static ConstructorInfo _pact;

        private static PropertyInfo _expansionismManager;
        private static FieldInfo _expansionism;

        private static PropertyInfo _cooldownManager;
        private static FieldInfo _peaceProposed;
        private static FieldInfo _allianceFormed;
        private static FieldInfo _fiefReturned;

        private static PropertyInfo _settings;

        /// <summary>Finds everything this part uses in Diplomacy, or fails naming what is missing.</summary>
        public static void Bind(Assembly diplomacy)
        {
            // Diplomacy's options, kept by Mod Configuration Menu on a base class of its Settings.
            _settings = TypeIn(diplomacy, "Diplomacy.Settings").GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                ?? throw Missing("Settings.Instance");

            var agreementManager = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.DiplomaticAgreementManager");
            _agreementManager = PropertyOf(agreementManager, "Instance");
            _agreements = FieldOf(agreementManager, "_agreements");
            _registerAgreement = MethodOf(agreementManager, "RegisterAgreement");
            var agreement = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.DiplomaticAgreement");
            _startDate = PropertyOf(agreement, "StartDate");
            _endDate = PropertyOf(agreement, "EndDate");
            _factions = PropertyOf(agreement, "Factions");
            _isExpired = MethodOf(agreement, "IsExpired");
            _expire = MethodOf(agreement, "Expire");
            var factionPair = TypeIn(diplomacy, "Diplomacy.FactionPair");
            _faction1 = PropertyOf(factionPair, "Faction1");
            _faction2 = PropertyOf(factionPair, "Faction2");
            _pactType = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPactAgreement");
            _pact = _pactType.GetConstructor(Any, null, new[] { typeof(CampaignTime), typeof(CampaignTime), typeof(Kingdom), typeof(Kingdom) }, null)
                ?? throw Missing("NonAggressionPactAgreement(CampaignTime, CampaignTime, Kingdom, Kingdom)");

            var expansionismManager = TypeIn(diplomacy, "Diplomacy.ExpansionismManager");
            _expansionismManager = PropertyOf(expansionismManager, "Instance");
            _expansionism = FieldOf(expansionismManager, "_expansionism");

            var cooldownManager = TypeIn(diplomacy, "Diplomacy.CooldownManager");
            _cooldownManager = PropertyOf(cooldownManager, "Instance");
            _peaceProposed = FieldOf(cooldownManager, "_lastPeaceProposalTime");
            _allianceFormed = FieldOf(cooldownManager, "_lastAllianceFormedTime");
            _fiefReturned = FieldOf(cooldownManager, "_lastFiefReturnTime");

            var civilWar = TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.CivilWarBehavior");
            var expansionism = TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.ExpansionismBehavior");
            var agreements = TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.DiplomaticAgreementBehavior");
            var cooldowns = TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.CooldownBehavior");
            var influence = TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.MaintainInfluenceBehavior");
            ServerOnly = new[]
            {
                // Rebel factions and civil wars: Coop replays peace, changes of kingdom and the like in
                // a player's game, where Diplomacy would end civil wars and move clans on its own.
                MethodOf(civilWar, "RemoveClanFromRebelFaction"),
                MethodOf(civilWar, "ResolveCivilWar"),
                MethodOf(civilWar, "NewKing"),
                MethodOf(civilWar, "DailyTick"),
                MethodOf(civilWar, "OnClanDesroyed"),
                MethodOf(civilWar, "OnKingdomDestroyed"),
                MethodOf(civilWar, "OnGameLoadFinished"),
                // Expansionism, pacts ended by an alliance and cooldowns come from the server.
                MethodOf(expansionism, "OnSettlementOwnerChanged"),
                MethodOf(expansionism, "OnDailyTickClan"),
                MethodOf(agreements, "ExpireNonAggressionPact"),
                MethodOf(cooldowns, "RegisterAllianceFormedCooldown"),
                MethodOf(cooldowns, "RegisterFiefReturnCooldown"),
                MethodOf(cooldowns, "RegisterPeaceProposalCooldown"),
                // Keeping a captured fief would change its owner in the player's game, which Coop refuses.
                MethodOf(TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.KeepFiefAfterSiegeBehavior"), "OnPlayerSettlementTaken"),
            };
            ClanDecisions = new[]
            {
                MethodOf(agreements, "ConsiderDiplomaticAgreements"),
                MethodOf(civilWar, "DailyTickClan"),
                MethodOf(influence, "ReduceCorruption"),
            };
            EnsureRuler = MethodOf(TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.KingdomRulerRepairBehavior"), "EnsureRuler");
            FindFiefBuyer = MethodOf(influence, "GetBestFiefBarter");
            PactAcceptance = MethodOf(TypeIn(diplomacy, "Diplomacy.DiplomaticAction.NonAggressionPact.HasEnoughScoreCondition"), "ApplyCondition");
        }

        /// <summary>One of Diplomacy's options, by name; null without options loaded.</summary>
        public static object Setting(string name) => Member(_settings.GetValue(null), name);

        /// <summary>On the server: Diplomacy's state besides war exhaustion, or null before Diplomacy has set it up.</summary>
        public static DiplomacyState Read()
        {
            var agreementManager = _agreementManager.GetValue(null);
            var expansionismManager = _expansionismManager.GetValue(null);
            var cooldownManager = _cooldownManager.GetValue(null);
            if (agreementManager == null || expansionismManager == null || cooldownManager == null || Campaign.Current == null) return null;

            var state = new DiplomacyState { Protocol = MessageTypes.Protocol, Pacts = new List<DiplomacyPactEntry>(), Expansionism = new List<DiplomacyValueEntry>() };
            foreach (var pact in Pacts(agreementManager))
            {
                if ((bool)_isExpired.Invoke(pact, null)) continue;
                var factions = _factions.GetValue(pact);
                state.Pacts.Add(new DiplomacyPactEntry
                {
                    Kingdom1 = (_faction1.GetValue(factions) as IFaction)?.StringId,
                    Kingdom2 = (_faction2.GetValue(factions) as IFaction)?.StringId,
                    Start = Ticks(_startDate.GetValue(pact)),
                    End = Ticks(_endDate.GetValue(pact)),
                });
            }
            if (_expansionism.GetValue(expansionismManager) is IDictionary expansionism)
            {
                foreach (DictionaryEntry entry in expansionism)
                {
                    if (entry.Key is IFaction faction)
                        state.Expansionism.Add(new DiplomacyValueEntry { Key = faction.StringId, Value = Number(entry.Value) });
                }
            }
            state.AllianceFormed = ReadTimes(_allianceFormed.GetValue(cooldownManager) as IDictionary, key => key as string);
            state.FiefReturned = ReadTimes(_fiefReturned.GetValue(cooldownManager) as IDictionary, key => key as string);
            state.PeaceProposed = ReadTimes(_peaceProposed.GetValue(cooldownManager) as IDictionary, key => (key as Kingdom)?.StringId);
            RebelFactions.Read(state);
            return state;
        }

        /// <summary>
        /// In a player's game: replaces Diplomacy's state with the server's. A pact in force here that
        /// the server no longer has ends as Diplomacy ends a pact, with its notice; a new one is
        /// announced unless <paramref name="quiet"/>. Returns false if Diplomacy has not set up its
        /// state in this game.
        /// </summary>
        public static bool Apply(DiplomacyState state, bool quiet, out int unknown, out bool pactsChanged, out bool factionsChanged)
        {
            unknown = 0;
            pactsChanged = false;
            factionsChanged = false;
            var agreementManager = _agreementManager.GetValue(null);
            var expansionismManager = _expansionismManager.GetValue(null);
            var cooldownManager = _cooldownManager.GetValue(null);
            if (agreementManager == null || expansionismManager == null || cooldownManager == null || Campaign.Current == null) return false;

            var known = new Dictionary<string, object>();
            foreach (var pact in Pacts(agreementManager))
            {
                var factions = _factions.GetValue(pact);
                known[PactKey((_faction1.GetValue(factions) as IFaction)?.StringId, (_faction2.GetValue(factions) as IFaction)?.StringId, Ticks(_startDate.GetValue(pact)))] = pact;
            }
            var inForce = new HashSet<string>();
            foreach (var entry in state.Pacts ?? new List<DiplomacyPactEntry>())
            {
                var first = FindKingdom(entry.Kingdom1);
                var second = FindKingdom(entry.Kingdom2);
                if (first == null || second == null)
                {
                    unknown++;
                    continue;
                }
                var key = PactKey(entry.Kingdom1, entry.Kingdom2, entry.Start);
                inForce.Add(key);
                if (known.TryGetValue(key, out var existing))
                {
                    if (Ticks(_endDate.GetValue(existing)) != entry.End)
                        _endDate.SetValue(existing, Time(entry.End));
                    continue;
                }
                var pact = _pact.Invoke(new[] { Time(entry.Start), Time(entry.End), first, second });
                _registerAgreement.Invoke(null, new[] { first, second, pact });
                pactsChanged = true;
                if (!quiet) AnnouncePact(first, second);
            }
            // Ended on the server: by an alliance, or a moment earlier there than here.
            foreach (var pair in known)
            {
                if (inForce.Contains(pair.Key) || (bool)_isExpired.Invoke(pair.Value, null)) continue;
                _expire.Invoke(pair.Value, null);
                pactsChanged = true;
            }

            if (_expansionism.GetValue(expansionismManager) is IDictionary expansionism)
            {
                expansionism.Clear();
                foreach (var entry in state.Expansionism ?? new List<DiplomacyValueEntry>())
                {
                    var faction = FindFaction(entry.Key);
                    if (faction == null) unknown++;
                    else expansionism[faction] = entry.Value;
                }
            }

            ApplyTimes(_allianceFormed.GetValue(cooldownManager) as IDictionary, state.AllianceFormed, key => key, ref unknown);
            // Diplomacy creates this one lazily, for saves made before fiefs could be handed back.
            if (!(_fiefReturned.GetValue(cooldownManager) is IDictionary fiefReturned))
            {
                fiefReturned = new Dictionary<string, CampaignTime>();
                _fiefReturned.SetValue(cooldownManager, fiefReturned);
            }
            ApplyTimes(fiefReturned, state.FiefReturned, key => key, ref unknown);
            ApplyTimes(_peaceProposed.GetValue(cooldownManager) as IDictionary, state.PeaceProposed, key => FindKingdom(key), ref unknown);
            factionsChanged = RebelFactions.Apply(state, ref unknown);
            return true;
        }

        /// <summary>For the log: the pacts in force, the expansionism of each kingdom and the rebel factions.</summary>
        public static string Describe(DiplomacyState state)
        {
            var pacts = state.Pacts ?? new List<DiplomacyPactEntry>();
            var expansionism = state.Expansionism ?? new List<DiplomacyValueEntry>();
            return (pacts.Count == 0 ? "no pacts" : "pacts " + string.Join(", ", pacts.Select(pact => pact.Kingdom1 + "+" + pact.Kingdom2)))
                + "; expansionism " + (expansionism.Count == 0 ? "none" : string.Join(", ", expansionism.Select(value => $"{value.Key} {value.Value:0.#}")))
                + "; " + RebelFactions.Describe(state);
        }

        // Every non-aggression pact Diplomacy keeps, ended ones included.
        private static IEnumerable<object> Pacts(object agreementManager)
        {
            if (!(_agreements.GetValue(agreementManager) is IDictionary agreements)) yield break;
            foreach (var list in agreements.Values.OfType<IList>().ToList())
            {
                foreach (var agreement in list)
                {
                    if (agreement?.GetType() == _pactType) yield return agreement;
                }
            }
        }

        private static string PactKey(string kingdom1, string kingdom2, long start) => WarExhaustion.PairKey(kingdom1 ?? string.Empty, kingdom2 ?? string.Empty) + "@" + start;

        private static List<DiplomacyTimeEntry> ReadTimes(IDictionary times, Func<object, string> key)
        {
            var entries = new List<DiplomacyTimeEntry>();
            if (times == null) return entries;
            foreach (DictionaryEntry entry in times)
            {
                var name = key(entry.Key);
                if (name != null) entries.Add(new DiplomacyTimeEntry { Key = name, Time = Ticks(entry.Value) });
            }
            return entries;
        }

        private static void ApplyTimes(IDictionary times, List<DiplomacyTimeEntry> entries, Func<string, object> key, ref int unknown)
        {
            if (times == null) return;
            times.Clear();
            foreach (var entry in entries ?? new List<DiplomacyTimeEntry>())
            {
                var target = entry.Key == null ? null : key(entry.Key);
                if (target == null) unknown++;
                else times[target] = Time(entry.Time);
            }
        }

        // As Diplomacy tells of a pact on the server, where nobody sees it.
        private static void AnnouncePact(Kingdom kingdom, Kingdom otherKingdom)
        {
            var text = new TextObject("{=cdp_pact_formed}{KINGDOM} and {OTHER_KINGDOM} have formed a non-aggression pact.");
            text.SetTextVariable("KINGDOM", kingdom.Name);
            text.SetTextVariable("OTHER_KINGDOM", otherKingdom.Name);
            InformationManager.DisplayMessage(new InformationMessage(text.ToString()));
        }

        private static Kingdom FindKingdom(string stringId) =>
            stringId == null ? null : Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        // Diplomacy counts expansionism for factions; in practice for kingdoms.
        private static IFaction FindFaction(string stringId) =>
            (IFaction)FindKingdom(stringId) ?? (stringId == null ? null : Clan.All.FirstOrDefault(clan => clan.StringId == stringId));
    }
}
