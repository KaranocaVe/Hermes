/** 导演模式面板：控制 demo 脚本，并调节路由/调度参数以便稳定演示。 */
import {useEffect, useState} from 'react'
import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query'
import {Button, Card, Chip, Input, Switch, Tooltip} from '@heroui/react'
import toast from 'react-hot-toast'
import dayjs from 'dayjs'
import {Gauge, Shield, Sparkles} from 'lucide-react'

import {hermesApi} from '@/shared/api/hermesApi'
import {ApiError} from '@/shared/api/http'
import type {Bbox, DemoStartResult, DemoStatusDto, LoadScenarioResponse} from '@/shared/api/types'

function statusChipColor(status: DemoStatusDto) {
    if (status.running) return 'success'
    if (status.lastError) return 'danger'
    return 'default'
}

const DISPATCH_PRESETS = [
    {
        id: 'conservative',
        label: '保守',
        icon: Shield,
        settings: {maxAirWeightKg: 2.0, airOnlyMinDeclaredValue: 12000, airOnlyMinValueDensity: 4000},
        desc: '减少 AIR_ONLY（更稳）',
    },
    {
        id: 'default',
        label: '默认',
        icon: Gauge,
        settings: {maxAirWeightKg: 4.5, airOnlyMinDeclaredValue: 8000, airOnlyMinValueDensity: 2500},
        desc: '推荐演示',
    },
    {
        id: 'aggressive',
        label: '激进',
        icon: Sparkles,
        settings: {maxAirWeightKg: 5.0, airOnlyMinDeclaredValue: 3000, airOnlyMinValueDensity: 1200},
        desc: '更强调空运',
    },
] as const

