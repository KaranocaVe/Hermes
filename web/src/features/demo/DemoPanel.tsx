import { useMutation, useQuery } from '@tanstack/react-query'
import { Button, Card, Chip } from '@heroui/react'
import toast from 'react-hot-toast'
import dayjs from 'dayjs'

import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { HudCard } from '@/shared/ui/HudCard'
import type { Bbox, DemoStartResult, DemoStatusDto, LoadScenarioResponse } from '@/shared/api/types'

function statusChipColor(status: DemoStatusDto) {
  if (status.running) return 'success'
  if (status.lastError) return 'danger'
  return 'default'
}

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
  const statusQuery = useQuery({
    queryKey: ['demo-status'],
    queryFn: hermesApi.getDemoStatus,
    enabled,
    retry: false,
    refetchOnWindowFocus: false,
    refetchInterval: (q) => (q.state.data?.running ? 800 : 2_500),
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

  return (
    <HudCard>
      <Card.Header>
        <Card.Title>导演模式</Card.Title>
        <Card.Description>一键演示：自动触发事件、创建/恢复快照，减少答辩现场误触。</Card.Description>
      </Card.Header>
      <Card.Content style={{ display: 'grid', gap: 10 }}>
        {errorText ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{errorText}</div> : null}

        {status ? (
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center' }}>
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
          <div style={{ opacity: 0.75, fontSize: 12 }}>{statusQuery.isFetching ? '读取状态中…' : '暂无状态'}</div>
        )}

        {status?.lastError ? (
          <div style={{ color: 'var(--danger)', fontSize: 12, whiteSpace: 'pre-wrap' }} data-testid="demo-last-error">
            {status.lastError}
          </div>
        ) : null}

        {status?.baselineSnapshotId ? (
          <div style={{ fontSize: 12, opacity: 0.8 }}>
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

        <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', flexWrap: 'wrap' }}>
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

        <div style={{ fontSize: 12, opacity: 0.7 }}>
          提示：导演模式会重新载入场景并重置数据库内容（用于“可复现”演示）。
        </div>
      </Card.Content>
    </HudCard>
  )
}
