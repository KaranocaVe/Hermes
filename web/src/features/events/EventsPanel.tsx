/** 事件面板：列出网络事件、触发/撤销事件与创建区域封控。 */
import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query'
import {Button, Card, Chip, Tooltip} from '@heroui/react'
import {CircleStop, Repeat, Zap} from 'lucide-react'
import toast from 'react-hot-toast'
import {useMemo, useState} from 'react'

import {hermesApi} from '@/shared/api/hermesApi'
import {ApiError} from '@/shared/api/http'
import {useSandboxStore} from '@/features/sandbox/sandboxStore'
import {NETWORK_EVENT_TYPES} from '@/shared/domain/constants'
import {eventTypeLabel} from '@/shared/i18n/labels'

function eventChipColor(eventType: string) {
    if (eventType === NETWORK_EVENT_TYPES.ROAD_CLOSURE) return 'danger'
    if (eventType === NETWORK_EVENT_TYPES.SPEED_LIMIT) return 'warning'
    if (eventType === NETWORK_EVENT_TYPES.PRIORITY_LANE) return 'accent'
    if (eventType === NETWORK_EVENT_TYPES.NO_FLY_ZONE) return 'danger'
    if (eventType === NETWORK_EVENT_TYPES.NEW_ORDERS) return 'success'
    return 'default'
}

function formatRemaining(ms: number) {
    const total = Math.max(0, Math.floor(ms / 1000))
    const m = Math.floor(total / 60)
    const s = total % 60
    return `${m.toString().padStart(2, '0')}:${s.toString().padStart(2, '0')}`
}

