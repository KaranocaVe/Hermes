import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card } from '@heroui/react'
import toast from 'react-hot-toast'

import { useSandboxStore } from '@/features/sandbox/sandboxStore'
import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { HudCard } from '@/shared/ui/HudCard'

export function SnapshotsPanel({ enabled, scenarioId }: { enabled: boolean; scenarioId: number | null }) {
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
      toast.success(`Snapshot created: ${meta.name}`)
      queryClient.invalidateQueries({ queryKey: ['snapshots', scenarioId] })
    },
    onError: (e) => {
      const message = e instanceof ApiError ? e.message : String(e)
      toast.error(message)
    },
  })

  const restoreMutation = useMutation({
    mutationFn: (id: string) => hermesApi.restoreSnapshot(id, { resume: false, resetLogs: true }),
    onSuccess: (snapshot) => {
      setSnapshot(snapshot)
      toast.success('Snapshot restored')
    },
    onError: (e) => {
      const message = e instanceof ApiError ? e.message : String(e)
      toast.error(message)
    },
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => hermesApi.deleteSnapshot(id),
    onSuccess: () => {
      toast.success('Snapshot deleted')
      queryClient.invalidateQueries({ queryKey: ['snapshots', scenarioId] })
    },
    onError: (e) => {
      const message = e instanceof ApiError ? e.message : String(e)
      toast.error(message)
    },
  })

  const errorText =
    snapshotsQuery.error instanceof ApiError ? snapshotsQuery.error.message : snapshotsQuery.error ? String(snapshotsQuery.error) : null

  return (
    <HudCard>
      <Card.Header>
        <Card.Title>Snapshots</Card.Title>
        <Card.Description>Time travel: create → cause changes → restore.</Card.Description>
      </Card.Header>
      <Card.Content style={{ display: 'grid', gap: 10 }}>
        {errorText ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{errorText}</div> : null}
        <Button size="sm" variant="primary" onPress={() => createMutation.mutate()} isDisabled={!enabled || createMutation.isPending}>
          {createMutation.isPending ? 'Creating…' : 'Create Snapshot'}
        </Button>

        <div style={{ display: 'grid', gap: 8 }}>
          {(snapshotsQuery.data ?? []).map((s) => (
            <div key={s.id} style={{ display: 'grid', gridTemplateColumns: '1fr auto', gap: 8, alignItems: 'center' }}>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                <strong style={{ fontSize: 13 }}>{s.name}</strong>
                <span style={{ fontSize: 12, opacity: 0.7 }}>{s.id}</span>
              </div>
              <div style={{ display: 'flex', gap: 8 }}>
                <Button
                  size="sm"
                  variant="secondary"
                  onPress={() => restoreMutation.mutate(s.id)}
                  isDisabled={!enabled || restoreMutation.isPending}
                >
                  Restore
                </Button>
                <Button
                  size="sm"
                  variant="danger-soft"
                  onPress={() => deleteMutation.mutate(s.id)}
                  isDisabled={!enabled || deleteMutation.isPending}
                >
                  Delete
                </Button>
              </div>
            </div>
          ))}
          {snapshotsQuery.isFetching ? <div style={{ opacity: 0.7, fontSize: 12 }}>loading…</div> : null}
          {(snapshotsQuery.data ?? []).length === 0 && enabled ? <div style={{ opacity: 0.7, fontSize: 12 }}>No snapshots</div> : null}
        </div>
      </Card.Content>
    </HudCard>
  )
}
