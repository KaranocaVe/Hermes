/** 前后端共享 DTO/类型定义（与 Hermes.Server API/协议对齐）。 */
export type LngLat = [lng: number, lat: number]
export type Bbox = [south: number, west: number, north: number, east: number]

export type ScenarioSummary = {
    id: number
    name: string
    description: string
}

export type LoadScenarioResponse = {
    scenarioId: number
    bbox: Bbox
    stats: {
        nodes: number
        vehicles: number
        items: number
        eventCards: number
    }
    message: string
}

export type DemoStatusDto = {
    running: boolean
    scenarioId: number
    scriptName: string
    stage: string
    startedAtMs: number | null
    lastActionAtMs: number | null
    baselineSnapshotId: string | null
    lastSnapshotId: string | null
    lastError: string | null
}

export type DemoStartResult = {
    scenarioId: number
    bbox: Bbox
    stats: LoadScenarioResponse['stats']
    status: DemoStatusDto
    message: string
}

export type SandboxKpiDto = {
    scenarioId: number
    running: boolean
    simTimeMs: number
    timeScale: number
    itemsTotal: number
    itemsCreated: number
    itemsAssigned: number
    itemsInTransit: number
    itemsDelivered: number
    itemsCancelled: number
    itemsOverdue: number
    itemsStuck: number
    deliveredOnTime: number
    deliveredLate: number
    rerouteCount: number
    activeEventCount: number
    vehiclesTotal: number
    vehiclesIdle: number
    vehiclesBusy: number
    vehiclesStuck: number
    vehiclesFaulted: number
}

export type NodeKind = 'warehouse' | 'hospital' | 'venue' | 'relief' | 'drone_pad' | string

export type NodeDto = {
    id: number
    name: string
    kind: NodeKind
    lng: number
    lat: number
    enabled: boolean
    metaJson: string | null
    createdAtMs: number
    updatedAtMs: number
}

export type VehicleStatus = 'idle' | 'to_pickup' | 'delivering' | 'stuck' | 'faulted'

export type VehicleDto = {
    id: number
    name: string
    vehicleType: string
    status: VehicleStatus
    lng: number
    lat: number
    speedKmph: number
    payloadKg: number
    currentItemId: number | null
    enabled: boolean
    updatedAtMs: number
}

export type ItemStatus = 'created' | 'assigned' | 'in_transit' | 'delivered' | 'cancelled'
export type PlanType = 'FASTEST' | 'CHEAPEST' | 'BEST' | 'AIR_ONLY' | string

export type ItemRouteDto = {
    polyline: LngLat[]
}

export type ItemDto = {
    id: number
    title: string
    category: string
    fromNodeId: number
    toNodeId: number
    allowAir: boolean
    deadlineAtMs: number
    weightKg: number
    declaredValue: number
    priority: number
    planType: PlanType
    status: ItemStatus
    assignedVehicleId: number | null
    route: ItemRouteDto | null
    createdAtMs: number
    updatedAtMs: number
}

export type PlanTreeItemNodeDto = {
    id: number
    title: string
    status: ItemStatus
    category: string
    priority: number
    deadlineAtMs: number
    assignedVehicleId: number | null
}

export type PlanTreeBucketNodeDto = {
    bucketId: string
    label: string
    count: number
    items: PlanTreeItemNodeDto[]
}

export type PlanTreePlanNodeDto = {
    planType: PlanType
    totalCount: number
    buckets: PlanTreeBucketNodeDto[]
}

export type PlanTreeDto = {
    scenarioId: number
    simTimeMs: number
    plans: PlanTreePlanNodeDto[]
}

export type NetworkEventType = 'RoadClosure' | 'SpeedLimit' | 'PriorityLane' | 'NoFlyZone' | 'NewOrders' | string

export type NetworkEventScope = { type: 'bbox'; bbox: Bbox } | { type: string; [key: string]: unknown }

export type NetworkEventDto = {
    id: number
    name: string
    eventType: NetworkEventType
    scope: NetworkEventScope
    params: Record<string, unknown>
    active: boolean
    startTsMs: number | null
    endTsMs: number | null
    createdAtMs: number
}

export type TriggerNetworkEventResponse = {
    affectedItemIds: number[]
    reroutedItemIds: number[]
    createdItemIds: number[]
}

export type CreateBoxRoadClosureResponse = TriggerNetworkEventResponse & {
    eventId: number
}

export type AdHocRouteRequest = {
    start: LngLat
    end: LngLat
    planType?: PlanType | null
}

export type AdHocRouteResponse = {
    planType: PlanType
    polyline: LngLat[]
}

export type ItemStatusEventDto = {
    id: number
    itemId: number
    tsMs: number
    eventType: string
    lng: number
    lat: number
    detailJson: string
}

export type SandboxVehicleSnapshotDto = {
    id: number
    lng: number
    lat: number
    status: VehicleStatus
    currentItemId: number | null
}

export type SandboxActiveRouteDto = {
    itemId: number
    planType: PlanType
    polyline: LngLat[]
}

export type SandboxEventAreaDto = {
    id: number
    name: string
    active: boolean
    bbox: Bbox
}

export type SandboxLatestEventDto = {
    tsMs: number
    kind: string
    message: string
    itemId?: number
    vehicleId?: number
}

export type SandboxSnapshotDto = {
    seq: number
    running: boolean
    simTimeMs: number
    timeScale: number
    vehicles: SandboxVehicleSnapshotDto[]
    activeRoutes: SandboxActiveRouteDto[]
    eventAreas: SandboxEventAreaDto[]
    latestEvents: SandboxLatestEventDto[]
}

export type SandboxRoutingSettingsDto = {
    bestDistancePenaltySecondsPerKm: number
}

export type SandboxDispatchSettingsDto = {
    maxAirWeightKg: number
    airOnlyMinDeclaredValue: number
    airOnlyMinValueDensity: number
}

export type SandboxSnapshotMetaDto = {
    id: string
    scenarioId: number
    simTimeMs: number
    createdAtMs: number
    name: string
    kind: string
}

export type RestoreSnapshotRequest = {
    resume?: boolean
    resetLogs?: boolean
}

export type SqlResultCell = { kind: string; value: unknown }

export type SqlResultSet = {
    columns: string[]
    rows: SqlResultCell[][]
}

export type SqlResponse = {
    success: boolean
    affectedRows: number
    message: string | null
    resultSet: SqlResultSet | null
}

export type DbStatusDto = {
    processId: number
    startedAtUtc: string
    databasePath: string
    lockPath: string
    sizeBytes: number
    lastSnapshotOffset: number
    tableCount: number
}

export type DbColumnDto = {
    name: string
    type: string
    nullable: boolean
}

export type DbIndexDto = {
    name: string
    column: string
    unique: boolean
}

export type DbTableSchemaDto = {
    name: string
    primaryKey: string
    primaryKeyIndex: number
    columns: DbColumnDto[]
    indexes: DbIndexDto[]
}

export type WalFrameInfoDto = {
    offset: number
    type: string
    tableId: number
    payloadLength: number
}

export type LogFileDto = {
    source: string
    name: string
    sizeBytes: number
    lastWriteTimeUtc: string
}

export type LogTailDto = {
    source: string
    name: string
    lines: number
    content: string
}

export type EnsureSchemaResponse = {
    message: string
}

export type ProblemDetails = {
    type?: string
    title?: string
    status?: number
    detail?: string
    instance?: string
}

export type VehiclePositionEventDto = {
    id: string
    scenarioId: number
    vehicleId: number
    tsMs: number
    lng: number
    lat: number
    status: string
    currentItemId: number | null
}
