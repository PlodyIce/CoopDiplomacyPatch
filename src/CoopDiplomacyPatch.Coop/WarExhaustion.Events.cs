using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CoopDiplomacyPatch.Messages;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// The single events behind the rows of the war report. Diplomacy records every battle, raid,
    /// siege and day of a war, one list per war under the same key as its war exhaustion, and shows
    /// them as the tooltips of the rows. The server reads them for a player who opens the report; the
    /// player's game rebuilds them as Diplomacy's own records, from which Diplomacy builds the rows
    /// and their tooltips itself, in the player's language.
    /// </summary>
    internal static partial class WarExhaustion
    {
        // What DiplomacyPatches patches: the war report opening and closing.
        public static ConstructorInfo WarReportConstructor { get; private set; }
        public static MethodInfo WarReportClosed { get; private set; }

        private static FieldInfo _eventRecords;
        private static Type _eventRecordList;
        private static Type _dailyRecord;
        private static PropertyInfo _numTicks;
        private static ConstructorInfo _campaignTime;

        private static readonly Dictionary<WarExhaustionEventKind, ConstructorInfo> RecordConstructors =
            new Dictionary<WarExhaustionEventKind, ConstructorInfo>();

        private static readonly Dictionary<Type, WarExhaustionEventKind> RecordKinds = new Dictionary<Type, WarExhaustionEventKind>();

        // In a player's game, by PairKey: the fingerprint of the server's events Diplomacy has here
        // for a war, and the fingerprint the server last named for the war.
        private static readonly Dictionary<string, int> FetchedEvents = new Dictionary<string, int>();
        private static readonly Dictionary<string, int> ServerEvents = new Dictionary<string, int>();

        private static bool _eventsFailureLogged;

        private static void BindEvents(Assembly diplomacy, Type manager)
        {
            _eventRecords = FieldOf(manager, "_warExhaustionEventRecords");
            _eventRecordList = typeof(List<>).MakeGenericType(TypeIn(diplomacy, "Diplomacy.WarExhaustion.EventRecords.WarExhaustionEventRecord"));
            _numTicks = typeof(CampaignTime).GetProperty("NumTicks", Any) ?? throw MissingInGame("CampaignTime.NumTicks");
            _campaignTime = typeof(CampaignTime).GetConstructor(Any, null, new[] { typeof(long) }, null) ?? throw MissingInGame("CampaignTime(long)");

            var time = typeof(CampaignTime);
            var text = typeof(TextObject);
            BindRecord(diplomacy, WarExhaustionEventKind.Daily, "DailyRecord",
                time, typeof(int), typeof(float), typeof(int), typeof(float), typeof(bool), typeof(bool));
            BindRecord(diplomacy, WarExhaustionEventKind.SummaryCasualty, "SummaryCasualtyRecord",
                time, time, typeof(int), typeof(float), typeof(int), typeof(float));
            BindRecord(diplomacy, WarExhaustionEventKind.BattleCasualty, "BattleCasualtyRecord",
                time, typeof(int), typeof(float), typeof(int), typeof(float), text, text, typeof(Settlement));
            BindRecord(diplomacy, WarExhaustionEventKind.CaravanRaid, "CaravanRaidRecord",
                time, typeof(int), typeof(float), typeof(int), typeof(float), text, text);
            BindRecord(diplomacy, WarExhaustionEventKind.Raid, "RaidRecord",
                time, typeof(Village), typeof(int), typeof(float), typeof(int), typeof(float), text, typeof(bool));
            BindRecord(diplomacy, WarExhaustionEventKind.Siege, "SiegeRecord",
                time, typeof(Settlement), typeof(int), typeof(float), typeof(int), typeof(float), text, text, typeof(bool));
            BindRecord(diplomacy, WarExhaustionEventKind.HeroImprisoned, "HeroImprisonedRecord",
                time, typeof(Hero), typeof(int), typeof(float), typeof(int), typeof(float), text, typeof(bool));
            BindRecord(diplomacy, WarExhaustionEventKind.HeroPerished, "HeroPerishedRecord",
                time, typeof(Hero), typeof(int), typeof(float), typeof(int), typeof(float), text,
                typeof(KillCharacterAction.KillCharacterActionDetail), typeof(bool));
            BindRecord(diplomacy, WarExhaustionEventKind.Occupied, "OccupiedRecord",
                time, typeof(int), typeof(float), typeof(int), typeof(float), typeof(Kingdom), typeof(Kingdom), typeof(bool));
            BindRecord(diplomacy, WarExhaustionEventKind.Divine, "DivineInterventionRecord",
                time, typeof(int), typeof(float), typeof(int), typeof(float), text, text);
            _dailyRecord = RecordConstructors[WarExhaustionEventKind.Daily].DeclaringType;

            var report = TypeIn(diplomacy, "Diplomacy.ViewModel.DetailWarVM");
            WarReportConstructor = report.GetConstructor(Any, null, new[] { typeof(Kingdom), typeof(Action) }, null)
                ?? throw Missing("DetailWarVM(Kingdom, Action)");
            WarReportClosed = MethodOf(report, "OnComplete");
        }

        private static void BindRecord(Assembly diplomacy, WarExhaustionEventKind kind, string name, params Type[] parameters)
        {
            var type = TypeIn(diplomacy, "Diplomacy.WarExhaustion.EventRecords." + name);
            RecordConstructors[kind] = type.GetConstructor(Any, null, parameters, null)
                ?? throw Missing($"{name}({string.Join(", ", parameters.Select(parameter => parameter.Name))})");
            RecordKinds[type] = kind;
        }

        /// <summary>Whether a player's game has the server's current events of the war of two kingdoms.</summary>
        public static bool HasCurrentEvents(Kingdom kingdom1, Kingdom kingdom2) =>
            kingdom1 != null && kingdom2 != null && HasCurrentEvents(PairKey(kingdom1.StringId, kingdom2.StringId));

        // Current as long as the server has named no change to the events since they were fetched.
        private static bool HasCurrentEvents(string pairKey) =>
            FetchedEvents.TryGetValue(pairKey, out var fetched) && ServerEvents.TryGetValue(pairKey, out var server) && fetched == server;

        /// <summary>On the server: the single events of the war of two kingdoms, for a player's war report.</summary>
        public static WarExhaustionEvents ReadEvents(string kingdom1, string kingdom2)
        {
            var reply = new WarExhaustionEvents { Protocol = MessageTypes.Protocol, Kingdom1 = kingdom1, Kingdom2 = kingdom2 };
            try
            {
                var manager = _instance.GetValue(null);
                var first = FindKingdom(kingdom1);
                var second = FindKingdom(kingdom2);
                if (manager == null || Campaign.Current == null || first == null || second == null) return reply;
                var key = KeyOf(first, second, out var reversed);
                if (key == null || !(((IDictionary)_eventRecords.GetValue(manager))?[key] is IList records)) return reply;

                if (reversed) (first, second) = (second, first);
                var events = new List<WarExhaustionEventEntry>(records.Count);
                foreach (var record in records)
                {
                    var entry = Describe(record);
                    if (entry == null)
                    {
                        LogEventsFailure($"server: Diplomacy keeps an event this patch does not know, {record?.GetType().Name}, so players see the war report of {first.StringId} and {second.StringId} without tooltips");
                        return reply;
                    }
                    events.Add(entry);
                }
                reply.Kingdom1 = first.StringId;
                reply.Kingdom2 = second.StringId;
                reply.HasEvents = true;
                reply.Version = EventsVersion(records);
                reply.Events = events;
            }
            catch (Exception e)
            {
                LogEventsFailure($"server: the events of the war of {kingdom1} and {kingdom2} could not be read, so players see the war report without tooltips: {BridgeLoader.Describe(e)}");
                reply.HasEvents = false;
                reply.Events = null;
            }
            return reply;
        }

        private static WarExhaustionEventEntry Describe(object record)
        {
            if (record == null || !RecordKinds.TryGetValue(record.GetType(), out var kind)) return null;
            var entry = new WarExhaustionEventEntry
            {
                Kind = (int)kind,
                Date = Ticks(Member(record, "EventDate")),
                Value1 = Convert.ToInt32(Member(record, "Faction1Value")),
                Exhaustion1 = Number(Member(record, "Faction1ExhaustionValue")),
                Value2 = Convert.ToInt32(Member(record, "Faction2Value")),
                Exhaustion2 = Number(Member(record, "Faction2ExhaustionValue")),
            };
            switch (kind)
            {
                case WarExhaustionEventKind.Daily:
                    entry.Occupied1 = Member(record, "Faction1IsOccupied") is true;
                    entry.Occupied2 = Member(record, "Faction2IsOccupied") is true;
                    break;
                case WarExhaustionEventKind.SummaryCasualty:
                    entry.EndDate = Ticks(Member(record, "SummingUpDate"));
                    break;
                case WarExhaustionEventKind.BattleCasualty:
                    entry.Name1 = Text(Member(record, "Faction1RelatedPartyName"));
                    entry.Name2 = Text(Member(record, "Faction2RelatedPartyName"));
                    entry.ObjectId = (Member(record, "Settlement") as Settlement)?.StringId;
                    break;
                case WarExhaustionEventKind.CaravanRaid:
                    entry.Name1 = Text(Member(record, "Faction1RelatedPartyName"));
                    entry.Name2 = Text(Member(record, "Faction2RelatedPartyName"));
                    break;
                case WarExhaustionEventKind.Raid:
                    entry.ObjectId = (Member(record, "RaidedVillage") as Village)?.Settlement?.StringId;
                    entry.Name1 = Text(Member(record, "RaidingPartyName"));
                    entry.DiminishingReturns = Member(record, "YieldsDiminishingReturns") is true;
                    break;
                case WarExhaustionEventKind.Siege:
                    entry.ObjectId = (Member(record, "Settlement") as Settlement)?.StringId;
                    entry.Name1 = Text(Member(record, "Faction1RelatedPartyName"));
                    entry.Name2 = Text(Member(record, "Faction2RelatedPartyName"));
                    entry.DiminishingReturns = Member(record, "YieldsDiminishingReturns") is true;
                    break;
                case WarExhaustionEventKind.HeroImprisoned:
                case WarExhaustionEventKind.HeroPerished:
                    entry.ObjectId = (Member(record, "Hero") as Hero)?.StringId;
                    entry.Name1 = Text(Member(record, "OtherPartyName"));
                    entry.DiminishingReturns = Member(record, "YieldsDiminishingReturns") is true;
                    if (kind == WarExhaustionEventKind.HeroPerished)
                        entry.DeathDetail = Convert.ToInt32(Member(record, "DeathDetail"));
                    break;
                case WarExhaustionEventKind.Occupied:
                    // As Diplomacy stored them, which is not always in the order of the war's key.
                    entry.Kingdom1 = (Member(record, "Faction1") as Kingdom)?.StringId;
                    entry.Kingdom2 = (Member(record, "Faction2") as Kingdom)?.StringId;
                    entry.DiminishingReturns = Member(record, "YieldsDiminishingReturns") is true;
                    break;
                case WarExhaustionEventKind.Divine:
                    entry.Name1 = Text(Member(record, "Faction1Name"));
                    entry.Name2 = Text(Member(record, "Faction2Name"));
                    break;
            }
            return entry;
        }

        /// <summary>
        /// In a player's game: puts the server's events of a war into Diplomacy, in place of the ones
        /// this game recorded until the player joined. Returns false, and leaves Diplomacy's events
        /// as they were, if they cannot all be rebuilt here; the war report then shows the server's
        /// rows without tooltips.
        /// </summary>
        public static bool ApplyEvents(WarExhaustionEvents reply, out string pairKey)
        {
            pairKey = PairKey(reply.Kingdom1 ?? string.Empty, reply.Kingdom2 ?? string.Empty);
            FetchedEvents.Remove(pairKey);
            var manager = _instance.GetValue(null);
            if (!reply.HasEvents || manager == null || Campaign.Current == null) return false;
            var first = FindKingdom(reply.Kingdom1);
            var second = FindKingdom(reply.Kingdom2);
            if (first == null || second == null)
            {
                Log.Warn($"client: the server sent events of a war of {reply.Kingdom1} and {reply.Kingdom2}, a kingdom this game does not have");
                return false;
            }
            var key = KeyOf(first, second, out var reversed);
            if (key == null) return false;

            // Kingdoms made during the campaign can have other ids here than on the server, so this
            // game can keep the two sides the other way round.
            var records = (IList)Activator.CreateInstance(_eventRecordList);
            foreach (var entry in reply.Events ?? new List<WarExhaustionEventEntry>())
            {
                var record = Rebuild(entry, swap: reversed, out var missing);
                if (record == null)
                {
                    Log.Warn($"client: an event of the war of {first.StringId} and {second.StringId} names {missing}, which this game does not have, so the war report shows no tooltips");
                    return false;
                }
                records.Add(record);
            }
            ((IDictionary)_eventRecords.GetValue(manager))[key] = records;
            FetchedEvents[pairKey] = reply.Version;
            ServerEvents[pairKey] = reply.Version;
            return true;
        }

        private static object Rebuild(WarExhaustionEventEntry entry, bool swap, out string missing)
        {
            missing = null;
            var kind = (WarExhaustionEventKind)(entry?.Kind ?? 0);
            if (entry == null || !RecordConstructors.TryGetValue(kind, out var constructor))
            {
                missing = $"an event of kind {entry?.Kind}";
                return null;
            }

            var date = Time(entry.Date);
            object value1 = swap ? entry.Value2 : entry.Value1;
            object exhaustion1 = swap ? entry.Exhaustion2 : entry.Exhaustion1;
            object value2 = swap ? entry.Value1 : entry.Value2;
            object exhaustion2 = swap ? entry.Exhaustion1 : entry.Exhaustion2;
            // Names of the two sides; an event with one name only, such as a raid's raiding party, keeps it in Name1.
            var name1 = Name(swap ? entry.Name2 : entry.Name1);
            var name2 = Name(swap ? entry.Name1 : entry.Name2);

            object[] arguments;
            switch (kind)
            {
                case WarExhaustionEventKind.Daily:
                    arguments = new[] { date, value1, exhaustion1, value2, exhaustion2, swap ? entry.Occupied2 : entry.Occupied1, swap ? entry.Occupied1 : entry.Occupied2 };
                    break;
                case WarExhaustionEventKind.SummaryCasualty:
                    arguments = new[] { date, Time(entry.EndDate), value1, exhaustion1, value2, exhaustion2 };
                    break;
                case WarExhaustionEventKind.BattleCasualty:
                    Settlement battleSite = null;
                    if (entry.ObjectId != null && (battleSite = Settlement.Find(entry.ObjectId)) == null)
                    {
                        missing = "settlement " + entry.ObjectId;
                        return null;
                    }
                    arguments = new object[] { date, value1, exhaustion1, value2, exhaustion2, name1, name2, battleSite };
                    break;
                case WarExhaustionEventKind.CaravanRaid:
                case WarExhaustionEventKind.Divine:
                    arguments = new object[] { date, value1, exhaustion1, value2, exhaustion2, name1, name2 };
                    break;
                case WarExhaustionEventKind.Raid:
                    var village = entry.ObjectId == null ? null : Settlement.Find(entry.ObjectId)?.Village;
                    if (village == null)
                    {
                        missing = "village " + entry.ObjectId;
                        return null;
                    }
                    arguments = new object[] { date, village, value1, exhaustion1, value2, exhaustion2, Name(entry.Name1), entry.DiminishingReturns };
                    break;
                case WarExhaustionEventKind.Siege:
                    var besieged = entry.ObjectId == null ? null : Settlement.Find(entry.ObjectId);
                    if (besieged == null)
                    {
                        missing = "settlement " + entry.ObjectId;
                        return null;
                    }
                    arguments = new object[] { date, besieged, value1, exhaustion1, value2, exhaustion2, name1, name2, entry.DiminishingReturns };
                    break;
                case WarExhaustionEventKind.HeroImprisoned:
                case WarExhaustionEventKind.HeroPerished:
                    var hero = FindHero(entry.ObjectId);
                    if (hero == null)
                    {
                        missing = "hero " + entry.ObjectId;
                        return null;
                    }
                    arguments = kind == WarExhaustionEventKind.HeroPerished
                        ? new object[]
                        {
                            date, hero, value1, exhaustion1, value2, exhaustion2, Name(entry.Name1),
                            Enum.ToObject(typeof(KillCharacterAction.KillCharacterActionDetail), entry.DeathDetail), entry.DiminishingReturns,
                        }
                        : new object[] { date, hero, value1, exhaustion1, value2, exhaustion2, Name(entry.Name1), entry.DiminishingReturns };
                    break;
                case WarExhaustionEventKind.Occupied:
                    var occupied1 = FindKingdom(entry.Kingdom1);
                    var occupied2 = FindKingdom(entry.Kingdom2);
                    if (occupied1 == null || occupied2 == null)
                    {
                        missing = "kingdom " + (occupied1 == null ? entry.Kingdom1 : entry.Kingdom2);
                        return null;
                    }
                    arguments = new object[] { date, value1, exhaustion1, value2, exhaustion2, swap ? occupied2 : occupied1, swap ? occupied1 : occupied2, entry.DiminishingReturns };
                    break;
                default:
                    missing = $"an event of kind {entry.Kind}";
                    return null;
            }
            return constructor.Invoke(arguments);
        }

        // Diplomacy adds events at the end of a war's list and changes only one in place, the latest
        // record of the days of war, which it extends day by day. The number of events, the last one
        // and the latest daily record therefore tell whether the list has changed.
        private static int EventsVersion(IList records)
        {
            if (records == null) return 0;
            unchecked
            {
                var version = 17 * 31 + records.Count;
                if (records.Count > 0)
                    version = version * 31 + Fingerprint(records[records.Count - 1]);
                for (var i = records.Count - 1; i >= 0; i--)
                {
                    if (records[i]?.GetType() != _dailyRecord) continue;
                    version = version * 31 + Fingerprint(records[i]);
                    break;
                }
                return version == 0 ? 1 : version;
            }
        }

        private static int Fingerprint(object record)
        {
            if (record == null) return 0;
            unchecked
            {
                var hash = Ticks(Member(record, "EventDate")).GetHashCode();
                hash = hash * 31 + Convert.ToInt32(Member(record, "Faction1Value"));
                hash = hash * 31 + Number(Member(record, "Faction1ExhaustionValue")).GetHashCode();
                hash = hash * 31 + Convert.ToInt32(Member(record, "Faction2Value"));
                return hash * 31 + Number(Member(record, "Faction2ExhaustionValue")).GetHashCode();
            }
        }

        private static long Ticks(object time) => time is CampaignTime ? (long)_numTicks.GetValue(time) : 0L;

        private static object Time(long ticks) => _campaignTime.Invoke(new object[] { ticks });

        private static string Text(object text) => (text as TextObject)?.ToString();

        // The server's text, shown as it is.
        private static TextObject Name(string text) => text == null ? TextObject.GetEmpty() : new TextObject("{=!}" + text);

        private static Kingdom FindKingdom(string stringId) =>
            stringId == null ? null : Kingdom.All.FirstOrDefault(kingdom => kingdom.StringId == stringId);

        private static Hero FindHero(string stringId) =>
            stringId == null ? null : Hero.Find(stringId) ?? Hero.DeadOrDisabledHeroes.FirstOrDefault(hero => hero.StringId == stringId);

        private static void LogEventsFailure(string message)
        {
            if (_eventsFailureLogged) return;
            _eventsFailureLogged = true;
            Log.Warn(message);
        }

        private static Exception MissingInGame(string what) => new MissingMemberException($"The game has no {what}; this patch does not fit the installed version of the game");
    }
}
