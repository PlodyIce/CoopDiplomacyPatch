using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// Diplomacy's war exhaustion, read and written through reflection. Diplomacy keeps it in
    /// WarExhaustionManager, one record per war under a key made of the two kingdoms' ids,
    /// lower id first; "Faction 1" of a record is the kingdom with the lower id.
    /// </summary>
    internal static class WarExhaustion
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        // What DiplomacyPatches patches.
        public static MethodInfo AddUIElements { get; private set; }
        public static MethodInfo ApplyPeaceInternal { get; private set; }
        public static MethodInfo UpdateDaily { get; private set; }
        public static MethodInfo ProcessWarExhaustion { get; private set; }
        public static MethodInfo AddWarExhaustion { get; private set; }
        public static MethodInfo OnAfterSaveLoaded { get; private set; }
        public static MethodInfo RegisterWarExhaustion { get; private set; }
        public static MethodInfo ClearWarExhaustion { get; private set; }

        private static MethodInfo _acceptPeace;
        private static int[] _acceptPeaceArguments;

        private static PropertyInfo _instance;
        private static FieldInfo _scores;
        private static FieldInfo _rates;
        private static MethodInfo _createKey;
        private static PropertyInfo _reversedKeyOrder;
        private static ConstructorInfo _record;
        private static PropertyInfo _value1;
        private static PropertyInfo _value2;
        private static PropertyInfo _victor;
        private static PropertyInfo _questState;
        private static Type _victorType;
        private static Type _questStateType;
        private static PropertyInfo _events;
        private static MethodInfo _onInitialized;
        private static ConstructorInfo _initializedEvent;

        /// <summary>Finds everything this patch uses in Diplomacy, or fails naming what is missing.</summary>
        public static void Bind(Assembly diplomacy)
        {
            var manager = TypeIn(diplomacy, "Diplomacy.WarExhaustion.WarExhaustionManager");
            var record = TypeIn(diplomacy, "Diplomacy.WarExhaustion.WarExhaustionRecord");
            var kingdoms = manager.GetNestedType("Kingdoms", Any) ?? throw Missing("WarExhaustionManager.Kingdoms");
            _victorType = record.GetNestedType("VictoriousFactionType", Any) ?? throw Missing("WarExhaustionRecord.VictoriousFactionType");
            _questStateType = record.GetNestedType("ActiveQuestState", Any) ?? throw Missing("WarExhaustionRecord.ActiveQuestState");

            _instance = PropertyOf(manager, "Instance");
            _scores = FieldOf(manager, "_warExhaustionScores");
            _rates = FieldOf(manager, "_warExhaustionRates");
            _createKey = MethodOf(manager, "CreateKey");
            _reversedKeyOrder = PropertyOf(kingdoms, "ReversedKeyOrder");
            _record = record.GetConstructor(Any, null, new[] { typeof(float), typeof(float), _victorType, _questStateType, typeof(bool) }, null)
                ?? throw Missing("WarExhaustionRecord(float, float, VictoriousFactionType, ActiveQuestState, bool)");
            _value1 = PropertyOf(record, "Faction1Value");
            _value2 = PropertyOf(record, "Faction2Value");
            _victor = PropertyOf(record, "VictoriousFaction");
            _questState = PropertyOf(record, "QuestState");

            UpdateDaily = MethodOf(manager, "UpdateDailyWarExhaustionForAllKingdoms");
            ProcessWarExhaustion = MethodOf(manager, "ProcessWarExhaustion");
            AddWarExhaustion = MethodOf(manager, "AddWarExhaustion");
            OnAfterSaveLoaded = MethodOf(manager, "OnAfterSaveLoaded");
            RegisterWarExhaustion = MethodOf(manager, "RegisterWarExhaustion");
            ClearWarExhaustion = MethodOf(manager, "ClearWarExhaustion");

            AddUIElements = MethodOf(TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.UIBehavior"), "AddUIElements");

            var peace = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction");
            ApplyPeaceInternal = MethodOf(peace, "ApplyPeaceInternal");
            _acceptPeace = MethodOf(peace, "AcceptPeace");
            // AcceptPeace takes a subset of ApplyPeaceInternal's arguments, under the same names.
            var applyParameters = ApplyPeaceInternal.GetParameters().Select(p => p.Name).ToList();
            _acceptPeaceArguments = _acceptPeace.GetParameters().Select(p =>
            {
                var index = applyParameters.IndexOf(p.Name);
                return index >= 0 ? index : throw Missing($"ApplyPeaceInternal argument '{p.Name}'");
            }).ToArray();

            var events = TypeIn(diplomacy, "Diplomacy.Events.DiplomacyEvents");
            _events = PropertyOf(events, "Instance");
            _onInitialized = MethodOf(events, "OnWarExhaustionInitialized");
            _initializedEvent = TypeIn(diplomacy, "Diplomacy.Events.WarExhaustionInitializedEvent").GetConstructor(new[] { typeof(Kingdom), typeof(Kingdom) })
                ?? throw Missing("WarExhaustionInitializedEvent(Kingdom, Kingdom)");
        }

        /// <summary>Diplomacy's peace without its questions, from ApplyPeaceInternal's arguments.</summary>
        public static void AcceptPeace(object[] applyPeaceInternalArguments) =>
            _acceptPeace.Invoke(null, _acceptPeaceArguments.Select(i => applyPeaceInternalArguments[i]).ToArray());

        /// <summary>Every war's exhaustion in this game, by the kingdoms' string ids. Empty without war exhaustion.</summary>
        public static List<WarExhaustionPair> Read()
        {
            var pairs = new List<WarExhaustionPair>();
            var manager = _instance.GetValue(null);
            if (manager == null || Campaign.Current == null) return pairs;
            var scores = (IDictionary)_scores.GetValue(manager);
            var rates = (IDictionary)_rates.GetValue(manager);
            if (scores == null || scores.Count == 0) return pairs;

            var all = Kingdom.All;
            for (var i = 0; i < all.Count; i++)
            {
                for (var j = i + 1; j < all.Count; j++)
                {
                    var key = KeyOf(all[i], all[j], out var reversed);
                    if (key == null || !scores.Contains(key)) continue;
                    var first = reversed ? all[j] : all[i];
                    var second = reversed ? all[i] : all[j];
                    var score = scores[key];
                    var pair = new WarExhaustionPair
                    {
                        Kingdom1 = first.StringId,
                        Kingdom2 = second.StringId,
                        Value1 = (float)_value1.GetValue(score),
                        Value2 = (float)_value2.GetValue(score),
                        Victor = Convert.ToInt32(_victor.GetValue(score)),
                        QuestState = Convert.ToInt32(_questState.GetValue(score)),
                    };
                    if (rates != null && rates.Contains(key))
                    {
                        var rate = rates[key];
                        pair.HasRates = true;
                        pair.Rate1 = (float)_value1.GetValue(rate);
                        pair.Rate2 = (float)_value2.GetValue(rate);
                    }
                    pairs.Add(pair);
                }
            }
            return pairs;
        }

        /// <summary>
        /// Replaces this game's war exhaustion with the given one. Returns the number of wars
        /// taken over, or -1 if Diplomacy's war exhaustion is not running in this game.
        /// </summary>
        public static int Apply(List<WarExhaustionPair> pairs, out int unknown)
        {
            unknown = 0;
            var manager = _instance.GetValue(null);
            if (manager == null || Campaign.Current == null) return -1;
            var scores = (IDictionary)_scores.GetValue(manager);
            var rates = (IDictionary)_rates.GetValue(manager);
            var byId = new Dictionary<string, Kingdom>();
            foreach (var kingdom in Kingdom.All)
                byId[kingdom.StringId] = kingdom;

            scores.Clear();
            rates.Clear();
            var applied = 0;
            foreach (var pair in pairs)
            {
                if (pair == null
                    || !byId.TryGetValue(pair.Kingdom1 ?? string.Empty, out var first)
                    || !byId.TryGetValue(pair.Kingdom2 ?? string.Empty, out var second))
                {
                    unknown++;
                    continue;
                }
                var key = KeyOf(first, second, out var reversed);
                if (key == null) continue;
                // Kingdoms made during the campaign can have other ids here than on the server,
                // so the order of the two can differ.
                scores[key] = reversed
                    ? Record(pair.Value2, pair.Value1, SwapSides(pair.Victor), pair.QuestState)
                    : Record(pair.Value1, pair.Value2, pair.Victor, pair.QuestState);
                if (pair.HasRates)
                    rates[key] = reversed ? Record(pair.Rate2, pair.Rate1, 0, 0) : Record(pair.Rate1, pair.Rate2, 0, 0);
                applied++;
            }
            RefreshMapGauge();
            return applied;
        }

        // Diplomacy's map gauge rebuilds itself when it hears of a war of the player's kingdom
        // being set up, and not otherwise.
        private static void RefreshMapGauge()
        {
            var events = _events.GetValue(null);
            if (events == null || !(Clan.PlayerClan?.MapFaction is Kingdom player)) return;
            var other = Kingdom.All.FirstOrDefault(kingdom => kingdom != player);
            if (other == null) return;
            _onInitialized.Invoke(events, new[] { _initializedEvent.Invoke(new object[] { player, other }) });
        }

        private static string KeyOf(Kingdom a, Kingdom b, out bool reversed)
        {
            // CreateKey(kingdom1, kingdom2, out Kingdoms kingdoms, bool checkStates)
            var arguments = new object[] { a, b, null, false };
            var key = (string)_createKey.Invoke(null, arguments);
            reversed = key != null && arguments[2] != null && (bool)_reversedKeyOrder.GetValue(arguments[2]);
            return key;
        }

        private static object Record(float value1, float value2, int victor, int questState) =>
            _record.Invoke(new[] { value1, value2, Enum.ToObject(_victorType, victor), Enum.ToObject(_questStateType, questState), (object)false });

        private static int SwapSides(int victor) => ((victor & 1) << 1) | ((victor & 2) >> 1);

        private static Type TypeIn(Assembly assembly, string name) => assembly.GetType(name, throwOnError: false) ?? throw Missing(name);

        private static PropertyInfo PropertyOf(Type type, string name) => type.GetProperty(name, Any) ?? throw Missing($"{type.Name}.{name}");

        private static FieldInfo FieldOf(Type type, string name) => type.GetField(name, Any) ?? throw Missing($"{type.Name}.{name}");

        private static MethodInfo MethodOf(Type type, string name) => type.GetMethod(name, Any) ?? throw Missing($"{type.Name}.{name}");

        private static Exception Missing(string what) => new MissingMemberException($"Diplomacy has no {what}; this patch does not fit the installed version of Diplomacy");
    }
}
