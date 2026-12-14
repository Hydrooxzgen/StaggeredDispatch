using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;

namespace StaggeredDispatch
{
    public enum DispatchMode
    {
        AutoByStops = 0,
        FixedTime = 1
    }

    /// <summary>
    /// In-game Options UI settings and localization entries for StaggeredDispatch.
    /// </summary>
    [FileLocation(nameof(StaggeredDispatch))]
    [SettingsUIGroupOrder(kMainGroup, kDepotGroup)]
    [SettingsUIShowGroupName(kMainGroup, kDepotGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kMainGroup = "DispatchSettings";
        public const string kDepotGroup = "DepotStaggerSettings";

        public Setting(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        [SettingsUISection(kSection, kMainGroup)]
        public bool Enabled { get; set; }

        [SettingsUISection(kSection, kMainGroup)]
        public DispatchMode Mode { get; set; }

        [SettingsUISlider(min = 1, max = 10, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsNotAutoStopMode))]
        [SettingsUISection(kSection, kMainGroup)]
        public int StopsBeforeNextDispatch { get; set; }

        [SettingsUISlider(min = 5, max = 120, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsNotFixedTimeMode))]
        [SettingsUISection(kSection, kMainGroup)]
        public int DispatchIntervalSeconds { get; set; }

        [SettingsUISection(kSection, kMainGroup)]
        public bool AllowFirstVehicleImmediately { get; set; }

        [SettingsUISection(kSection, kDepotGroup)]
        public bool EnableDepotStagger { get; set; }

        [SettingsUISlider(min = 2, max = 60, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsDepotStaggerDisabled))]
        [SettingsUISection(kSection, kDepotGroup)]
        public int DepotDispatchIntervalSeconds { get; set; }

        [SettingsUIHideByCondition(typeof(Setting), nameof(IsDepotStaggerDisabled))]
        [SettingsUISection(kSection, kDepotGroup)]
        public bool HoldWhenDepotExitCongested { get; set; }

        [SettingsUISection(kSection, kMainGroup)]
        public bool DebugLogging { get; set; }

        [SettingsUIButton]
        [SettingsUISection(kSection, kMainGroup)]
        public bool ResetDefaults
        {
            set => SetDefaults();
        }

        public bool IsNotAutoStopMode() => Mode != DispatchMode.AutoByStops;

        public bool IsNotFixedTimeMode() => Mode != DispatchMode.FixedTime;

        public bool IsDepotStaggerDisabled() => !EnableDepotStagger;

