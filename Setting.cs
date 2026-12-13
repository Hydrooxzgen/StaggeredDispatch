using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;

namespace StaggeredDispatch
{
    /// <summary>
    /// In-game Options UI settings and localization entries for StaggeredDispatch.
    /// </summary>
    [FileLocation(nameof(StaggeredDispatch))]
    [SettingsUIGroupOrder(kMainGroup)]
    [SettingsUIShowGroupName(kMainGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kMainGroup = "DispatchSettings";

        public Setting(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        [SettingsUISection(kSection, kMainGroup)]
        public bool Enabled { get; set; }

        [SettingsUISlider(min = 5, max = 120, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUISection(kSection, kMainGroup)]
        public int DispatchIntervalSeconds { get; set; }

        [SettingsUISection(kSection, kMainGroup)]
        public bool AllowFirstVehicleImmediately { get; set; }

        [SettingsUISection(kSection, kMainGroup)]
        public bool DebugLogging { get; set; }

        [SettingsUIButton]
        [SettingsUISection(kSection, kMainGroup)]
        public bool ResetDefaults
        {
            set => SetDefaults();
        }

        public override void SetDefaults()
        {
            Enabled = true;
            DispatchIntervalSeconds = 15;
            AllowFirstVehicleImmediately = true;
            DebugLogging = false;
        }

        /// <summary>
        /// Builds the Options UI localization dictionary for the given locale ID.
        /// </summary>
        public Dictionary<string, string> CreateLocaleDictionary(string localeId)
        {
            switch (localeId)
            {
                case "zh-HANS":
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch 错峰发车" },
                        { GetOptionTabLocaleID(kSection), "常规" },
                        { GetOptionGroupLocaleID(kMainGroup), "发车调度设置" },
                        { GetOptionLabelLocaleID(nameof(Enabled)), "启用错峰发车" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "开启后，同一条交通线路每次只放行 1 辆车，等待设定间隔后再放出下一辆，防止车库门口堵死。" },
                        { GetOptionLabelLocaleID(nameof(DispatchIntervalSeconds)), "发车间隔（秒）" },
                        { GetOptionDescLocaleID(nameof(DispatchIntervalSeconds)), "同一条线路相邻两辆车出库的最小间隔时间（1 倍速下约 1 秒 = 60 模拟帧，修改后立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(AllowFirstVehicleImmediately)), "首车立即发车" },
                        { GetOptionDescLocaleID(nameof(AllowFirstVehicleImmediately)), "当线路当前在途车辆数为 0 时，第 1 辆车无需等待间隔直接发车。" },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "调试日志" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "在游戏日志中记录被延迟和放行的发车请求，便于排查问题。" },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "恢复默认设置" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "将所有选项重置为默认值（启用、15 秒间隔、首车立即发车）。" },
                    };

                case "zh-HANT":
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch 錯峰發車" },
                        { GetOptionTabLocaleID(kSection), "一般" },
                        { GetOptionGroupLocaleID(kMainGroup), "發車調度設定" },
                        { GetOptionLabelLocaleID(nameof(Enabled)), "啟用錯峰發車" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "開啟後，同一條交通路線每次只放行 1 輛車，等待設定間隔後再放出下一輛，防止車庫門口堵死。" },
                        { GetOptionLabelLocaleID(nameof(DispatchIntervalSeconds)), "發車間隔（秒）" },
                        { GetOptionDescLocaleID(nameof(DispatchIntervalSeconds)), "同一條路線相鄰兩輛車出庫的最小間隔時間（1 倍速下約 1 秒 = 60 模擬幀，修改後立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(AllowFirstVehicleImmediately)), "首車立即發車" },
                        { GetOptionDescLocaleID(nameof(AllowFirstVehicleImmediately)), "當路線目前在途車輛數為 0 時，第 1 輛車無需等待間隔直接發車。" },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "偵錯日誌" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "在遊戲日誌中記錄被延遲與放行的發車請求，便於排查問題。" },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "恢復預設設定" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "將所有選項重設為預設值（啟用、15 秒間隔、首車立即發車）。" },
                    };

                default:
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch" },
                        { GetOptionTabLocaleID(kSection), "General" },
                        { GetOptionGroupLocaleID(kMainGroup), "Dispatch Settings" },
                        { GetOptionLabelLocaleID(nameof(Enabled)), "Enable Staggered Dispatch" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "Dispatches at most one vehicle per transit line within the configured interval to prevent depot exit congestion." },
                        { GetOptionLabelLocaleID(nameof(DispatchIntervalSeconds)), "Dispatch Interval (Seconds)" },
                        { GetOptionDescLocaleID(nameof(DispatchIntervalSeconds)), "Minimum interval between consecutive vehicle dispatches on the same route (approx. 60 simulation frames per second at 1x speed; takes effect immediately)." },
                        { GetOptionLabelLocaleID(nameof(AllowFirstVehicleImmediately)), "Allow First Vehicle Immediately" },
                        { GetOptionDescLocaleID(nameof(AllowFirstVehicleImmediately)), "Allows the first vehicle of a line with 0 active vehicles to dispatch without waiting." },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "Debug Logging" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "Logs deferred and allowed vehicle dispatch requests to the game log." },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "Reset to Defaults" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "Resets all options to their default values (Enabled, 15s interval, immediate first vehicle)." },
                    };
            }
        }
    }
}