export function DemoPanel({
                              enabled,
                              scenarioId,
                              onScenarioLoaded,
                              onExitReplay,
                          }: {
    enabled: boolean
    scenarioId: number | null
    onScenarioLoaded: (scenarioId: number, bbox: Bbox, stats: LoadScenarioResponse['stats']) => void
    onExitReplay?: () => void
}) {
    const queryClient = useQueryClient()

    const statusQuery = useQuery({
        queryKey: ['demo-status'],
        queryFn: hermesApi.getDemoStatus,
        enabled,
        retry: false,
        refetchOnWindowFocus: false,
        refetchInterval: (q) => (q.state.data?.running ? 800 : 2_500),
    })

    const routingQuery = useQuery({
        queryKey: ['sandbox-routing-settings'],
        queryFn: hermesApi.getRoutingSettings,
        enabled,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const dispatchQuery = useQuery({
        queryKey: ['sandbox-dispatch-settings'],
        queryFn: hermesApi.getDispatchSettings,
        enabled,
        refetchOnWindowFocus: false,
        retry: false,
    })

    const [bestPenaltyDraft, setBestPenaltyDraft] = useState('')
    useEffect(() => {
        if (!routingQuery.data) return
        setBestPenaltyDraft(String(routingQuery.data.bestDistancePenaltySecondsPerKm))
    }, [routingQuery.data?.bestDistancePenaltySecondsPerKm])

    const [maxAirWeightDraft, setMaxAirWeightDraft] = useState('')
    const [airOnlyMinValueDraft, setAirOnlyMinValueDraft] = useState('')
    const [airOnlyMinDensityDraft, setAirOnlyMinDensityDraft] = useState('')
    const [recomputeCreatedItems, setRecomputeCreatedItems] = useState(true)

    useEffect(() => {
        if (!dispatchQuery.data) return
        setMaxAirWeightDraft(String(dispatchQuery.data.maxAirWeightKg))
        setAirOnlyMinValueDraft(String(dispatchQuery.data.airOnlyMinDeclaredValue))
        setAirOnlyMinDensityDraft(String(dispatchQuery.data.airOnlyMinValueDensity))
    }, [dispatchQuery.data?.maxAirWeightKg, dispatchQuery.data?.airOnlyMinDeclaredValue, dispatchQuery.data?.airOnlyMinValueDensity])

    const setBestPenaltyMutation = useMutation({
        mutationFn: (value: number) => hermesApi.setRoutingSettings(value),
        onSuccess: (res) => {
            toast.success(`BEST 已设置为 ${res.bestDistancePenaltySecondsPerKm} 秒/公里`)
            routingQuery.refetch()
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const setDispatchSettingsMutation = useMutation({
        mutationFn: (settings: {
            maxAirWeightKg: number;
            airOnlyMinDeclaredValue: number;
            airOnlyMinValueDensity: number;
            recomputeCreatedItems: boolean
        }) =>
            hermesApi.setDispatchSettings(settings),
        onSuccess: () => {
            toast.success(recomputeCreatedItems ? '调度策略已应用（待派单已重算）' : '调度策略已更新')
            dispatchQuery.refetch()
            if (scenarioId) {
                queryClient.invalidateQueries({queryKey: ['items', scenarioId]})
                queryClient.invalidateQueries({queryKey: ['plan-tree', scenarioId]})
            }
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const startMutation = useMutation({
        mutationFn: (id: number) => hermesApi.startDemo(id),
        onSuccess: (res: DemoStartResult) => {
            onExitReplay?.()
            onScenarioLoaded(res.scenarioId, res.bbox, res.stats)
            toast.success(res.message)
            statusQuery.refetch()
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const stopMutation = useMutation({
        mutationFn: hermesApi.stopDemo,
        onSuccess: () => {
            toast.success('已停止导演模式')
            statusQuery.refetch()
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const status = statusQuery.data ?? null
    const errorText =
        statusQuery.error instanceof ApiError ? statusQuery.error.message : statusQuery.error ? String(statusQuery.error) : null

    const bestPenalty = routingQuery.data?.bestDistancePenaltySecondsPerKm ?? 30
    const routingErrorText =
        routingQuery.error instanceof ApiError ? routingQuery.error.message : routingQuery.error ? String(routingQuery.error) : null
    const dispatchErrorText =
        dispatchQuery.error instanceof ApiError ? dispatchQuery.error.message : dispatchQuery.error ? String(dispatchQuery.error) : null

    return (
        <Card variant="transparent" data-testid="demo-card">
            <Card.Header>
                <Card.Title>导演模式</Card.Title>
                <Card.Description>一键演示：自动触发事件、创建/恢复快照，减少答辩现场误触。</Card.Description>
            </Card.Header>
            <Card.Content style={{display: 'grid', gap: 10}}>
                {errorText ? <div style={{color: 'var(--danger)', fontSize: 12}}>{errorText}</div> : null}
                {routingErrorText ? <div style={{color: 'var(--danger)', fontSize: 12}}>{routingErrorText}</div> : null}
                {dispatchErrorText ?
                    <div style={{color: 'var(--danger)', fontSize: 12}}>{dispatchErrorText}</div> : null}

                {status ? (
                    <div style={{display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center'}}>
                        <Chip size="sm" variant="soft" color={statusChipColor(status)} data-testid="demo-running-chip">
                            {status.running ? '运行中' : status.lastError ? '失败' : '空闲'}
                        </Chip>
                        <Chip size="sm" variant="secondary">
                            {status.stage}
                        </Chip>
                        <Chip size="sm" variant="secondary">
                            脚本：{status.scriptName}
                        </Chip>
                        {status.lastActionAtMs ? (
                            <Chip size="sm" variant="secondary">
                                更新：{dayjs(status.lastActionAtMs).format('HH:mm:ss')}
                            </Chip>
                        ) : null}
                    </div>
                ) : (
                    <div style={{
                        opacity: 0.75,
                        fontSize: 12
                    }}>{statusQuery.isFetching ? '读取状态中…' : '暂无状态'}</div>
                )}

                {status?.lastError ? (
                    <div style={{color: 'var(--danger)', fontSize: 12, whiteSpace: 'pre-wrap'}}
                         data-testid="demo-last-error">
                        {status.lastError}
                    </div>
                ) : null}

                {status?.baselineSnapshotId ? (
                    <div style={{fontSize: 12, opacity: 0.8}}>
                        基线快照：
                        <span
                            style={{
                                fontFamily:
                                    'ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, "Liberation Mono", "Courier New", monospace',
                                overflowWrap: 'anywhere',
                                wordBreak: 'break-word',
                            }}
                        >
              {status.baselineSnapshotId}
            </span>
                    </div>
                ) : null}

                <div style={{display: 'flex', gap: 8, justifyContent: 'flex-end', flexWrap: 'wrap'}}>
                    {status?.running ? (
                        <Button
                            size="sm"
                            variant="danger-soft"
                            onPress={() => stopMutation.mutate()}
                            isDisabled={!enabled || stopMutation.isPending}
                            data-testid="demo-stop"
                        >
                            {stopMutation.isPending ? '停止中…' : '停止'}
                        </Button>
                    ) : (
                        <Button
                            size="sm"
                            variant="primary"
                            onPress={() => startMutation.mutate(scenarioId ?? 1)}
                            isDisabled={!enabled || startMutation.isPending}
                            data-testid="demo-start"
                        >
                            {startMutation.isPending ? '启动中…' : '一键导演'}
                        </Button>
                    )}
                </div>

                <div
                    style={{
                        padding: 10,
                        border: '1px solid var(--hud-overlay-border)',
                        borderRadius: 12,
                        background: 'var(--hud-surface-bg)',
                        display: 'grid',
                        gap: 10,
                    }}
                    data-testid="routing-settings"
                >
                    <div style={{
                        display: 'flex',
                        gap: 10,
                        alignItems: 'center',
                        justifyContent: 'space-between',
                        flexWrap: 'wrap'
                    }}>
                        <div style={{display: 'grid', gap: 2}}>
                            <div style={{fontSize: 12, fontWeight: 600}}>算路偏好（BEST）</div>
                            <div style={{fontSize: 12, opacity: 0.75}}>距离惩罚越大，越偏向走更短距离。</div>
                        </div>
                        <Chip size="sm" variant="secondary" data-testid="best-penalty-chip">
                            {bestPenalty} 秒/公里
                        </Chip>
                    </div>

                    <div style={{
                        display: 'flex',
                        gap: 8,
                        justifyContent: 'flex-end',
                        flexWrap: 'wrap',
                        alignItems: 'center'
                    }}>
                        <Input
                            value={bestPenaltyDraft}
                            onChange={(e) => setBestPenaltyDraft(e.target.value)}
                            placeholder="0–300"
                            aria-label="BEST 距离惩罚（秒/公里）"
                            isOnSurface
                            data-testid="best-penalty-input"
                        />
                        <Button
                            size="sm"
                            variant="secondary"
                            isDisabled={!enabled || setBestPenaltyMutation.isPending}
                            onPress={() => {
                                const parsed = Number.parseInt(bestPenaltyDraft.trim(), 10)
                                if (!Number.isFinite(parsed)) {
                                    toast.error('请输入整数（0–300）')
                                    return
                                }
                                if (parsed < 0 || parsed > 300) {
                                    toast.error('范围应为 0–300 秒/公里')
                                    return
                                }
                                setBestPenaltyMutation.mutate(parsed)
                            }}
                            data-testid="best-penalty-apply"
                        >
                            {setBestPenaltyMutation.isPending ? '应用中…' : '应用'}
                        </Button>
                    </div>
                </div>

                <div
                    style={{
                        padding: 10,
                        border: '1px solid var(--hud-overlay-border)',
                        borderRadius: 12,
                        background: 'var(--hud-surface-bg)',
                        display: 'grid',
                        gap: 10,
                    }}
                    data-testid="dispatch-settings"
                >
                    <div style={{
                        display: 'flex',
                        gap: 10,
                        alignItems: 'center',
                        justifyContent: 'space-between',
                        flexWrap: 'wrap'
                    }}>
                        <div style={{display: 'grid', gap: 2}}>
                            <div style={{fontSize: 12, fontWeight: 600}}>调度策略（空运 / AIR_ONLY）</div>
                            <div style={{fontSize: 12, opacity: 0.75}}>更保守：减少 AIR_ONLY
                                锁死无人机；更激进：更强调高价值急件空运。
                            </div>
                        </div>
                        <Chip size="sm" variant="secondary" data-testid="air-max-weight-chip">
                            {dispatchQuery.data?.maxAirWeightKg ?? 4.5} kg
                        </Chip>
                    </div>

                    <div style={{
                        display: 'flex',
                        gap: 8,
                        flexWrap: 'wrap',
                        alignItems: 'center',
                        justifyContent: 'space-between'
                    }}>
                        <div style={{display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center'}}>
                            <span style={{fontSize: 12, opacity: 0.75}}>预设</span>
                            {DISPATCH_PRESETS.map((p) => {
                                const Icon = p.icon
                                return (
                                    <Tooltip key={p.id}>
                                        <Tooltip.Trigger asChild>
                                            <Button
                                                size="sm"
                                                variant="secondary"
                                                onPress={() => {
                                                    setMaxAirWeightDraft(String(p.settings.maxAirWeightKg))
                                                    setAirOnlyMinValueDraft(String(p.settings.airOnlyMinDeclaredValue))
                                                    setAirOnlyMinDensityDraft(String(p.settings.airOnlyMinValueDensity))
                                                    setDispatchSettingsMutation.mutate({
                                                        ...p.settings,
                                                        recomputeCreatedItems
                                                    })
                                                }}
                                                isDisabled={!enabled || setDispatchSettingsMutation.isPending}
                                                data-testid={`dispatch-preset-${p.id}`}
                                            >
                        <span style={{display: 'inline-flex', alignItems: 'center', gap: 6}}>
                          <Icon size={16}/> {p.label}
                        </span>
                                            </Button>
                                        </Tooltip.Trigger>
                                        <Tooltip.Content>{p.desc}</Tooltip.Content>
                                    </Tooltip>
                                )
                            })}
                        </div>

                        <Switch
                            size="sm"
                            isSelected={recomputeCreatedItems}
                            onChange={(v) => setRecomputeCreatedItems(v)}
                            isDisabled={!enabled || setDispatchSettingsMutation.isPending}
                            aria-label="应用后重算待派单"
                            data-testid="dispatch-recompute-switch"
                        >
                            重算待派单
                        </Switch>
                    </div>

                    <div
                        style={{
                            display: 'grid',
                            gap: 8,
                            gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))',
                        }}
                    >
                        <Input
                            value={maxAirWeightDraft}
                            onChange={(e) => setMaxAirWeightDraft(e.target.value)}
                            placeholder="0.1–10"
                            aria-label="空运重量上限（kg）"
                            isOnSurface
                            type="number"
                            inputMode="decimal"
                            data-testid="air-max-weight-input"
                        />
                        <Input
                            value={airOnlyMinValueDraft}
                            onChange={(e) => setAirOnlyMinValueDraft(e.target.value)}
                            placeholder="0–200000"
                            aria-label="AIR_ONLY 价值阈值"
                            isOnSurface
                            type="number"
                            inputMode="numeric"
                            data-testid="air-min-value-input"
                        />
                        <Input
                            value={airOnlyMinDensityDraft}
                            onChange={(e) => setAirOnlyMinDensityDraft(e.target.value)}
                            placeholder="0–200000"
                            aria-label="AIR_ONLY 密度阈值"
                            isOnSurface
                            type="number"
                            inputMode="numeric"
                            data-testid="air-min-density-input"
                        />
                    </div>

                    <div style={{
                        display: 'flex',
                        gap: 8,
                        justifyContent: 'flex-end',
                        flexWrap: 'wrap',
                        alignItems: 'center'
                    }}>
                        <Button
                            size="sm"
                            variant="secondary"
                            isDisabled={!enabled || setDispatchSettingsMutation.isPending}
                            onPress={() => {
                                const maxAir = Number.parseFloat(maxAirWeightDraft.trim())
                                const minValue = Number.parseFloat(airOnlyMinValueDraft.trim())
                                const minDensity = Number.parseFloat(airOnlyMinDensityDraft.trim())

                                if (!Number.isFinite(maxAir)) {
                                    toast.error('请输入空运重量上限（数字）')
                                    return
                                }
                                if (maxAir <= 0 || maxAir > 10) {
                                    toast.error('空运重量上限范围应为 0–10 kg')
                                    return
                                }

                                if (!Number.isFinite(minValue) || minValue < 0 || minValue > 200_000) {
                                    toast.error('AIR_ONLY 价值阈值范围应为 0–200000')
                                    return
                                }

                                if (!Number.isFinite(minDensity) || minDensity < 0 || minDensity > 200_000) {
                                    toast.error('AIR_ONLY 价值密度阈值范围应为 0–200000')
                                    return
                                }

                                setDispatchSettingsMutation.mutate({
                                    maxAirWeightKg: maxAir,
                                    airOnlyMinDeclaredValue: minValue,
                                    airOnlyMinValueDensity: minDensity,
                                    recomputeCreatedItems,
                                })
                            }}
                            data-testid="dispatch-settings-apply"
                        >
                            {setDispatchSettingsMutation.isPending ? '应用中…' : '应用'}
                        </Button>
                    </div>
                </div>

                <div style={{fontSize: 12, opacity: 0.7}}>
                    提示：导演模式会重新载入场景并重置数据库内容（用于“可复现”演示）。
                </div>
            </Card.Content>
        </Card>
    )
}
