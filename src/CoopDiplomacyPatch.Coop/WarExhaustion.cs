using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// Diplomacy's war exhaustion, read and written through reflection. Diplomacy keeps it in
    /// WarExhaustionManager, one record per war under a key made of the two kingdoms' ids,
    /// lower id first; "Faction 1" of a record is the kingdom with the lower id.
    /// </summary>
    internal static partial class WarExhaustion
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        private static readonly string[] PeaceArguments =
            { "kingdomMakingPeace", "otherKingdom", "isATie", "diplomacyCost", "dailyPeaceTributeToPay", "fiefsToBeReturned", "shouldBeDestroyed" };

        // What DiplomacyPatches patches.
        public static MethodInfo AddUIElements { get; private set; }
        public static MethodInfo ApplyPeaceInternal { get; private set; }
        public static MethodInfo UpdateDaily { get; private set; }
        public static MethodInfo ProcessWarExhaustion { get; private set; }
        public static MethodInfo AddWarExhaustion { get; private set; }
        public static MethodInfo OnAfterSaveLoaded { get; private set; }
        public static MethodInfo RegisterWarExhaustion { get; private set; }
        public static MethodInfo ClearWarExhaustion { get; private set; }
        public static MethodInfo GetWarExhaustionBreakdown { get; private set; }

        private static MethodInfo _acceptPeace;
        private static int[] _acceptPeaceArguments;
        private static Dictionary<string, int> _applyPeaceArguments;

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

        private static Type _row;
        private static Type _rowKind;
        private static PropertyInfo _rowType;
        private static PropertyInfo _rowCount1;
        private static PropertyInfo _rowCount2;
        private static PropertyInfo _rowExhaustion1;
        private static PropertyInfo _rowExhaustion2;

        // The server's war report rows of each war, in a player's game, by PairKey.
        private static readonly Dictionary<string, (string Kingdom1, List<WarExhaustionBreakdownEntry> Rows)> Breakdowns =
            new Dictionary<string, (string, List<WarExhaustionBreakdownEntry>)>();

        private static bool _breakdownFailureLogged;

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

            GetWarExhaustionBreakdown = MethodOf(manager, "GetWarExhaustionBreakdown");
            _row = manager.GetNestedType("WarExhaustionBreakdown", Any) ?? throw Missing("WarExhaustionManager.WarExhaustionBreakdown");
            _rowKind = TypeIn(diplomacy, "Diplomacy.WarExhaustion.WarExhaustionType");
            _rowType = PropertyOf(_row, "Type");
            _rowCount1 = PropertyOf(_row, "ValueFaction1");
            _rowCount2 = PropertyOf(_row, "ValueFaction2");
            _rowExhaustion1 = PropertyOf(_row, "WarExhaustionValueFaction1");
            _rowExhaustion2 = PropertyOf(_row, "WarExhaustionValueFaction2");
            BindEvents(diplomacy, manager);

            AddUIElements = MethodOf(TypeIn(diplomacy, "Diplomacy.CampaignBehaviors.UIBehavior"), "AddUIElements");

            var peace = TypeIn(diplomacy, "Diplomacy.DiplomaticAction.WarPeace.KingdomPeaceAction");
            ApplyPeaceInternal = MethodOf(peace, "ApplyPeaceInternal");
            _acceptPeace = MethodOf(peace, "AcceptPeace");
            // AcceptPeace takes a subset of ApplyPeaceInternal's arguments, under the same names.
            _applyPeaceArguments = ApplyPeaceInternal.GetParameters().Select((p, i) => (p.Name, i)).ToDictionary(p => p.Name, p => p.i);
            _acceptPeaceArguments = _acceptPeace.GetParameters().Select(p => ArgumentIndex(p.Name)).ToArray();
            foreach (var name in PeaceArguments)
                ArgumentIndex(name);

            var events = TypeIn(diplomacy, "Diplomacy.Events.DiplomacyEvents");
            _events = PropertyOf(events, "Instance");
            _onInitialized = MethodOf(events, "OnWarExhaustionInitialized");
            _initializedEvent = TypeIn(diplomacy, "Diplomacy.Events.WarExhaustionInitializedEvent").GetConstructor(new[] { typeof(Kingdom), typeof(Kingdom) })
                ?? throw Missing("WarExhaustionInitializedEvent(Kingdom, Kingdom)");
        }

        /// <summary>Diplomacy's peace without its questions, from ApplyPeaceInternal's arguments.</summary>
        public static void AcceptPeace(object[] applyPeaceInternalArguments) =>
            _acceptPeace.Invoke(null, _acceptPeaceArguments.Select(i => applyPeaceInternalArguments[i]).ToArray());

        /// <summary>What a peace from ApplyPeaceInternal's arguments cost and gave, for the players of both kingdoms.</summary>
        public static WarExhaustionPeace DescribePeace(object[] applyPeaceInternalArguments)
        {
            object Argument(string name) => applyPeaceInternalArguments[ArgumentIndex(name)];

            var making = (Kingdom)Argument("kingdomMakingPeace");
            var other = (Kingdom)Argument("otherKingdom");
            var cost = Argument("diplomacyCost");
            var peace = new WarExhaustionPeace
            {
                Protocol = MessageTypes.Protocol,
                KingdomMakingPeace = making.StringId,
                OtherKingdom = other.StringId,
                IsTie = (bool)Argument("isATie"),
                Gold = (int)Number(Member(Member(cost, "GoldCost"), "Value")),
                Influence = (int)Number(Member(Member(cost, "InfluenceCost"), "Value")),
                DailyTribute = (int)Argument("dailyPeaceTributeToPay"),
                FiefsReturned = (Argument("fiefsToBeReturned") as IEnumerable)?.OfType<Town>().Select(town => town.Settlement.StringId).ToList()
                    ?? new List<string>(),
            };
            foreach (var wallet in Member(cost, "KingdomWalletCosts") as IEnumerable ?? Array.Empty<object>())
            {
                var value = (int)Number(Member(wallet, "Value"));
                if (ReferenceEquals(Member(wallet, "PayingKingdom"), making))
                    peace.Reparations += value;
                else if (ReferenceEquals(Member(wallet, "ReceivingKingdom"), making))
                    peace.Reparations -= value;
            }
            var destroyed = Argument("shouldBeDestroyed");
            peace.KingdomMakingPeaceDestroyed = Member(destroyed, "KingdomMakingPeace") is true;
            peace.OtherKingdomDestroyed = Member(destroyed, "OtherKingdom") is true;
            return peace;
        }

        /// <summary>Every war's exhaustion in this game, by the kingdoms' string ids. Empty without war exhaustion.</summary>
        public static List<WarExhaustionPair> Read()
        {
            var pairs = new List<WarExhaustionPair>();
            var manager = _instance.GetValue(null);
            if (manager == null || Campaign.Current == null) return pairs;
            var scores = (IDictionary)_scores.GetValue(manager);
            var rates = (IDictionary)_rates.GetValue(manager);
            if (scores == null || scores.Count == 0) return pairs;
            var events = (IDictionary)_eventRecords.GetValue(manager);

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
                        Breakdown = ReadBreakdown(manager, first, second),
                        EventsVersion = EventsVersion(events?[key] as IList),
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

        // The rows of the war report, from Diplomacy itself. A war it cannot report on goes without.
        private static List<WarExhaustionBreakdownEntry> ReadBreakdown(object manager, Kingdom first, Kingdom second)
        {
            try
            {
                var rows = new List<WarExhaustionBreakdownEntry>();
                if (GetWarExhaustionBreakdown.Invoke(manager, new object[] { first, second }) is IList list)
                {
                    foreach (var row in list)
                    {
                        rows.Add(new WarExhaustionBreakdownEntry
                        {
                            Type = Convert.ToInt32(_rowType.GetValue(row)),
                            Count1 = (int)_rowCount1.GetValue(row),
                            Count2 = (int)_rowCount2.GetValue(row),
                            Exhaustion1 = (float)_rowExhaustion1.GetValue(row),
                            Exhaustion2 = (float)_rowExhaustion2.GetValue(row),
                        });
                    }
                }
                return rows;
            }
            catch (Exception e)
            {
                if (!_breakdownFailureLogged)
                {
                    _breakdownFailureLogged = true;
                    Log.Warn($"server: Diplomacy's war report for {first.StringId} and {second.StringId} could not be read, players see it without rows: {BridgeLoader.Describe(e)}");
                }
                return null;
            }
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
            Breakdowns.Clear();
            ServerEvents.Clear();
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
                if (pair.Breakdown != null)
                    Breakdowns[PairKey(pair.Kingdom1, pair.Kingdom2)] = (pair.Kingdom1, pair.Breakdown);
                ServerEvents[PairKey(pair.Kingdom1, pair.Kingdom2)] = pair.EventsVersion;
                applied++;
            }
            // Diplomacy drops the events of a war that ended here as well.
            foreach (var ended in FetchedEvents.Keys.Where(key => !ServerEvents.ContainsKey(key)).ToList())
                FetchedEvents.Remove(ended);
            RefreshMapGauge();
            return applied;
        }

        /// <summary>
        /// Puts the server's rows into the war report Diplomacy has just built for two kingdoms, in
        /// a player's game. Diplomacy builds them from the events it recorded, which in a player's
        /// game stopped when the player joined, unless the server's current events were fetched for
        /// the report; then they are left, with their tooltips. Without rows from the server as well.
        /// </summary>
        public static void ReplaceBreakdown(IList report, Kingdom kingdom1, Kingdom kingdom2)
        {
            if (kingdom1 == null || kingdom2 == null) return;
            var pairKey = PairKey(kingdom1.StringId, kingdom2.StringId);
            if (HasCurrentEvents(pairKey) || !Breakdowns.TryGetValue(pairKey, out var synced))
                return;
            var swap = synced.Kingdom1 != kingdom1.StringId;
            report.Clear();
            foreach (var entry in synced.Rows)
            {
                // The rows go without their lists of single events; Diplomacy shows no tooltip then.
                var row = Activator.CreateInstance(_row);
                _rowType.SetValue(row, Enum.ToObject(_rowKind, entry.Type));
                _rowCount1.SetValue(row, swap ? entry.Count2 : entry.Count1);
                _rowCount2.SetValue(row, swap ? entry.Count1 : entry.Count2);
                _rowExhaustion1.SetValue(row, swap ? entry.Exhaustion2 : entry.Exhaustion1);
                _rowExhaustion2.SetValue(row, swap ? entry.Exhaustion1 : entry.Exhaustion2);
                report.Add(row);
            }
        }

        public static void Forget()
        {
            Breakdowns.Clear();
            ServerEvents.Clear();
            FetchedEvents.Clear();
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

        /// <summary>The same key for two kingdoms in either order, from their string ids.</summary>
        internal static string PairKey(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;

        private static object Record(float value1, float value2, int victor, int questState) =>
            _record.Invoke(new[] { value1, value2, Enum.ToObject(_victorType, victor), Enum.ToObject(_questStateType, questState), (object)false });

        private static int SwapSides(int victor) => ((victor & 1) << 1) | ((victor & 2) >> 1);

        private static int ArgumentIndex(string name) =>
            _applyPeaceArguments.TryGetValue(name, out var index) ? index : throw Missing($"ApplyPeaceInternal argument '{name}'");

        // A property or field of whatever Diplomacy passed, read by name.
        private static object Member(object target, string name)
        {
            if (target == null) return null;
            var type = target.GetType();
            var property = type.GetProperty(name, Any);
            if (property != null) return property.GetValue(target);
            return type.GetField(name, Any)?.GetValue(target);
        }

        private static float Number(object value) => value == null ? 0f : Convert.ToSingle(value);

        private static Type TypeIn(Assembly assembly, string name) => assembly.GetType(name, throwOnError: false) ?? throw Missing(name);

        private static PropertyInfo PropertyOf(Type type, string name) => type.GetProperty(name, Any) ?? throw Missing($"{type.Name}.{name}");

        private static FieldInfo FieldOf(Type type, string name) => type.GetField(name, Any) ?? throw Missing($"{type.Name}.{name}");

        private static MethodInfo MethodOf(Type type, string name) => type.GetMethod(name, Any) ?? throw Missing($"{type.Name}.{name}");

        private static Exception Missing(string what) => new MissingMemberException($"Diplomacy has no {what}; this patch does not fit the installed version of Diplomacy");
    }
}
