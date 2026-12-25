using System;
using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Objects;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using PrefabRef = Game.Prefabs.PrefabRef;
using RoutePosition = Game.Routes.Position;
using TransportLineData = Game.Prefabs.TransportLineData;
using TransportType = Game.Prefabs.TransportType;

namespace StaggeredDispatch
{
    internal sealed class RouteDispatchState
    {
        public bool Initialized;
        public uint LastAllowFrame;
        public Entity AllowedRequest;
        public bool WaitingForSpawn;
        public Entity TrackedVehicle;
        public Entity ArrivedStop;
        public Entity LastReachedStop;
        public Entity LastTargetWaypoint;
        public int StopsReached;
        public Entity Depot;
        public Entity FirstStopEntity;
        public TransportType TransportType = TransportType.None;
        public string LineKey = string.Empty;
        public readonly HashSet<Entity> KnownVehicles = new HashSet<Entity>();
    }

    internal sealed class SharedHubInfo
    {
        public Entity HubEntity;
        public TransportType TransportType;
        public float3 Position;
        public uint LastAllowFrame;
        public bool IsCongested;
        public int BlockedVehicleCount;
        public readonly HashSet<Entity> Routes = new HashSet<Entity>();
    }

    internal sealed class VehicleBoardingState
    {
        public Entity Route;
        public Entity Stop;
        public bool WasBoarding;
        public uint HoldUntilFrame;
        public bool IsHolding;
    }

    /// <summary>
    /// Runs before <see cref="TransportVehicleDispatchSystem"/> to handle:
    /// 1) Per-line dispatch throttling (departure-based stop counting or fixed interval, with per-line overrides),
    /// 2) Shared depot cross-line staggering and depot-exit congestion hold,
    /// 3) First-stop / turnaround occupancy hold without deleting vehicles,
    /// 4) Shared transit hub smart dispatch (cross-depot pacing, throat congestion hold, starved-line priority), and
    /// 5) Dynamic station unbunching via <see cref="PublicTransport.m_DepartureFrame"/>.
    /// </summary>
    public partial class StaggeredDispatchSystem : GameSystemBase
    {
        private const uint SpawnGraceFrames = 120;
        private const uint SpawnTimeoutFrames = 600;
        private const uint RailSpawnTimeoutFrames = 1200;
        private const uint PeriodicScanIntervalFrames = 30;
        private const uint SnapshotRefreshIntervalFrames = 60;
        private const uint CongestionConfirmFrames = 180;
        private const float MaxStationarySpeedSq = 0.25f;
        private const float DepotExitRadiusSq = 100f * 100f;
        private const float HubThroatRadiusSq = 150f * 150f;
        private const float SameLineFirstStopRadiusSq = 80f * 80f;
        private const float RailFirstStopRadiusSq = 60f * 60f;
        private const float ApproachingStopRadiusSq = 60f * 60f;
        private const float HubApproachingStopRadiusSq = 80f * 80f;

        private readonly Dictionary<Entity, RouteDispatchState> _routeStates = new Dictionary<Entity, RouteDispatchState>();
        private readonly List<Entity> _deadKeys = new List<Entity>();

        private readonly Dictionary<Entity, uint> _depotLastAllowFrame = new Dictionary<Entity, uint>();
        private readonly Dictionary<TransportType, uint> _typeLastAllowFrame = new Dictionary<TransportType, uint>();
        private readonly Dictionary<Entity, uint> _vehicleBlockedSinceFrame = new Dictionary<Entity, uint>();
        private readonly HashSet<Entity> _congestedDepots = new HashSet<Entity>();
        private readonly HashSet<Entity> _prevCongestedDepots = new HashSet<Entity>();
        private readonly HashSet<Entity> _currentlyBlockedVehicles = new HashSet<Entity>();
        private readonly List<Entity> _staleVehicles = new List<Entity>();

        private readonly List<Entity> _activeRailVehicles = new List<Entity>();
        private readonly List<(Entity Controller, Entity Route, float3 Position, bool IsBoarding)> _activeTransitVehicles =
            new List<(Entity Controller, Entity Route, float3 Position, bool IsBoarding)>();
        private readonly Dictionary<(Entity Hub, TransportType Type), SharedHubInfo> _sharedHubs =
            new Dictionary<(Entity Hub, TransportType Type), SharedHubInfo>();
        private readonly Dictionary<Entity, List<(Entity Hub, TransportType Type)>> _routeToHubs =
            new Dictionary<Entity, List<(Entity Hub, TransportType Type)>>();
        private readonly Dictionary<(Entity Hub, TransportType Type), uint> _hubLastAllowFrameCache =
            new Dictionary<(Entity Hub, TransportType Type), uint>();
        private readonly HashSet<(Entity Hub, TransportType Type)> _prevCongestedHubs =
            new HashSet<(Entity Hub, TransportType Type)>();

        private readonly Dictionary<Entity, VehicleBoardingState> _boardingStates = new Dictionary<Entity, VehicleBoardingState>();
        private readonly Dictionary<(Entity Route, Entity Stop), uint> _stopLastDepartureFrame =
            new Dictionary<(Entity Route, Entity Stop), uint>();
        private readonly HashSet<Entity> _activePublicTransportSet = new HashSet<Entity>();
        private readonly HashSet<Entity> _blockedByTargets = new HashSet<Entity>();
        private readonly List<(Entity Route, Entity Stop)> _staleStopKeys = new List<(Entity Route, Entity Stop)>();

        private EntityQuery _requestQuery;
        private EntityQuery _transitVehicleQuery;
        private EntityQuery _routeLineQuery;
        private EntityQuery _publicTransportQuery;
        private EntityQuery _blockedVehiclesQuery;
        private SimulationSystem _simSystem;
        private CityConfigurationSystem _cityConfigSystem;
        private NameSystem _nameSystem;

        private uint _lastSeenFrame;
        private uint _lastPeriodicScanFrame;
        private uint _lastSnapshotFrame;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _cityConfigSystem = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            _nameSystem = World.GetOrCreateSystemManaged<NameSystem>();

            _requestQuery = GetEntityQuery(
                ComponentType.ReadOnly<TransportVehicleRequest>(),
                ComponentType.Exclude<Dispatched>());

