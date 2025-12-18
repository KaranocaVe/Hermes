import { apiFetch } from '@/shared/api/http'
import type {
  ItemDto,
  ItemStatusEventDto,
  LoadScenarioResponse,
  NetworkEventDto,
  RestoreSnapshotRequest,
  SandboxSnapshotDto,
  SandboxSnapshotMetaDto,
  ScenarioSummary,
  SqlResponse,
  TriggerNetworkEventResponse,
  VehicleDto,
  NodeDto,
  VehiclePositionEventDto,
} from '@/shared/api/types'

export const hermesApi = {
  getScenarios: () => apiFetch<ScenarioSummary[]>('/api/scenarios'),
  loadScenario: (scenarioId: number) => apiFetch<LoadScenarioResponse>(`/api/scenarios/load/${scenarioId}`, { method: 'POST' }),

  startSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/start', { method: 'POST' }),
  pauseSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/pause', { method: 'POST' }),
  stepSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/step', { method: 'POST' }),
  setSpeed: (timeScale: number) =>
    apiFetch<SandboxSnapshotDto>('/api/sandbox/speed', {
      method: 'POST',
      body: JSON.stringify({ timeScale }),
    }),
  getSnapshot: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/snapshot'),

  getNodes: () => apiFetch<NodeDto[]>('/api/nodes'),
  getVehicles: () => apiFetch<VehicleDto[]>('/api/vehicles'),
  getItems: () => apiFetch<ItemDto[]>('/api/items'),
  getItemStatus: (itemId: number) => apiFetch<ItemStatusEventDto[]>(`/api/items/${itemId}/status`),

  getNetworkEvents: () => apiFetch<NetworkEventDto[]>('/api/network-events'),
  triggerNetworkEvent: (id: number, durationMs?: number) =>
    apiFetch<TriggerNetworkEventResponse>(`/api/network-events/${id}/trigger`, {
      method: 'POST',
      body: durationMs ? JSON.stringify({ durationMs }) : '{}',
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
}
