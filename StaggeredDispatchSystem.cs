using System;
using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using PrefabRef = Game.Prefabs.PrefabRef;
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
        public Entity LastReachedStop;
        public Entity LastTargetWaypoint;
        public int StopsReached;
        public Entity Depot;
        public TransportType TransportType = TransportType.None;
        public readonly HashSet<Entity> KnownVehicles = new HashSet<Entity>();
    }

    /// <summary>
    /// Runs before <see cref="TransportVehicleDispatchSystem"/> to throttle consecutive vehicle
    /// dispatch requests per transit route and across lines sharing the same depot, supporting
    /// stop-arrival tracking, fixed intervals, and depot-exit congestion holds.
    /// </summary>
    public partial class StaggeredDispatchSystem : GameSystemBase
    {
        private const uint SpawnGraceFrames = 120;
        private const uint SpawnTimeoutFrames = 600;
        private const uint CongestionScanIntervalFrames = 30;
        private const uint CongestionConfirmFrames = 180;
        private const float MaxStationarySpeedSq = 0.25f;
        private const float DepotExitRadiusSq = 100f * 100f;

        private readonly Dictionary<Entity, RouteDispatchState> _routeStates = new Dictionary<Entity, RouteDispatchState>();
        private readonly List<Entity> _deadKeys = new List<Entity>();

        private readonly Dictionary<Entity, uint> _depotLastAllowFrame = new Dictionary<Entity, uint>();
        private readonly Dictionary<TransportType, uint> _typeLastAllowFrame = new Dictionary<TransportType, uint>();
        private readonly Dictionary<Entity, uint> _vehicleBlockedSinceFrame = new Dictionary<Entity, uint>();
        private readonly HashSet<Entity> _congestedDepots = new HashSet<Entity>();
        private readonly HashSet<Entity> _currentlyBlockedVehicles = new HashSet<Entity>();
        private readonly List<Entity> _staleVehicles = new List<Entity>();

        private EntityQuery _requestQuery;
        private EntityQuery _transitVehicleQuery;
        private SimulationSystem _simSystem;
        private uint _lastSeenFrame;
        private uint _lastCongestionScanFrame;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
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
        }

        protected override void OnDestroy()
        {
            ClearAllTrackingState();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            var setting = Mod.ActiveSetting;
            if (setting == null || !setting.Enabled || _simSystem == null)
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

                if (setting.EnableDepotStagger && setting.HoldWhenDepotExitCongested)
                {
                    if (frameIndex - _lastCongestionScanFrame >= CongestionScanIntervalFrames)
                    {
                        _lastCongestionScanFrame = frameIndex;
                        UpdateDepotExitCongestion(frameIndex, setting.DebugLogging);
                    }
                }
                else
                {
                    _congestedDepots.Clear();
                    _vehicleBlockedSinceFrame.Clear();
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
            _currentlyBlockedVehicles.Clear();
            _staleVehicles.Clear();
            _lastCongestionScanFrame = 0;
        }

        private void UpdateDepotExitCongestion(uint frameIndex, bool debugLog)
        {
            _congestedDepots.Clear();
            _currentlyBlockedVehicles.Clear();

            if (!_transitVehicleQuery.IsEmptyIgnoreFilter)
            {
                using var entities = _transitVehicleQuery.ToEntityArray(Allocator.Temp);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity entity = entities[i];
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

                    Entity controller = ResolveController(entity);
                    if (IsBoarding(controller))
                        continue;

                    Entity depot = GetVehicleDepot(controller);
                    if (depot == Entity.Null || !EntityManager.HasComponent<Transform>(depot))
                        continue;

                    float3 vehiclePos = EntityManager.GetComponentData<Transform>(entity).m_Position;
                    float3 depotPos = EntityManager.GetComponentData<Transform>(depot).m_Position;
                    if (math.distancesq(vehiclePos, depotPos) > DepotExitRadiusSq)
                        continue;

                    _currentlyBlockedVehicles.Add(controller);
                    if (!_vehicleBlockedSinceFrame.TryGetValue(controller, out uint blockedSince))
                    {
                        blockedSince = frameIndex;
                        _vehicleBlockedSinceFrame[controller] = blockedSince;
                    }

                    if (frameIndex - blockedSince >= CongestionConfirmFrames)
                    {
                        if (_congestedDepots.Add(depot) && debugLog)
                        {
                            Mod.Log.Info($"Detected congestion near depot {depot.Index}:{depot.Version} exit (vehicle {controller.Index}:{controller.Version}, blockerType={blocker.m_Type}).");
                        }
                    }
                }
            }

            if (_vehicleBlockedSinceFrame.Count > 0)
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

                var vehicles = EntityManager.GetBuffer<RouteVehicle>(route);
                SyncRouteVehicles(route, state, vehicles, frameIndex, debugLog);

                if (state.WaitingForSpawn)
                {
                    uint waitElapsed = frameIndex - state.LastAllowFrame;
                    bool requestGone = state.AllowedRequest != Entity.Null && !EntityManager.Exists(state.AllowedRequest);
                    if ((requestGone && waitElapsed > SpawnGraceFrames) || waitElapsed > SpawnTimeoutFrames)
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
                state.LastReachedStop = Entity.Null;
                state.LastAllowFrame = frameIndex;
                state.LastTargetWaypoint = GetTargetWaypoint(newlySpawned);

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
                return;
            }

            Entity target = EntityManager.HasComponent<Target>(v)
                ? EntityManager.GetComponentData<Target>(v).m_Target
                : Entity.Null;

            bool isBoardingOrArriving = IsBoardingOrArriving(v);

            if (isBoardingOrArriving && target != Entity.Null && target != state.LastReachedStop)
            {
                state.LastReachedStop = target;
                state.StopsReached++;
                if (debugLog)
                {
                    Mod.Log.Info($"Vehicle {v.Index}:{v.Version} on route {route.Index}:{route.Version} reached stop #{state.StopsReached}.");
                }
            }
            else if (state.LastTargetWaypoint != Entity.Null &&
                     target != Entity.Null &&
                     target != state.LastTargetWaypoint &&
                     EntityManager.HasComponent<Waypoint>(target))
            {
                // Fallback for pass-through stops where Boarding/Arriving flags were brief between ticks.
                if (state.LastTargetWaypoint != state.LastReachedStop)
                {
                    state.LastReachedStop = state.LastTargetWaypoint;
                    state.StopsReached++;
                    if (debugLog)
                    {
                        Mod.Log.Info($"Vehicle {v.Index}:{v.Version} on route {route.Index}:{route.Version} passed stop #{state.StopsReached}.");
                    }
                }
            }

            if (target != Entity.Null && EntityManager.HasComponent<Waypoint>(target))
            {
                state.LastTargetWaypoint = target;
            }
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
            int requiredStops = Math.Max(1, setting.StopsBeforeNextDispatch);
            uint cooldown = (uint)Math.Max(60, setting.DispatchIntervalSeconds * 60);
            uint depotCooldown = (uint)Math.Max(120, setting.DepotDispatchIntervalSeconds * 60);

            using var entities = _requestQuery.ToEntityArray(Allocator.Temp);
            using var requests = _requestQuery.ToComponentDataArray<TransportVehicleRequest>(Allocator.Temp);

            for (int i = 0; i < entities.Length; i++)
            {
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
                        TransportType = GetRouteTransportType(route)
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

                // Never destroy a request that we already approved while waiting for dispatch/pathfinding.
                if (reqEntity == state.AllowedRequest)
                {
                    continue;
                }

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

                    if (setting.Mode == DispatchMode.AutoByStops)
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

                if (shouldAllow)
                {
                    state.Initialized = true;
                    state.AllowedRequest = reqEntity;
                    state.WaitingForSpawn = true;
                    state.LastAllowFrame = frameIndex;
                    state.TrackedVehicle = Entity.Null;
                    state.StopsReached = 0;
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

                    if (debugLog)
                    {
                        Mod.Log.Info($"Allowing dispatch ({setting.Mode}, {reason}) for route {route.Index}:{route.Version} at frame {frameIndex} (vehicles={currentVehicles}).");
                    }
                }
                else
                {
                    DeferRequest(reqEntity, route, frameIndex, $"{setting.Mode}, {reason}", currentVehicles, debugLog);
                }
            }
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
