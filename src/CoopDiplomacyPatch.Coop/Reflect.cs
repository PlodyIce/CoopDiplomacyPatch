using System;
using System.Reflection;
using TaleWorlds.CampaignSystem;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// How this patch reaches into Diplomacy and the game: types and members by name, failing with
    /// a message that names what is missing.
    /// </summary>
    internal static class Reflect
    {
        internal const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        private static PropertyInfo _numTicks;
        private static ConstructorInfo _campaignTime;

        /// <summary>Finds what this patch uses of the game itself, or fails naming what is missing.</summary>
        internal static void BindGame()
        {
            _numTicks = typeof(CampaignTime).GetProperty("NumTicks", Any) ?? throw MissingInGame("CampaignTime.NumTicks");
            _campaignTime = typeof(CampaignTime).GetConstructor(Any, null, new[] { typeof(long) }, null) ?? throw MissingInGame("CampaignTime(long)");
        }

        // A CampaignTime goes over the network as its ticks.
        internal static long Ticks(object time) => time is CampaignTime ? (long)_numTicks.GetValue(time) : 0L;

        internal static object Time(long ticks) => _campaignTime.Invoke(new object[] { ticks });

        // A property or field of whatever Diplomacy passed, read by name.
        internal static object Member(object target, string name)
        {
            if (target == null) return null;
            var type = target.GetType();
            var property = type.GetProperty(name, Any);
            if (property != null) return property.GetValue(target);
            return type.GetField(name, Any)?.GetValue(target);
        }

        internal static float Number(object value) => value == null ? 0f : Convert.ToSingle(value);

        internal static Type TypeIn(Assembly assembly, string name) => assembly.GetType(name, throwOnError: false) ?? throw Missing(name);

        internal static PropertyInfo PropertyOf(Type type, string name) => type.GetProperty(name, Any) ?? throw Missing($"{type.Name}.{name}");

        internal static FieldInfo FieldOf(Type type, string name) => type.GetField(name, Any) ?? throw Missing($"{type.Name}.{name}");

        internal static MethodInfo MethodOf(Type type, string name) => type.GetMethod(name, Any) ?? throw Missing($"{type.Name}.{name}");

        internal static Exception Missing(string what) =>
            new MissingMemberException($"Diplomacy has no {what}; this patch does not fit the installed version of Diplomacy");

        internal static Exception MissingInGame(string what) =>
            new MissingMemberException($"The game has no {what}; this patch does not fit the installed version of the game");
    }
}
