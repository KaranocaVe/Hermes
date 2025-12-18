import { create } from 'zustand'

import type { Bbox, SandboxSnapshotDto } from '@/shared/api/types'
import type { MapMode } from '@/shared/map/MapViewport'

export type SandboxConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'error'

type SandboxState = {
  scenarioId: number | null
  bbox: Bbox | null
  snapshot: SandboxSnapshotDto | null
  connection: SandboxConnectionStatus

  selectedItemId: number | null
  selectedVehicleId: number | null
  selectedNodeId: number | null

  mapMode: MapMode
  followSelectedVehicle: boolean

  setScenario: (scenarioId: number, bbox: Bbox) => void
  setSnapshot: (snapshot: SandboxSnapshotDto) => void
  setConnection: (connection: SandboxConnectionStatus) => void

  selectItem: (itemId: number | null) => void
  selectVehicle: (vehicleId: number | null) => void
  selectNode: (nodeId: number | null) => void

  setMapMode: (mode: MapMode) => void
  setFollowSelectedVehicle: (enabled: boolean) => void
}

export const useSandboxStore = create<SandboxState>((set) => ({
  scenarioId: null,
  bbox: null,
  snapshot: null,
  connection: 'disconnected',

  selectedItemId: null,
  selectedVehicleId: null,
  selectedNodeId: null,

  mapMode: '3d',
  followSelectedVehicle: false,

  setScenario: (scenarioId, bbox) =>
    set({
      scenarioId,
      bbox,
      snapshot: null,
      selectedItemId: null,
      selectedVehicleId: null,
      selectedNodeId: null,
      followSelectedVehicle: false,
    }),
  setSnapshot: (snapshot) => set({ snapshot }),
  setConnection: (connection) => set({ connection }),

  selectItem: (itemId) => set({ selectedItemId: itemId, selectedVehicleId: null, selectedNodeId: null, followSelectedVehicle: false }),
  selectVehicle: (vehicleId) =>
    set((state) => ({
      selectedVehicleId: vehicleId,
      selectedItemId: null,
      selectedNodeId: null,
      followSelectedVehicle: vehicleId ? state.followSelectedVehicle : false,
    })),
  selectNode: (nodeId) => set({ selectedNodeId: nodeId, selectedItemId: null, selectedVehicleId: null, followSelectedVehicle: false }),

  setMapMode: (mode) => set({ mapMode: mode }),
  setFollowSelectedVehicle: (enabled) =>
    set((state) => ({
      followSelectedVehicle: enabled && !!state.selectedVehicleId,
    })),
}))