            _transitVehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Blocker>(),
                    ComponentType.ReadOnly<Moving>(),
                    ComponentType.ReadOnly<Transform>()
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<PublicTransport>(),
                    ComponentType.ReadOnly<CargoTransport>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<ParkedCar>(),
                    ComponentType.ReadOnly<ParkedTrain>(),
                    ComponentType.ReadOnly<OutOfControl>(),
                    ComponentType.ReadOnly<Destroyed>()
                }
            });

            _routeLineQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<TransportLine>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            _publicTransportQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadWrite<PublicTransport>(),
                    ComponentType.ReadOnly<CurrentRoute>(),
                    ComponentType.ReadOnly<Target>(),
                    ComponentType.ReadOnly<Transform>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<ParkedCar>(),
                    ComponentType.ReadOnly<ParkedTrain>(),
                    ComponentType.ReadOnly<OutOfControl>(),
                    ComponentType.ReadOnly<Destroyed>()
                }
            });

            _blockedVehiclesQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Blocker>(),
                    ComponentType.ReadOnly<Moving>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<ParkedCar>(),
                    ComponentType.ReadOnly<ParkedTrain>(),
                    ComponentType.ReadOnly<OutOfControl>(),
                    ComponentType.ReadOnly<Destroyed>()
                }
            });
        }

        protected override void OnDestroy()
        {
            ClearAllTrackingState();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            var setting = Mod.ActiveSetting;
            if (setting == null || _simSystem == null)
                return;

            try
            {
                uint frameIndex = _simSystem.frameIndex;
                if (frameIndex < _lastSeenFrame)
                {
                    // Save was reloaded or timeline reset.
                    ClearAllTrackingState();
                }
                _lastSeenFrame = frameIndex;

                if (frameIndex - _lastSnapshotFrame >= SnapshotRefreshIntervalFrames)
                {
                    _lastSnapshotFrame = frameIndex;
                    RefreshLineSnapshots();
                }

                bool hasOverrides = Mod.LineStore != null && Mod.LineStore.TotalOverrideCount > 0;
                if (!setting.Enabled && !hasOverrides)
                    return;

                if (frameIndex - _lastPeriodicScanFrame >= PeriodicScanIntervalFrames)
                {
                    _lastPeriodicScanFrame = frameIndex;
                    ScanTransitVehicles(frameIndex, setting);

                    if (setting.EnableStationUnbunching || hasOverrides)
                    {
                        UpdateStationUnbunching(frameIndex, setting);
                    }
                    else
                    {
                        _boardingStates.Clear();
                        _stopLastDepartureFrame.Clear();
                    }
                }

                if (_routeStates.Count > 0)
                {
                    UpdateTrackedRoutes(frameIndex, setting.DebugLogging);
                }

                if (!_requestQuery.IsEmptyIgnoreFilter)
                {
                    ProcessRequests(frameIndex, setting);
                }
            }
            catch (Exception ex)
            {
                Mod.Log.Error(ex);
            }
        }

        private void ClearAllTrackingState()
        {
            _routeStates.Clear();
            _depotLastAllowFrame.Clear();
            _typeLastAllowFrame.Clear();
            _vehicleBlockedSinceFrame.Clear();
            _congestedDepots.Clear();
            _prevCongestedDepots.Clear();
            _currentlyBlockedVehicles.Clear();
            _staleVehicles.Clear();
            _activeRailVehicles.Clear();
            _activeTransitVehicles.Clear();
            _sharedHubs.Clear();
            _routeToHubs.Clear();
            _hubLastAllowFrameCache.Clear();
            _prevCongestedHubs.Clear();
            _boardingStates.Clear();
            _stopLastDepartureFrame.Clear();
            _activePublicTransportSet.Clear();
            _blockedByTargets.Clear();
            _staleStopKeys.Clear();
            _lastPeriodicScanFrame = 0;
            _lastSnapshotFrame = 0;
        }

        private void RefreshLineSnapshots()
        {
            var store = Mod.LineStore;
            if (store == null)
                return;

            if (_routeLineQuery.IsEmptyIgnoreFilter)
            {
                store.CurrentCityKey = string.Empty;
                store.UpdateLineSnapshots(null);
                return;
            }

            string cityKey = _cityConfigSystem != null ? _cityConfigSystem.cityName : string.Empty;
            if (string.IsNullOrEmpty(cityKey))
            {
                cityKey = "City";
            }
            store.CurrentCityKey = cityKey;

            var entries = new List<(TransportType Type, int Num, LineSnapshot Snapshot)>();
            using var routes = _routeLineQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < routes.Length; i++)
            {
                Entity route = routes[i];
                if (!EntityManager.Exists(route))
                    continue;

                TransportType type = GetRouteTransportType(route);
                int number = GetRouteNumber(route);
                string key = BuildLineKey(type, number);
                string typeLabel = GetTransportTypeLabel(type);
                string baseLabel = $"{typeLabel} #{number}";

                string rendered = _nameSystem != null ? _nameSystem.GetRenderedLabelName(route) : string.Empty;
                string displayName = !string.IsNullOrEmpty(rendered) &&
                                     !string.Equals(rendered, baseLabel, StringComparison.Ordinal)
                    ? $"[{baseLabel}] {rendered}"
                    : baseLabel;

                entries.Add((type, number, new LineSnapshot
                {
                    LineKey = key,
                    DisplayName = displayName
                }));

                if (_routeStates.TryGetValue(route, out var state))
                {
                    state.LineKey = key;
                    state.TransportType = type;
                }
            }

            entries.Sort((a, b) =>
            {
                int cmp = ((int)a.Type).CompareTo((int)b.Type);
                if (cmp != 0)
                    return cmp;
                cmp = a.Num.CompareTo(b.Num);
                return cmp != 0 ? cmp : string.Compare(a.Snapshot.LineKey, b.Snapshot.LineKey, StringComparison.Ordinal);
            });

            var snapshots = new List<LineSnapshot>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                snapshots.Add(entries[i].Snapshot);
            }

            store.UpdateLineSnapshots(snapshots);
            RebuildSharedHubGraph();
        }

        private void RebuildSharedHubGraph()
        {
            _sharedHubs.Clear();
            _routeToHubs.Clear();

            if (_routeLineQuery.IsEmptyIgnoreFilter)
                return;

            var candidateHubs = new Dictionary<(Entity Hub, TransportType Type), SharedHubInfo>();
            using var routes = _routeLineQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < routes.Length; i++)
            {
                Entity route = routes[i];
                if (!EntityManager.Exists(route) || !EntityManager.HasBuffer<RouteWaypoint>(route))
                    continue;

                TransportType type = GetRouteTransportType(route);
                if (type == TransportType.None)
                    continue;

                var waypoints = EntityManager.GetBuffer<RouteWaypoint>(route);
                for (int j = 0; j < waypoints.Length; j++)
                {
                    Entity wp = waypoints[j].m_Waypoint;
                    if (wp == Entity.Null || !EntityManager.Exists(wp))
                        continue;

                    Entity hub = ResolveWaypointHub(wp);
                    if (hub == Entity.Null)
                        continue;

                    var key = (hub, type);
                    if (!candidateHubs.TryGetValue(key, out var info))
                    {
                        float3 pos = default;
                        if (EntityManager.HasComponent<Transform>(hub))
                        {
                            pos = EntityManager.GetComponentData<Transform>(hub).m_Position;
                        }
                        else if (EntityManager.HasComponent<RoutePosition>(wp))
                        {
                            pos = EntityManager.GetComponentData<RoutePosition>(wp).m_Position;
                        }

                        _hubLastAllowFrameCache.TryGetValue(key, out uint lastAllow);
                        info = new SharedHubInfo
                        {
                            HubEntity = hub,
                            TransportType = type,
                            Position = pos,
                            LastAllowFrame = lastAllow
                        };
                        candidateHubs[key] = info;
                    }

                    info.Routes.Add(route);
                }
            }

            foreach (var kvp in candidateHubs)
            {
                if (kvp.Value.Routes.Count < 2)
                    continue;

                _sharedHubs[kvp.Key] = kvp.Value;
                foreach (Entity route in kvp.Value.Routes)
                {
                    if (!_routeToHubs.TryGetValue(route, out var list))
                    {
                        list = new List<(Entity Hub, TransportType Type)>();
                        _routeToHubs[route] = list;
                    }
                    list.Add(kvp.Key);
                }
            }
        }

        private Entity ResolveWaypointHub(Entity waypoint)
        {
            if (!EntityManager.HasComponent<Connected>(waypoint))
                return Entity.Null;

            Entity connected = EntityManager.GetComponentData<Connected>(waypoint).m_Connected;
            if (connected == Entity.Null || !EntityManager.Exists(connected))
                return Entity.Null;

            Entity current = connected;
            for (int depth = 0; depth < 4; depth++)
            {
                if (!EntityManager.HasComponent<Owner>(current))
                    break;

                Entity owner = EntityManager.GetComponentData<Owner>(current).m_Owner;
                if (owner == Entity.Null || !EntityManager.Exists(owner) || owner == current)
                    break;

                current = owner;
            }

            return current;
        }

        private void ScanTransitVehicles(uint frameIndex, Setting setting)
        {
            bool checkDepotCongestion = setting.EnableDepotStagger && setting.HoldWhenDepotExitCongested;
            bool checkHubCongestion = setting.EnableSharedHubDispatch && setting.HoldWhenHubCongested && _sharedHubs.Count > 0;

            _prevCongestedDepots.Clear();
            foreach (Entity prevDepot in _congestedDepots)
            {
                _prevCongestedDepots.Add(prevDepot);
            }
            _congestedDepots.Clear();

            _prevCongestedHubs.Clear();
            foreach (var kvp in _sharedHubs)
            {
                if (kvp.Value.IsCongested)
                {
                    _prevCongestedHubs.Add(kvp.Key);
                }
                kvp.Value.IsCongested = false;
                kvp.Value.BlockedVehicleCount = 0;
            }

            _currentlyBlockedVehicles.Clear();
            _activeRailVehicles.Clear();
            _activeTransitVehicles.Clear();

            if (!checkDepotCongestion && !checkHubCongestion)
            {
                _vehicleBlockedSinceFrame.Clear();
                _prevCongestedDepots.Clear();
                _prevCongestedHubs.Clear();
            }

            if (!_transitVehicleQuery.IsEmptyIgnoreFilter)
            {
                using var entities = _transitVehicleQuery.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = entities[i];
                    Entity controller = ResolveController(entity);
                    bool isController = entity == controller;
                    bool isBoarding = IsBoarding(controller);

                    if (isController && EntityManager.HasComponent<Train>(entity))
                    {
                        _activeRailVehicles.Add(entity);
                    }

                    Entity currentRoute = isController && EntityManager.HasComponent<CurrentRoute>(entity)
                        ? EntityManager.GetComponentData<CurrentRoute>(entity).m_Route
                        : Entity.Null;

                    float3 vehiclePos = EntityManager.GetComponentData<Transform>(entity).m_Position;
                    if (isController && currentRoute != Entity.Null)
                    {
                        _activeTransitVehicles.Add((entity, currentRoute, vehiclePos, isBoarding));
                    }

                    if (!checkDepotCongestion && !checkHubCongestion)
                        continue;

                    Blocker blocker = EntityManager.GetComponentData<Blocker>(entity);
                    if (blocker.m_Blocker == Entity.Null || !EntityManager.Exists(blocker.m_Blocker))
                        continue;

                    if (blocker.m_Type == BlockerType.None ||
                        blocker.m_Type == BlockerType.Signal ||
                        blocker.m_Type == BlockerType.Limit ||
                        blocker.m_Type == BlockerType.Caution)
                    {
                        continue;
                    }

                    Moving moving = EntityManager.GetComponentData<Moving>(entity);
                    if (math.lengthsq(moving.m_Velocity) > MaxStationarySpeedSq)
                        continue;

                    if (isBoarding)
                        continue;

                    Entity depot = checkDepotCongestion ? GetVehicleDepot(controller) : Entity.Null;
                    bool nearDepotExit = depot != Entity.Null &&
                                         EntityManager.HasComponent<Transform>(depot) &&
                                         math.distancesq(vehiclePos, EntityManager.GetComponentData<Transform>(depot).m_Position) <= DepotExitRadiusSq;

                    Entity controllerRoute = currentRoute != Entity.Null
                        ? currentRoute
                        : (EntityManager.HasComponent<CurrentRoute>(controller)
                            ? EntityManager.GetComponentData<CurrentRoute>(controller).m_Route
                            : Entity.Null);

                    bool nearSharedHub = false;
                    List<(Entity Hub, TransportType Type)> vehicleHubs = null;
                    if (checkHubCongestion && controllerRoute != Entity.Null && _routeToHubs.TryGetValue(controllerRoute, out vehicleHubs))
                    {
                        for (int h = 0; h < vehicleHubs.Count; h++)
                        {
                            if (_sharedHubs.TryGetValue(vehicleHubs[h], out var hubInfo) &&
                                math.distancesq(vehiclePos, hubInfo.Position) <= HubThroatRadiusSq)
                            {
                                nearSharedHub = true;
                                break;
                            }
                        }
                    }

                    if (!nearDepotExit && !nearSharedHub)
                        continue;

                    _currentlyBlockedVehicles.Add(controller);
                    if (!_vehicleBlockedSinceFrame.TryGetValue(controller, out uint blockedSince))
                    {
                        blockedSince = frameIndex;
                        _vehicleBlockedSinceFrame[controller] = blockedSince;
                    }

                    if (frameIndex - blockedSince >= CongestionConfirmFrames)
                    {
                        if (nearDepotExit)
                        {
                            if (_congestedDepots.Add(depot) && setting.DebugLogging && !_prevCongestedDepots.Contains(depot))
                            {
                                Mod.Log.Info($"Detected congestion near depot {depot.Index}:{depot.Version} exit (vehicle {controller.Index}:{controller.Version}, blockerType={blocker.m_Type}).");
                            }
                        }

                        if (nearSharedHub && vehicleHubs != null)
                        {
                            for (int h = 0; h < vehicleHubs.Count; h++)
                            {
                                var hubKey = vehicleHubs[h];
                                if (_sharedHubs.TryGetValue(hubKey, out var hubInfo) &&
                                    math.distancesq(vehiclePos, hubInfo.Position) <= HubThroatRadiusSq)
                                {
                                    hubInfo.BlockedVehicleCount++;
                                    if (!hubInfo.IsCongested)
                                    {
                                        hubInfo.IsCongested = true;
                                        if (setting.DebugLogging && !_prevCongestedHubs.Contains(hubKey))
                                        {
                                            Mod.Log.Info($"Detected congestion at shared hub {hubKey.Hub.Index} ({hubKey.Type}, routes={hubInfo.Routes.Count}) throat (vehicle {controller.Index}:{controller.Version}, blockerType={blocker.m_Type}).");
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if ((checkDepotCongestion || checkHubCongestion) && _vehicleBlockedSinceFrame.Count > 0)
            {
                _staleVehicles.Clear();
                foreach (Entity tracked in _vehicleBlockedSinceFrame.Keys)
                {
                    if (!_currentlyBlockedVehicles.Contains(tracked))
                    {
                        _staleVehicles.Add(tracked);
                    }
                }

                for (int i = 0; i < _staleVehicles.Count; i++)
                {
                    _vehicleBlockedSinceFrame.Remove(_staleVehicles[i]);
                }
            }
        }

        private void UpdateStationUnbunching(uint frameIndex, Setting setting)
        {
            if (_publicTransportQuery.IsEmptyIgnoreFilter)
            {
                _boardingStates.Clear();
                return;
            }

            _activePublicTransportSet.Clear();
            bool hasAnyHolding = false;
            foreach (var b in _boardingStates.Values)
            {
                if (b.IsHolding)
                {
                    hasAnyHolding = true;
                    break;
                }
            }

            _blockedByTargets.Clear();
            if (hasAnyHolding && setting.UnbunchingReleaseWhenBlocked && !_blockedVehiclesQuery.IsEmptyIgnoreFilter)
            {
                using var blockers = _blockedVehiclesQuery.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < blockers.Length; i++)
                {
                    Entity bEntity = blockers[i];
                    Blocker blocker = EntityManager.GetComponentData<Blocker>(bEntity);
                    if (blocker.m_Blocker == Entity.Null || !EntityManager.Exists(blocker.m_Blocker))
                        continue;

                    Moving moving = EntityManager.GetComponentData<Moving>(bEntity);
                    if (math.lengthsq(moving.m_Velocity) > MaxStationarySpeedSq)
                        continue;

                    _blockedByTargets.Add(blocker.m_Blocker);
                    _blockedByTargets.Add(ResolveController(blocker.m_Blocker));
                }
            }

            float headwayRatio = math.clamp(setting.UnbunchingHeadwayPercent / 100f, 0.2f, 0.95f);
            uint maxHoldFrames = (uint)Math.Max(5, setting.UnbunchingMaxHoldSeconds) * 60u;

            using var vehicles = _publicTransportQuery.ToEntityArray(Allocator.Temp);
            for (int i = 0; i < vehicles.Length; i++)
            {
                Entity v = vehicles[i];
                if (!EntityManager.Exists(v))
                    continue;

                Entity controller = ResolveController(v);
                if (controller != v)
                    continue;

                _activePublicTransportSet.Add(v);

                PublicTransport pt = EntityManager.GetComponentData<PublicTransport>(v);
                Entity route = EntityManager.GetComponentData<CurrentRoute>(v).m_Route;
                Entity target = EntityManager.GetComponentData<Target>(v).m_Target;

                if (route == Entity.Null || !EntityManager.Exists(route) || !EntityManager.HasComponent<TransportLine>(route))
                    continue;

                if (!_boardingStates.TryGetValue(v, out var bState))
                {
                    bState = new VehicleBoardingState();
                    _boardingStates[v] = bState;
                }

                bool isBoarding = (pt.m_State & PublicTransportFlags.Boarding) != 0;
                bool isReturningOrAbandoned = (pt.m_State & (PublicTransportFlags.Returning | PublicTransportFlags.AbandonRoute)) != 0;
                bool isFull = (pt.m_State & PublicTransportFlags.Full) != 0;

                if (bState.WasBoarding && (!isBoarding || target != bState.Stop || route != bState.Route))
                {
                    if (bState.Route != Entity.Null && bState.Stop != Entity.Null)
                    {
                        _stopLastDepartureFrame[(bState.Route, bState.Stop)] = frameIndex;
                    }
                    bState.WasBoarding = false;
                    bState.IsHolding = false;
                    bState.HoldUntilFrame = 0;
                }

                if (!isBoarding || isReturningOrAbandoned || target == Entity.Null || !EntityManager.HasComponent<Waypoint>(target))
                {
                    bState.Route = route;
                    bState.Stop = target;
                    continue;
                }

                var effective = ResolveEffectiveConfig(route, null, setting);
                if (!effective.Enabled || !effective.EnableStationUnbunching)
                {
                    bState.WasBoarding = true;
                    bState.Route = route;
                    bState.Stop = target;
                    bState.IsHolding = false;
                    continue;
                }

                if (!bState.WasBoarding)
                {
                    bState.WasBoarding = true;
                    bState.Route = route;
                    bState.Stop = target;
                    bState.IsHolding = false;
                    bState.HoldUntilFrame = 0;

                    int routeVehicleCount = EntityManager.HasBuffer<RouteVehicle>(route)
                        ? EntityManager.GetBuffer<RouteVehicle>(route).Length
                        : 0;

                    if (!isFull &&
                        routeVehicleCount > 1 &&
                        _stopLastDepartureFrame.TryGetValue((route, target), out uint lastDeparture))
                    {
                        uint actualHeadway = frameIndex >= lastDeparture ? frameIndex - lastDeparture : uint.MaxValue;
                        uint targetHeadway = ComputeTargetHeadwayFrames(route, routeVehicleCount, headwayRatio);

                        if (targetHeadway > 0 && actualHeadway < targetHeadway)
                        {
                            uint neededHold = targetHeadway - actualHeadway;
                            uint clampedHold = Math.Min(neededHold, maxHoldFrames);
                            uint desiredDeparture = frameIndex + clampedHold;

                            if (desiredDeparture > pt.m_DepartureFrame)
                            {
                                pt.m_DepartureFrame = desiredDeparture;
                                EntityManager.SetComponentData(v, pt);
                                bState.IsHolding = true;
                                bState.HoldUntilFrame = desiredDeparture;

                                if (setting.DebugLogging)
                                {
                                    Mod.Log.Info($"Unbunching hold on vehicle {v.Index}:{v.Version} (route {route.Index}:{route.Version}, stop {target.Index}): +{clampedHold / 60f:F1}s (actual={actualHeadway / 60f:F1}s < target={targetHeadway / 60f:F1}s).");
                                }
                            }
                        }
                    }
                }
                else if (bState.IsHolding)
                {
                    bool releaseEarly = isFull;
                    if (!releaseEarly && setting.UnbunchingReleaseWhenBlocked)
                    {
                        if (IsVehicleOrLayoutBlocked(v) ||
                            IsSameLineVehicleApproachingStop(route, v, target) ||
                            (setting.EnableSharedHubDispatch && IsHubPeerVehicleApproachingStop(route, v, target)))
                        {
                            releaseEarly = true;
                        }
                    }

                    if (releaseEarly && pt.m_DepartureFrame > frameIndex)
                    {
                        pt.m_DepartureFrame = frameIndex;
                        EntityManager.SetComponentData(v, pt);
                        bState.IsHolding = false;
                        bState.HoldUntilFrame = frameIndex;

                        if (setting.DebugLogging)
                        {
                            Mod.Log.Info($"Released unbunching hold early on vehicle {v.Index}:{v.Version} (full={isFull}, blockedBehind={setting.UnbunchingReleaseWhenBlocked}).");
                        }
                    }
                    else if (frameIndex >= bState.HoldUntilFrame)
                    {
                        bState.IsHolding = false;
                    }
                }
            }

            if (_boardingStates.Count > 0)
            {
                _staleVehicles.Clear();
                foreach (Entity tracked in _boardingStates.Keys)
                {
                    if (!_activePublicTransportSet.Contains(tracked))
                    {
                        _staleVehicles.Add(tracked);
                    }
                }

                for (int i = 0; i < _staleVehicles.Count; i++)
                {
                    _boardingStates.Remove(_staleVehicles[i]);
                }
            }

            if (_stopLastDepartureFrame.Count > 0)
            {
                _staleStopKeys.Clear();
                foreach (var key in _stopLastDepartureFrame.Keys)
                {
                    if (!EntityManager.Exists(key.Route) || !EntityManager.Exists(key.Stop))
                    {
                        _staleStopKeys.Add(key);
                    }
                }

                for (int i = 0; i < _staleStopKeys.Count; i++)
                {
                    _stopLastDepartureFrame.Remove(_staleStopKeys[i]);
                }
            }
        }

        private uint ComputeTargetHeadwayFrames(Entity route, int vehicleCount, float headwayRatio)
        {
            TransportLine line = EntityManager.GetComponentData<TransportLine>(route);
            float intervalSec = line.m_VehicleInterval;

            if (intervalSec <= 1f && EntityManager.HasComponent<RouteInfo>(route))
            {
                float duration = EntityManager.GetComponentData<RouteInfo>(route).m_Duration;
                if (duration > 1f && vehicleCount > 0)
                {
                    intervalSec = duration / vehicleCount;
                }
            }

            if (intervalSec <= 1f)
            {
                intervalSec = 60f;
            }

            return (uint)Math.Max(60f, intervalSec * 60f * headwayRatio);
        }

        private bool IsVehicleOrLayoutBlocked(Entity vehicle)
        {
            if (_blockedByTargets.Contains(vehicle))
                return true;

            if (EntityManager.HasBuffer<LayoutElement>(vehicle))
            {
                var layout = EntityManager.GetBuffer<LayoutElement>(vehicle);
                for (int i = 0; i < layout.Length; i++)
                {
                    Entity part = layout[i].m_Vehicle;
                    if (part != Entity.Null && _blockedByTargets.Contains(part))
                        return true;
                }
            }

            return false;
        }

        private bool IsSameLineVehicleApproachingStop(Entity route, Entity holdingVehicle, Entity stop)
        {
            if (!EntityManager.HasComponent<RoutePosition>(stop) || !EntityManager.HasBuffer<RouteVehicle>(route))
                return false;

            float3 stopPos = EntityManager.GetComponentData<RoutePosition>(stop).m_Position;
            var vehicles = EntityManager.GetBuffer<RouteVehicle>(route);

            for (int i = 0; i < vehicles.Length; i++)
            {
                Entity other = vehicles[i].m_Vehicle;
                if (other == Entity.Null || other == holdingVehicle || !EntityManager.Exists(other))
                    continue;

                if (!EntityManager.HasComponent<Transform>(other))
                    continue;

                if (EntityManager.HasComponent<PublicTransport>(other))
                {
                    var pt = EntityManager.GetComponentData<PublicTransport>(other);
                    if ((pt.m_State & (PublicTransportFlags.Boarding | PublicTransportFlags.Returning | PublicTransportFlags.AbandonRoute)) != 0)
                        continue;
                }

                float3 otherPos = EntityManager.GetComponentData<Transform>(other).m_Position;
                if (math.distancesq(otherPos, stopPos) <= ApproachingStopRadiusSq)
                    return true;
            }

            return false;
        }

        private bool IsHubPeerVehicleApproachingStop(Entity route, Entity holdingVehicle, Entity stop)
        {
            if (!_routeToHubs.TryGetValue(route, out var hubs) || !EntityManager.HasComponent<RoutePosition>(stop))
                return false;

            float3 stopPos = EntityManager.GetComponentData<RoutePosition>(stop).m_Position;
            for (int vIdx = 0; vIdx < _activeTransitVehicles.Count; vIdx++)
            {
                var other = _activeTransitVehicles[vIdx];
                if (other.Controller == holdingVehicle || other.Route == route || other.IsBoarding)
                    continue;

                bool sharesHub = false;
                for (int h = 0; h < hubs.Count; h++)
                {
                    if (_sharedHubs.TryGetValue(hubs[h], out var hubInfo) && hubInfo.Routes.Contains(other.Route))
                    {
                        sharesHub = true;
                        break;
                    }
                }

                if (!sharesHub)
                    continue;

                if (math.distancesq(other.Position, stopPos) <= HubApproachingStopRadiusSq)
                    return true;
            }

            return false;
        }

        private void UpdateTrackedRoutes(uint frameIndex, bool debugLog)
        {
            _deadKeys.Clear();

            foreach (var kvp in _routeStates)
            {
                Entity route = kvp.Key;
                RouteDispatchState state = kvp.Value;

                if (!EntityManager.Exists(route) || !EntityManager.HasBuffer<RouteVehicle>(route))
                {
                    _deadKeys.Add(route);
                    continue;
                }

                if (state.Depot != Entity.Null && !EntityManager.Exists(state.Depot))
                {
                    state.Depot = Entity.Null;
                }

                if (state.FirstStopEntity != Entity.Null && !EntityManager.Exists(state.FirstStopEntity))
                {
                    state.FirstStopEntity = Entity.Null;
                }

                var vehicles = EntityManager.GetBuffer<RouteVehicle>(route);
                SyncRouteVehicles(route, state, vehicles, frameIndex, debugLog);

                if (state.WaitingForSpawn)
                {
                    uint waitElapsed = frameIndex - state.LastAllowFrame;
                    uint timeoutFrames = IsRailTransport(state.TransportType) ? RailSpawnTimeoutFrames : SpawnTimeoutFrames;
                    bool requestGone = state.AllowedRequest != Entity.Null && !EntityManager.Exists(state.AllowedRequest);
                    if ((requestGone && waitElapsed > SpawnGraceFrames) || waitElapsed > timeoutFrames)
                    {
                        state.WaitingForSpawn = false;
                        state.AllowedRequest = Entity.Null;
                        if (debugLog)
                        {
                            Mod.Log.Info($"Cleared spawn wait on route {route.Index}:{route.Version} after {waitElapsed} frames (requestGone={requestGone}).");
                        }
                    }
                }

                if (state.TrackedVehicle != Entity.Null)
                {
                    UpdateTrackedVehicleProgress(route, state, debugLog);
                }
            }

            for (int i = 0; i < _deadKeys.Count; i++)
            {
                _routeStates.Remove(_deadKeys[i]);
            }
        }

        private void SyncRouteVehicles(
            Entity route,
            RouteDispatchState state,
            DynamicBuffer<RouteVehicle> vehicles,
            uint frameIndex,
            bool debugLog)
        {
            Entity newlySpawned = Entity.Null;

            for (int i = 0; i < vehicles.Length; i++)
            {
                Entity v = vehicles[i].m_Vehicle;
                if (v != Entity.Null && !state.KnownVehicles.Contains(v))
                {
                    newlySpawned = v;
                }
            }

            state.KnownVehicles.Clear();
            for (int i = 0; i < vehicles.Length; i++)
            {
                Entity v = vehicles[i].m_Vehicle;
                if (v != Entity.Null)
                {
                    state.KnownVehicles.Add(v);
                }
            }

            if (newlySpawned != Entity.Null)
            {
                state.TrackedVehicle = newlySpawned;
                state.WaitingForSpawn = false;
                state.AllowedRequest = Entity.Null;
                state.StopsReached = 0;
                state.ArrivedStop = Entity.Null;
                state.LastReachedStop = Entity.Null;
                state.LastAllowFrame = frameIndex;
                state.LastTargetWaypoint = GetTargetWaypoint(newlySpawned);

                if (state.FirstStopEntity == Entity.Null && state.LastTargetWaypoint != Entity.Null)
                {
                    state.FirstStopEntity = state.LastTargetWaypoint;
                }

                Entity depot = GetVehicleDepot(newlySpawned);
                if (depot != Entity.Null)
                {
                    state.Depot = depot;
                    _depotLastAllowFrame[depot] = frameIndex;
                }

                if (state.TransportType != TransportType.None)
                {
                    _typeLastAllowFrame[state.TransportType] = frameIndex;
                }

                if (debugLog)
                {
                    string depotInfo = depot != Entity.Null ? $", depot={depot.Index}:{depot.Version}" : string.Empty;
                    Mod.Log.Info($"Detected new vehicle {newlySpawned.Index}:{newlySpawned.Version} on route {route.Index}:{route.Version} at frame {frameIndex}{depotInfo}.");
                }
            }
        }

        private void UpdateTrackedVehicleProgress(Entity route, RouteDispatchState state, bool debugLog)
        {
            Entity v = state.TrackedVehicle;
            if (!EntityManager.Exists(v) || IsReturningOrAbandoned(v))
            {
                state.TrackedVehicle = Entity.Null;
                state.ArrivedStop = Entity.Null;
                return;
            }

            Entity target = EntityManager.HasComponent<Target>(v)
                ? EntityManager.GetComponentData<Target>(v).m_Target
                : Entity.Null;

            if (target == Entity.Null || !EntityManager.HasComponent<Waypoint>(target))
                return;

            if (state.FirstStopEntity == Entity.Null)
            {
                state.FirstStopEntity = target;
            }

            if (state.LastTargetWaypoint != Entity.Null && target != state.LastTargetWaypoint)
            {
                state.LastReachedStop = state.LastTargetWaypoint;
                state.ArrivedStop = Entity.Null;
                state.StopsReached++;
                if (debugLog)
                {
                    Mod.Log.Info($"Vehicle {v.Index}:{v.Version} on route {route.Index}:{route.Version} departed stop #{state.StopsReached}.");
                }
            }

            state.LastTargetWaypoint = target;
        }

        private bool IsFirstStopOccupied(
            Entity route,
            RouteDispatchState state,
            DynamicBuffer<RouteVehicle> vehicles,
            out string occupiedReason)
        {
            occupiedReason = string.Empty;
            Entity firstStop = GetFirstStopEntity(route, state);
            if (firstStop == Entity.Null || !EntityManager.HasComponent<RoutePosition>(firstStop))
                return false;

            float3 firstStopPos = EntityManager.GetComponentData<RoutePosition>(firstStop).m_Position;

            for (int i = 0; i < vehicles.Length; i++)
            {
                Entity v = vehicles[i].m_Vehicle;
                if (v == Entity.Null || !EntityManager.Exists(v))
                    continue;

                if (EntityManager.HasComponent<Transform>(v))
                {
                    float3 pos = EntityManager.GetComponentData<Transform>(v).m_Position;
                    if (math.distancesq(pos, firstStopPos) <= SameLineFirstStopRadiusSq)
                    {
                        occupiedReason = $"first_stop_occupied_same_line stop={firstStop.Index}";
                        return true;
                    }
                }

                if (EntityManager.HasComponent<Target>(v) &&
                    EntityManager.GetComponentData<Target>(v).m_Target == firstStop &&
                    IsBoardingOrArriving(v))
                {
                    occupiedReason = $"first_stop_occupied_same_line stop={firstStop.Index}";
                    return true;
                }
            }

            if (IsRailTransport(state.TransportType))
            {
                for (int i = 0; i < _activeRailVehicles.Count; i++)
                {
                    Entity rail = _activeRailVehicles[i];
                    if (!EntityManager.Exists(rail) || !EntityManager.HasComponent<Transform>(rail))
                        continue;

                    float3 railPos = EntityManager.GetComponentData<Transform>(rail).m_Position;
                    if (math.distancesq(railPos, firstStopPos) <= RailFirstStopRadiusSq)
                    {
                        occupiedReason = $"first_stop_occupied_rail stop={firstStop.Index}";
                        return true;
                    }
                }
            }

            return false;
        }

        private Entity GetFirstStopEntity(Entity route, RouteDispatchState state)
        {
            if (state != null &&
                state.FirstStopEntity != Entity.Null &&
                EntityManager.Exists(state.FirstStopEntity) &&
                EntityManager.HasComponent<RoutePosition>(state.FirstStopEntity))
            {
                return state.FirstStopEntity;
            }

            if (!EntityManager.HasBuffer<RouteWaypoint>(route))
                return Entity.Null;

            var waypoints = EntityManager.GetBuffer<RouteWaypoint>(route);
            for (int i = 0; i < waypoints.Length; i++)
            {
                Entity wp = waypoints[i].m_Waypoint;
                if (wp != Entity.Null && EntityManager.Exists(wp) && EntityManager.HasComponent<RoutePosition>(wp))
                {
                    if (state != null)
                    {
                        state.FirstStopEntity = wp;
                    }
                    return wp;
                }
            }

            return Entity.Null;
        }

        private LineConfig ResolveEffectiveConfig(Entity route, RouteDispatchState state, Setting setting)
        {
            var store = Mod.LineStore;
            if (store != null && !string.IsNullOrEmpty(store.CurrentCityKey))
            {
                string lineKey = state != null && !string.IsNullOrEmpty(state.LineKey)
                    ? state.LineKey
                    : BuildLineKey(GetRouteTransportType(route), GetRouteNumber(route));

                if (state != null && string.IsNullOrEmpty(state.LineKey))
                {
                    state.LineKey = lineKey;
                }

                if (store.TryGetOverride(store.CurrentCityKey, lineKey, out var customConfig))
                    return customConfig;
            }

            return LineConfig.FromGlobal(setting);
        }

        private static bool IsRailTransport(TransportType type) =>
            type == TransportType.Tram || type == TransportType.Train || type == TransportType.Subway;

        private static string BuildLineKey(TransportType type, int number) => $"{type}#{number}";

        private static string GetTransportTypeLabel(TransportType type)
        {
            switch (type)
            {
                case TransportType.Bus: return "Bus";
                case TransportType.Tram: return "Tram";
                case TransportType.Train: return "Train";
                case TransportType.Subway: return "Subway";
                case TransportType.Ship: return "Ship";
                case TransportType.Ferry: return "Ferry";
                case TransportType.Airplane: return "Plane";
                case TransportType.Helicopter: return "Heli";
                default: return type.ToString();
            }
        }

        private int GetRouteNumber(Entity route)
        {
            return EntityManager.HasComponent<RouteNumber>(route)
                ? EntityManager.GetComponentData<RouteNumber>(route).m_Number
                : route.Index;
        }

        private Entity ResolveController(Entity vehicle)
        {
            if (EntityManager.HasComponent<Controller>(vehicle))
            {
                Entity controller = EntityManager.GetComponentData<Controller>(vehicle).m_Controller;
                if (controller != Entity.Null && EntityManager.Exists(controller))
                    return controller;
            }

            return vehicle;
        }

        private Entity GetVehicleDepot(Entity vehicle)
        {
            Entity controller = ResolveController(vehicle);
            if (!EntityManager.HasComponent<Owner>(controller))
                return Entity.Null;

            Entity owner = EntityManager.GetComponentData<Owner>(controller).m_Owner;
            if (owner != Entity.Null &&
                EntityManager.Exists(owner) &&
                EntityManager.HasComponent<TransportDepot>(owner))
            {
                return owner;
            }

            return Entity.Null;
        }

        private TransportType GetRouteTransportType(Entity route)
        {
            if (!EntityManager.HasComponent<PrefabRef>(route))
                return TransportType.None;

            Entity prefab = EntityManager.GetComponentData<PrefabRef>(route).m_Prefab;
            if (prefab != Entity.Null &&
                EntityManager.Exists(prefab) &&
                EntityManager.HasComponent<TransportLineData>(prefab))
            {
                return EntityManager.GetComponentData<TransportLineData>(prefab).m_TransportType;
            }

            return TransportType.None;
        }

        private Entity GetTargetWaypoint(Entity vehicle)
        {
            if (!EntityManager.HasComponent<Target>(vehicle))
                return Entity.Null;

            Entity target = EntityManager.GetComponentData<Target>(vehicle).m_Target;
            return target != Entity.Null && EntityManager.HasComponent<Waypoint>(target)
                ? target
                : Entity.Null;
        }

        private bool IsReturningOrAbandoned(Entity vehicle)
        {
            if (EntityManager.HasComponent<PublicTransport>(vehicle))
            {
                var pt = EntityManager.GetComponentData<PublicTransport>(vehicle);
                if ((pt.m_State & (PublicTransportFlags.Returning | PublicTransportFlags.AbandonRoute)) != 0)
                    return true;
            }

            if (EntityManager.HasComponent<CargoTransport>(vehicle))
            {
                var ct = EntityManager.GetComponentData<CargoTransport>(vehicle);
                if ((ct.m_State & (CargoTransportFlags.Returning | CargoTransportFlags.AbandonRoute)) != 0)
                    return true;
            }

            return false;
        }

        private bool IsBoarding(Entity vehicle)
        {
            if (EntityManager.HasComponent<PublicTransport>(vehicle))
            {
                var pt = EntityManager.GetComponentData<PublicTransport>(vehicle);
                if ((pt.m_State & PublicTransportFlags.Boarding) != 0)
                    return true;
            }

            if (EntityManager.HasComponent<CargoTransport>(vehicle))
            {
                var ct = EntityManager.GetComponentData<CargoTransport>(vehicle);
                if ((ct.m_State & CargoTransportFlags.Boarding) != 0)
                    return true;
            }

            return false;
        }

        private bool IsBoardingOrArriving(Entity vehicle)
        {
            if (EntityManager.HasComponent<PublicTransport>(vehicle))
            {
                var pt = EntityManager.GetComponentData<PublicTransport>(vehicle);
                if ((pt.m_State & (PublicTransportFlags.Boarding | PublicTransportFlags.Arriving)) != 0)
                    return true;
            }

            if (EntityManager.HasComponent<CargoTransport>(vehicle))
            {
                var ct = EntityManager.GetComponentData<CargoTransport>(vehicle);
                if ((ct.m_State & (CargoTransportFlags.Boarding | CargoTransportFlags.Arriving)) != 0)
                    return true;
            }

            return false;
        }

        private void ProcessRequests(uint frameIndex, Setting setting)
        {
            bool allowFirst = setting.AllowFirstVehicleImmediately;
            bool debugLog = setting.DebugLogging;
            uint depotCooldown = (uint)Math.Max(120, setting.DepotDispatchIntervalSeconds * 60);
            uint hubCooldown = (uint)Math.Max(180, setting.HubDispatchIntervalSeconds * 60);

            using var entities = _requestQuery.ToEntityArray(Allocator.Temp);
            using var requests = _requestQuery.ToComponentDataArray<TransportVehicleRequest>(Allocator.Temp);

            int[] order = new int[entities.Length];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
            }

            if (order.Length > 1)
            {
                Array.Sort(order, (a, b) =>
                {
                    int ca = GetRouteVehicleCountSafe(requests[a].m_Route);
                    int cb = GetRouteVehicleCountSafe(requests[b].m_Route);
                    return ca.CompareTo(cb);
                });
            }

            for (int idx = 0; idx < order.Length; idx++)
            {
                int i = order[idx];
                Entity reqEntity = entities[i];
                if (!EntityManager.Exists(reqEntity))
                    continue;

                Entity route = requests[i].m_Route;
                if (route == Entity.Null ||
                    !EntityManager.Exists(route) ||
                    !EntityManager.HasComponent<TransportLine>(route) ||
                    !EntityManager.HasBuffer<RouteVehicle>(route))
                {
                    continue;
                }

                var vehicles = EntityManager.GetBuffer<RouteVehicle>(route);
                int currentVehicles = vehicles.Length;

                if (!_routeStates.TryGetValue(route, out var state))
                {
                    state = new RouteDispatchState
                    {
                        TransportType = GetRouteTransportType(route),
                        LineKey = BuildLineKey(GetRouteTransportType(route), GetRouteNumber(route)),
                        FirstStopEntity = GetFirstStopEntity(route, null)
                    };
                    for (int j = 0; j < vehicles.Length; j++)
                    {
                        Entity v = vehicles[j].m_Vehicle;
                        if (v != Entity.Null)
                        {
                            state.KnownVehicles.Add(v);
                            if (state.Depot == Entity.Null)
                            {
                                state.Depot = GetVehicleDepot(v);
                            }
                        }
                    }
                    _routeStates[route] = state;
                }

                LineConfig effective = ResolveEffectiveConfig(route, state, setting);
                if (!effective.Enabled)
                    continue;

                // Never destroy a request that we already approved while waiting for dispatch/pathfinding.
                if (reqEntity == state.AllowedRequest)
                {
                    continue;
                }

                int requiredStops = Math.Max(1, effective.StopsBeforeNextDispatch);
                uint cooldown = (uint)Math.Max(60, effective.DispatchIntervalSeconds * 60);

                bool shouldAllow;
                string reason;

                if ((allowFirst && currentVehicles == 0) || !state.Initialized)
                {
                    shouldAllow = true;
                    reason = "initial";
                }
                else
                {
                    if (state.WaitingForSpawn)
                    {
                        bool requestStillExists = state.AllowedRequest != Entity.Null && EntityManager.Exists(state.AllowedRequest);
                        uint waitElapsed = frameIndex - state.LastAllowFrame;
                        if (requestStillExists || waitElapsed < SpawnGraceFrames)
                        {
                            DeferRequest(reqEntity, route, frameIndex, $"waiting_spawn elapsed={waitElapsed}", currentVehicles, debugLog);
                            continue;
                        }

                        state.WaitingForSpawn = false;
                        state.AllowedRequest = Entity.Null;
                    }

                    if (effective.Mode == DispatchMode.AutoByStops)
                    {
                        shouldAllow = state.TrackedVehicle == Entity.Null || state.StopsReached >= requiredStops;
                        reason = $"stops={state.StopsReached}/{requiredStops}";
                    }
                    else
                    {
                        uint elapsed = frameIndex - state.LastAllowFrame;
                        shouldAllow = elapsed >= cooldown;
                        reason = $"elapsed={elapsed}/{cooldown}";
                    }
                }

                if (shouldAllow && setting.EnableDepotStagger)
                {
                    if (state.Depot != Entity.Null && EntityManager.Exists(state.Depot))
                    {
                        if (setting.HoldWhenDepotExitCongested && _congestedDepots.Contains(state.Depot))
                        {
                            shouldAllow = false;
                            reason = $"depot_exit_congested depot={state.Depot.Index}";
                        }
                        else if (_depotLastAllowFrame.TryGetValue(state.Depot, out uint depotLast) &&
                                 frameIndex - depotLast < depotCooldown)
                        {
                            shouldAllow = false;
                            reason = $"depot_cooldown elapsed={frameIndex - depotLast}/{depotCooldown} depot={state.Depot.Index}";
                        }
                    }
                    else if (state.TransportType != TransportType.None &&
                             _typeLastAllowFrame.TryGetValue(state.TransportType, out uint typeLast) &&
                             frameIndex - typeLast < depotCooldown)
                    {
                        shouldAllow = false;
                        reason = $"depot_type_cooldown type={state.TransportType} elapsed={frameIndex - typeLast}/{depotCooldown}";
                    }
                }

                if (shouldAllow && effective.HoldWhenFirstStopOccupied)
                {
                    if (IsFirstStopOccupied(route, state, vehicles, out string occupiedReason))
                    {
                        shouldAllow = false;
                        reason = occupiedReason;
                    }
                }

                List<(Entity Hub, TransportType Type)> routeHubs = null;
                if (shouldAllow && setting.EnableSharedHubDispatch && _routeToHubs.TryGetValue(route, out routeHubs))
                {
                    for (int h = 0; h < routeHubs.Count; h++)
                    {
                        var hubKey = routeHubs[h];
                        if (!_sharedHubs.TryGetValue(hubKey, out var hubInfo))
                            continue;

                        if (setting.HoldWhenHubCongested && hubInfo.IsCongested)
                        {
                            shouldAllow = false;
                            reason = $"hub_congested hub={hubKey.Hub.Index} blocked={hubInfo.BlockedVehicleCount}";
                            break;
                        }

                        if (hubInfo.LastAllowFrame > 0 && frameIndex - hubInfo.LastAllowFrame < hubCooldown)
                        {
                            shouldAllow = false;
                            reason = $"hub_cooldown hub={hubKey.Hub.Index} elapsed={frameIndex - hubInfo.LastAllowFrame}/{hubCooldown}";
                            break;
                        }
                    }
                }

                if (shouldAllow)
                {
                    state.Initialized = true;
                    state.AllowedRequest = reqEntity;
                    state.WaitingForSpawn = true;
                    state.LastAllowFrame = frameIndex;
                    state.TrackedVehicle = Entity.Null;
                    state.StopsReached = 0;
                    state.ArrivedStop = Entity.Null;
                    state.LastReachedStop = Entity.Null;
                    state.LastTargetWaypoint = Entity.Null;

                    if (state.Depot != Entity.Null)
                    {
                        _depotLastAllowFrame[state.Depot] = frameIndex;
                    }

                    if (state.TransportType != TransportType.None)
                    {
                        _typeLastAllowFrame[state.TransportType] = frameIndex;
                    }

                    if (routeHubs != null)
                    {
                        for (int h = 0; h < routeHubs.Count; h++)
                        {
                            var hubKey = routeHubs[h];
                            if (_sharedHubs.TryGetValue(hubKey, out var hubInfo))
                            {
                                hubInfo.LastAllowFrame = frameIndex;
                            }
                            _hubLastAllowFrameCache[hubKey] = frameIndex;
                        }
                    }

                    if (debugLog)
                    {
                        Mod.Log.Info($"Allowing dispatch ({effective.Mode}, {reason}) for route {route.Index}:{route.Version} [{state.LineKey}] at frame {frameIndex} (vehicles={currentVehicles}).");
                    }
                }
                else
                {
                    DeferRequest(reqEntity, route, frameIndex, $"{effective.Mode}, {reason}", currentVehicles, debugLog);
                }
            }
        }

        private int GetRouteVehicleCountSafe(Entity route)
        {
            if (route == Entity.Null || !EntityManager.Exists(route) || !EntityManager.HasBuffer<RouteVehicle>(route))
                return int.MaxValue;

            return EntityManager.GetBuffer<RouteVehicle>(route).Length;
        }

        private void DeferRequest(
            Entity reqEntity,
            Entity route,
            uint frameIndex,
            string detail,
            int currentVehicles,
            bool debugLog)
        {
            var line = EntityManager.GetComponentData<TransportLine>(route);
            if (line.m_VehicleRequest == reqEntity)
            {
                line.m_VehicleRequest = Entity.Null;
                EntityManager.SetComponentData(route, line);
            }
            EntityManager.DestroyEntity(reqEntity);

            if (debugLog)
            {
                Mod.Log.Info($"Deferred dispatch ({detail}) for route {route.Index}:{route.Version} at frame {frameIndex} (vehicles={currentVehicles}).");
            }
        }
    }
}
