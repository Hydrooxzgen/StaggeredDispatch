using System;
using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using Game.Simulation;

namespace StaggeredDispatch
{
    /// <summary>
    /// Native Cities: Skylines II mod entry point for StaggeredDispatch.
    /// </summary>
    public sealed class Mod : IMod
    {
        public static readonly ILog Log = LogManager.GetLogger(nameof(StaggeredDispatch)).SetShowsErrorsInUI(false);

        public static Setting ActiveSetting { get; private set; }
        public static LineOverrideStore LineStore { get; private set; }
        public static bool IsLocalDevBuild { get; private set; }

        private List<(string LocaleId, MemorySource Source)> _localeSources;

        public void OnLoad(UpdateSystem updateSystem)
        {
            _localeSources = new List<(string LocaleId, MemorySource Source)>();
            IsLocalDevBuild = DetectLocalDevBuild(this);
            LineStore = new LineOverrideStore();
            LineStore.Load();

            ActiveSetting = new Setting(this);
            ActiveSetting.RegisterInOptionsUI();

            var localizationManager = GameManager.instance?.localizationManager;
            if (localizationManager != null)
            {
                foreach (var localeId in new[] { "zh-HANS", "zh-HANT", "en-US" })
                {
                    var source = new MemorySource(ActiveSetting.CreateLocaleDictionary(localeId));
                    localizationManager.AddSource(localeId, source);
                    _localeSources.Add((localeId, source));
                }
            }

            AssetDatabase.global.LoadSettings(nameof(StaggeredDispatch), ActiveSetting, new Setting(this));
            updateSystem.UpdateBefore<StaggeredDispatchSystem, TransportVehicleDispatchSystem>(SystemUpdatePhase.GameSimulation);

            Log.Info(
                $"StaggeredDispatch v1.3.0 ({(IsLocalDevBuild ? "Dev" : "Paradox")}) loaded (Enabled={ActiveSetting.Enabled}, Mode={ActiveSetting.Mode}, " +
                $"Stops={ActiveSetting.StopsBeforeNextDispatch}, Interval={ActiveSetting.DispatchIntervalSeconds}s, " +
                $"DepotStagger={ActiveSetting.EnableDepotStagger}, DepotInterval={ActiveSetting.DepotDispatchIntervalSeconds}s, " +
                $"DepotCongestionHold={ActiveSetting.HoldWhenDepotExitCongested}, FirstStopHold={ActiveSetting.HoldWhenFirstStopOccupied}, " +
                $"HubDispatch={ActiveSetting.EnableSharedHubDispatch}, HubInterval={ActiveSetting.HubDispatchIntervalSeconds}s, HubCongestionHold={ActiveSetting.HoldWhenHubCongested}, " +
                $"Unbunching={ActiveSetting.EnableStationUnbunching}, LineOverrides={LineStore.TotalOverrideCount}).");
        }

        public void OnDispose()
        {
            try
            {
                if (_localeSources != null)
                {
                    var localizationManager = GameManager.instance?.localizationManager;
                    if (localizationManager != null)
                    {
                        foreach (var (localeId, source) in _localeSources)
                        {
                            localizationManager.RemoveSource(localeId, source);
                        }
                    }
                    _localeSources.Clear();
                    _localeSources = null;
                }

                ActiveSetting?.UnregisterInOptionsUI();
                ActiveSetting = null;
                LineStore = null;
                IsLocalDevBuild = false;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        private static bool DetectLocalDevBuild(IMod mod)
        {
            try
            {
                var modManager = GameManager.instance?.modManager;
                if (modManager != null && modManager.TryGetExecutableAsset(mod, out var asset) && asset != null)
                {
                    return asset.isLocal;
                }

                string location = Assembly.GetExecutingAssembly().Location;
                return string.IsNullOrEmpty(location) ||
                       location.IndexOf("mods_subscribed", StringComparison.OrdinalIgnoreCase) < 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
