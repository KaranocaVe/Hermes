import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Button, Card, Chip, Dropdown, NumberField, Switch, Tooltip } from '@heroui/react'
import {
  ChevronUp,
  Clapperboard,
  Layers3,
  LocateFixed,
  MessageSquareText,
  Pause,
  Play,
  Route,
  SkipForward,
  Terminal,
  Users,
  X,
  Zap,
} from 'lucide-react'
import toast from 'react-hot-toast'
import dayjs from 'dayjs'
import type { VehiclePositionEventDto } from '@/shared/api/types'

import styles from '@/pages/SandboxPage/SandboxPage.module.css'
import { EntitiesPanel } from '@/features/entities/EntitiesPanel'
import { EventsPanel } from '@/features/events/EventsPanel'
import { ReplayDrawer } from '@/features/replay/ReplayDrawer'
import { SnapshotsPanel } from '@/features/snapshots/SnapshotsPanel'
import { useSandboxStore } from '@/features/sandbox/sandboxStore'
import { useSandboxStream } from '@/features/sandbox/useSandboxStream'
import { SqlDrawer } from '@/features/sql/SqlDrawer'
import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { MapViewport } from '@/shared/map/MapViewport'
import { HudCard } from '@/shared/ui/HudCard'
import { connectionStatusLabel } from '@/shared/i18n/labels'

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
  const scenarioStats = useSandboxStore((s) => s.scenarioStats)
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
  const showRoads = useSandboxStore((s) => s.showRoads)
  const setShowRoads = useSandboxStore((s) => s.setShowRoads)

  const [sqlOpen, setSqlOpen] = useState(false)
  const [timeScale, setTimeScale] = useState(32)
  const [entitiesOpen, setEntitiesOpen] = useState(false)
  const [actionsOpen, setActionsOpen] = useState(false)
  const [timelineOpen, setTimelineOpen] = useState(false)
  const [replayOpen, setReplayOpen] = useState(false)
  const [replayOverlay, setReplayOverlay] = useState({
    enabled: false,
    vehicleId: null as number | null,
    positions: null as null | VehiclePositionEventDto[],
    cursorMs: null as number | null,
    follow: true,
  })

  useSandboxStream(replayOverlay.enabled ? null : scenarioId)

  const scenariosQuery = useQuery({
    queryKey: ['scenarios'],
    queryFn: hermesApi.getScenarios,
    enabled: true,
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnReconnect: true,
    refetchInterval: (query) => (query.state.status === 'error' ? 3_000 : false),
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
    enabled: !!scenarioId && connection !== 'connected' && !replayOverlay.enabled,
    refetchInterval: 1_000,
    refetchOnWindowFocus: false,
  })

  const loadScenarioMutation = useMutation({
    mutationFn: (id: number) => hermesApi.loadScenario(id),
    onSuccess: (res) => {
      setScenario(res.scenarioId, res.bbox, res.stats)
      setReplayOverlay({ enabled: false, vehicleId: null, positions: null, cursorMs: null, follow: true })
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
  const apiConnection = scenariosQuery.isFetching ? 'connecting' : scenariosQuery.error ? 'error' : 'connected'
  const lastEvent = useMemo(() => {
    if (latestEvents.length === 0) return null
    for (let i = latestEvents.length - 1; i >= 0; i--) {
      const e = latestEvents[i]
      if (e.kind === 'event') return e
    }
    return latestEvents[latestEvents.length - 1]
  }, [latestEvents])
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
        scenarioId={scenarioId}
        bbox={bbox}
        snapshot={snapshot}
        nodes={nodesQuery.data ?? null}
        mapMode={mapMode}
        showRoads={showRoads}
        replay={replayOverlay.enabled ? replayOverlay : null}
        selectedItemId={selectedItemId}
        selectedVehicleId={selectedVehicleId}
        selectedNodeId={selectedNodeId}
        followSelectedVehicle={followSelectedVehicle}
        onSelectItemId={selectItem}
        onSelectVehicleId={selectVehicle}
        onSelectNodeId={selectNode}
      />

      <div className={`${styles.hudLayer} ${actionsOpen ? '' : styles.hudLayerNoRight}`}>
        <div className={styles.hudTopLeft}>
          <HudCard className={styles.missionCard}>
            <Card.Header>
              <div className={styles.missionHeader}>
                <div>
                  <Card.Title>Hermes 沙盘</Card.Title>
                  <Card.Description>沉浸式 3D HUD（无传统导航栏）。</Card.Description>
                </div>
                <div className={styles.missionHeaderActions}>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant={replayOverlay.enabled ? 'primary' : 'secondary'}
                        isIconOnly
                        onPress={() => setReplayOpen(true)}
                        aria-label="打开回放"
                        data-testid="open-replay"
                      >
                        <Clapperboard size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>回放</Tooltip.Content>
                  </Tooltip>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant="secondary"
                        isIconOnly
                        onPress={() => setSqlOpen(true)}
                        aria-label="打开 SQL 控制台"
                        data-testid="open-sql"
                      >
                        <Terminal size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>SQL 控制台</Tooltip.Content>
                  </Tooltip>
                </div>
              </div>
            </Card.Header>
            <Card.Content className={styles.missionContent}>
              <div className={styles.statusRow}>
                <Chip size="sm" variant="soft" color={connectionChipColor(apiConnection)}>
                  后端 API：{connectionStatusLabel(apiConnection)}
                </Chip>
                <Chip size="sm" variant="soft" color={connectionChipColor(connection)}>
                  实时推送：{connectionStatusLabel(connection)}
                </Chip>
                <Chip
                  size="sm"
                  variant="soft"
                  color={isRunning ? 'success' : 'default'}
                  data-testid="sandbox-run-state"
                  data-state={isRunning ? 'running' : 'paused'}
                >
                  {isRunning ? '运行中' : '暂停'}
                </Chip>
                {replayOverlay.enabled ? (
                  <Chip size="sm" variant="soft" color="warning">
                    回放中
                  </Chip>
                ) : null}
                {scenarioStats ? (
                  <Chip size="sm" variant="soft" color="default">
                    节点:{scenarioStats.nodes} 车辆:{scenarioStats.vehicles} 物品:{scenarioStats.items} 事件:{scenarioStats.eventCards}
                  </Chip>
                ) : null}
                {simTimeMs ? (
                  <Chip size="sm" variant="soft" color="default" data-testid="sim-time">
                    {dayjs(simTimeMs).format('HH:mm:ss')}
                  </Chip>
                ) : null}
              </div>

              <div className={styles.scenarioRow}>
                <Dropdown>
                  <Dropdown.Trigger
                    className={styles.dropdownTrigger}
                    isDisabled={replayOverlay.enabled || scenariosQuery.isFetching || loadScenarioMutation.isPending}
                    aria-label="选择场景"
                    data-testid="scenario-trigger"
                  >
                    {scenarioId
                      ? `场景：${scenarioName}`
                      : scenariosQuery.isFetching
                        ? '加载场景中…'
                        : scenariosQuery.error
                          ? '后端未连接'
                          : '选择场景'}
                  </Dropdown.Trigger>
                  <Dropdown.Popover placement="bottom start">
                    <Dropdown.Menu aria-label="选择场景"
                      onAction={(key) => {
                        if (key === 'retry') {
                          void scenariosQuery.refetch()
                          return
                        }
                        const id = Number(key)
                        if (!Number.isFinite(id)) return
                        loadScenarioMutation.mutate(id)
                      }}
                    >
                      {scenariosQuery.isFetching ? (
                        <Dropdown.Item key="loading" id="loading" textValue="加载中" isDisabled>
                          加载中…
                        </Dropdown.Item>
                      ) : scenariosQuery.error ? (
                        <>
                          <Dropdown.Item key="error" id="error" textValue="后端不可用" isDisabled>
                            后端不可用：请先启动 Hermes.Server（默认：http://localhost:5289），或设置 HERMES_BACKEND_URL。
                          </Dropdown.Item>
                          <Dropdown.Item key="retry" id="retry" textValue="重试">
                            重试
                          </Dropdown.Item>
                        </>
                      ) : (scenariosQuery.data ?? []).length === 0 ? (
                        <Dropdown.Item key="empty" id="empty" textValue="暂无场景" isDisabled>
                          暂无可用场景
                        </Dropdown.Item>
                      ) : (
                        (scenariosQuery.data ?? []).map((s) => (
                          <Dropdown.Item key={String(s.id)} id={String(s.id)} textValue={s.name}>
                            <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                              <strong style={{ fontSize: 13 }}>{s.name}</strong>
                              <span style={{ opacity: 0.7, fontSize: 12 }}>{s.description}</span>
                            </div>
                          </Dropdown.Item>
                        ))
                      )}
                    </Dropdown.Menu>
                  </Dropdown.Popover>
                </Dropdown>

                <Switch isSelected={mapMode === '3d'} onChange={(v) => setMapMode(v ? '3d' : '2d')} aria-label="切换 3D 视角">
                  <span className={styles.switchLabel}>
                    <Layers3 size={14} /> 3D 视角
                  </span>
                </Switch>
              </div>

              <div className={styles.togglesRow}>
                <Switch
                  isSelected={followSelectedVehicle}
                  onChange={(v) => setFollowSelectedVehicle(v)}
                  aria-label="切换跟随车辆"
                  isDisabled={!selectedVehicleId}
                >
                  <span className={styles.switchLabel}>
                    <LocateFixed size={14} /> 跟随
                  </span>
                </Switch>

                <Switch isSelected={showRoads} onChange={(v) => setShowRoads(v)} aria-label="切换路网显示">
                  <span className={styles.switchLabel}>
                    <Route size={14} /> 路网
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
                        aria-label="切换实体面板"
                        data-testid="toggle-entities"
                      >
                        <Users size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>{entitiesOpen ? '隐藏实体面板' : '显示实体面板'}</Tooltip.Content>
                  </Tooltip>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant={actionsOpen ? 'primary' : 'secondary'}
                        isIconOnly
                        onPress={() => setActionsOpen((v) => !v)}
                        aria-label="切换事件/快照面板"
                        data-testid="toggle-actions"
                      >
                        <Zap size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>{actionsOpen ? '隐藏事件/快照' : '显示事件/快照'}</Tooltip.Content>
                  </Tooltip>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button
                        size="sm"
                        variant={timelineOpen ? 'primary' : 'secondary'}
                        isIconOnly
                        onPress={() => setTimelineOpen((v) => !v)}
                        aria-label="切换时间线"
                        data-testid="toggle-timeline"
                      >
                        <MessageSquareText size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>{timelineOpen ? '隐藏时间线' : '显示时间线'}</Tooltip.Content>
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
                  isDisabled={replayOverlay.enabled || !scenarioId || startMutation.isPending || pauseMutation.isPending}
                  data-testid="btn-start-pause"
                >
                  {isRunning ? (
                    <span className={styles.buttonLabel}>
                      <Pause size={16} /> 暂停
                    </span>
                  ) : (
                    <span className={styles.buttonLabel}>
                      <Play size={16} /> 开始
                    </span>
                  )}
                </Button>
                <Button
                  size="sm"
                  variant="ghost"
                  onPress={() => stepMutation.mutate()}
                  isDisabled={replayOverlay.enabled || !scenarioId || stepMutation.isPending}
                  data-testid="btn-step"
                >
                  <span className={styles.buttonLabel}>
                    <SkipForward size={16} /> 单步
                  </span>
                </Button>

                {replayOverlay.enabled ? (
                  <Button
                    size="sm"
                    variant="danger-soft"
                    onPress={() => setReplayOverlay({ enabled: false, vehicleId: null, positions: null, cursorMs: null, follow: true })}
                    data-testid="btn-exit-replay"
                  >
                    退出回放
                  </Button>
                ) : null}
              </div>

              <div className={styles.controlsRight}>
                <NumberField
                  aria-label="时间倍速"
                  value={timeScale}
                  isDisabled={replayOverlay.enabled}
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
                    <NumberField.DecrementButton aria-label="降低倍速">-</NumberField.DecrementButton>
                    <NumberField.Input aria-label="时间倍速" />
                    <NumberField.IncrementButton aria-label="提高倍速">+</NumberField.IncrementButton>
                  </NumberField.Group>
                </NumberField>
                <Button
                  size="sm"
                  variant="secondary"
                  onPress={() => speedMutation.mutate(timeScale)}
                  isDisabled={replayOverlay.enabled || !scenarioId || speedMutation.isPending}
                  data-testid="btn-apply-speed"
                >
                  应用 ×{timeScale}
                </Button>
              </div>

              {lastEvent ? (
                <div className={styles.subtitle} title={lastEvent.message} data-testid="last-event">
                  {lastEvent.message}
                </div>
              ) : (
                <div className={styles.subtitleMuted} data-testid="last-event">
                  暂无事件
                </div>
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
                    <Card.Title>时间线</Card.Title>
                    <Card.Description>最新事件（演示字幕）。</Card.Description>
                  </div>
                  <Tooltip>
                    <Tooltip.Trigger asChild>
                      <Button size="sm" variant="secondary" isIconOnly onPress={() => setTimelineOpen(false)} aria-label="隐藏时间线">
                        <X size={16} />
                      </Button>
                    </Tooltip.Trigger>
                    <Tooltip.Content>隐藏时间线</Tooltip.Content>
                  </Tooltip>
                </div>
              </Card.Header>
              <Card.Content className={styles.timelineContent}>
                {selectedItemId ? (
                  <div style={{ display: 'grid', gap: 6, paddingBottom: 8 }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, alignItems: 'baseline' }}>
                      <strong style={{ fontSize: 12, opacity: 0.9 }}>物品 #{selectedItemId} 状态</strong>
                      <span style={{ fontSize: 12, opacity: 0.65 }}>{itemStatusQuery.isFetching ? '加载中…' : ''}</span>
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

                {latestEvents.length === 0 ? <div className={styles.timelineEmpty}>暂无事件</div> : null}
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
                <Button size="sm" variant="secondary" isIconOnly onPress={() => setTimelineOpen(true)} aria-label="显示时间线">
                  <ChevronUp size={16} />
                </Button>
              </Tooltip.Trigger>
              <Tooltip.Content>显示时间线</Tooltip.Content>
            </Tooltip>
          </div>
        )}

        <ReplayDrawer
          open={replayOpen}
          onOpenChange={setReplayOpen}
          scenarioId={scenarioId}
          simTimeMs={simTimeMs}
          onSnapshotUpdate={(s) => {
            setSnapshot(s)
            setTimeScale(s.timeScale)
          }}
          overlay={replayOverlay}
          onOverlayChange={setReplayOverlay}
        />

        <SqlDrawer open={sqlOpen} onOpenChange={setSqlOpen} />
      </div>
    </div>
  )
}