        public override void SetDefaults()
        {
            Enabled = true;
            Mode = DispatchMode.AutoByStops;
            StopsBeforeNextDispatch = 1;
            DispatchIntervalSeconds = 15;
            AllowFirstVehicleImmediately = true;
            EnableDepotStagger = true;
            DepotDispatchIntervalSeconds = 5;
            HoldWhenDepotExitCongested = true;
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
                        { GetOptionGroupLocaleID(kDepotGroup), "车库跨线路调度" },
                        { GetOptionLabelLocaleID(nameof(Enabled)), "启用错峰发车" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "开启后，同一条交通线路每次只放行 1 辆车，避免车库同时发车把门口堵死。" },
                        { GetOptionLabelLocaleID(nameof(Mode)), "发车触发模式" },
                        { GetOptionDescLocaleID(nameof(Mode)), "选择按上一班车到达站点数自动发车，或按固定时间间隔发车。" },
                        { GetEnumValueLocaleID(DispatchMode.AutoByStops), "自动按站点识别" },
                        { GetEnumValueLocaleID(DispatchMode.FixedTime), "固定时间间隔" },
                        { GetOptionLabelLocaleID(nameof(StopsBeforeNextDispatch)), "到达站数后发车" },
                        { GetOptionDescLocaleID(nameof(StopsBeforeNextDispatch)), "上一班车离开车库并到达第 N 站后，自动放行下一辆车（例如设为 1 表示到达下 1 站后发车，设为 2 表示到达下 2 站后发车；修改后立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(DispatchIntervalSeconds)), "发车间隔（秒）" },
                        { GetOptionDescLocaleID(nameof(DispatchIntervalSeconds)), "同一条线路相邻两辆车出库的最小间隔时间（1 倍速下约 1 秒 = 60 模拟帧，修改后立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(AllowFirstVehicleImmediately)), "首车立即发车" },
                        { GetOptionDescLocaleID(nameof(AllowFirstVehicleImmediately)), "当线路当前在途车辆数为 0 时，第 1 辆车无需等待直接发车。" },
                        { GetOptionLabelLocaleID(nameof(EnableDepotStagger)), "启用同车库跨线路错峰" },
                        { GetOptionDescLocaleID(nameof(EnableDepotStagger)), "多条线路共用同一个车库（如轻轨/公交车库）时，不同线路之间也会错开出库时间，防止多个首车同一秒堵在车库大门口。" },
                        { GetOptionLabelLocaleID(nameof(DepotDispatchIntervalSeconds)), "同车库发车最小间隔（秒）" },
                        { GetOptionDescLocaleID(nameof(DepotDispatchIntervalSeconds)), "同一个车库向不同线路放行车辆之间的最小间隔秒数（1 倍速下约 1 秒 = 60 模拟帧，修改后立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(HoldWhenDepotExitCongested)), "车库出口拥堵时暂缓发车" },
                        { GetOptionDescLocaleID(nameof(HoldWhenDepotExitCongested)), "检测到车库出口 100 米内有本车库车辆持续被堵（排除等红灯和正常停站）时，暂缓该车库所有线路发车，待出口疏通后再放行。" },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "调试日志" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "在游戏日志中记录被延迟、放行及到站/车库拥堵检测的详细信息，便于排查问题。" },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "恢复默认设置" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "将所有选项重置为默认值（启用、自动按站点识别、到达第 1 站后发车、启用同车库错峰）。" },
                    };

                case "zh-HANT":
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch 錯峰發車" },
                        { GetOptionTabLocaleID(kSection), "一般" },
                        { GetOptionGroupLocaleID(kMainGroup), "發車調度設定" },
                        { GetOptionGroupLocaleID(kDepotGroup), "車庫跨路線調度" },
                        { GetOptionLabelLocaleID(nameof(Enabled)), "啟用錯峰發車" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "開啟後，同一條交通路線每次只放行 1 輛車，避免車庫同時發車把門口堵死。" },
                        { GetOptionLabelLocaleID(nameof(Mode)), "發車觸發模式" },
                        { GetOptionDescLocaleID(nameof(Mode)), "選擇依上一班車到達站點數自動發車，或依固定時間間隔發車。" },
                        { GetEnumValueLocaleID(DispatchMode.AutoByStops), "自動按站點識別" },
                        { GetEnumValueLocaleID(DispatchMode.FixedTime), "固定時間間隔" },
                        { GetOptionLabelLocaleID(nameof(StopsBeforeNextDispatch)), "到達站數後發車" },
                        { GetOptionDescLocaleID(nameof(StopsBeforeNextDispatch)), "上一班車離開車庫並到達第 N 站後，自動放行下一輛車（例如設為 1 表示到達下 1 站後發車，設為 2 表示到達下 2 站後發車；修改後立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(DispatchIntervalSeconds)), "發車間隔（秒）" },
                        { GetOptionDescLocaleID(nameof(DispatchIntervalSeconds)), "同一條路線相鄰兩輛車出庫的最小間隔時間（1 倍速下約 1 秒 = 60 模擬幀，修改後立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(AllowFirstVehicleImmediately)), "首車立即發車" },
                        { GetOptionDescLocaleID(nameof(AllowFirstVehicleImmediately)), "當路線目前在途車輛數為 0 時，第 1 輛車無需等待直接發車。" },
                        { GetOptionLabelLocaleID(nameof(EnableDepotStagger)), "啟用同車庫跨路線錯峰" },
                        { GetOptionDescLocaleID(nameof(EnableDepotStagger)), "多條路線共用同一個車庫（如輕軌/公車車庫）時，不同路線之間也會錯開出庫時間，防止多個首車同一秒堵在車庫大門口。" },
                        { GetOptionLabelLocaleID(nameof(DepotDispatchIntervalSeconds)), "同車庫發車最小間隔（秒）" },
                        { GetOptionDescLocaleID(nameof(DepotDispatchIntervalSeconds)), "同一個車庫向不同路線放行車輛之間的最小間隔秒數（1 倍速下約 1 秒 = 60 模擬幀，修改後立即生效）。" },
                        { GetOptionLabelLocaleID(nameof(HoldWhenDepotExitCongested)), "車庫出口壅塞時暫緩發車" },
                        { GetOptionDescLocaleID(nameof(HoldWhenDepotExitCongested)), "偵測到車庫出口 100 公尺內有本車庫車輛持續受阻（排除等紅燈與正常停站）時，暫緩該車庫所有路線發車，待出口疏通後再放行。" },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "偵錯日誌" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "在遊戲日誌中記錄被延遲、放行與到站/車庫壅塞偵測的詳細資訊，便於排查問題。" },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "恢復預設設定" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "將所有選項重設為預設值（啟用、自動按站點識別、到達第 1 站後發車、啟用同車庫錯峰）。" },
                    };

