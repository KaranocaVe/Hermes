import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card, Chip } from '@heroui/react'
import toast from 'react-hot-toast'

import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { HudCard } from '@/shared/ui/HudCard'
import { useSandboxStore } from '@/features/sandbox/sandboxStore'

function eventChipColor(eventType: string) {
  if (eventType === 'RoadClosure') return 'danger'
  if (eventType === 'SpeedLimit') return 'warning'
  if (eventType === 'PriorityLane') return 'accent'
  if (eventType === 'NoFlyZone') return 'danger'
  if (eventType === 'NewOrders') return 'success'
  return 'default'
}

export function EventsPanel({ enabled }: { enabled: boolean }) {
  const queryClient = useQueryClient()
  const scenarioId = useSandboxStore((s) => s.scenarioId)

  const eventsQuery = useQuery({
    queryKey: ['network-events', scenarioId],
    queryFn: hermesApi.getNetworkEvents,
    enabled: enabled && !!scenarioId,
  })

  const triggerMutation = useMutation({
    mutationFn: ({ id, durationMs }: { id: number; durationMs?: number }) => hermesApi.triggerNetworkEvent(id, durationMs),
    onSuccess: (res) => {
      toast.success(`Triggered. affected=${res.affectedItemIds.length}, rerouted=${res.reroutedItemIds.length}`)
      queryClient.invalidateQueries({ queryKey: ['network-events', scenarioId] })
    },
    onError: (e) => {
      const message = e instanceof ApiError ? e.message : String(e)
      toast.error(message)
    },
  })

  const errorText =
    eventsQuery.error instanceof ApiError ? eventsQuery.error.message : eventsQuery.error ? String(eventsQuery.error) : null

  return (
    <HudCard>
      <Card.Header>
        <Card.Title>Event Cards</Card.Title>
        <Card.Description>Trigger scenarios (road closure / speed limit / no-fly / new orders).</Card.Description>
      </Card.Header>
      <Card.Content style={{ display: 'grid', gap: 8 }}>
        {errorText ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{errorText}</div> : null}
        {(eventsQuery.data ?? []).map((e) => (
          <div key={e.id} style={{ display: 'grid', gridTemplateColumns: '1fr auto', gap: 8, alignItems: 'center' }}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <strong style={{ fontSize: 13 }}>{e.name}</strong>
                <Chip size="sm" variant={e.active ? 'primary' : 'soft'} color={eventChipColor(e.eventType)}>
                  {e.eventType}
                </Chip>
                {e.active ? (
                  <Chip size="sm" variant="secondary" color="success">
                    active
                  </Chip>
                ) : (
                  <Chip size="sm" variant="secondary" color="default">
                    idle
                  </Chip>
                )}
              </div>
            </div>
            <Button
              size="sm"
              variant={e.active ? 'secondary' : 'primary'}
              onPress={() => triggerMutation.mutate({ id: e.id })}
              isDisabled={triggerMutation.isPending}
            >
              {e.active ? 'Re-trigger' : 'Trigger'}
            </Button>
          </div>
        ))}
        {eventsQuery.isFetching ? <div style={{ opacity: 0.7, fontSize: 12 }}>loading…</div> : null}
      </Card.Content>
    </HudCard>
  )
}
