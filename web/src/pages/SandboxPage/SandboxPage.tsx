/** 沙盘页：全屏地图为主舞台，操作以浮层/Drawer/面板呈现。 */
import {useEffect, useMemo, useRef, useState} from 'react'
import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query'
import {Button, Card, Chip, Dropdown, Switch, Tabs, Tooltip} from '@heroui/react'
import {useNavigate} from 'react-router-dom'
import {
    BoxSelect,
    ChevronUp,
    Clapperboard,
    Clock,
    Database,
    Keyboard,
    Layers3,
    LocateFixed,
    MapPin,
    Maximize2,
    MessageSquareText,
    Minimize2,
    Moon,
    Navigation2,
    Package,
    Pause,
    Play,
    Route,
    Server,
    SkipForward,
    Sun,
    Truck,
    Users,
    Wifi,
    X,
    Zap,
} from 'lucide-react'
import toast from 'react-hot-toast'
import dayjs from 'dayjs'
import type {Bbox, LngLat, VehiclePositionEventDto} from '@/shared/api/types'

import styles from '@/pages/SandboxPage/SandboxPage.module.css'
import {EntitiesPanel} from '@/features/entities/EntitiesPanel'
import {DemoPanel} from '@/features/demo/DemoPanel'
import {EventsPanel} from '@/features/events/EventsPanel'
import {ReplayDrawer} from '@/features/replay/ReplayDrawer'
import {ScenarioPicker} from '@/features/scenarios/ScenarioPicker'
import {SnapshotsPanel} from '@/features/snapshots/SnapshotsPanel'
import {useSandboxStore} from '@/features/sandbox/sandboxStore'
import {useSandboxStream} from '@/features/sandbox/useSandboxStream'
import {SqlDrawer} from '@/features/sql/SqlDrawer'
import {hermesApi} from '@/shared/api/hermesApi'
import {ApiError} from '@/shared/api/http'
import {MapViewport} from '@/shared/map/MapViewport'
import {HudCard} from '@/shared/ui/HudCard'
import {connectionStatusLabel} from '@/shared/i18n/labels'
import {useTheme} from '@/shared/theme/useTheme'

function connectionSummaryColor(apiConnection: string, streamConnection: string) {
    if (apiConnection === 'error' || streamConnection === 'error') return 'danger'
    if (apiConnection === 'connecting' || streamConnection === 'connecting') return 'warning'
    if (apiConnection === 'connected' && streamConnection === 'connected') return 'success'
    return 'default'
}

function connectionPillClass(status: string) {
    if (status === 'connected') return styles.metricPillSuccess
    if (status === 'connecting') return styles.metricPillWarning
    if (status === 'error') return styles.metricPillDanger
    return ''
}

type AdHocRouteOverlay = {
    start: LngLat | null
    end: LngLat | null
    polyline: LngLat[] | null
    planType: string | null
}