                default:
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch" },
                        { GetOptionTabLocaleID(kSection), "General" },
                        { GetOptionGroupLocaleID(kMainGroup), "Dispatch Settings" },
                        { GetOptionGroupLocaleID(kDepotGroup), "Shared Depot Staggering" },
                        { GetOptionLabelLocaleID(nameof(Enabled)), "Enable Staggered Dispatch" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "Dispatches at most one vehicle at a time per transit line to prevent depot exit congestion." },
                        { GetOptionLabelLocaleID(nameof(Mode)), "Dispatch Trigger Mode" },
                        { GetOptionDescLocaleID(nameof(Mode)), "Choose whether to automatically dispatch the next vehicle after the previous one reaches N stops, or after a fixed time interval." },
                        { GetEnumValueLocaleID(DispatchMode.AutoByStops), "Auto (By Stops Reached)" },
                        { GetEnumValueLocaleID(DispatchMode.FixedTime), "Fixed Time Interval" },
                        { GetOptionLabelLocaleID(nameof(StopsBeforeNextDispatch)), "Stops Before Next Dispatch" },
                        { GetOptionDescLocaleID(nameof(StopsBeforeNextDispatch)), "Dispatches the next vehicle once the previous vehicle reaches this many stops (e.g. 1 = after 1st stop, 2 = after 2nd stop; takes effect immediately)." },
                        { GetOptionLabelLocaleID(nameof(DispatchIntervalSeconds)), "Dispatch Interval (Seconds)" },
                        { GetOptionDescLocaleID(nameof(DispatchIntervalSeconds)), "Minimum interval between consecutive vehicle dispatches on the same route (approx. 60 simulation frames per second at 1x speed; takes effect immediately)." },
                        { GetOptionLabelLocaleID(nameof(AllowFirstVehicleImmediately)), "Allow First Vehicle Immediately" },
                        { GetOptionDescLocaleID(nameof(AllowFirstVehicleImmediately)), "Allows the first vehicle of a line with 0 active vehicles to dispatch without waiting." },
                        { GetOptionLabelLocaleID(nameof(EnableDepotStagger)), "Enable Cross-Line Depot Staggering" },
                        { GetOptionDescLocaleID(nameof(EnableDepotStagger)), "Staggers dispatches across different transit lines sharing the same depot so multiple first-vehicles do not spawn together at the depot exit." },
                        { GetOptionLabelLocaleID(nameof(DepotDispatchIntervalSeconds)), "Shared Depot Interval (Seconds)" },
                        { GetOptionDescLocaleID(nameof(DepotDispatchIntervalSeconds)), "Minimum interval between dispatches from the same depot across all lines (approx. 60 simulation frames per second at 1x speed; takes effect immediately)." },
                        { GetOptionLabelLocaleID(nameof(HoldWhenDepotExitCongested)), "Hold Dispatch When Depot Exit Is Congested" },
                        { GetOptionDescLocaleID(nameof(HoldWhenDepotExitCongested)), "Temporarily holds new dispatches from a depot when one of its vehicles is blocked near the depot exit (within 100 m, excluding red lights and station boarding)." },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "Debug Logging" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "Logs deferred, allowed, stop-arrival, and depot-exit congestion events to the game log." },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "Reset to Defaults" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "Resets all options to their default values (Enabled, Auto by stops = 1, shared depot staggering enabled)." },
                    };
            }
        }
    }
}
