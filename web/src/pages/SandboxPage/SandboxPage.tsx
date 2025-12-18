import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Button, Card, Chip, Dropdown, NumberField, Switch, Tooltip } from '@heroui/react'
import { ChevronUp, Layers3, LocateFixed, MessageSquareText, Pause, Play, SkipForward, Terminal, Users, X, Zap } from 'lucide-react'
import toast from 'react-hot-toast'
import dayjs from 'dayjs'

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
  const selectedNodeId = useSandboxStore((s) => s.selectedNodeId)
  const selectItem = useSandboxStore((s) => s.selectItem)
  const selectVehicle = useSandboxStore((s) => s.selectVehicle)
  const selectNode = useSandboxStore((s) => s.selectNode)
  const mapMode = useSandboxStore((s) => s.mapMode)
  const followSelectedVehicle = useSandboxStore((s) => s.followSelectedVehicle)
  const setMapMode = useSandboxStore((s) => s.setMapMode)
  const setFollowSelectedVehicle = useSandboxStore((s) => s.setFollowSelectedVehicle)

  const [sqlOpen, setSqlOpen] = useState(false)
  const [timeScale, setTimeScale] = useState(4)
  const [entitiesOpen, setEntitiesOpen] = useState(true)
  const [actionsOpen, setActionsOpen] = useState(true)
  const [timelineOpen, setTimelineOpen] = useState(true)

  useSandboxStream(scenarioId)

  const scenariosQuery = useQuery({
    queryKey: ['scenarios'],
    queryFn: hermesApi.getScenarios,
  })

  const nodesQuery = useQuery({
    queryKey: ['nodes', scenarioId],
    queryFn: hermesApi.getNodes,
    enabled: !!scenarioId,
  })

  const itemStatusQuery = useQuery({
    queryKey: ['item-status', scenarioId, selectedItemId],
    queryFn: () => hermesApi.getItemStatus(selectedItemId as number),
    enabled: !!scenarioId && !!selectedItemId,
    staleTime: 2_000,
    refetchOnWindowFocus: false,
  })

  const snapshotFallbackQuery = useQuery({
    queryKey: ['sandbox-snapshot-fallback', scenarioId],
    queryFn: hermesApi.getSnapshot,
    enabled: !!scenarioId && connection !== 'connected',
    refetchInterval: 1_000,
    refetchOnWindowFocus: false,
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
  const lastEvent = latestEvents.length ? latestEvents[latestEvents.length - 1] : null
  const scenarioName = useMemo(() => {
    if (!scenarioId) return null
    const scenarios = scenariosQuery.data ?? []
    return scenarios.find((s) => s.id === scenarioId)?.name ?? `#${scenarioId}`
  }, [scenarioId, scenariosQuery.data])

  useEffect(() => {
    if (!snapshotFallbackQuery.data) return
    setSnapshot(snapshotFallbackQuery.data)
  }, [setSnapshot, snapshotFallbackQuery.data])

  return (
    <div className={styles.root}>
      <MapViewport
        bbox={bbox}
        snapshot={snapshot}
        nodes={nodesQuery.data ?? null}
        mapMode={mapMode}
        selectedItemId={selectedItemId}
        selectedVehicleId={selectedVehicleId}
        selectedNodeId={selectedNodeId}
        followSelectedVehicle={followSelectedVehicle}
        onSelectItemId={selectItem}
        onSelectVehicleId={selectVehicle}
        onSelectNodeId={selectNode}
      />

      <div className={styles.hudLayer}>
        <div className={styles.hudTopLeft}>
          <HudCard className={styles.missionCard}>
            <Card.Header>
              <div className={styles.missionHeader}>
                <div>
                  <Card.Title>Hermes Sandbox</Card.Title>
                  <Card.Description>Immersive 3D HUD (no traditional navbar).</Card.Description>
                </div>
                <div className={styles.missionHeaderActions}>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button size="sm" variant="secondary" isIconOnly onPress={() => setSqlOpen(true)} aria-label="Open SQL">
                        <Terminal size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>Open SQL console</Tooltip.Content>
                  </Tooltip>
                </div>
              </div>
            </Card.Header>
            <Card.Content className={styles.missionContent}>
              <div className={styles.statusRow}>
                <Chip size="sm" variant="soft" color={connectionChipColor(connection)}>
                  SSE: {connection}
                </Chip>
                <Chip size="sm" variant="soft" color={isRunning ? 'success' : 'default'}>
                  {isRunning ? 'running' : 'paused'}
                </Chip>
                {simTimeMs ? (
                  <Chip size="sm" variant="soft" color="default">
                    {dayjs(simTimeMs).format('HH:mm:ss')}
                  </Chip>
                ) : null}
              </div>

              <div className={styles.scenarioRow}>
                <Dropdown>
                  <Dropdown.Trigger>
                    <Button size="sm" variant="secondary" isDisabled={scenariosQuery.isFetching || loadScenarioMutation.isPending}>
                      {scenarioId
                        ? `Scenario: ${scenarioName}`
                        : scenariosQuery.isFetching
                          ? 'Loading scenarios…'
                          : 'Load scenario'}
                    </Button>
                  </Dropdown.Trigger>
                  <Dropdown.Popover placement="bottom start">
                    <Dropdown.Menu
                      onAction={(key) => {
                        const id = Number(key)
                        if (!Number.isFinite(id)) return
                        loadScenarioMutation.mutate(id)
                      }}
                    >
                      {(scenariosQuery.data ?? []).map((s) => (
                        <Dropdown.Item key={String(s.id)} id={String(s.id)} textValue={s.name}>
                          <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                            <strong style={{ fontSize: 13 }}>{s.name}</strong>
                            <span style={{ opacity: 0.7, fontSize: 12 }}>{s.description}</span>
                          </div>
                        </Dropdown.Item>
                      ))}
                    </Dropdown.Menu>
                  </Dropdown.Popover>
                </Dropdown>

                <Switch isSelected={mapMode === '3d'} onChange={(v) => setMapMode(v ? '3d' : '2d')} aria-label="Toggle 3D">
                  <span className={styles.switchLabel}>
                    <Layers3 size={14} /> 3D
                  </span>
                </Switch>
              </div>

              <div className={styles.togglesRow}>
                <Switch
                  isSelected={followSelectedVehicle}
                  onChange={(v) => setFollowSelectedVehicle(v)}
                  aria-label="Toggle follow vehicle"
                  isDisabled={!selectedVehicleId}
                >
                  <span className={styles.switchLabel}>
                    <LocateFixed size={14} /> Follow
                  </span>
                </Switch>

                <div className={styles.panelToggles}>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant={entitiesOpen ? 'primary' : 'secondary'}
                        isIconOnly
                        onPress={() => setEntitiesOpen((v) => !v)}
                        aria-label="Toggle entities panel"
                      >
                        <Users size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>{entitiesOpen ? 'Hide entities panel' : 'Show entities panel'}</Tooltip.Content>
                  </Tooltip>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant={actionsOpen ? 'primary' : 'secondary'}
                        isIconOnly
                        onPress={() => setActionsOpen((v) => !v)}
                        aria-label="Toggle actions panel"
                      >
                        <Zap size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>{actionsOpen ? 'Hide actions panel' : 'Show actions panel'}</Tooltip.Content>
                  </Tooltip>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant={timelineOpen ? 'primary' : 'secondary'}
                        isIconOnly
                        onPress={() => setTimelineOpen((v) => !v)}
                        aria-label="Toggle timeline"
                      >
                        <MessageSquareText size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>{timelineOpen ? 'Hide timeline' : 'Show timeline'}</Tooltip.Content>
                  </Tooltip>
                </div>
              </div>
            </Card.Content>
          </HudCard>
        </div>

        <div className={styles.hudBottomCenter}>
          <HudCard className={styles.controlsCard}>
            <Card.Content className={styles.controlsContent}>
              <div className={styles.controlsLeft}>
                <Button
                  size="sm"
                  variant={isRunning ? 'secondary' : 'primary'}
                  onPress={() => (isRunning ? pauseMutation.mutate() : startMutation.mutate())}
                  isDisabled={!scenarioId || startMutation.isPending || pauseMutation.isPending}
                >
                  {isRunning ? (
                    <span className={styles.buttonLabel}>
                      <Pause size={16} /> Pause
                    </span>
                  ) : (
                    <span className={styles.buttonLabel}>
                      <Play size={16} /> Start
                    </span>
                  )}
                </Button>
                <Button
                  size="sm"
                  variant="ghost"
                  onPress={() => stepMutation.mutate()}
                  isDisabled={!scenarioId || stepMutation.isPending}
                >
                  <span className={styles.buttonLabel}>
                    <SkipForward size={16} /> Step
                  </span>
                </Button>
              </div>

              <div className={styles.controlsRight}>
                <NumberField
                  value={timeScale}
                  onChange={(v) => {
                    if (typeof v !== 'number') return
                    if (!Number.isFinite(v)) return
                    setTimeScale(v)
                  }}
                  minValue={0.25}
                  maxValue={64}
                  step={0.25}
                >
                  <NumberField.Group>
                    <NumberField.DecrementButton aria-label="Decrease speed">-</NumberField.DecrementButton>
                    <NumberField.Input aria-label="Time scale" />
                    <NumberField.IncrementButton aria-label="Increase speed">+</NumberField.IncrementButton>
                  </NumberField.Group>
                </NumberField>
                <Button
                  size="sm"
                  variant="secondary"
                  onPress={() => speedMutation.mutate(timeScale)}
                  isDisabled={!scenarioId || speedMutation.isPending}
                >
                  Apply ×{timeScale}
                </Button>
              </div>

              {lastEvent ? (
                <div className={styles.subtitle} title={lastEvent.message}>
                  {lastEvent.message}
                </div>
              ) : (
                <div className={styles.subtitleMuted}>No events yet</div>
              )}
            </Card.Content>
          </HudCard>
        </div>

        {entitiesOpen ? (
        <div className={styles.panelLeft}>
          <EntitiesPanel enabled={!!scenarioId} />
        </div>
        ) : null}

        {actionsOpen ? (
        <div className={styles.panelRight}>
          <div style={{ display: 'grid', gap: 12 }}>
            <EventsPanel enabled={!!scenarioId} />
            <SnapshotsPanel enabled={!!scenarioId} scenarioId={scenarioId} />
          </div>
        </div>
        ) : null}

        {timelineOpen ? (
          <div className={styles.timeline}>
            <HudCard>
              <Card.Header>
                <div className={styles.timelineHeader}>
                  <div>
                    <Card.Title>Timeline</Card.Title>
                    <Card.Description>Latest events (as “subtitles” for demo).</Card.Description>
                  </div>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button size="sm" variant="secondary" isIconOnly onPress={() => setTimelineOpen(false)} aria-label="Hide timeline">
                        <X size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>Hide timeline</Tooltip.Content>
                  </Tooltip>
                </div>
              </Card.Header>
              <Card.Content className={styles.timelineContent}>
                {selectedItemId ? (
                  <div style={{ display: 'grid', gap: 6, paddingBottom: 8 }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, alignItems: 'baseline' }}>
                      <strong style={{ fontSize: 12, opacity: 0.9 }}>Item #{selectedItemId} status</strong>
                      <span style={{ fontSize: 12, opacity: 0.65 }}>{itemStatusQuery.isFetching ? 'loading…' : ''}</span>
                    </div>
                    {itemStatusQuery.error instanceof ApiError ? (
                      <div style={{ fontSize: 12, color: 'var(--danger)' }}>{itemStatusQuery.error.message}</div>
                    ) : null}
                    {(itemStatusQuery.data ?? []).slice(-6).map((ev) => (
                      <div key={ev.id} className={styles.timelineRow}>
                        <span className={styles.timelineTs}>{dayjs(ev.tsMs).format('HH:mm:ss')}</span>
                        <span className={styles.timelineMsg}>
                          <strong>{ev.eventType}</strong>
                          {ev.detailJson ? <span style={{ opacity: 0.7 }}> — {ev.detailJson}</span> : null}
                        </span>
                      </div>
                    ))}
                  </div>
                ) : null}

                {latestEvents.length === 0 ? <div className={styles.timelineEmpty}>No events</div> : null}
                {latestEvents.map((e, idx) => (
                  <div key={`${e.tsMs}-${idx}`} className={styles.timelineRow}>
                    <span className={styles.timelineTs}>{dayjs(e.tsMs).format('HH:mm:ss')}</span>
                    <span className={styles.timelineMsg}>{e.message}</span>
                  </div>
                ))}
              </Card.Content>
            </HudCard>
          </div>
        ) : (
          <div className={styles.timelineCollapsed}>
            <Tooltip>
              <Tooltip.Trigger asChild>
                <Button size="sm" variant="secondary" isIconOnly onPress={() => setTimelineOpen(true)} aria-label="Show timeline">
                  <ChevronUp size={16} />
                </Button>
              </Tooltip.Trigger>
              <Tooltip.Content>Show timeline</Tooltip.Content>
            </Tooltip>
          </div>
        )}

        <SqlDrawer open={sqlOpen} onOpenChange={setSqlOpen} />
      </div>
    </div>
  )
}
