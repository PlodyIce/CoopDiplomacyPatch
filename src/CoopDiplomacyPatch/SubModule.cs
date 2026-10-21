using TaleWorlds.MountAndBlade;

namespace CoopDiplomacyPatch
{
    /// <summary>
    /// The module's entry point. It only waits for Coop and Diplomacy; the code that
    /// works with them is in CoopDiplomacyPatch.Coop.dll, see <see cref="BridgeLoader"/>.
    /// </summary>
    public sealed class SubModule : MBSubModuleBase
    {
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Log.Info($"v{Runtime.Version} loading as {Runtime.Role}");
            BridgeLoader.InstallResolver();
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            BridgeLoader.TryStart();
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            BridgeLoader.Tick();
        }
    }
}
