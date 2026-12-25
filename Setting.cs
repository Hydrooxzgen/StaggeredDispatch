using System.Collections.Generic;
using System.Reflection;
using Colossal.IO.AssetDatabase;
using Colossal.Json;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Localization;
using Game.UI.Widgets;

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
    [SettingsUITabOrder(kSection, kPerLineSection)]
    [SettingsUIGroupOrder(
        kMainGroup,
        kDepotGroup,
        kHubGroup,
        kUnbunchGroup,
        kMiscGroup,
        kPerLineSelectGroup,
        kPerLineConfigGroup)]
    [SettingsUIShowGroupName(
        kMainGroup,
        kDepotGroup,
        kHubGroup,
        kUnbunchGroup,
        kMiscGroup,
        kPerLineSelectGroup,
        kPerLineConfigGroup)]
    public sealed class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kPerLineSection = "PerLine";

        public const string kMainGroup = "DispatchSettings";
        public const string kDepotGroup = "DepotStaggerSettings";
        public const string kHubGroup = "SharedHubSettings";
        public const string kUnbunchGroup = "UnbunchingSettings";
        public const string kMiscGroup = "MiscSettings";

        public const string kPerLineSelectGroup = "PerLineSelect";
        public const string kPerLineConfigGroup = "PerLineConfig";

        private string _selectedLineKey = string.Empty;
        private bool _lineEnabled = true;
        private DispatchMode _lineMode = DispatchMode.AutoByStops;
        private int _lineStopsBeforeNextDispatch = 1;
        private int _lineDispatchIntervalSeconds = 15;
        private bool _lineHoldWhenFirstStopOccupied = true;
        private bool _lineEnableStationUnbunching = true;

        public Setting(IMod mod) : base(mod)
        {
            SetDefaults();
        }

        // --- Tab 1: Global Defaults ---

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

        [SettingsUISection(kSection, kDepotGroup)]
        public bool HoldWhenFirstStopOccupied { get; set; }

        [SettingsUISection(kSection, kHubGroup)]
        public bool EnableSharedHubDispatch { get; set; }

        [SettingsUISlider(min = 3, max = 60, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsSharedHubDispatchDisabled))]
        [SettingsUISection(kSection, kHubGroup)]
        public int HubDispatchIntervalSeconds { get; set; }

        [SettingsUIHideByCondition(typeof(Setting), nameof(IsSharedHubDispatchDisabled))]
        [SettingsUISection(kSection, kHubGroup)]
        public bool HoldWhenHubCongested { get; set; }

        [SettingsUISection(kSection, kUnbunchGroup)]
        public bool EnableStationUnbunching { get; set; }

        [SettingsUISlider(min = 40, max = 95, step = 5, scalarMultiplier = 1, unit = Unit.kPercentage)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsUnbunchingDisabled))]
        [SettingsUISection(kSection, kUnbunchGroup)]
        public int UnbunchingHeadwayPercent { get; set; }

        [SettingsUISlider(min = 5, max = 60, step = 5, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsUnbunchingDisabled))]
        [SettingsUISection(kSection, kUnbunchGroup)]
        public int UnbunchingMaxHoldSeconds { get; set; }

        [SettingsUIHideByCondition(typeof(Setting), nameof(IsUnbunchingDisabled))]
        [SettingsUISection(kSection, kUnbunchGroup)]
        public bool UnbunchingReleaseWhenBlocked { get; set; }

        [Exclude]
        [SettingsUISection(kSection, kMiscGroup)]
        public string ModVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                string baseVersion = v != null ? $"v{v.Major}.{v.Minor}.{v.Build}" : "v1.2.0";
                return Mod.IsLocalDevBuild ? $"{baseVersion} (Dev)" : baseVersion;
            }
        }

        [SettingsUISection(kSection, kMiscGroup)]
        public bool DebugLogging { get; set; }

        [SettingsUIButton]
        [SettingsUISection(kSection, kMiscGroup)]
        public bool ResetDefaults
        {
            set => SetDefaults();
        }

        // --- Tab 2: Per-Line Overrides (transient UI state excluded from .coc) ---

        [Exclude]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTransitLineDropdownItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetTransitLineDropdownVersion))]
        [SettingsUISection(kPerLineSection, kPerLineSelectGroup)]
        public string SelectedLineKey
        {
            get
            {
                EnsureSelectedLineValid();
                return _selectedLineKey;
            }
            set
            {
                string next = value ?? string.Empty;
                if (_selectedLineKey != next)
                {
                    _selectedLineKey = next;
                }
                LoadSelectedLineFields();
            }
        }

        [Exclude]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HasNoSelectedLine))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public bool UseCustomLineConfig
        {
            get => HasSelectedLineOverride();
            set
            {
                if (HasNoSelectedLine())
                    return;

                var store = Mod.LineStore;
                if (store == null || string.IsNullOrEmpty(store.CurrentCityKey))
                    return;

                if (value)
                {
                    if (!store.HasOverride(store.CurrentCityKey, _selectedLineKey))
                    {
                        LoadSelectedLineFields();
                        SaveSelectedLineOverride();
                    }
                }
                else
                {
                    store.RemoveOverride(store.CurrentCityKey, _selectedLineKey);
                    LoadSelectedLineFields();
                }
            }
        }

        [Exclude]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabled))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public bool LineEnabled
        {
            get => _lineEnabled;
            set
            {
                _lineEnabled = value;
                SaveSelectedLineOverride();
            }
        }

        [Exclude]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabled))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public DispatchMode LineMode
        {
            get => _lineMode;
            set
            {
                _lineMode = value;
                SaveSelectedLineOverride();
            }
        }

        [Exclude]
        [SettingsUISlider(min = 1, max = 10, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabledOrNotAutoStop))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public int LineStopsBeforeNextDispatch
        {
            get => _lineStopsBeforeNextDispatch;
            set
            {
                _lineStopsBeforeNextDispatch = value;
                SaveSelectedLineOverride();
            }
        }

        [Exclude]
        [SettingsUISlider(min = 5, max = 120, step = 1, scalarMultiplier = 1, unit = Unit.kInteger)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabledOrNotFixedTime))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public int LineDispatchIntervalSeconds
        {
            get => _lineDispatchIntervalSeconds;
            set
            {
                _lineDispatchIntervalSeconds = value;
                SaveSelectedLineOverride();
            }
        }

        [Exclude]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabled))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public bool LineHoldWhenFirstStopOccupied
        {
            get => _lineHoldWhenFirstStopOccupied;
            set
            {
                _lineHoldWhenFirstStopOccupied = value;
                SaveSelectedLineOverride();
            }
        }

        [Exclude]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabled))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public bool LineEnableStationUnbunching
        {
            get => _lineEnableStationUnbunching;
            set
            {
                _lineEnableStationUnbunching = value;
                SaveSelectedLineOverride();
            }
        }

        [Exclude]
        [SettingsUIButton]
        [SettingsUIHideByCondition(typeof(Setting), nameof(IsCustomLineConfigDisabled))]
        [SettingsUISection(kPerLineSection, kPerLineConfigGroup)]
        public bool ResetSelectedLine
        {
            set
            {
                if (HasNoSelectedLine())
                    return;

                var store = Mod.LineStore;
                if (store != null && !string.IsNullOrEmpty(store.CurrentCityKey))
                {
                    store.RemoveOverride(store.CurrentCityKey, _selectedLineKey);
                }
                LoadSelectedLineFields();
            }
        }

        // --- Visibility Helpers ---

        public bool IsNotAutoStopMode() => Mode != DispatchMode.AutoByStops;

        public bool IsNotFixedTimeMode() => Mode != DispatchMode.FixedTime;

        public bool IsDepotStaggerDisabled() => !EnableDepotStagger;

        public bool IsSharedHubDispatchDisabled() => !EnableSharedHubDispatch;

        public bool IsUnbunchingDisabled() => !EnableStationUnbunching;

        public bool HasNoSelectedLine()
        {
            EnsureSelectedLineValid();
            var store = Mod.LineStore;
            return store == null ||
                   string.IsNullOrEmpty(store.CurrentCityKey) ||
                   string.IsNullOrEmpty(_selectedLineKey) ||
                   store.GetLineSnapshots().Count == 0;
        }

        public bool IsCustomLineConfigDisabled() => HasNoSelectedLine() || !HasSelectedLineOverride();

        public bool IsCustomLineConfigDisabledOrNotAutoStop() =>
            IsCustomLineConfigDisabled() || _lineMode != DispatchMode.AutoByStops;

        public bool IsCustomLineConfigDisabledOrNotFixedTime() =>
            IsCustomLineConfigDisabled() || _lineMode != DispatchMode.FixedTime;

        public int GetTransitLineDropdownVersion() => Mod.LineStore?.DropdownVersion ?? 0;

        public static DropdownItem<string>[] GetTransitLineDropdownItems()
        {
            var store = Mod.LineStore;
            if (store == null)
            {
                return new[]
                {
                    new DropdownItem<string>
                    {
                        value = string.Empty,
                        displayName = LocalizedString.Value("（请先进入存档加载线路 / Load a save to list lines）"),
                        disabled = true
                    }
                };
            }

            var snapshots = store.GetLineSnapshots();
            if (snapshots.Count == 0)
            {
                return new[]
                {
                    new DropdownItem<string>
                    {
                        value = string.Empty,
                        displayName = LocalizedString.Value("（请先进入存档加载线路 / Load a save to list lines）"),
                        disabled = true
                    }
                };
            }

            var items = new DropdownItem<string>[snapshots.Count];
            for (int i = 0; i < snapshots.Count; i++)
            {
                var snap = snapshots[i];
                bool hasOverride = !string.IsNullOrEmpty(store.CurrentCityKey) &&
                                   store.HasOverride(store.CurrentCityKey, snap.LineKey);
                string label = hasOverride ? $"★ {snap.DisplayName}" : snap.DisplayName;
                items[i] = new DropdownItem<string>
                {
                    value = snap.LineKey,
                    displayName = LocalizedString.Value(label)
                };
            }

            return items;
        }

        private void EnsureSelectedLineValid()
        {
            var store = Mod.LineStore;
            if (store == null)
            {
                _selectedLineKey = string.Empty;
                return;
            }

            var snapshots = store.GetLineSnapshots();
            if (snapshots.Count == 0)
            {
                _selectedLineKey = string.Empty;
                return;
            }

            if (!string.IsNullOrEmpty(_selectedLineKey))
            {
                for (int i = 0; i < snapshots.Count; i++)
                {
                    if (snapshots[i].LineKey == _selectedLineKey)
                        return;
                }
            }

            _selectedLineKey = snapshots[0].LineKey;
            LoadSelectedLineFields();
        }

        private bool HasSelectedLineOverride()
        {
            var store = Mod.LineStore;
            if (store == null || string.IsNullOrEmpty(store.CurrentCityKey) || string.IsNullOrEmpty(_selectedLineKey))
                return false;

            return store.HasOverride(store.CurrentCityKey, _selectedLineKey);
        }

        private void LoadSelectedLineFields()
        {
            var store = Mod.LineStore;
            LineConfig cfg = null;
            if (store != null && !string.IsNullOrEmpty(store.CurrentCityKey) && !string.IsNullOrEmpty(_selectedLineKey))
            {
                store.TryGetOverride(store.CurrentCityKey, _selectedLineKey, out cfg);
            }

            if (cfg == null)
            {
                cfg = LineConfig.FromGlobal(this);
            }

            _lineEnabled = cfg.Enabled;
            _lineMode = cfg.Mode;
            _lineStopsBeforeNextDispatch = cfg.StopsBeforeNextDispatch;
            _lineDispatchIntervalSeconds = cfg.DispatchIntervalSeconds;
            _lineHoldWhenFirstStopOccupied = cfg.HoldWhenFirstStopOccupied;
            _lineEnableStationUnbunching = cfg.EnableStationUnbunching;
        }

        private void SaveSelectedLineOverride()
        {
            var store = Mod.LineStore;
            if (store == null || string.IsNullOrEmpty(store.CurrentCityKey) || string.IsNullOrEmpty(_selectedLineKey))
                return;

            var cfg = new LineConfig
            {
                Enabled = _lineEnabled,
                Mode = _lineMode,
                StopsBeforeNextDispatch = _lineStopsBeforeNextDispatch,
                DispatchIntervalSeconds = _lineDispatchIntervalSeconds,
                HoldWhenFirstStopOccupied = _lineHoldWhenFirstStopOccupied,
                EnableStationUnbunching = _lineEnableStationUnbunching
            };
            store.SetOverride(store.CurrentCityKey, _selectedLineKey, cfg);
        }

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
            HoldWhenFirstStopOccupied = true;
            EnableSharedHubDispatch = true;
            HubDispatchIntervalSeconds = 10;
            HoldWhenHubCongested = true;
            EnableStationUnbunching = true;
            UnbunchingHeadwayPercent = 75;
            UnbunchingMaxHoldSeconds = 25;
            UnbunchingReleaseWhenBlocked = true;
            DebugLogging = false;
            LoadSelectedLineFields();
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
                        { GetOptionTabLocaleID(kSection), "全局默认" },
                        { GetOptionTabLocaleID(kPerLineSection), "单线路独立配置" },
                        { GetOptionGroupLocaleID(kMainGroup), "发车调度设置" },
                        { GetOptionGroupLocaleID(kDepotGroup), "车库与首站防堵" },
                        { GetOptionGroupLocaleID(kHubGroup), "共享枢纽跨线智能调度" },
                        { GetOptionGroupLocaleID(kUnbunchGroup), "站台动态防串车" },
                        { GetOptionGroupLocaleID(kMiscGroup), "其他与日志" },
                        { GetOptionGroupLocaleID(kPerLineSelectGroup), "选择要配置的线路" },
                        { GetOptionGroupLocaleID(kPerLineConfigGroup), "该线路独立规则（覆盖全局默认）" },

                        { GetOptionLabelLocaleID(nameof(Enabled)), "启用错峰发车" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "开启后，同一条交通线路每次只放行 1 辆车，避免车库同时发车把门口堵死。" },
                        { GetOptionLabelLocaleID(nameof(Mode)), "发车触发模式" },
                        { GetOptionDescLocaleID(nameof(Mode)), "选择按上一班车离开第 N 站后自动发车，或按固定时间间隔发车。" },
                        { GetEnumValueLocaleID(DispatchMode.AutoByStops), "自动按离站识别" },
                        { GetEnumValueLocaleID(DispatchMode.FixedTime), "固定时间间隔" },
                        { GetOptionLabelLocaleID(nameof(StopsBeforeNextDispatch)), "离开站数后发车" },
                        { GetOptionDescLocaleID(nameof(StopsBeforeNextDispatch)), "上一班车完成上下客/掉头并离开第 N 站后，自动放行下一辆车（例如设为 1 表示离开第 1 站后发车；修改后立即生效）。" },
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
                        { GetOptionLabelLocaleID(nameof(HoldWhenFirstStopOccupied)), "首站 / 掉头站占用避让" },
                        { GetOptionDescLocaleID(nameof(HoldWhenFirstStopOccupied)), "发车前若检测到首站（或轨交掉头区）正被本线回程车或同轨车辆占用，则暂缓出库，避免新车进站与正在掉头的车辆顶牛，无需删车。" },

                        { GetOptionLabelLocaleID(nameof(EnableSharedHubDispatch)), "启用共享枢纽跨线智能调度" },
                        { GetOptionDescLocaleID(nameof(EnableSharedHubDispatch)), "自动识别共用同一座换乘大站/枢纽的多条同类型线路（例如 4 条地铁共用同站），综合所有关联线路的路况错峰放车、缺车少车优先，并在站台防串车时主动避让关联线路来车。" },
                        { GetOptionLabelLocaleID(nameof(HubDispatchIntervalSeconds)), "共享枢纽跨线发车间隔（秒）" },
                        { GetOptionDescLocaleID(nameof(HubDispatchIntervalSeconds)), "共用同一个枢纽的多条线路之间，两次放行新车的最小间隔时间（即使来自不同车库也会错开；1 倍速下约 1 秒 = 60 模拟帧）。" },
                        { GetOptionLabelLocaleID(nameof(HoldWhenHubCongested)), "枢纽咽喉拥堵时暂缓关联线路发车" },
                        { GetOptionDescLocaleID(nameof(HoldWhenHubCongested)), "检测到共享枢纽周围 150 米咽喉道岔区有任意关联线路车辆持续受阻（排除等红灯与正常停站）时，自动暂缓该枢纽所有关联线路的新车出库，待疏通后再放行。" },

                        { GetOptionLabelLocaleID(nameof(EnableStationUnbunching)), "启用站台动态防串车" },
                        { GetOptionDescLocaleID(nameof(EnableStationUnbunching)), "车辆在途追尾靠近前车时，通过动态延长停站等待时间柔和拉开间隔，避免几辆车扎堆跑。" },
                        { GetOptionLabelLocaleID(nameof(UnbunchingHeadwayPercent)), "目标间距比例" },
                        { GetOptionDescLocaleID(nameof(UnbunchingHeadwayPercent)), "期望保持的前后车发车间隔占线路理论间隔的百分比（推荐 75%）。" },
                        { GetOptionLabelLocaleID(nameof(UnbunchingMaxHoldSeconds)), "单站最长等待上限（秒）" },
                        { GetOptionDescLocaleID(nameof(UnbunchingMaxHoldSeconds)), "为防串车而在单个站台额外停留的最长时间，避免长时间占站。" },
                        { GetOptionLabelLocaleID(nameof(UnbunchingReleaseWhenBlocked)), "后方来车 / 被堵时提前发车" },
                        { GetOptionDescLocaleID(nameof(UnbunchingReleaseWhenBlocked)), "停站拉距期间若后方有车被挡住或同线后车即将进站，立即取消剩余等待提前发车腾出站台。" },

                        { GetOptionLabelLocaleID(nameof(ModVersion)), "版本号" },
                        { GetOptionDescLocaleID(nameof(ModVersion)), "当前已加载的 StaggeredDispatch 模组版本。" },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "调试日志" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "在游戏日志中记录发车放行、延迟、首站避让与站台防串车的详细信息，便于排查问题。" },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "恢复默认设置" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "将全局默认选项重置为初始推荐值（不影响已保存的单线路独立配置）。" },

                        { GetOptionLabelLocaleID(nameof(SelectedLineKey)), "选择交通线路" },
                        { GetOptionDescLocaleID(nameof(SelectedLineKey)), "列出当前存档的所有公交、电车、地铁、火车、轮船和飞机线路（带 ★ 表示已启用独立配置）。" },
                        { GetOptionLabelLocaleID(nameof(UseCustomLineConfig)), "为该线路启用独立配置" },
                        { GetOptionDescLocaleID(nameof(UseCustomLineConfig)), "开启后，该线路将使用下方独立参数覆盖全局默认设置；关闭则立即恢复跟随全局默认。" },
                        { GetOptionLabelLocaleID(nameof(LineEnabled)), "该线路启用错峰发车" },
                        { GetOptionDescLocaleID(nameof(LineEnabled)), "关闭后，本线路的发车请求将完全由游戏原版直接调度。" },
                        { GetOptionLabelLocaleID(nameof(LineMode)), "该线路发车触发模式" },
                        { GetOptionDescLocaleID(nameof(LineMode)), "为该线路单独选择按离站计数或固定时间间隔。" },
                        { GetOptionLabelLocaleID(nameof(LineStopsBeforeNextDispatch)), "该线路离开站数后发车" },
                        { GetOptionDescLocaleID(nameof(LineStopsBeforeNextDispatch)), "该线路上一班车离开第 N 站后再放行下一辆车。" },
                        { GetOptionLabelLocaleID(nameof(LineDispatchIntervalSeconds)), "该线路发车间隔（秒）" },
                        { GetOptionDescLocaleID(nameof(LineDispatchIntervalSeconds)), "该线路相邻两辆车出库的最小固定间隔秒数。" },
                        { GetOptionLabelLocaleID(nameof(LineHoldWhenFirstStopOccupied)), "该线路启用首站 / 掉头站避让" },
                        { GetOptionDescLocaleID(nameof(LineHoldWhenFirstStopOccupied)), "该线路发车前检测首站及折返区是否被占用，避免进站顶牛。" },
                        { GetOptionLabelLocaleID(nameof(LineEnableStationUnbunching)), "该线路启用站台防串车" },
                        { GetOptionDescLocaleID(nameof(LineEnableStationUnbunching)), "单独控制该线路在站台是否启用动态拉开前后车间距。" },
                        { GetOptionLabelLocaleID(nameof(ResetSelectedLine)), "重置该线路为全局默认" },
                        { GetOptionDescLocaleID(nameof(ResetSelectedLine)), "清除该线路的独立配置，使其恢复遵循全局默认设置。" },
                    };

                case "zh-HANT":
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch 錯峰發車" },
                        { GetOptionTabLocaleID(kSection), "全域預設" },
                        { GetOptionTabLocaleID(kPerLineSection), "單路線獨立設定" },
                        { GetOptionGroupLocaleID(kMainGroup), "發車調度設定" },
                        { GetOptionGroupLocaleID(kDepotGroup), "車庫與首站防堵" },
                        { GetOptionGroupLocaleID(kHubGroup), "共享樞紐跨線智慧調度" },
                        { GetOptionGroupLocaleID(kUnbunchGroup), "站台動態防串車" },
                        { GetOptionGroupLocaleID(kMiscGroup), "其他與日誌" },
                        { GetOptionGroupLocaleID(kPerLineSelectGroup), "選擇要設定的路線" },
                        { GetOptionGroupLocaleID(kPerLineConfigGroup), "該路線獨立規則（覆蓋全域預設）" },

                        { GetOptionLabelLocaleID(nameof(Enabled)), "啟用錯峰發車" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "開啟後，同一條交通路線每次只放行 1 輛車，避免車庫同時發車把門口堵死。" },
                        { GetOptionLabelLocaleID(nameof(Mode)), "發車觸發模式" },
                        { GetOptionDescLocaleID(nameof(Mode)), "選擇依上一班車離開第 N 站後自動發車，或依固定時間間隔發車。" },
                        { GetEnumValueLocaleID(DispatchMode.AutoByStops), "自動按離站識別" },
                        { GetEnumValueLocaleID(DispatchMode.FixedTime), "固定時間間隔" },
                        { GetOptionLabelLocaleID(nameof(StopsBeforeNextDispatch)), "離開站數後發車" },
                        { GetOptionDescLocaleID(nameof(StopsBeforeNextDispatch)), "上一班車完成上下客/掉頭並離開第 N 站後，自動放行下一輛車（例如設為 1 表示離開第 1 站後發車；修改後立即生效）。" },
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
                        { GetOptionLabelLocaleID(nameof(HoldWhenFirstStopOccupied)), "首站 / 掉頭站佔用避讓" },
                        { GetOptionDescLocaleID(nameof(HoldWhenFirstStopOccupied)), "發車前若偵測到首站（或軌交掉頭區）正被本線回程車或同軌車輛佔用，則暫緩出庫，避免新車進站與正在掉頭的車輛頂牛，無需刪車。" },

                        { GetOptionLabelLocaleID(nameof(EnableSharedHubDispatch)), "啟用共享樞紐跨線智慧調度" },
                        { GetOptionDescLocaleID(nameof(EnableSharedHubDispatch)), "自動識別共用同一座轉乘樞紐站的多條同類型路線（例如 4 條地鐵共用同站），綜合所有關聯路線路況錯峰放車、缺車優先，並在站台防串車時主動避讓關聯路線來車。" },
                        { GetOptionLabelLocaleID(nameof(HubDispatchIntervalSeconds)), "共享樞紐跨線發車間隔（秒）" },
                        { GetOptionDescLocaleID(nameof(HubDispatchIntervalSeconds)), "共用同一個樞紐的多條路線之間，兩次放行新車的最小間隔時間（即使來自不同車庫也會錯開；1 倍速下約 1 秒 = 60 模擬幀）。" },
                        { GetOptionLabelLocaleID(nameof(HoldWhenHubCongested)), "樞紐咽喉壅塞時暫緩關聯路線發車" },
                        { GetOptionDescLocaleID(nameof(HoldWhenHubCongested)), "偵測到共享樞紐周圍 150 公尺咽喉道岔區有任意關聯路線車輛持續受阻（排除等紅燈與正常停站）時，自動暫緩該樞紐所有關聯路線的新車出庫，待疏通後再放行。" },

                        { GetOptionLabelLocaleID(nameof(EnableStationUnbunching)), "啟用站台動態防串車" },
                        { GetOptionDescLocaleID(nameof(EnableStationUnbunching)), "車輛在途追近前車時，透過動態延長停站等待時間柔和拉開間隔，避免多輛車扎堆。" },
                        { GetOptionLabelLocaleID(nameof(UnbunchingHeadwayPercent)), "目標間距比例" },
                        { GetOptionDescLocaleID(nameof(UnbunchingHeadwayPercent)), "期望保持的前後車發車間隔佔路線理論間隔的百分比（推薦 75%）。" },
                        { GetOptionLabelLocaleID(nameof(UnbunchingMaxHoldSeconds)), "單站最長等待上限（秒）" },
                        { GetOptionDescLocaleID(nameof(UnbunchingMaxHoldSeconds)), "為防串車而在單個站台額外停留的最長時間，避免長時間佔站。" },
                        { GetOptionLabelLocaleID(nameof(UnbunchingReleaseWhenBlocked)), "後方來車 / 受阻時提前發車" },
                        { GetOptionDescLocaleID(nameof(UnbunchingReleaseWhenBlocked)), "停站拉距期間若後方有車被擋住或同線後車即將進站，立即取消剩餘等待提前發車騰出站台。" },

                        { GetOptionLabelLocaleID(nameof(ModVersion)), "版本號" },
                        { GetOptionDescLocaleID(nameof(ModVersion)), "目前載入的 StaggeredDispatch 模組版本。" },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "偵錯日誌" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "在遊戲日誌中記錄發車放行、延遲、首站避讓與站台防串車的詳細資訊，便於排查問題。" },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "恢復預設設定" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "將全域預設選項重設為初始推薦值（不影響已儲存的單路線獨立設定）。" },

                        { GetOptionLabelLocaleID(nameof(SelectedLineKey)), "選擇交通路線" },
                        { GetOptionDescLocaleID(nameof(SelectedLineKey)), "列出目前存檔的所有公車、電車、地鐵、火車、渡輪與飛機路線（帶 ★ 表示已啟用獨立設定）。" },
                        { GetOptionLabelLocaleID(nameof(UseCustomLineConfig)), "為該路線啟用獨立設定" },
                        { GetOptionDescLocaleID(nameof(UseCustomLineConfig)), "開啟後，該路線將使用下方獨立參數覆蓋全域預設設定；關閉則立即恢復跟隨全域預設。" },
                        { GetOptionLabelLocaleID(nameof(LineEnabled)), "該路線啟用錯峰發車" },
                        { GetOptionDescLocaleID(nameof(LineEnabled)), "關閉後，本路線的發車請求將完全由遊戲原版直接調度。" },
                        { GetOptionLabelLocaleID(nameof(LineMode)), "該路線發車觸發模式" },
                        { GetOptionDescLocaleID(nameof(LineMode)), "為該路線單獨選擇依離站計數或固定時間間隔。" },
                        { GetOptionLabelLocaleID(nameof(LineStopsBeforeNextDispatch)), "該路線離開站數後發車" },
                        { GetOptionDescLocaleID(nameof(LineStopsBeforeNextDispatch)), "該路線上一班車離開第 N 站後再放行下一輛車。" },
                        { GetOptionLabelLocaleID(nameof(LineDispatchIntervalSeconds)), "該路線發車間隔（秒）" },
                        { GetOptionDescLocaleID(nameof(LineDispatchIntervalSeconds)), "該路線相鄰兩輛車出庫的最小固定間隔秒數。" },
                        { GetOptionLabelLocaleID(nameof(LineHoldWhenFirstStopOccupied)), "該路線啟用首站 / 掉頭站避讓" },
                        { GetOptionDescLocaleID(nameof(LineHoldWhenFirstStopOccupied)), "該路線發車前偵測首站及折返區是否被佔用，避免進站頂牛。" },
                        { GetOptionLabelLocaleID(nameof(LineEnableStationUnbunching)), "該路線啟用站台防串車" },
                        { GetOptionDescLocaleID(nameof(LineEnableStationUnbunching)), "單獨控制該路線在站台是否啟用動態拉開前後車間距。" },
                        { GetOptionLabelLocaleID(nameof(ResetSelectedLine)), "重設該路線為全域預設" },
                        { GetOptionDescLocaleID(nameof(ResetSelectedLine)), "清除該路線的獨立設定，使其恢復遵循全域預設設定。" },
                    };

                default:
                    return new Dictionary<string, string>
                    {
                        { GetSettingsLocaleID(), "StaggeredDispatch" },
                        { GetOptionTabLocaleID(kSection), "Global Defaults" },
                        { GetOptionTabLocaleID(kPerLineSection), "Per-Line Config" },
                        { GetOptionGroupLocaleID(kMainGroup), "Dispatch Settings" },
                        { GetOptionGroupLocaleID(kDepotGroup), "Depot & First-Stop Protection" },
                        { GetOptionGroupLocaleID(kHubGroup), "Shared Hub Smart Dispatch" },
                        { GetOptionGroupLocaleID(kUnbunchGroup), "Dynamic Station Unbunching" },
                        { GetOptionGroupLocaleID(kMiscGroup), "Misc & Logging" },
                        { GetOptionGroupLocaleID(kPerLineSelectGroup), "Select Transit Line" },
                        { GetOptionGroupLocaleID(kPerLineConfigGroup), "Line Override Settings" },

                        { GetOptionLabelLocaleID(nameof(Enabled)), "Enable Staggered Dispatch" },
                        { GetOptionDescLocaleID(nameof(Enabled)), "Dispatches at most one vehicle at a time per transit line to prevent depot exit congestion." },
                        { GetOptionLabelLocaleID(nameof(Mode)), "Dispatch Trigger Mode" },
                        { GetOptionDescLocaleID(nameof(Mode)), "Choose whether to automatically dispatch the next vehicle after the previous one departs N stops, or after a fixed time interval." },
                        { GetEnumValueLocaleID(DispatchMode.AutoByStops), "Auto (By Stops Departed)" },
                        { GetEnumValueLocaleID(DispatchMode.FixedTime), "Fixed Time Interval" },
                        { GetOptionLabelLocaleID(nameof(StopsBeforeNextDispatch)), "Stops Departed Before Next Dispatch" },
                        { GetOptionDescLocaleID(nameof(StopsBeforeNextDispatch)), "Dispatches the next vehicle after the previous vehicle finishes boarding/turning around and leaves this many stops (takes effect immediately)." },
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
                        { GetOptionLabelLocaleID(nameof(HoldWhenFirstStopOccupied)), "Hold When First Stop / Turnaround Is Occupied" },
                        { GetOptionDescLocaleID(nameof(HoldWhenFirstStopOccupied)), "Holds new dispatches while a returning vehicle or same-rail vehicle is occupying the line's first stop / turnaround area, preventing head-on jams without deleting vehicles." },

                        { GetOptionLabelLocaleID(nameof(EnableSharedHubDispatch)), "Enable Shared Hub Smart Dispatch" },
                        { GetOptionDescLocaleID(nameof(EnableSharedHubDispatch)), "Automatically detects transit hubs shared by 2+ lines of the same type (e.g., 4 metro lines sharing one station), coordinates cross-depot dispatch timing, prioritizes starved lines, and yields hub platforms to approaching peer lines." },
                        { GetOptionLabelLocaleID(nameof(HubDispatchIntervalSeconds)), "Shared Hub Cross-Line Interval (Seconds)" },
                        { GetOptionDescLocaleID(nameof(HubDispatchIntervalSeconds)), "Minimum interval between new vehicle dispatches across different lines sharing the same hub, even if dispatched from different depots (approx. 60 frames/sec at 1x speed)." },
                        { GetOptionLabelLocaleID(nameof(HoldWhenHubCongested)), "Hold Dispatches When Hub Throat Is Congested" },
                        { GetOptionDescLocaleID(nameof(HoldWhenHubCongested)), "Temporarily holds new dispatches for all lines sharing a hub when any peer-line vehicle is continuously blocked within 150 m of the hub throat (excluding red lights and station boarding)." },

                        { GetOptionLabelLocaleID(nameof(EnableStationUnbunching)), "Enable Dynamic Station Unbunching" },
                        { GetOptionDescLocaleID(nameof(EnableStationUnbunching)), "Gently extends station dwell time when a vehicle catches up too closely behind the preceding vehicle on the same line." },
                        { GetOptionLabelLocaleID(nameof(UnbunchingHeadwayPercent)), "Target Headway Ratio" },
                        { GetOptionDescLocaleID(nameof(UnbunchingHeadwayPercent)), "Target minimum headway between consecutive departures at a stop as a percentage of the line's ideal interval (recommended 75%)." },
                        { GetOptionLabelLocaleID(nameof(UnbunchingMaxHoldSeconds)), "Max Unbunching Hold Per Stop (Seconds)" },
                        { GetOptionDescLocaleID(nameof(UnbunchingMaxHoldSeconds)), "Maximum extra dwell time added at a single stop to prevent blocking platforms too long." },
                        { GetOptionLabelLocaleID(nameof(UnbunchingReleaseWhenBlocked)), "Release Early When Blocking Traffic" },
                        { GetOptionDescLocaleID(nameof(UnbunchingReleaseWhenBlocked)), "Cancels remaining unbunching hold immediately if a vehicle behind is blocked or another vehicle on the same line is approaching the stop." },

                        { GetOptionLabelLocaleID(nameof(ModVersion)), "Mod Version" },
                        { GetOptionDescLocaleID(nameof(ModVersion)), "Currently loaded version of StaggeredDispatch." },
                        { GetOptionLabelLocaleID(nameof(DebugLogging)), "Debug Logging" },
                        { GetOptionDescLocaleID(nameof(DebugLogging)), "Logs dispatch, first-stop hold, depot-exit congestion, and unbunching events to the game log." },
                        { GetOptionLabelLocaleID(nameof(ResetDefaults)), "Reset to Defaults" },
                        { GetOptionDescLocaleID(nameof(ResetDefaults)), "Resets global default options (does not erase saved per-line overrides)." },

                        { GetOptionLabelLocaleID(nameof(SelectedLineKey)), "Select Transit Line" },
                        { GetOptionDescLocaleID(nameof(SelectedLineKey)), "Lists all transit lines in the currently loaded city (★ indicates a custom per-line override is active)." },
                        { GetOptionLabelLocaleID(nameof(UseCustomLineConfig)), "Use Custom Config For This Line" },
                        { GetOptionDescLocaleID(nameof(UseCustomLineConfig)), "When enabled, this line uses the settings below instead of Global Defaults. Turn off to follow Global Defaults again." },
                        { GetOptionLabelLocaleID(nameof(LineEnabled)), "Enable Staggered Dispatch (This Line)" },
                        { GetOptionDescLocaleID(nameof(LineEnabled)), "When off, dispatches for this line bypass throttling and follow vanilla behavior." },
                        { GetOptionLabelLocaleID(nameof(LineMode)), "Dispatch Mode (This Line)" },
                        { GetOptionDescLocaleID(nameof(LineMode)), "Choose stop-departure tracking or fixed time interval for this line." },
                        { GetOptionLabelLocaleID(nameof(LineStopsBeforeNextDispatch)), "Stops Departed Before Next Dispatch (This Line)" },
                        { GetOptionDescLocaleID(nameof(LineStopsBeforeNextDispatch)), "Next vehicle dispatches after the previous vehicle departs N stops on this line." },
                        { GetOptionLabelLocaleID(nameof(LineDispatchIntervalSeconds)), "Dispatch Interval Seconds (This Line)" },
                        { GetOptionDescLocaleID(nameof(LineDispatchIntervalSeconds)), "Minimum fixed interval in seconds between dispatches on this line." },
                        { GetOptionLabelLocaleID(nameof(LineHoldWhenFirstStopOccupied)), "Hold When First Stop Occupied (This Line)" },
                        { GetOptionDescLocaleID(nameof(LineHoldWhenFirstStopOccupied)), "Holds new dispatches for this line when its first stop / turnaround area is occupied." },
                        { GetOptionLabelLocaleID(nameof(LineEnableStationUnbunching)), "Enable Station Unbunching (This Line)" },
                        { GetOptionDescLocaleID(nameof(LineEnableStationUnbunching)), "Controls whether vehicles on this line dynamically wait at stops to maintain spacing." },
                        { GetOptionLabelLocaleID(nameof(ResetSelectedLine)), "Reset Line to Global Defaults" },
                        { GetOptionDescLocaleID(nameof(ResetSelectedLine)), "Removes the custom override for this line so it follows Global Defaults again." },
                    };
            }
        }
    }
}