export function EventsPanel({enabled}: { enabled: boolean }) {
    const queryClient = useQueryClient()
    const scenarioId = useSandboxStore((s) => s.scenarioId)
    const simTimeMs = useSandboxStore((s) => s.snapshot?.simTimeMs ?? null)

    const [durationById, setDurationById] = useState<Record<number, number | null>>({})
    const durationOptions = useMemo(() => [120_000, 300_000, 600_000] as const, [])

    const eventsQuery = useQuery({
        queryKey: ['network-events', scenarioId],
        queryFn: hermesApi.getNetworkEvents,
        enabled: enabled && !!scenarioId,
    })

    const triggerMutation = useMutation({
        mutationFn: ({id, durationMs}: {
            id: number;
            durationMs?: number
        }) => hermesApi.triggerNetworkEvent(id, durationMs),
        onSuccess: (res) => {
            toast.success(`已触发：影响=${res.affectedItemIds.length}，重算=${res.reroutedItemIds.length}`)
            queryClient.invalidateQueries({queryKey: ['network-events', scenarioId]})
            if (res.createdItemIds.length > 0) {
                queryClient.invalidateQueries({queryKey: ['items', scenarioId]})
            }
        },
        onError: (e) => {
            const message = e instanceof ApiError ? e.message : String(e)
            toast.error(message)
        },
    })

    const deactivateMutation = useMutation({
        mutationFn: (id: number) => hermesApi.deactivateNetworkEvent(id),
        onSuccess: (res) => {
            toast.success(`已结束：影响=${res.affectedItemIds.length}，重算=${res.reroutedItemIds.length}`)
            queryClient.invalidateQueries({queryKey: ['network-events', scenarioId]})
        },
        onError: (e) => {
            const message = e instanceof ApiError ? e.message : String(e)
            toast.error(message)
        },
    })

    const errorText =
        eventsQuery.error instanceof ApiError ? eventsQuery.error.message : eventsQuery.error ? String(eventsQuery.error) : null

    return (
        <Card variant="transparent" data-testid="events-card">
            <Card.Header>
                <Card.Title>事件卡</Card.Title>
                <Card.Description>触发场景变化（封路 / 限速 / 禁飞 / 新订单）。</Card.Description>
            </Card.Header>
            <Card.Content style={{display: 'grid', gap: 8}}>
                {errorText ? <div style={{color: 'var(--danger)', fontSize: 12}}>{errorText}</div> : null}
                {(eventsQuery.data ?? []).map((e) => (
                    <div
                        key={e.id}
                        data-testid={`event-card-${e.id}`}
                        data-active={e.active ? 'true' : 'false'}
                        style={{
                            display: 'grid',
                            gridTemplateColumns: 'minmax(0, 1fr) auto',
                            gap: 10,
                            alignItems: 'start'
                        }}
                    >
                        <div style={{display: 'flex', flexDirection: 'column', gap: 6, minWidth: 0}}>
                            <div style={{display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap'}}>
                                <strong style={{fontSize: 13}}>{e.name}</strong>
                                <Chip size="sm" variant="soft" color={eventChipColor(e.eventType)}>
                                    {eventTypeLabel(e.eventType)}
                                </Chip>
                                {e.active ? (
                                    <Chip size="sm" variant="soft" color="success">
                                        生效
                                    </Chip>
                                ) : (
                                    <Chip size="sm" variant="soft" color="default">
                                        未生效
                                    </Chip>
                                )}
                                {e.active && e.endTsMs && typeof simTimeMs === 'number' ? (
                                    <Chip size="sm" variant="soft" color="warning">
                                        剩余 {formatRemaining(e.endTsMs - simTimeMs)}
                                    </Chip>
                                ) : null}
                            </div>

                            {e.eventType !== NETWORK_EVENT_TYPES.NEW_ORDERS ? (
                                <div style={{display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center'}}>
                                    <span style={{fontSize: 12, opacity: 0.75}}>持续</span>
                                    {durationOptions.map((ms) => (
                                        <Button
                                            key={ms}
                                            size="sm"
                                            variant={durationById[e.id] === ms || (durationById[e.id] === undefined && ms === 600_000) ? 'primary' : 'secondary'}
                                            onPress={() => setDurationById((prev) => ({...prev, [e.id]: ms}))}
                                            isDisabled={triggerMutation.isPending || deactivateMutation.isPending}
                                            data-testid={`event-duration-${e.id}-${ms}`}
                                        >
                                            {Math.round(ms / 60_000)} 分钟
                                        </Button>
                                    ))}
                                    <Button
                                        size="sm"
                                        variant={durationById[e.id] === null ? 'primary' : 'secondary'}
                                        onPress={() => setDurationById((prev) => ({...prev, [e.id]: null}))}
                                        isDisabled={triggerMutation.isPending || deactivateMutation.isPending}
                                        data-testid={`event-duration-${e.id}-forever`}
                                    >
                                        永久
                                    </Button>
                                </div>
                            ) : null}
                        </div>
                        <div style={{
                            display: 'flex',
                            gap: 8,
                            alignItems: 'center',
                            flexWrap: 'wrap',
                            justifyContent: 'flex-end'
                        }}>
                            <Tooltip>
                                <Tooltip.Trigger asChild>
                                    <Button
                                        size="sm"
                                        variant={e.active ? 'secondary' : 'primary'}
                                        isIconOnly
                                        aria-label={e.active ? '再次触发事件' : '触发事件'}
                                        onPress={() =>
                                            triggerMutation.mutate({
                                                id: e.id,
                                                durationMs:
                                                    e.eventType === NETWORK_EVENT_TYPES.NEW_ORDERS
                                                        ? undefined
                                                        : durationById[e.id] === null
                                                            ? undefined
                                                            : durationById[e.id] ?? 600_000,
                                            })
                                        }
                                        data-testid={`event-trigger-${e.id}`}
                                        isDisabled={triggerMutation.isPending || deactivateMutation.isPending}
                                    >
                                        {e.active ? <Repeat size={16}/> : <Zap size={16}/>}
                                    </Button>
                                </Tooltip.Trigger>
                                <Tooltip.Content>{e.active ? '再次触发' : '触发'}</Tooltip.Content>
                            </Tooltip>
                            {e.active ? (
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                                        <Button
                                            size="sm"
                                            variant="danger-soft"
                                            isIconOnly
                                            aria-label="结束事件"
                                            onPress={() => deactivateMutation.mutate(e.id)}
                                            data-testid={`event-deactivate-${e.id}`}
                                            isDisabled={triggerMutation.isPending || deactivateMutation.isPending}
                                        >
                                            <CircleStop size={16}/>
                                        </Button>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>结束</Tooltip.Content>
                                </Tooltip>
                            ) : null}
                        </div>
                    </div>
                ))}
                {eventsQuery.isFetching ? <div style={{opacity: 0.7, fontSize: 12}}>加载中…</div> : null}
            </Card.Content>
        </Card>
    )
}
