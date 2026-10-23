using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using static CoopDiplomacyPatch.Bridge.Reflect;

namespace CoopDiplomacyPatch.Bridge
{
    /// <summary>
    /// In a player's game: redraws the banners above the settlements on the map. The game redraws
    /// one when its settlement changes hands or kingdom, keeping the banner it drew; colours that
    /// Coop brings a clan after that stay unseen until the player joins again.
    /// </summary>
    internal static class MapBanners
    {
        private static bool _bound;
        private static bool _missingLogged;
        private static PropertyInfo _mapScreen;
        private static MethodInfo _nameplateView;
        private static FieldInfo _dataSource;
        private static PropertyInfo _nameplates;
        private static PropertyInfo _settlement;
        private static FieldInfo _drawnBanner;
        private static MethodInfo _refresh;

        /// <summary>Redraws the banners of the settlements of these kingdoms; returns how many.</summary>
        public static int Redraw(ICollection<Kingdom> kingdoms)
        {
            if (kingdoms.Count == 0 || !Bind()) return 0;
            var mapScreen = _mapScreen.GetValue(null);
            var view = mapScreen == null ? null : _nameplateView.Invoke(mapScreen, null);
            var dataSource = view == null ? null : _dataSource.GetValue(view);
            if (dataSource == null || !(_nameplates.GetValue(dataSource) is IEnumerable nameplates))
            {
                if (!_missingLogged)
                {
                    _missingLogged = true;
                    Log.Warn($"client: no settlement nameplates to redraw: map screen {(mapScreen != null ? "found" : "missing")}, nameplate view {(view != null ? "found" : "missing")}");
                }
                return 0;
            }
            var redrawn = 0;
            foreach (var nameplate in nameplates.Cast<object>().ToList())
            {
                if (!(_settlement.GetValue(nameplate) is Settlement settlement) || !(settlement.MapFaction is Kingdom kingdom) || !kingdoms.Contains(kingdom))
                    continue;
                // Forgetting the banner it drew makes the nameplate draw the clan's banner of now.
                _drawnBanner.SetValue(nameplate, null);
                _refresh.Invoke(nameplate, new object[] { true });
                redrawn++;
            }
            return redrawn;
        }

        // The map's view models load with the campaign map, long after this patch has started.
        private static bool Bind()
        {
            if (_bound) return _refresh != null;
            var view = LoadedAssembly("SandBox.View");
            var gauntlet = LoadedAssembly("SandBox.GauntletUI");
            var viewModels = LoadedAssembly("SandBox.ViewModelCollection");
            if (view == null || gauntlet == null || viewModels == null) return false;
            _bound = true;
            try
            {
                var mapScreen = view.GetType("SandBox.View.Map.MapScreen") ?? throw MissingInGame("MapScreen");
                // The map's own view of the nameplates, which keeps them in its data source.
                var nameplateView = gauntlet.GetType("SandBox.GauntletUI.Map.GauntletMapSettlementNameplateView") ?? throw MissingInGame("GauntletMapSettlementNameplateView");
                var nameplates = viewModels.GetType("SandBox.ViewModelCollection.Nameplate.SettlementNameplatesVM") ?? throw MissingInGame("SettlementNameplatesVM");
                var nameplate = viewModels.GetType("SandBox.ViewModelCollection.Nameplate.SettlementNameplateVM") ?? throw MissingInGame("SettlementNameplateVM");
                _mapScreen = mapScreen.GetProperty("Instance", Any) ?? throw MissingInGame("MapScreen.Instance");
                _nameplateView = (mapScreen.GetMethod("GetMapView", Any) ?? throw MissingInGame("MapScreen.GetMapView")).MakeGenericMethod(nameplateView);
                _dataSource = nameplateView.GetField("_dataSource", Any) ?? throw MissingInGame("GauntletMapSettlementNameplateView._dataSource");
                _nameplates = nameplates.GetProperty("AllNameplates", Any) ?? throw MissingInGame("SettlementNameplatesVM.AllNameplates");
                _settlement = nameplate.GetProperty("Settlement", Any) ?? throw MissingInGame("SettlementNameplateVM.Settlement");
                _drawnBanner = nameplate.GetField("_latestBanner", Any) ?? throw MissingInGame("SettlementNameplateVM._latestBanner");
                _refresh = nameplate.GetMethod("RefreshDynamicProperties", Any) ?? throw MissingInGame("SettlementNameplateVM.RefreshDynamicProperties");
                return true;
            }
            catch (Exception e)
            {
                _refresh = null;
                Log.Warn("client: the banners above settlements cannot be redrawn, they keep their colours until the player joins again: " + e.Message);
                return false;
            }
        }

        private static Assembly LoadedAssembly(string name) =>
            AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == name);
    }
}
