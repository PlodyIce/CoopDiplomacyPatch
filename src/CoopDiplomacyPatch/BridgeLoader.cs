using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace CoopDiplomacyPatch
{
    /// <summary>
    /// Starts the part of the patch that works with Coop and Diplomacy, CoopDiplomacyPatch.Coop.dll,
    /// once both are loaded. That part is compiled against Coop's libraries, which a dedicated
    /// server loads after every other module; kept apart, this module loads anywhere and stays
    /// idle in a game without them.
    /// </summary>
    internal static class BridgeLoader
    {
        private const string BridgeFile = "CoopDiplomacyPatch.Coop.dll";
        private const string BridgeEntry = "CoopDiplomacyPatch.Bridge.Entry";
        private const string DiplomacyManager = "Diplomacy.WarExhaustion.WarExhaustionManager";
        private const int LookupIntervalMs = 1000;
        private const int MaxTickFailures = 10;

        private static bool _started;
        private static bool _waitLogged;
        private static int _nextLookup;
        private static Action _tick;
        private static int _tickFailures;

        public static void InstallResolver() => AppDomain.CurrentDomain.AssemblyResolve += ResolveLoaded;

        // Coop's libraries are in Coop's folder, where the runtime does not look for this
        // patch. By the time the patch asks for them they are loaded; this hands that copy over.
        private static Assembly ResolveLoaded(object sender, ResolveEventArgs args)
        {
            var requester = args.RequestingAssembly?.GetName().Name;
            if (requester == null || !requester.StartsWith("CoopDiplomacyPatch", StringComparison.Ordinal))
                return null;
            var wanted = new AssemblyName(args.Name).Name;
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                !assembly.IsDynamic && string.Equals(assembly.GetName().Name, wanted, StringComparison.OrdinalIgnoreCase));
        }

        public static void TryStart()
        {
            if (_started) return;
            var diplomacy = FindDiplomacy();
            var coop = IsLoaded("Common") && IsLoaded("GameInterface");
            if (diplomacy == null || !coop)
            {
                if (!_waitLogged)
                {
                    _waitLogged = true;
                    Log.Info("waiting for " + (diplomacy == null && !coop ? "Diplomacy and Coop" : diplomacy == null ? "Diplomacy" : "Coop"));
                }
                return;
            }

            _started = true;
            try
            {
                var directory = Path.GetDirectoryName(typeof(BridgeLoader).Assembly.Location);
                var bridge = Assembly.LoadFrom(Path.Combine(directory, BridgeFile));
                var start = bridge.GetType(BridgeEntry, throwOnError: true).GetMethod("Start", BindingFlags.Public | BindingFlags.Static);
                _tick = (Action)start.Invoke(null, new object[] { diplomacy });
            }
            catch (Exception e)
            {
                Log.Error("could not start, so the patch does nothing in this game: " + Describe(e));
            }
        }

        public static void Tick()
        {
            if (_tick != null)
            {
                RunTick();
                return;
            }
            if (_started || unchecked(Environment.TickCount - _nextLookup) < 0) return;
            _nextLookup = unchecked(Environment.TickCount + LookupIntervalMs);
            TryStart();
        }

        private static void RunTick()
        {
            try
            {
                _tick();
            }
            catch (Exception e)
            {
                Log.Error("tick failed: " + Describe(e));
                if (++_tickFailures < MaxTickFailures) return;
                _tick = null;
                Log.Error($"stopped after {MaxTickFailures} failures: war exhaustion is no longer exchanged with the server");
            }
        }

        // Diplomacy ships one build per game version, Bannerlord.Diplomacy.<game version>.dll,
        // and loads the one for the running game.
        private static Assembly FindDiplomacy() => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
            !assembly.IsDynamic
            && assembly.GetName().Name.StartsWith("Bannerlord.Diplomacy.", StringComparison.Ordinal)
            && assembly.GetType(DiplomacyManager, throwOnError: false) != null);

        private static bool IsLoaded(string name) => AppDomain.CurrentDomain.GetAssemblies().Any(assembly =>
            !assembly.IsDynamic && assembly.GetName().Name == name);

        internal static string Describe(Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null)
                e = e.InnerException;
            if (e is ReflectionTypeLoadException load)
            {
                var first = load.LoaderExceptions.FirstOrDefault(x => x != null);
                return $"{e.GetType().Name}: {e.Message}" + (first == null ? string.Empty : $" (first: {first.Message})");
            }
            return e.ToString();
        }
    }
}
