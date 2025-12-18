import { create } from 'zustand'

import type { Bbox, SandboxSnapshotDto } from '@/shared/api/types'

export type SandboxConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'error'

type SandboxState = {
  scenarioId: number | null
  bbox: Bbox | null
  snapshot: SandboxSnapshotDto | null
  connection: SandboxConnectionStatus

  selectedItemId: number | null
  selectedVehicleId: number | null

  setScenario: (scenarioId: number, bbox: Bbox) => void
  setSnapshot: (snapshot: SandboxSnapshotDto) => void
  setConnection: (connection: SandboxConnectionStatus) => void

  selectItem: (itemId: number | null) => void
  selectVehicle: (vehicleId: number | null) => void
}

export const useSandboxStore = create<SandboxState>((set) => ({
  scenarioId: null,
  bbox: null,
  snapshot: null,
  connection: 'disconnected',

  selectedItemId: null,
  selectedVehicleId: null,

  setScenario: (scenarioId, bbox) => set({ scenarioId, bbox }),
  setSnapshot: (snapshot) => set({ snapshot }),
  setConnection: (connection) => set({ connection }),

  selectItem: (itemId) => set({ selectedItemId: itemId, selectedVehicleId: null }),
  selectVehicle: (vehicleId) => set({ selectedVehicleId: vehicleId, selectedItemId: null }),
}))

