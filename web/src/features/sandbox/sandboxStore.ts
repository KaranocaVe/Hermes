/** 沙盘页面的 Zustand store：场景/快照/选择状态与 UI 开关。 */
import {create} from 'zustand'

import type {Bbox, SandboxSnapshotDto} from '@/shared/api/types'
import type {MapMode} from '@/shared/map/MapViewport'

export type SandboxConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'error'

export type ScenarioStats = {
    nodes: number
    vehicles: number
    items: number
    eventCards: number
}

type SandboxState = {
    scenarioId: number | null
    bbox: Bbox | null
    snapshot: SandboxSnapshotDto | null
    connection: SandboxConnectionStatus
    scenarioStats: ScenarioStats | null

    selectedItemId: number | null
    selectedVehicleId: number | null
    selectedNodeId: number | null

    mapMode: MapMode
    followSelectedVehicle: boolean
    showRoads: boolean
    focusMode: boolean
    driverView: boolean

    setScenario: (scenarioId: number, bbox: Bbox, stats?: ScenarioStats) => void
    setSnapshot: (snapshot: SandboxSnapshotDto) => void
    setConnection: (connection: SandboxConnectionStatus) => void

    selectItem: (itemId: number | null) => void
    selectVehicle: (vehicleId: number | null) => void
    selectNode: (nodeId: number | null) => void

    setMapMode: (mode: MapMode) => void
    setFollowSelectedVehicle: (enabled: boolean) => void
    setShowRoads: (enabled: boolean) => void
    setFocusMode: (enabled: boolean) => void
    setDriverView: (enabled: boolean) => void
}

export const useSandboxStore = create<SandboxState>((set) => ({
    scenarioId: null,
    bbox: null,
    snapshot: null,
    connection: 'disconnected',
    scenarioStats: null,

    selectedItemId: null,
    selectedVehicleId: null,
    selectedNodeId: null,

    mapMode: '3d',
    followSelectedVehicle: false,
    showRoads: false,
    focusMode: false,
    driverView: false,

    setScenario: (scenarioId, bbox, stats) =>
        set({
            scenarioId,
            bbox,
            snapshot: null,
            selectedItemId: null,
            selectedVehicleId: null,
            selectedNodeId: null,
            followSelectedVehicle: false,
            focusMode: false,
            driverView: false,
            scenarioStats: stats ?? null,
        }),
    setSnapshot: (snapshot) =>
        set((state) => {
            const current = state.snapshot
            if (current && typeof current.seq === 'number' && typeof snapshot.seq === 'number' && snapshot.seq < current.seq) {
                return {}
            }
            return {snapshot}
        }),
    setConnection: (connection) => set({connection}),

    selectItem: (itemId) => set({
        selectedItemId: itemId,
        selectedVehicleId: null,
        selectedNodeId: null,
        followSelectedVehicle: false,
        driverView: false
    }),
    selectVehicle: (vehicleId) =>
        set((state) => ({
            selectedVehicleId: vehicleId,
            selectedItemId: null,
            selectedNodeId: null,
            followSelectedVehicle: vehicleId ? state.followSelectedVehicle : false,
            driverView: vehicleId ? state.driverView : false,
        })),
    selectNode: (nodeId) => set({
        selectedNodeId: nodeId,
        selectedItemId: null,
        selectedVehicleId: null,
        followSelectedVehicle: false,
        driverView: false,
    }),

    setMapMode: (mode) => set({mapMode: mode}),
    setFollowSelectedVehicle: (enabled) =>
        set((state) => ({
            followSelectedVehicle: enabled && !!state.selectedVehicleId,
        })),
    setShowRoads: (enabled) => set({showRoads: enabled}),
    setFocusMode: (enabled) => set({focusMode: enabled}),
    setDriverView: (enabled) =>
        set((state) => ({
            driverView: enabled && !!state.selectedVehicleId,
        })),
}))
