/** Hermes 后端 API 封装：集中定义 endpoints 与请求/响应类型。 */
import {apiFetch} from '@/shared/api/http'
import type {
    AdHocRouteResponse,
    Bbox,
    CreateBoxRoadClosureResponse,
    DbStatusDto,
    DbTableSchemaDto,
    DemoStartResult,
    DemoStatusDto,
    EnsureSchemaResponse,
    ItemDto,
    ItemStatusEventDto,
    LngLat,
    LoadScenarioResponse,
    LogFileDto,
    LogTailDto,
    NetworkEventDto,
    NodeDto,
    PlanTreeDto,
    RestoreSnapshotRequest,
    SandboxDispatchSettingsDto,
    SandboxKpiDto,
    SandboxRoutingSettingsDto,
    SandboxSnapshotDto,
    SandboxSnapshotMetaDto,
    ScenarioSummary,
    SqlResponse,
    TriggerNetworkEventResponse,
    VehicleDto,
    VehiclePositionEventDto,
    WalFrameInfoDto,
} from '@/shared/api/types'

export const hermesApi = {
    getScenarios: () => apiFetch<ScenarioSummary[]>('/api/scenarios'),
    loadScenario: (scenarioId: number) => apiFetch<LoadScenarioResponse>(`/api/scenarios/load/${scenarioId}`, {method: 'POST'}),

    getDemoStatus: () => apiFetch<DemoStatusDto>('/api/demo/status'),
    startDemo: (scenarioId: number) =>
        apiFetch<DemoStartResult>('/api/demo/start', {
            method: 'POST',
            body: JSON.stringify({scenarioId}),
        }),
    stopDemo: () => apiFetch<DemoStatusDto>('/api/demo/stop', {method: 'POST'}),

    getKpis: () => apiFetch<SandboxKpiDto>('/api/kpis'),

    startSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/start', {method: 'POST'}),
    pauseSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/pause', {method: 'POST'}),
    stepSandbox: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/step', {method: 'POST'}),
    setSpeed: (timeScale: number) =>
        apiFetch<SandboxSnapshotDto>('/api/sandbox/speed', {
            method: 'POST',
            body: JSON.stringify({timeScale}),
        }),
    adHocRoute: (start: LngLat, end: LngLat, planType?: string | null) =>
        apiFetch<AdHocRouteResponse>('/api/sandbox/ad-hoc-route', {
            method: 'POST',
            body: JSON.stringify({start, end, planType: planType ?? null}),
        }),
    getSnapshot: () => apiFetch<SandboxSnapshotDto>('/api/sandbox/snapshot'),
    getRoutingSettings: () => apiFetch<SandboxRoutingSettingsDto>('/api/sandbox/routing-settings'),
    setRoutingSettings: (bestDistancePenaltySecondsPerKm: number) =>
        apiFetch<SandboxRoutingSettingsDto>('/api/sandbox/routing-settings', {
            method: 'POST',
            body: JSON.stringify({bestDistancePenaltySecondsPerKm}),
        }),
    getDispatchSettings: () => apiFetch<SandboxDispatchSettingsDto>('/api/sandbox/dispatch-settings'),
    setDispatchSettings: (settings: SandboxDispatchSettingsDto & { recomputeCreatedItems?: boolean }) =>
        apiFetch<SandboxDispatchSettingsDto>('/api/sandbox/dispatch-settings', {
            method: 'POST',
            body: JSON.stringify(settings),
        }),

    getNodes: () => apiFetch<NodeDto[]>('/api/nodes'),
    getVehicles: () => apiFetch<VehicleDto[]>('/api/vehicles'),
    getItems: () => apiFetch<ItemDto[]>('/api/items'),
    getPlanTree: () => apiFetch<PlanTreeDto>('/api/items/plan-tree'),
    getItemStatus: (itemId: number) => apiFetch<ItemStatusEventDto[]>(`/api/items/${itemId}/status`),
    cancelItem: (itemId: number) => apiFetch<SandboxSnapshotDto>(`/api/items/${itemId}/cancel`, {method: 'POST'}),
    rerouteItem: (itemId: number, planType?: string) =>
        apiFetch<SandboxSnapshotDto>(`/api/items/${itemId}/reroute`, {
            method: 'POST',
            body: JSON.stringify({planType: planType ?? null}),
        }),

    getNetworkEvents: () => apiFetch<NetworkEventDto[]>('/api/network-events'),
    triggerNetworkEvent: (id: number, durationMs?: number) =>
        apiFetch<TriggerNetworkEventResponse>(`/api/network-events/${id}/trigger`, {
            method: 'POST',
            body: durationMs ? JSON.stringify({durationMs}) : '{}',
        }),
    deactivateNetworkEvent: (id: number) =>
        apiFetch<TriggerNetworkEventResponse>(`/api/network-events/${id}/deactivate`, {
            method: 'POST',
            body: '{}',
        }),
    createBoxRoadClosure: (bbox: Bbox, durationMs?: number | null) =>
        apiFetch<CreateBoxRoadClosureResponse>('/api/network-events/box/road-closure', {
            method: 'POST',
            body: JSON.stringify({bbox, durationMs: durationMs ?? null}),
        }),

    execSql: (sql: string) =>
        apiFetch<SqlResponse>('/api/sql', {
            method: 'POST',
            body: JSON.stringify({sql}),
        }),

    getDbStatus: () => apiFetch<DbStatusDto>('/api/db/status'),
    ensureDbSchema: () =>
        apiFetch<EnsureSchemaResponse>('/api/db/ensure-schema', {
            method: 'POST',
            body: '{}',
        }),
    listDbTables: () => apiFetch<string[]>('/api/db/tables'),
    getDbTableSchema: (tableName: string) => apiFetch<DbTableSchemaDto>(`/api/db/tables/${encodeURIComponent(tableName)}/schema`),
    dumpDbFrames: (limit = 200) => apiFetch<WalFrameInfoDto[]>(`/api/db/frames?limit=${limit}`),

    listLogFiles: () => apiFetch<LogFileDto[]>('/api/admin/logs/files'),
    tailLog: (source: string, name: string, lines = 200) =>
        apiFetch<LogTailDto>(`/api/admin/logs/tail?source=${encodeURIComponent(source)}&name=${encodeURIComponent(name)}&lines=${lines}`),

    createSnapshot: (name?: string, kind?: string) =>
        apiFetch<SandboxSnapshotMetaDto>('/api/sandbox/snapshots', {
            method: 'POST',
            body: JSON.stringify({name, kind}),
        }),
    listSnapshots: (scenarioId: number, limit = 50) =>
        apiFetch<SandboxSnapshotMetaDto[]>(`/api/sandbox/snapshots?scenarioId=${scenarioId}&limit=${limit}`),
    deleteSnapshot: (id: string) => apiFetch<void>(`/api/sandbox/snapshots/${id}`, {method: 'DELETE'}),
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
            body: reason ? JSON.stringify({reason}) : '{}',
        }),
    recoverVehicle: (vehicleId: number) => apiFetch<SandboxSnapshotDto>(`/api/vehicles/${vehicleId}/recover`, {method: 'POST'}),
}
