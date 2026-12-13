using System;
using System.Collections.Generic;
using Game;
using Game.Routes;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;

namespace StaggeredDispatch
{
    internal sealed class RouteDispatchState
    {
        public int LastVehicleCount;
        public uint LastAllowFrame;
        public bool Initialized;
    }

    /// <summary>
    /// Runs before <see cref="TransportVehicleDispatchSystem"/> to throttle consecutive vehicle
    /// dispatch requests per transit route.
    /// </summary>
    public partial class StaggeredDispatchSystem : GameSystemBase
    {
        private const int PruneThreshold = 256;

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
            RequireForUpdate(_requestQuery);
        }

        protected override void OnDestroy()
        {
            _routeStates.Clear();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            var setting = Mod.ActiveSetting;
            if (setting == null || !setting.Enabled)
                return;

            if (_simSystem == null || _requestQuery.IsEmptyIgnoreFilter)
                return;

            try
            {
                ProcessRequests(setting);
            }
            catch (Exception ex)
            {
                Mod.Log.Error(ex);
            }
        }

        private void ProcessRequests(Setting setting)
        {
            uint frameIndex = _simSystem.frameIndex;
            if (frameIndex < _lastSeenFrame)
            {
                // Save was reloaded or timeline reset.
                _routeStates.Clear();
            }
            _lastSeenFrame = frameIndex;

            if (_routeStates.Count > PruneThreshold)
            {
                PruneDeadRoutes();
            }

            uint cooldown = (uint)Math.Max(60, setting.DispatchIntervalSeconds * 60);
            bool allowFirst = setting.AllowFirstVehicleImmediately;
            bool debugLog = setting.DebugLogging;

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

                int currentVehicles = EntityManager.GetBuffer<RouteVehicle>(route).Length;

                if (!_routeStates.TryGetValue(route, out var state))
                {
                    state = new RouteDispatchState
                    {
                        LastVehicleCount = currentVehicles,
                        LastAllowFrame = 0,
                        Initialized = false
                    };
                    _routeStates[route] = state;
                }

                if (currentVehicles > state.LastVehicleCount)
                {
                    state.LastVehicleCount = currentVehicles;
                    state.LastAllowFrame = frameIndex;
                }
                else if (currentVehicles < state.LastVehicleCount)
                {
                    state.LastVehicleCount = currentVehicles;
                }

                if ((allowFirst && currentVehicles == 0) || !state.Initialized)
                {
                    state.Initialized = true;
                    state.LastAllowFrame = frameIndex;
                    if (debugLog)
                        Mod.Log.Info($"Allowing initial dispatch for route {route.Index}:{route.Version} at frame {frameIndex} (vehicles={currentVehicles}).");
                    continue;
                }

                uint elapsed = frameIndex - state.LastAllowFrame;
                if (elapsed < cooldown)
                {
                    var line = EntityManager.GetComponentData<TransportLine>(route);
                    if (line.m_VehicleRequest == reqEntity)
                    {
                        line.m_VehicleRequest = Entity.Null;
                        EntityManager.SetComponentData(route, line);
                    }
                    EntityManager.DestroyEntity(reqEntity);

                    if (debugLog)
                        Mod.Log.Info($"Deferred dispatch for route {route.Index}:{route.Version} (elapsed={elapsed}/{cooldown}, vehicles={currentVehicles}).");
                }
                else
                {
                    state.LastAllowFrame = frameIndex;
                    if (debugLog)
                        Mod.Log.Info($"Allowing staggered dispatch for route {route.Index}:{route.Version} at frame {frameIndex} (vehicles={currentVehicles}).");
                }
            }
        }

        private void PruneDeadRoutes()
        {
            _deadKeys.Clear();
            foreach (var key in _routeStates.Keys)
            {
                if (!EntityManager.Exists(key))
                    _deadKeys.Add(key);
            }
            for (int i = 0; i < _deadKeys.Count; i++)
            {
                _routeStates.Remove(_deadKeys[i]);
            }
        }
    }
}
