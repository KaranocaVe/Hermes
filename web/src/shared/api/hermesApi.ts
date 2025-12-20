import { apiFetch } from '@/shared/api/http'
import type {
  DemoStartResult,
  DemoStatusDto,
  ItemDto,
  ItemStatusEventDto,
  LoadScenarioResponse,
  NetworkEventDto,
  PlanTreeDto,
  RestoreSnapshotRequest,
  SandboxSnapshotDto,
  SandboxSnapshotMetaDto,
  ScenarioSummary,
  SqlResponse,
	  TriggerNetworkEventResponse,
	  VehicleDto,
	  NodeDto,
	  VehiclePositionEventDto,
	  SandboxKpiDto,
	  SandboxRoutingSettingsDto,
	} from '@/shared/api/types'

export const hermesApi = {
  getScenarios: () => apiFetch<ScenarioSummary[]>('/api/scenarios'),
  loadScenario: (scenarioId: number) => apiFetch<LoadScenarioResponse>(`/api/scenarios/load/${scenarioId}`, { method: 'POST' }),

  getDemoStatus: () => apiFetch<DemoStatusDto>('/api/demo/status'),
  startDemo: (scenarioId: number) =>
    apiFetch<DemoStartResult>('/api/demo/start', {
      method: 'POST',
      body: JSON.stringify({ scenarioId }),
    }),
  stopDemo: () => apiFetch<DemoStatusDto>('/api/demo/stop', { method: 'POST' }),

  getKpis: () => apiFetch<SandboxKpiDto>('/api/kpis'),

  startSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/start', { method: 'POST' }),
  pauseSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/pause', { method: 'POST' }),
	  stepSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/step', { method: 'POST' }),
	  setSpeed: (timeScale: number) =>
	    apiFetch<SandboxSnapshotDto>('/api/sandbox/speed', {
	      method: 'POST',
	      body: JSON.stringify({ timeScale }),
	    }),
	  getSnapshot: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/snapshot'),
	  getRoutingSettings: () => apiFetch<SandboxRoutingSettingsDto>('/api/sandbox/routing-settings'),
	  setRoutingSettings: (bestDistancePenaltySecondsPerKm: number) =>
	    apiFetch<SandboxRoutingSettingsDto>('/api/sandbox/routing-settings', {
	      method: 'POST',
	      body: JSON.stringify({ bestDistancePenaltySecondsPerKm }),
	    }),

  getNodes: () => apiFetch<NodeDto[]>('/api/nodes'),
  getVehicles: () => apiFetch<VehicleDto[]>('/api/vehicles'),
  getItems: () => apiFetch<ItemDto[]>('/api/items'),
  getPlanTree: () => apiFetch<PlanTreeDto>('/api/items/plan-tree'),
  getItemStatus: (itemId: number) => apiFetch<ItemStatusEventDto[]>(`/api/items/${itemId}/status`),
  cancelItem: (itemId: number) => apiFetch<SandboxSnapshotDto>(`/api/items/${itemId}/cancel`, { method: 'POST' }),
  rerouteItem: (itemId: number, planType?: string) =>
    apiFetch<SandboxSnapshotDto>(`/api/items/${itemId}/reroute`, {
      method: 'POST',
      body: JSON.stringify({ planType: planType ?? null }),
    }),

  getNetworkEvents: () => apiFetch<NetworkEventDto[]>('/api/network-events'),
  triggerNetworkEvent: (id: number, durationMs?: number) =>
    apiFetch<TriggerNetworkEventResponse>(`/api/network-events/${id}/trigger`, {
      method: 'POST',
      body: durationMs ? JSON.stringify({ durationMs }) : '{}',
    }),
  deactivateNetworkEvent: (id: number) =>
    apiFetch<TriggerNetworkEventResponse>(`/api/network-events/${id}/deactivate`, {
      method: 'POST',
      body: '{}',
    }),

  execSql: (sql: string) =>
    apiFetch<SqlResponse>('/api/sql', {
      method: 'POST',
      body: JSON.stringify({ sql }),
    }),

  createSnapshot: (name?: string, kind?: string) =>
    apiFetch<SandboxSnapshotMetaDto>('/api/sandbox/snapshots', {
      method: 'POST',
      body: JSON.stringify({ name, kind }),
    }),
  listSnapshots: (scenarioId: number, limit = 50) =>
    apiFetch<SandboxSnapshotMetaDto[]>(`/api/sandbox/snapshots?scenarioId=${scenarioId}&limit=${limit}`),
  deleteSnapshot: (id: string) => apiFetch<void>(`/api/sandbox/snapshots/${id}`, { method: 'DELETE' }),
  restoreSnapshot: (id: string, request?: RestoreSnapshotRequest) =>
    apiFetch<SandboxSnapshotDto>(`/api/sandbox/snapshots/${id}/restore`, {
      method: 'POST',
      body: JSON.stringify(request ?? {}),
    }),

  getVehicleReplayPositions: (
    vehicleId: number,
    options?: { scenarioId?: number; fromMs?: number; toMs?: number; limit?: number },
  ) => {
    const params = new URLSearchParams()
    if (options?.scenarioId) params.set('scenarioId', String(options.scenarioId))
    if (options?.fromMs) params.set('fromMs', String(options.fromMs))
    if (options?.toMs) params.set('toMs', String(options.toMs))
    if (options?.limit) params.set('limit', String(options.limit))
    const qs = params.size ? `?${params.toString()}` : ''
    return apiFetch<VehiclePositionEventDto[]>(`/api/replay/vehicles/${vehicleId}/positions${qs}`)
  },

  faultVehicle: (vehicleId: number, reason?: string) =>
    apiFetch<SandboxSnapshotDto>(`/api/vehicles/${vehicleId}/fault`, {
      method: 'POST',
      body: reason ? JSON.stringify({ reason }) : '{}',
    }),
  recoverVehicle: (vehicleId: number) => apiFetch<SandboxSnapshotDto>(`/api/vehicles/${vehicleId}/recover`, { method: 'POST' }),
}
