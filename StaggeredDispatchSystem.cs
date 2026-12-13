using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Routes;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;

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
        public readonly HashSet<Entity> KnownVehicles = new HashSet<Entity>();
    }

    /// <summary>
    /// Runs before <see cref="TransportVehicleDispatchSystem"/> to throttle consecutive vehicle
    /// dispatch requests per transit route, supporting both stop-arrival tracking and fixed intervals.
    /// </summary>
    public partial class StaggeredDispatchSystem : GameSystemBase
    {
        private const uint SpawnGraceFrames = 120;
        private const uint SpawnTimeoutFrames = 600;

        private readonly Dictionary<Entity, RouteDispatchState> _routeStates = new Dictionary<Entity, RouteDispatchState>();
        private readonly List<Entity> _deadKeys = new List<Entity>();

        private EntityQuery _requestQuery;
        private SimulationSystem _simSystem;
        private uint _lastSeenFrame;

        protected override void OnCreate()
        {
            base.OnCreate();
            _simSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            _requestQuery = GetEntityQuery(
                ComponentType.ReadOnly<TransportVehicleRequest>(),
                ComponentType.Exclude<Dispatched>());
        }

        protected override void OnDestroy()
        {
            _routeStates.Clear();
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
                    _routeStates.Clear();
                }
                _lastSeenFrame = frameIndex;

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

                if (debugLog)
                {
                    Mod.Log.Info($"Detected new vehicle {newlySpawned.Index}:{newlySpawned.Version} on route {route.Index}:{route.Version} at frame {frameIndex}.");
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
                    state = new RouteDispatchState();
                    for (int j = 0; j < vehicles.Length; j++)
                    {
                        Entity v = vehicles[j].m_Vehicle;
                        if (v != Entity.Null)
                        {
                            state.KnownVehicles.Add(v);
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
