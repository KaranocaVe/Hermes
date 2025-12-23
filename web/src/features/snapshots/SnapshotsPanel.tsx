/** 快照面板：创建/列出/恢复/删除沙盘快照（时间旅行演示主入口）。 */
import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query'
import {Button, Card, Tooltip} from '@heroui/react'
import {RotateCcw, Trash2} from 'lucide-react'
import toast from 'react-hot-toast'

import {useSandboxStore} from '@/features/sandbox/sandboxStore'
import {hermesApi} from '@/shared/api/hermesApi'
import {ApiError} from '@/shared/api/http'

export function SnapshotsPanel({enabled, scenarioId}: { enabled: boolean; scenarioId: number | null }) {
    const queryClient = useQueryClient()
    const setSnapshot = useSandboxStore((s) => s.setSnapshot)

    const snapshotsQuery = useQuery({
        queryKey: ['snapshots', scenarioId],
        queryFn: () => hermesApi.listSnapshots(scenarioId as number, 50),
        enabled: enabled && !!scenarioId,
    })

    const createMutation = useMutation({
        mutationFn: () => hermesApi.createSnapshot(undefined, 'manual'),
        onSuccess: (meta) => {
            toast.success(`已创建快照：${meta.name}`)
            queryClient.invalidateQueries({queryKey: ['snapshots', scenarioId]})
        },
        onError: (e) => {
            const message = e instanceof ApiError ? e.message : String(e)
            toast.error(message)
        },
    })

    const restoreMutation = useMutation({
        mutationFn: (id: string) => hermesApi.restoreSnapshot(id, {resume: false, resetLogs: true}),
        onSuccess: (snapshot) => {
            setSnapshot(snapshot)
            toast.success('已恢复快照')
            queryClient.invalidateQueries({queryKey: ['items', scenarioId]})
            queryClient.invalidateQueries({queryKey: ['vehicles', scenarioId]})
            queryClient.invalidateQueries({queryKey: ['nodes', scenarioId]})
            queryClient.invalidateQueries({queryKey: ['network-events', scenarioId]})
        },
        onError: (e) => {
            const message = e instanceof ApiError ? e.message : String(e)
            toast.error(message)
        },
    })

    const deleteMutation = useMutation({
        mutationFn: (id: string) => hermesApi.deleteSnapshot(id),
        onSuccess: () => {
            toast.success('已删除快照')
            queryClient.invalidateQueries({queryKey: ['snapshots', scenarioId]})
        },
        onError: (e) => {
            const message = e instanceof ApiError ? e.message : String(e)
            toast.error(message)
        },
    })

    const errorText =
        snapshotsQuery.error instanceof ApiError ? snapshotsQuery.error.message : snapshotsQuery.error ? String(snapshotsQuery.error) : null

    return (
        <Card variant="transparent" data-testid="snapshots-card">
            <Card.Header>
                <Card.Title>快照</Card.Title>
                <Card.Description>时间旅行：创建 → 制造变化 → 恢复。</Card.Description>
            </Card.Header>
            <Card.Content style={{display: 'grid', gap: 10}}>
                {errorText ? <div style={{color: 'var(--danger)', fontSize: 12}}>{errorText}</div> : null}
                <Button
                    size="sm"
                    variant="primary"
                    onPress={() => createMutation.mutate()}
                    data-testid="snapshot-create"
                    isDisabled={!enabled || createMutation.isPending}
                >
                    {createMutation.isPending ? '创建中…' : '创建快照'}
                </Button>

                <div style={{display: 'grid', gap: 8}}>
                    {(snapshotsQuery.data ?? []).map((s) => (
                        <div
                            key={s.id}
                            data-testid={`snapshot-row-${s.id}`}
                            style={{
                                display: 'grid',
                                gridTemplateColumns: 'minmax(0, 1fr) auto',
                                gap: 8,
                                alignItems: 'center'
                            }}
                        >
                            <div style={{display: 'flex', flexDirection: 'column', gap: 2, minWidth: 0}}>
                                <strong style={{fontSize: 13}}>{s.name}</strong>
                                <span style={{
                                    fontSize: 12,
                                    opacity: 0.7,
                                    overflowWrap: 'anywhere',
                                    wordBreak: 'break-word'
                                }}>{s.id}</span>
                            </div>
                            <div style={{display: 'flex', gap: 8, flexWrap: 'wrap', justifyContent: 'flex-end'}}>
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                                        <Button
                                            size="sm"
                                            variant="secondary"
                                            isIconOnly
                                            aria-label="恢复快照"
                                            onPress={() => restoreMutation.mutate(s.id)}
                                            data-testid={`snapshot-restore-${s.id}`}
                                            isDisabled={!enabled || restoreMutation.isPending}
                                        >
                                            <RotateCcw size={16}/>
                                        </Button>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>恢复</Tooltip.Content>
                                </Tooltip>
                                <Tooltip>
                                    <Tooltip.Trigger asChild>
                                        <Button
                                            size="sm"
                                            variant="danger-soft"
                                            isIconOnly
                                            aria-label="删除快照"
                                            onPress={() => deleteMutation.mutate(s.id)}
                                            data-testid={`snapshot-delete-${s.id}`}
                                            isDisabled={!enabled || deleteMutation.isPending}
                                        >
                                            <Trash2 size={16}/>
                                        </Button>
                                    </Tooltip.Trigger>
                                    <Tooltip.Content>删除</Tooltip.Content>
                                </Tooltip>
                            </div>
                        </div>
                    ))}
                    {snapshotsQuery.isFetching ? <div style={{opacity: 0.7, fontSize: 12}}>加载中…</div> : null}
                    {(snapshotsQuery.data ?? []).length === 0 && enabled ?
                        <div style={{opacity: 0.7, fontSize: 12}}>暂无快照</div> : null}
                </div>
            </Card.Content>
        </Card>
    )
}
