using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace StaggeredDispatch
{
    /// <summary>
    /// Per-line dispatch and unbunching override configuration.
    /// </summary>
    public sealed class LineConfig
    {
        public bool Enabled = true;
        public DispatchMode Mode = DispatchMode.AutoByStops;
        public int StopsBeforeNextDispatch = 1;
        public int DispatchIntervalSeconds = 15;
        public bool HoldWhenFirstStopOccupied = true;
        public bool EnableStationUnbunching = true;

        public LineConfig Clone()
        {
            return new LineConfig
            {
                Enabled = Enabled,
                Mode = Mode,
                StopsBeforeNextDispatch = StopsBeforeNextDispatch,
                DispatchIntervalSeconds = DispatchIntervalSeconds,
                HoldWhenFirstStopOccupied = HoldWhenFirstStopOccupied,
                EnableStationUnbunching = EnableStationUnbunching
            };
        }

        public static LineConfig FromGlobal(Setting setting)
        {
            if (setting == null)
                return new LineConfig();

            return new LineConfig
            {
                Enabled = setting.Enabled,
                Mode = setting.Mode,
                StopsBeforeNextDispatch = setting.StopsBeforeNextDispatch,
                DispatchIntervalSeconds = setting.DispatchIntervalSeconds,
                HoldWhenFirstStopOccupied = setting.HoldWhenFirstStopOccupied,
                EnableStationUnbunching = setting.EnableStationUnbunching
            };
        }
    }

    public struct LineSnapshot
    {
        public string LineKey;
        public string DisplayName;
    }

    /// <summary>
    /// Stores per-city, per-line configuration overrides outside save files in ModsData.
    /// </summary>
    public sealed class LineOverrideStore
    {
        private readonly object _sync = new object();
        private readonly string _filePath;
        private Dictionary<string, Dictionary<string, LineConfig>> _byCity =
            new Dictionary<string, Dictionary<string, LineConfig>>(StringComparer.OrdinalIgnoreCase);

        private readonly List<LineSnapshot> _snapshots = new List<LineSnapshot>();
        private int _dropdownVersion = 1;

        public string CurrentCityKey { get; set; } = string.Empty;

        public int DropdownVersion
        {
            get
            {
                lock (_sync)
                {
                    return _dropdownVersion;
                }
            }
        }

        public LineOverrideStore()
        {
            _filePath = Path.Combine(
                Application.persistentDataPath,
                "ModsData",
                nameof(StaggeredDispatch),
                "LineOverrides.json");
        }

        public int TotalOverrideCount
        {
            get
            {
                lock (_sync)
                {
                    int total = 0;
                    foreach (var cityDict in _byCity.Values)
                    {
                        total += cityDict.Count;
                    }
                    return total;
                }
            }
        }

        public void Load()
        {
            lock (_sync)
            {
                try
                {
                    if (!File.Exists(_filePath))
                    {
                        _byCity = new Dictionary<string, Dictionary<string, LineConfig>>(StringComparer.OrdinalIgnoreCase);
                        return;
                    }

                    string json = File.ReadAllText(_filePath);
                    var loaded = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, LineConfig>>>(json);
                    var normalized = new Dictionary<string, Dictionary<string, LineConfig>>(StringComparer.OrdinalIgnoreCase);
                    if (loaded != null)
                    {
                        foreach (var cityEntry in loaded)
                        {
                            if (string.IsNullOrEmpty(cityEntry.Key) || cityEntry.Value == null)
                                continue;

                            var lineDict = new Dictionary<string, LineConfig>(StringComparer.OrdinalIgnoreCase);
                            foreach (var lineEntry in cityEntry.Value)
                            {
                                if (!string.IsNullOrEmpty(lineEntry.Key) && lineEntry.Value != null)
                                {
                                    lineDict[lineEntry.Key] = lineEntry.Value;
                                }
                            }
                            normalized[cityEntry.Key] = lineDict;
                        }
                    }

                    _byCity = normalized;
                }
                catch (Exception ex)
                {
                    Mod.Log.Warn($"Failed to load LineOverrides.json: {ex.Message}");
                    _byCity = new Dictionary<string, Dictionary<string, LineConfig>>(StringComparer.OrdinalIgnoreCase);
                }
            }
        }

        public void Save()
        {
            lock (_sync)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_filePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    string json = JsonConvert.SerializeObject(_byCity, Formatting.Indented);
                    File.WriteAllText(_filePath, json);
                }
                catch (Exception ex)
                {
                    Mod.Log.Error(ex, "Failed to save LineOverrides.json");
                }
            }
        }

        public bool TryGetOverride(string cityKey, string lineKey, out LineConfig config)
        {
            lock (_sync)
            {
                config = null;
                if (string.IsNullOrEmpty(cityKey) || string.IsNullOrEmpty(lineKey))
                    return false;

                if (_byCity.TryGetValue(cityKey, out var cityDict) &&
                    cityDict.TryGetValue(lineKey, out var found) &&
                    found != null)
                {
                    config = found;
                    return true;
                }

                return false;
            }
        }

        public bool HasOverride(string cityKey, string lineKey)
        {
            return TryGetOverride(cityKey, lineKey, out _);
        }

        public void SetOverride(string cityKey, string lineKey, LineConfig config)
        {
            if (string.IsNullOrEmpty(cityKey) || string.IsNullOrEmpty(lineKey) || config == null)
                return;

            lock (_sync)
            {
                if (!_byCity.TryGetValue(cityKey, out var cityDict))
                {
                    cityDict = new Dictionary<string, LineConfig>(StringComparer.OrdinalIgnoreCase);
                    _byCity[cityKey] = cityDict;
                }

                bool isNewOverride = !cityDict.ContainsKey(lineKey);
                cityDict[lineKey] = config.Clone();
                if (isNewOverride)
                {
                    _dropdownVersion++;
                }
            }

            Save();
        }

        public void RemoveOverride(string cityKey, string lineKey)
        {
            if (string.IsNullOrEmpty(cityKey) || string.IsNullOrEmpty(lineKey))
                return;

            bool removed = false;
            lock (_sync)
            {
                if (_byCity.TryGetValue(cityKey, out var cityDict))
                {
                    removed = cityDict.Remove(lineKey);
                    if (cityDict.Count == 0)
                    {
                        _byCity.Remove(cityKey);
                    }
                }
                if (removed)
                {
                    _dropdownVersion++;
                }
            }

            if (removed)
            {
                Save();
            }
        }

        public void UpdateLineSnapshots(List<LineSnapshot> snapshots)
        {
            lock (_sync)
            {
                int incomingCount = snapshots?.Count ?? 0;
                bool changed = incomingCount != _snapshots.Count;
                if (!changed && snapshots != null)
                {
                    for (int i = 0; i < incomingCount; i++)
                    {
                        if (_snapshots[i].LineKey != snapshots[i].LineKey ||
                            _snapshots[i].DisplayName != snapshots[i].DisplayName)
                        {
                            changed = true;
                            break;
                        }
                    }
                }

                if (!changed)
                    return;

                _snapshots.Clear();
                if (snapshots != null)
                {
                    _snapshots.AddRange(snapshots);
                }
                _dropdownVersion++;
            }
        }

        public List<LineSnapshot> GetLineSnapshots()
        {
            lock (_sync)
            {
                return new List<LineSnapshot>(_snapshots);
            }
        }
    }
}
