import { useMemo, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Button, Card, Chip } from '@heroui/react'
import toast from 'react-hot-toast'

import styles from '@/pages/SandboxPage/SandboxPage.module.css'
import { EntitiesPanel } from '@/features/entities/EntitiesPanel'
import { EventsPanel } from '@/features/events/EventsPanel'
import { SnapshotsPanel } from '@/features/snapshots/SnapshotsPanel'
import { useSandboxStore } from '@/features/sandbox/sandboxStore'
import { useSandboxStream } from '@/features/sandbox/useSandboxStream'
import { SqlDrawer } from '@/features/sql/SqlDrawer'
import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { MapViewport } from '@/shared/map/MapViewport'
import { HudCard } from '@/shared/ui/HudCard'

function connectionChipColor(connection: string) {
  if (connection === 'connected') return 'success'
  if (connection === 'connecting') return 'warning'
  if (connection === 'error') return 'danger'
  return 'default'
}

export function SandboxPage() {
  const scenarioId = useSandboxStore((s) => s.scenarioId)
  const bbox = useSandboxStore((s) => s.bbox)
  const snapshot = useSandboxStore((s) => s.snapshot)
  const connection = useSandboxStore((s) => s.connection)
  const setScenario = useSandboxStore((s) => s.setScenario)
  const setSnapshot = useSandboxStore((s) => s.setSnapshot)
  const selectedItemId = useSandboxStore((s) => s.selectedItemId)
  const selectedVehicleId = useSandboxStore((s) => s.selectedVehicleId)

  const [sqlOpen, setSqlOpen] = useState(false)
  const [timeScale, setTimeScale] = useState(4)

  useSandboxStream(!!scenarioId)

  const scenariosQuery = useQuery({
    queryKey: ['scenarios'],
    queryFn: hermesApi.getScenarios,
  })

  const loadScenarioMutation = useMutation({
    mutationFn: (id: number) => hermesApi.loadScenario(id),
    onSuccess: (res) => {
      setScenario(res.scenarioId, res.bbox)
      toast.success(res.message)
    },
    onError: (e) => {
      const message = e instanceof ApiError ? e.message : String(e)
      toast.error(message)
    },
  })

  const startMutation = useMutation({
    mutationFn: hermesApi.startSandbox,
    onSuccess: (s) => {
      setSnapshot(s)
      setTimeScale(s.timeScale)
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const pauseMutation = useMutation({
    mutationFn: hermesApi.pauseSandbox,
    onSuccess: (s) => {
      setSnapshot(s)
      setTimeScale(s.timeScale)
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const stepMutation = useMutation({
    mutationFn: hermesApi.stepSandbox,
    onSuccess: (s) => {
      setSnapshot(s)
      setTimeScale(s.timeScale)
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const speedMutation = useMutation({
    mutationFn: (ts: number) => hermesApi.setSpeed(ts),
    onSuccess: (s) => {
      setSnapshot(s)
      setTimeScale(s.timeScale)
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const latestEvents = useMemo(() => snapshot?.latestEvents ?? [], [snapshot])
  const isRunning = snapshot?.running ?? false
  const simTimeMs = snapshot?.simTimeMs ?? null

  return (
    <div className={styles.root}>
      <MapViewport bbox={bbox} snapshot={snapshot} selectedItemId={selectedItemId} selectedVehicleId={selectedVehicleId} />

      <div className={styles.hudLayer}>
        <div className={styles.hudTopLeft}>
          <Card>
            <Card.Header>
              <Card.Title>Hermes Sandbox</Card.Title>
              <Card.Description>Immersive HUD (no traditional navbar).</Card.Description>
            </Card.Header>
            <Card.Content style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center' }}>
              <Chip size="sm" variant="soft" color={connectionChipColor(connection)}>
                SSE: {connection}
              </Chip>
              <Chip size="sm" variant="soft" color={isRunning ? 'success' : 'default'}>
                {isRunning ? 'running' : 'paused'}
              </Chip>
              {simTimeMs ? (
                <Chip size="sm" variant="soft" color="default">
                  t={simTimeMs}
                </Chip>
              ) : null}
            </Card.Content>
            <Card.Footer style={{ display: 'grid', gap: 8 }}>
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                {(scenariosQuery.data ?? []).map((s) => (
                  <Button
                    key={s.id}
                    size="sm"
                    variant={scenarioId === s.id ? 'primary' : 'secondary'}
                    onPress={() => loadScenarioMutation.mutate(s.id)}
                    isDisabled={loadScenarioMutation.isPending}
                  >
                    Load: {s.name}
                  </Button>
                ))}
              </div>
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', justifyContent: 'space-between' }}>
                <Button size="sm" variant="secondary" onPress={() => setSqlOpen(true)}>
                  SQL Drawer
                </Button>
                {scenariosQuery.isFetching ? <span style={{ opacity: 0.7, fontSize: 12 }}>loading scenarios…</span> : null}
              </div>
            </Card.Footer>
          </Card>
        </div>

        <div className={styles.hudBottomCenter}>
          <Card>
            <Card.Header>
              <Card.Title>Controls</Card.Title>
              <Card.Description>Start / pause / step / timeScale.</Card.Description>
            </Card.Header>
            <Card.Content style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
              <Button size="sm" variant="primary" onPress={() => startMutation.mutate()} isDisabled={!scenarioId || startMutation.isPending}>
                Start
              </Button>
              <Button size="sm" variant="secondary" onPress={() => pauseMutation.mutate()} isDisabled={!scenarioId || pauseMutation.isPending}>
                Pause
              </Button>
              <Button size="sm" variant="ghost" onPress={() => stepMutation.mutate()} isDisabled={!scenarioId || stepMutation.isPending}>
                Step
              </Button>

              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <label style={{ fontSize: 12, opacity: 0.8 }}>timeScale</label>
                <input
                  type="number"
                  min={0.25}
                  step={0.25}
                  value={timeScale}
                  onChange={(e) => setTimeScale(Number(e.target.value))}
                  style={{
                    width: 90,
                    padding: '6px 8px',
                    border: '1px solid var(--separator)',
                    borderRadius: 8,
                    background: 'var(--surface)',
                    color: 'var(--foreground)',
                  }}
                />
                <Button
                  size="sm"
                  variant="tertiary"
                  onPress={() => speedMutation.mutate(timeScale)}
                  isDisabled={!scenarioId || speedMutation.isPending}
                >
                  Apply
                </Button>
              </div>
            </Card.Content>
          </Card>
        </div>

        <div className={styles.panelLeft}>
          <EntitiesPanel enabled={!!scenarioId} />
        </div>

        <div className={styles.panelRight}>
          <div style={{ display: 'grid', gap: 12 }}>
            <EventsPanel enabled={!!scenarioId} />
            <SnapshotsPanel enabled={!!scenarioId} scenarioId={scenarioId} />
          </div>
        </div>

        <div className={styles.timeline}>
          <Card>
            <Card.Header>
              <Card.Title>Timeline</Card.Title>
              <Card.Description>Latest events (as subtitles for demo).</Card.Description>
            </Card.Header>
            <Card.Content style={{ display: 'grid', gap: 6, maxHeight: 220, overflow: 'auto' }}>
              {latestEvents.length === 0 ? <div style={{ opacity: 0.7, fontSize: 12 }}>No events</div> : null}
              {latestEvents.map((e, idx) => (
                <div key={`${e.tsMs}-${idx}`} style={{ fontSize: 12, display: 'flex', gap: 8 }}>
                  <span style={{ opacity: 0.7 }}>{e.tsMs}</span>
                  <span style={{ opacity: 0.9 }}>{e.message}</span>
                </div>
              ))}
            </Card.Content>
          </Card>
        </div>

        <SqlDrawer open={sqlOpen} onOpenChange={setSqlOpen} />
      </div>
    </div>
  )
}