export function SandboxPage() {
    const queryClient = useQueryClient()
    const navigate = useNavigate()
    const {theme, toggleTheme} = useTheme()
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
    const focusMode = useSandboxStore((s) => s.focusMode)
    const setFocusMode = useSandboxStore((s) => s.setFocusMode)
    const driverView = useSandboxStore((s) => s.driverView)
    const setDriverView = useSandboxStore((s) => s.setDriverView)

    const [sqlOpen, setSqlOpen] = useState(false)
    const [entitiesOpen, setEntitiesOpen] = useState(false)
    const [actionsOpen, setActionsOpen] = useState(false)
    const [timelineOpen, setTimelineOpen] = useState(false)
    const [replayOpen, setReplayOpen] = useState(false)
    const [scenarioPickerOpen, setScenarioPickerOpen] = useState(false)
    const [boxSelectOpen, setBoxSelectOpen] = useState(false)
    const [routePickOpen, setRoutePickOpen] = useState(false)
    const [adHocRoute, setAdHocRoute] = useState<AdHocRouteOverlay>({
        start: null,
        end: null,
        polyline: null,
        planType: null
    })
    const [replayOverlay, setReplayOverlay] = useState({
        enabled: false,
        vehicleId: null as number | null,
        positions: null as null | VehiclePositionEventDto[],
        cursorMs: null as number | null,
        follow: true,
    })

    const shortcutHint =
        '空格：开始/暂停 · ⌘/Ctrl+K：场景 · ⌘/Ctrl+L：SQL · ⌘/Ctrl+R：回放 · ⌘/Ctrl+E：实体 · ⌘/Ctrl+A：操作 · ⌘/Ctrl+T：时间线 · ⌘/Ctrl+M：专注 · Esc：关闭面板'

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

    const kpisQuery = useQuery({
        queryKey: ['kpis', scenarioId],
        queryFn: hermesApi.getKpis,
        enabled: !!scenarioId && !replayOverlay.enabled,
        retry: false,
        staleTime: 500,
        refetchOnWindowFocus: false,
        refetchInterval: (q) => (q.state.data?.running ? 1_000 : 2_500),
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
            setScenarioPickerOpen(false)
            setScenario(res.scenarioId, res.bbox, res.stats)
            setReplayOverlay({enabled: false, vehicleId: null, positions: null, cursorMs: null, follow: true})
            queryClient.invalidateQueries({queryKey: ['db-tables']})
            toast.success(res.message)
        },
        onError: (e) => {
            setScenarioPickerOpen(false)
            const message = e instanceof ApiError ? e.message : String(e)
            toast.error(message)
        },
    })

    const startMutation = useMutation({
        mutationFn: hermesApi.startSandbox,
        onSuccess: (s) => {
            setSnapshot(s)
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const pauseMutation = useMutation({
        mutationFn: hermesApi.pauseSandbox,
        onSuccess: (s) => {
            setSnapshot(s)
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const stepMutation = useMutation({
        mutationFn: hermesApi.stepSandbox,
        onSuccess: (s) => {
            setSnapshot(s)
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const speedMutation = useMutation({
        mutationFn: (ts: number) => hermesApi.setSpeed(ts),
        onSuccess: (s) => {
            setSnapshot(s)
            toast.success(`已设置倍速 ×${s.timeScale}`)
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const createBoxRoadClosureMutation = useMutation({
        mutationFn: (selectedBbox: Bbox) => hermesApi.createBoxRoadClosure(selectedBbox, null),
        onSuccess: (res) => {
            toast.success(`已创建封路：影响=${res.affectedItemIds.length}，重算=${res.reroutedItemIds.length}`)
            queryClient.invalidateQueries({queryKey: ['network-events', scenarioId]})
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const adHocRouteMutation = useMutation({
        mutationFn: ({start, end}: { start: LngLat; end: LngLat }) => hermesApi.adHocRoute(start, end, null),
        onSuccess: (res, vars) => {
            const snappedStart = res.polyline?.[0] ?? vars.start
            const snappedEnd = res.polyline?.[res.polyline.length - 1] ?? vars.end
            setAdHocRoute({start: snappedStart, end: snappedEnd, polyline: res.polyline, planType: res.planType})
            toast.success(`已计算路线（${res.polyline.length} 点）`)
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const latestEvents = useMemo(() => snapshot?.latestEvents ?? [], [snapshot])
    const isRunning = snapshot?.running ?? false
    const simTimeMs = snapshot?.simTimeMs ?? null
    const simTimeScale = snapshot?.timeScale ?? 32
    const apiConnection = scenariosQuery.isFetching ? 'connecting' : scenariosQuery.error ? 'error' : 'connected'
    const scenarioPickerError = scenariosQuery.error
        ? '后端不可用：请先启动 Hermes.Server（默认：http://localhost:5289），或设置 HERMES_BACKEND_URL。'
        : null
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

    const scenarioIdRef = useRef<number | null>(scenarioId)
    const selectedItemIdRef = useRef<number | null>(selectedItemId)
    const selectedVehicleIdRef = useRef<number | null>(selectedVehicleId)
    const selectedNodeIdRef = useRef<number | null>(selectedNodeId)
    const isRunningRef = useRef(isRunning)
    const replayEnabledRef = useRef(replayOverlay.enabled)
    const focusModeRef = useRef(focusMode)
    const sqlOpenRef = useRef(sqlOpen)
    const replayOpenRef = useRef(replayOpen)
    const scenarioPickerOpenRef = useRef(scenarioPickerOpen)
    const entitiesOpenRef = useRef(entitiesOpen)
    const actionsOpenRef = useRef(actionsOpen)
    const timelineOpenRef = useRef(timelineOpen)
    const boxSelectOpenRef = useRef(boxSelectOpen)
    const routePickOpenRef = useRef(routePickOpen)
    const driverViewRef = useRef(driverView)
    const adHocRouteRef = useRef(adHocRoute)
    const startPendingRef = useRef(startMutation.isPending)
    const pausePendingRef = useRef(pauseMutation.isPending)
    const startMutateRef = useRef(startMutation.mutate)
    const pauseMutateRef = useRef(pauseMutation.mutate)
    const setFocusModeRef = useRef(setFocusMode)
    const selectItemRef = useRef(selectItem)

    useEffect(() => {
        scenarioIdRef.current = scenarioId
    }, [scenarioId])

    useEffect(() => {
        setAdHocRoute({start: null, end: null, polyline: null, planType: null})
        routePickOpenRef.current = false
        setRoutePickOpen(false)
    }, [scenarioId])

    useEffect(() => {
        selectedItemIdRef.current = selectedItemId
    }, [selectedItemId])

    useEffect(() => {
        selectedVehicleIdRef.current = selectedVehicleId
    }, [selectedVehicleId])

    useEffect(() => {
        selectedNodeIdRef.current = selectedNodeId
    }, [selectedNodeId])

    useEffect(() => {
        isRunningRef.current = isRunning
    }, [isRunning])

    useEffect(() => {
        replayEnabledRef.current = replayOverlay.enabled
    }, [replayOverlay.enabled])

    useEffect(() => {
        focusModeRef.current = focusMode
    }, [focusMode])

    useEffect(() => {
        sqlOpenRef.current = sqlOpen
    }, [sqlOpen])

    useEffect(() => {
        replayOpenRef.current = replayOpen
    }, [replayOpen])

    useEffect(() => {
        scenarioPickerOpenRef.current = scenarioPickerOpen
    }, [scenarioPickerOpen])

    useEffect(() => {
        entitiesOpenRef.current = entitiesOpen
    }, [entitiesOpen])

    useEffect(() => {
        actionsOpenRef.current = actionsOpen
    }, [actionsOpen])

    useEffect(() => {
        timelineOpenRef.current = timelineOpen
    }, [timelineOpen])

    useEffect(() => {
        boxSelectOpenRef.current = boxSelectOpen
    }, [boxSelectOpen])

    useEffect(() => {
        routePickOpenRef.current = routePickOpen
    }, [routePickOpen])

    useEffect(() => {
        driverViewRef.current = driverView
    }, [driverView])

    useEffect(() => {
        adHocRouteRef.current = adHocRoute
    }, [adHocRoute])

    useEffect(() => {
        startPendingRef.current = startMutation.isPending
    }, [startMutation.isPending])

    useEffect(() => {
        pausePendingRef.current = pauseMutation.isPending
    }, [pauseMutation.isPending])

    useEffect(() => {
        startMutateRef.current = startMutation.mutate
    }, [startMutation.mutate])

    useEffect(() => {
        pauseMutateRef.current = pauseMutation.mutate
    }, [pauseMutation.mutate])

    useEffect(() => {
        setFocusModeRef.current = setFocusMode
    }, [setFocusMode])

    useEffect(() => {
        selectItemRef.current = selectItem
    }, [selectItem])

    useEffect(() => {
        if (!focusMode) return
        setEntitiesOpen(false)
        setActionsOpen(false)
        setTimelineOpen(false)
    }, [focusMode])

    useEffect(() => {
        const isEditableTarget = (target: EventTarget | null) => {
            const el = target as HTMLElement | null
            if (!el) return false
            const tag = el.tagName?.toLowerCase()
            if (tag === 'input' || tag === 'textarea' || tag === 'select') return true
            if (el.isContentEditable) return true
            return false
        }

        const onKeyDown = (e: KeyboardEvent) => {
            if (e.defaultPrevented) return
            if (e.key !== 'Escape' && isEditableTarget(e.target)) return

            const mod = e.metaKey || e.ctrlKey
            const key = e.key.toLowerCase()

            if (e.key === 'Escape') {
                if (scenarioPickerOpenRef.current) {
                    e.preventDefault()
                    scenarioPickerOpenRef.current = false
                    setScenarioPickerOpen(false)
                    return
                }
                if (sqlOpenRef.current) {
                    e.preventDefault()
                    sqlOpenRef.current = false
                    setSqlOpen(false)
                    return
                }
                if (replayOpenRef.current) {
                    e.preventDefault()
                    replayOpenRef.current = false
                    setReplayOpen(false)
                    return
                }
                if (timelineOpenRef.current) {
                    e.preventDefault()
                    timelineOpenRef.current = false
                    setTimelineOpen(false)
                    return
                }
                if (actionsOpenRef.current) {
                    e.preventDefault()
                    actionsOpenRef.current = false
                    setActionsOpen(false)
                    return
                }
                if (entitiesOpenRef.current) {
                    e.preventDefault()
                    entitiesOpenRef.current = false
                    setEntitiesOpen(false)
                    return
                }
                if (routePickOpenRef.current) {
                    e.preventDefault()
                    routePickOpenRef.current = false
                    setRoutePickOpen(false)
                    if (!adHocRouteRef.current.polyline) {
                        setAdHocRoute({start: null, end: null, polyline: null, planType: null})
                    }
                    return
                }
                if (boxSelectOpenRef.current) {
                    e.preventDefault()
                    boxSelectOpenRef.current = false
                    setBoxSelectOpen(false)
                    return
                }
                if (driverViewRef.current) {
                    e.preventDefault()
                    driverViewRef.current = false
                    setDriverView(false)
                    toast.success('已退出驾驶视角')
                    return
                }
                if (selectedItemIdRef.current || selectedVehicleIdRef.current || selectedNodeIdRef.current) {
                    e.preventDefault()
                    selectItemRef.current(null)
                    return
                }
            }

            if (mod) {
                if (key === 'k') {
                    e.preventDefault()
                    scenarioPickerOpenRef.current = true
                    setScenarioPickerOpen(true)
                    return
                }
                if (key === 'l') {
                    e.preventDefault()
                    sqlOpenRef.current = true
                    setSqlOpen(true)
                    return
                }
                if (key === 'r') {
                    e.preventDefault()
                    replayOpenRef.current = true
                    setReplayOpen(true)
                    return
                }
                if (key === 'e') {
                    e.preventDefault()
                    const next = !entitiesOpenRef.current
                    entitiesOpenRef.current = next
                    setEntitiesOpen(next)
                    return
                }
                if (key === 'a') {
                    e.preventDefault()
                    const next = !actionsOpenRef.current
                    actionsOpenRef.current = next
                    setActionsOpen(next)
                    return
                }
                if (key === 't') {
                    e.preventDefault()
                    const next = !timelineOpenRef.current
                    timelineOpenRef.current = next
                    setTimelineOpen(next)
                    return
                }
                if (key === 'm') {
                    e.preventDefault()
                    const next = !focusModeRef.current
                    focusModeRef.current = next
                    setFocusModeRef.current(next)
                    return
                }
            }

            if (e.code === 'Space') {
                e.preventDefault()
                if (replayEnabledRef.current) return
                if (!scenarioIdRef.current) return
                if (pausePendingRef.current) return
                if (isRunningRef.current) {
                    pauseMutateRef.current()
                    return
                }
                if (startPendingRef.current) return
                startMutateRef.current()
            }
        }

        window.addEventListener('keydown', onKeyDown, true)
        return () => window.removeEventListener('keydown', onKeyDown, true)
    }, [])

    useEffect(() => {
        if (!snapshotFallbackQuery.data) return
        setSnapshot(snapshotFallbackQuery.data)
    }, [setSnapshot, snapshotFallbackQuery.data])

    const denseHud = entitiesOpen && actionsOpen

    const onSelectItemIdFromMap = (itemId: number | null) => {
        selectItem(itemId)
        if (itemId === null) return
        if (focusModeRef.current) return
        setEntitiesOpen(true)
    }

    const onSelectVehicleIdFromMap = (vehicleId: number | null) => {
        selectVehicle(vehicleId)
        if (vehicleId === null) return
        if (focusModeRef.current) return
        setEntitiesOpen(true)
    }

    const onSelectNodeIdFromMap = (nodeId: number | null) => {
        selectNode(nodeId)
        if (nodeId === null) return
        if (focusModeRef.current) return
        setEntitiesOpen(true)
    }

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
                driverViewEnabled={driverView}
                onSelectItemId={onSelectItemIdFromMap}
                onSelectVehicleId={onSelectVehicleIdFromMap}
                onSelectNodeId={onSelectNodeIdFromMap}
                boxSelectEnabled={boxSelectOpen}
                onBoxSelectBbox={(selectedBbox) => {
                    setBoxSelectOpen(false)
                    if (!scenarioId) {
                        toast.error('请先载入剧本。')
                        return
                    }
                    if (replayOverlay.enabled) {
                        toast.error('回放模式下不可封路。')
                        return
                    }
                    if (createBoxRoadClosureMutation.isPending) return
                    createBoxRoadClosureMutation.mutate(selectedBbox)
                }}
                routePickEnabled={routePickOpen}
                adHocRoute={adHocRoute}
                onRoutePickLngLat={(lngLat) => {
                    if (!scenarioId) {
                        toast.error('请先载入剧本。')
                        return
                    }
                    if (replayOverlay.enabled) {
                        toast.error('回放模式下不可算路。')
                        return
                    }
                    if (adHocRouteMutation.isPending) return

                    const current = adHocRouteRef.current
                    if (!current.start || current.end) {
                        setAdHocRoute({start: lngLat, end: null, polyline: null, planType: null})
                        toast.success('已设置起点，继续点击设置终点。')
                        return
                    }

                    const start = current.start
                    const end = lngLat
                    setAdHocRoute({start, end, polyline: null, planType: null})
                    routePickOpenRef.current = false
                    setRoutePickOpen(false)
                    adHocRouteMutation.mutate({start, end})
                }}
            />

            <div
                className={`${styles.hudLayer} ${actionsOpen ? '' : styles.hudLayerNoRight} ${denseHud ? styles.hudLayerDense : ''}`}>
                <div className={styles.hudTopLeft}>
                    <HudCard className={styles.missionCard} data-testid="hud-mission">
                        <Card.Header>
                            <div className={styles.missionHeader}>
                                <div className={styles.missionHeaderText}>
                                    <Card.Title>
                                        <span className={styles.missionTitle}>Hermes 沙盘</span>
                                    </Card.Title>
                                    <Card.Description>
                                        <span
                                            className={styles.missionDesc}>载入剧本后，可开始仿真、注入事件、创建/恢复快照。</span>
                                    </Card.Description>
                                </div>
                                <div className={styles.missionHeaderActions}>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant={entitiesOpen ? 'primary' : 'secondary'}
                                                isIconOnly
                                                onPress={() => {
                                                    const next = !entitiesOpen
                                                    setEntitiesOpen(next)
                                                }}
                                                aria-label="切换实体面板"
                                                data-testid="toggle-entities"
                                            >
                                                <Users size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{entitiesOpen ? '隐藏实体面板（Ctrl+E）' : '显示实体面板（Ctrl+E）'}</Tooltip.Content>
                                    </Tooltip>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant={actionsOpen ? 'primary' : 'secondary'}
                                                isIconOnly
                                                onPress={() => {
                                                    const next = !actionsOpen
                                                    setActionsOpen(next)
                                                }}
                                                aria-label="切换事件/快照面板"
                                                data-testid="toggle-actions"
                                            >
                                                <Zap size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{actionsOpen ? '隐藏事件/快照（Ctrl+A）' : '显示事件/快照（Ctrl+A）'}</Tooltip.Content>
                                    </Tooltip>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant={routePickOpen ? 'primary' : 'secondary'}
                                                isIconOnly
                                                onPress={() => {
                                                    if (!scenarioId) {
                                                        toast.error('请先载入剧本。')
                                                        return
                                                    }
                                                    if (replayOverlay.enabled) {
                                                        toast.error('回放模式下不可算路。')
                                                        return
                                                    }

                                                    const next = !routePickOpen
                                                    if (next) {
                                                        boxSelectOpenRef.current = false
                                                        setBoxSelectOpen(false)
                                                    } else if (!adHocRouteRef.current.polyline) {
                                                        setAdHocRoute({
                                                            start: null,
                                                            end: null,
                                                            polyline: null,
                                                            planType: null
                                                        })
                                                    }
                                                    setRoutePickOpen(next)
                                                }}
                                                aria-label={routePickOpen ? '退出选点算路' : '选点算路'}
                                                aria-pressed={routePickOpen}
                                                data-testid="toggle-ad-hoc-route"
                                                isDisabled={adHocRouteMutation.isPending}
                                            >
                                                <Route size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{routePickOpen ? '退出选点算路（Esc）' : '选点算路（点起点→点终点）'}</Tooltip.Content>
                                    </Tooltip>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant={boxSelectOpen ? 'primary' : 'secondary'}
                                                isIconOnly
                                                onPress={() => {
                                                    if (!scenarioId) {
                                                        toast.error('请先载入剧本。')
                                                        return
                                                    }
                                                    if (replayOverlay.enabled) {
                                                        toast.error('回放模式下不可封路。')
                                                        return
                                                    }
                                                    const next = !boxSelectOpen
                                                    if (next) {
                                                        routePickOpenRef.current = false
                                                        setRoutePickOpen(false)
                                                        if (!adHocRouteRef.current.polyline) {
                                                            setAdHocRoute({
                                                                start: null,
                                                                end: null,
                                                                polyline: null,
                                                                planType: null
                                                            })
                                                        }
                                                    }
                                                    setBoxSelectOpen(next)
                                                }}
                                                aria-label={boxSelectOpen ? '退出框选封路' : '框选封路'}
                                                aria-pressed={boxSelectOpen}
                                                data-testid="toggle-box-closure"
                                                isDisabled={createBoxRoadClosureMutation.isPending}
                                            >
                                                <BoxSelect size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{boxSelectOpen ? '退出框选封路（Esc）' : '框选封路（拖拽地图）'}</Tooltip.Content>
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
                                                <MessageSquareText size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{timelineOpen ? '隐藏时间线（Ctrl+T）' : '显示时间线（Ctrl+T）'}</Tooltip.Content>
                                    </Tooltip>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button size="sm" variant="secondary" isIconOnly aria-label="快捷键">
                                                <Keyboard size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{shortcutHint}</Tooltip.Content>
                                    </Tooltip>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant={focusMode ? 'primary' : 'secondary'}
                                                isIconOnly
                                                onPress={() => setFocusMode(!focusMode)}
                                                aria-label={focusMode ? '退出专注模式' : '进入专注模式'}
                                                data-testid="toggle-focus"
                                            >
                                                {focusMode ? <Minimize2 size={16}/> : <Maximize2 size={16}/>}
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{focusMode ? '退出专注' : '专注地图'}</Tooltip.Content>
                                    </Tooltip>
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
                                                <Clapperboard size={16}/>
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
                                                onPress={() => navigate('/db')}
                                                aria-label="打开数据库管理"
                                                data-testid="open-db-admin"
                                            >
                                                <Database size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>数据库</Tooltip.Content>
                                    </Tooltip>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant="secondary"
                                                isIconOnly
                                                onPress={toggleTheme}
                                                aria-label="切换主题"
                                                data-testid="toggle-theme"
                                            >
                                                {theme === 'dark' ? <Moon size={16}/> : <Sun size={16}/>}
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{theme === 'dark' ? '夜间模式（点击切换日间）' : '日间模式（点击切换夜间）'}</Tooltip.Content>
                                    </Tooltip>
                                </div>
                            </div>
                        </Card.Header>
                        <Card.Content className={styles.missionContent}>
                            {!focusMode ? (
                                <div className={styles.scenarioRow}>
                                    <button
                                        type="button"
                                        className={`${styles.dropdownTrigger} ${styles.scenarioTrigger}`}
                                        disabled={replayOverlay.enabled || scenariosQuery.isFetching || loadScenarioMutation.isPending}
                                        aria-label="选择场景"
                                        data-testid="scenario-trigger"
                                        onClick={() => setScenarioPickerOpen(true)}
                                    >
                                        {scenarioId
                                            ? `场景：${scenarioName}`
                                            : scenariosQuery.isFetching
                                                ? '加载场景中…'
                                                : scenariosQuery.error
                                                    ? '后端未连接'
                                                    : '选择场景'}
                                    </button>
                                </div>
                            ) : null}

                            {!focusMode ? (
                                <div className={styles.togglesRow}>
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                      <span style={{display: 'inline-flex'}}>
                        <Switch isSelected={mapMode === '3d'} onChange={(v) => setMapMode(v ? '3d' : '2d')}
                                aria-label="切换 3D 视角">
                          <span className={styles.switchLabel}>
                            <Layers3 size={14}/>
                          </span>
                        </Switch>
                      </span>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>3D 视角</Tooltip.Content>
                                    </Tooltip>

                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                      <span style={{display: 'inline-flex'}}>
                        <Switch
                            isSelected={followSelectedVehicle}
                            onChange={(v) => setFollowSelectedVehicle(v)}
                            aria-label="切换跟随车辆"
                            isDisabled={!selectedVehicleId}
                        >
                          <span className={styles.switchLabel}>
                            <LocateFixed size={14}/>
                          </span>
                        </Switch>
                      </span>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{selectedVehicleId ? '跟随选中车辆（地图会自动保持居中）' : '提示：先选中一辆车再启用“跟随”'}</Tooltip.Content>
                                    </Tooltip>

                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                      <span style={{display: 'inline-flex'}}>
                        <Switch
                            isSelected={driverView}
                            onChange={(v) => {
                                if (v) {
                                    if (!selectedVehicleId) {
                                        toast.error('提示：先在地图上选中一辆车。')
                                        return
                                    }
                                    if (replayOverlay.enabled) {
                                        toast.error('回放模式下不可进入驾驶视角。')
                                        return
                                    }
                                    if (routePickOpenRef.current) {
                                        routePickOpenRef.current = false
                                        setRoutePickOpen(false)
                                        if (!adHocRouteRef.current.polyline) {
                                            setAdHocRoute({start: null, end: null, polyline: null, planType: null})
                                        }
                                    }
                                    if (boxSelectOpenRef.current) {
                                        boxSelectOpenRef.current = false
                                        setBoxSelectOpen(false)
                                    }
                                    setFollowSelectedVehicle(false)
                                    setMapMode('3d')
                                    setDriverView(true)
                                    toast.success('驾驶视角已开启（Esc 退出）')
                                    return
                                }

                                setDriverView(false)
                            }}
                            aria-label="切换驾驶视角"
                            isDisabled={!selectedVehicleId}
                            data-testid="toggle-driver-view"
                        >
                          <span className={styles.switchLabel}>
                            <Navigation2 size={14}/>
                          </span>
                        </Switch>
                      </span>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>驾驶视角（第一人称跟随选中车辆）</Tooltip.Content>
                                    </Tooltip>

                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                      <span style={{display: 'inline-flex'}}>
                        <Switch isSelected={showRoads} onChange={(v) => setShowRoads(v)} aria-label="切换路网显示">
                          <span className={styles.switchLabel}>
                            <Route size={14}/>
                          </span>
                        </Switch>
                      </span>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>自建路网</Tooltip.Content>
                                    </Tooltip>
                                </div>
                            ) : null}
                        </Card.Content>
                    </HudCard>
                </div>

                {!focusMode ? (
                    <div className={styles.hudTopCenter} data-testid="hud-status">
                        <HudCard className={styles.statusCard}>
                            <Card.Content className={styles.statusCardContent}>
                                <div className={styles.statusRow} data-testid="status-row">
                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <div
                                                className={`${styles.metricPill} ${connectionPillClass(apiConnection)}`}
                                                aria-label="API 连接状态">
                                                <Server size={14}/>
                                                <span className={styles.metricPillStrong}>API</span>
                                            </div>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>API：{connectionStatusLabel(apiConnection)}</Tooltip.Content>
                                    </Tooltip>

                                    <Tooltip>
                                        <Tooltip.Trigger asChild>
                                            <div className={`${styles.metricPill} ${connectionPillClass(connection)}`}
                                                 aria-label="推送连接状态">
                                                <Wifi size={14}/>
                                                <span className={styles.metricPillStrong}>推送</span>
                                            </div>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>推送：{connectionStatusLabel(connection)}</Tooltip.Content>
                                    </Tooltip>

                                    <div
                                        className={`${styles.metricPill} ${isRunning ? styles.metricPillSuccess : ''}`}
                                        data-testid="sandbox-run-state"
                                        data-state={isRunning ? 'running' : 'paused'}
                                        aria-label="仿真运行状态"
                                    >
                                        {isRunning ? <Play size={14}/> : <Pause size={14}/>}
                                        <span className={styles.metricPillStrong}>{isRunning ? '运行' : '暂停'}</span>
                                    </div>

                                    {replayOverlay.enabled ? (
                                        <div className={`${styles.metricPill} ${styles.metricPillWarning}`}
                                             aria-label="回放模式">
                                            <Clapperboard size={14}/>
                                            <span className={styles.metricPillStrong}>回放中</span>
                                        </div>
                                    ) : null}

                                    {simTimeMs ? (
                                        <div className={styles.metricPill} data-testid="sim-time" aria-label="仿真时间">
                                            <Clock size={14}/>
                                            <span
                                                className={styles.metricPillStrong}>{dayjs(simTimeMs).format('HH:mm:ss')}</span>
                                        </div>
                                    ) : null}

                                    {apiConnection === 'connected' && connection === 'connected' ? null : (
                                        <Chip size="sm" variant="soft"
                                              color={connectionSummaryColor(apiConnection, connection)}
                                              className={styles.hudChip}>
                                            {apiConnection === 'error' || connection === 'error'
                                                ? '连接异常'
                                                : apiConnection === 'connecting' || connection === 'connecting'
                                                    ? '连接中'
                                                    : '未连接'}
                                        </Chip>
                                    )}
                                </div>

                                <div className={styles.kpiRow} data-testid="kpi-row">
                                    {scenarioStats ? (
                                        <Tooltip>
                                            <Tooltip.Trigger asChild>
                                                <div className={styles.metricPill} aria-label="场景规模">
                                                    <MapPin size={14}/>
                                                    <span
                                                        className={styles.metricPillStrong}>{scenarioStats.nodes}</span>
                                                    <Truck size={14}/>
                                                    <span
                                                        className={styles.metricPillStrong}>{scenarioStats.vehicles}</span>
                                                    <Package size={14}/>
                                                    <span
                                                        className={styles.metricPillStrong}>{scenarioStats.items}</span>
                                                    <Zap size={14}/>
                                                    <span
                                                        className={styles.metricPillStrong}>{scenarioStats.eventCards}</span>
                                                </div>
                                            </Tooltip.Trigger>
                                            <Tooltip.Content>节点 / 车辆 / 物品 / 事件卡</Tooltip.Content>
                                        </Tooltip>
                                    ) : null}

                                    {kpisQuery.data ? (
                                        <>
                                            <Tooltip>
                                                <Tooltip.Trigger asChild>
                                                    <div className={styles.metricPill} aria-label="运单概览">
                                                        <Package size={14}/>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.itemsAssigned + kpisQuery.data.itemsInTransit}</span>
                                                        <span className={styles.metricPillSubtle}>在途</span>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.itemsDelivered}</span>
                                                        <span
                                                            className={styles.metricPillSubtle}>/{kpisQuery.data.itemsTotal} 送达</span>
                                                    </div>
                                                </Tooltip.Trigger>
                                                <Tooltip.Content>
                                                    在途={kpisQuery.data.itemsAssigned + kpisQuery.data.itemsInTransit} ·
                                                    已送达={kpisQuery.data.itemsDelivered} ·
                                                    总数={kpisQuery.data.itemsTotal} ·
                                                    取消={kpisQuery.data.itemsCancelled}
                                                </Tooltip.Content>
                                            </Tooltip>

                                            <Tooltip>
                                                <Tooltip.Trigger asChild>
                                                    <div
                                                        className={`${styles.metricPill} ${kpisQuery.data.itemsOverdue > 0 ? styles.metricPillDanger : ''}`}
                                                        aria-label="超时运单数"
                                                    >
                                                        <Clock size={14}/>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.itemsOverdue}</span>
                                                    </div>
                                                </Tooltip.Trigger>
                                                <Tooltip.Content>超时运单：{kpisQuery.data.itemsOverdue}</Tooltip.Content>
                                            </Tooltip>

                                            <Tooltip>
                                                <Tooltip.Trigger asChild>
                                                    <div
                                                        className={`${styles.metricPill} ${kpisQuery.data.rerouteCount > 0 ? styles.metricPillWarning : ''}`}
                                                        aria-label="重算次数"
                                                    >
                                                        <Route size={14}/>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.rerouteCount}</span>
                                                    </div>
                                                </Tooltip.Trigger>
                                                <Tooltip.Content>重算次数：{kpisQuery.data.rerouteCount}</Tooltip.Content>
                                            </Tooltip>

                                            <Tooltip>
                                                <Tooltip.Trigger asChild>
                                                    <div
                                                        className={`${styles.metricPill} ${kpisQuery.data.activeEventCount > 0 ? styles.metricPillWarning : ''}`}
                                                        aria-label="生效事件数"
                                                    >
                                                        <Zap size={14}/>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.activeEventCount}</span>
                                                    </div>
                                                </Tooltip.Trigger>
                                                <Tooltip.Content>生效事件：{kpisQuery.data.activeEventCount}</Tooltip.Content>
                                            </Tooltip>

                                            <Tooltip>
                                                <Tooltip.Trigger asChild>
                                                    <div
                                                        className={`${styles.metricPill} ${
                                                            kpisQuery.data.vehiclesFaulted > 0 ? styles.metricPillDanger : kpisQuery.data.vehiclesStuck > 0 ? styles.metricPillWarning : ''
                                                        }`}
                                                        aria-label="车队状态"
                                                    >
                                                        <Truck size={14}/>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.vehiclesIdle}</span>
                                                        <span className={styles.metricPillSubtle}>闲</span>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.vehiclesBusy}</span>
                                                        <span className={styles.metricPillSubtle}>忙</span>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.vehiclesStuck}</span>
                                                        <span className={styles.metricPillSubtle}>卡</span>
                                                        <span
                                                            className={styles.metricPillStrong}>{kpisQuery.data.vehiclesFaulted}</span>
                                                        <span className={styles.metricPillSubtle}>故</span>
                                                    </div>
                                                </Tooltip.Trigger>
                                                <Tooltip.Content>
                                                    空闲={kpisQuery.data.vehiclesIdle} ·
                                                    忙={kpisQuery.data.vehiclesBusy} ·
                                                    卡住={kpisQuery.data.vehiclesStuck} ·
                                                    故障={kpisQuery.data.vehiclesFaulted}
                                                </Tooltip.Content>
                                            </Tooltip>
                                        </>
                                    ) : null}
                                </div>
                            </Card.Content>
                        </HudCard>
                    </div>
                ) : null}

                <div className={styles.hudBottomCenter}>
                    <HudCard className={styles.controlsCard} data-testid="hud-controls">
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
                      <Pause size={16}/> 暂停
                    </span>
                                    ) : (
                                        <span className={styles.buttonLabel}>
                      <Play size={16}/> 开始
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
                    <SkipForward size={16}/> 单步
                  </span>
                                </Button>

                                {replayOverlay.enabled ? (
                                    <Button
                                        size="sm"
                                        variant="danger-soft"
                                        onPress={() => setReplayOverlay({
                                            enabled: false,
                                            vehicleId: null,
                                            positions: null,
                                            cursorMs: null,
                                            follow: true
                                        })}
                                        data-testid="btn-exit-replay"
                                    >
                                        退出回放
                                    </Button>
                                ) : null}
                            </div>

                            <div className={styles.controlsRight}>
                                <Dropdown>
                                    <Dropdown.Trigger
                                        className={styles.dropdownTrigger}
                                        isDisabled={replayOverlay.enabled || !scenarioId || speedMutation.isPending}
                                        aria-label="设置时间倍速"
                                        data-testid="speed-trigger"
                                    >
                                        {speedMutation.isPending ? '设置中…' : `×${simTimeScale}`}
                                    </Dropdown.Trigger>
                                    <Dropdown.Popover placement="top end">
                                        <Dropdown.Menu
                                            aria-label="设置时间倍速"
                                            onAction={(key) => {
                                                const ts = Number(key)
                                                if (!Number.isFinite(ts)) return
                                                speedMutation.mutate(ts)
                                            }}
                                        >
                                            {[1, 2, 4, 8, 16, 32, 64].map((ts) => (
                                                <Dropdown.Item key={String(ts)} id={String(ts)}
                                                               textValue={`倍速 ×${ts}`}
                                                               data-testid={`speed-option-${ts}`}>
                                                    <div style={{display: 'grid', gap: 2}}>
                                                        <strong style={{fontSize: 13}}>×{ts}</strong>
                                                        <span style={{
                                                            fontSize: 12,
                                                            opacity: 0.7
                                                        }}>{ts === 1 ? '接近实时' : '加速仿真（演示用）'}</span>
                                                    </div>
                                                </Dropdown.Item>
                                            ))}
                                        </Dropdown.Menu>
                                    </Dropdown.Popover>
                                </Dropdown>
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
                    <div className={styles.panelLeft} data-testid="panel-entities">
                        <EntitiesPanel enabled={!!scenarioId} onClose={() => setEntitiesOpen(false)}/>
                    </div>
                ) : null}

                {actionsOpen ? (
                    <div className={styles.panelRight} data-testid="panel-actions">
                        <Tabs aria-label="操作面板" defaultSelectedKey="events" data-testid="actions-tabs"
                              className={styles.actionsTabs}>
                            <div className={styles.panelStickyTop}>
                                <div className={styles.panelHeaderBar}>
                                    <div className={styles.panelHeaderTitle}>
                                        <h3>操作</h3>
                                        <p>事件 / 快照 / 演示</p>
                                    </div>
                                    <Button size="sm" variant="secondary" isIconOnly aria-label="关闭操作面板"
                                            onPress={() => setActionsOpen(false)}>
                                        <X size={16}/>
                                    </Button>
                                </div>

                                <Tabs.List>
                                    <Tabs.Tab id="events" data-testid="actions-tab-events" aria-label="事件">
                                        <Tooltip>
                                            <Tooltip.Trigger asChild>
                          <span className={styles.actionTabLabel}>
                            <Zap size={16} aria-hidden/>
                          </span>
                                            </Tooltip.Trigger>
                                            <Tooltip.Content>事件</Tooltip.Content>
                                        </Tooltip>
                                    </Tabs.Tab>
                                    <Tabs.Tab id="snapshots" data-testid="actions-tab-snapshots" aria-label="快照">
                                        <Tooltip>
                                            <Tooltip.Trigger asChild>
                        <span className={styles.actionTabLabel}>
                          <Clock size={16} aria-hidden/>
                        </span>
                                            </Tooltip.Trigger>
                                            <Tooltip.Content>快照</Tooltip.Content>
                                        </Tooltip>
                                    </Tabs.Tab>
                                    <Tabs.Tab id="demo" data-testid="actions-tab-demo" aria-label="演示">
                                        <Tooltip>
                                            <Tooltip.Trigger asChild>
                        <span className={styles.actionTabLabel}>
                          <Clapperboard size={16} aria-hidden/>
                        </span>
                                            </Tooltip.Trigger>
                                            <Tooltip.Content>演示</Tooltip.Content>
                                        </Tooltip>
                                    </Tabs.Tab>
                                </Tabs.List>
                            </div>

                            <Tabs.Panel id="events">
                                <EventsPanel enabled={!!scenarioId}/>
                            </Tabs.Panel>
                            <Tabs.Panel id="snapshots">
                                <SnapshotsPanel enabled={!!scenarioId} scenarioId={scenarioId}/>
                            </Tabs.Panel>
                            <Tabs.Panel id="demo">
                                <DemoPanel
                                    enabled={true}
                                    scenarioId={scenarioId}
                                    onScenarioLoaded={(id, b, stats) => {
                                        setScenario(id, b, stats)
                                    }}
                                    onExitReplay={() => {
                                        setReplayOpen(false)
                                        setReplayOverlay({
                                            enabled: false,
                                            vehicleId: null,
                                            positions: null,
                                            cursorMs: null,
                                            follow: true
                                        })
                                    }}
                                />
                            </Tabs.Panel>
                        </Tabs>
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
                                            <Button size="sm" variant="secondary" isIconOnly
                                                    onPress={() => setTimelineOpen(false)} aria-label="隐藏时间线">
                                                <X size={16}/>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>隐藏时间线</Tooltip.Content>
                                    </Tooltip>
                                </div>
                            </Card.Header>
                            <Card.Content className={styles.timelineContent}>
                                {selectedItemId ? (
                                    <div style={{display: 'grid', gap: 6, paddingBottom: 8}}>
                                        <div style={{
                                            display: 'flex',
                                            justifyContent: 'space-between',
                                            gap: 8,
                                            alignItems: 'baseline'
                                        }}>
                                            <strong style={{fontSize: 12, opacity: 0.9}}>物品
                                                #{selectedItemId} 状态</strong>
                                            <span style={{
                                                fontSize: 12,
                                                opacity: 0.65
                                            }}>{itemStatusQuery.isFetching ? '加载中…' : ''}</span>
                                        </div>
                                        {itemStatusQuery.error instanceof ApiError ? (
                                            <div style={{
                                                fontSize: 12,
                                                color: 'var(--danger)'
                                            }}>{itemStatusQuery.error.message}</div>
                                        ) : null}
                                        {(itemStatusQuery.data ?? []).slice(-6).map((ev) => (
                                            <div key={ev.id} className={styles.timelineRow}>
                                                <span
                                                    className={styles.timelineTs}>{dayjs(ev.tsMs).format('HH:mm:ss')}</span>
                                                <span className={styles.timelineMsg}>
                          <strong>{ev.eventType}</strong>
                                                    {ev.detailJson ?
                                                        <span style={{opacity: 0.7}}> — {ev.detailJson}</span> : null}
                        </span>
                                            </div>
                                        ))}
                                    </div>
                                ) : null}

                                {latestEvents.length === 0 ?
                                    <div className={styles.timelineEmpty}>暂无事件</div> : null}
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
                                <Button size="sm" variant="secondary" isIconOnly onPress={() => setTimelineOpen(true)}
                                        aria-label="显示时间线">
                                    <ChevronUp size={16}/>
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
                    }}
                    overlay={replayOverlay}
                    onOverlayChange={setReplayOverlay}
                />

                <SqlDrawer open={sqlOpen} onOpenChange={setSqlOpen}/>

                <ScenarioPicker
                    open={scenarioPickerOpen}
                    onOpenChange={setScenarioPickerOpen}
                    scenarios={scenariosQuery.data ?? []}
                    loading={scenariosQuery.isFetching || loadScenarioMutation.isPending}
                    error={scenarioPickerError}
                    onRetry={() => scenariosQuery.refetch()}
                    onSelect={(id) => loadScenarioMutation.mutate(id)}
                />
            </div>
        </div>
    )
}
