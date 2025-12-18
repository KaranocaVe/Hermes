import { useQuery } from '@tanstack/react-query'
import { Card, Button } from '@heroui/react'

import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { useSandboxStore } from '@/features/sandbox/sandboxStore'
import { HudCard } from '@/shared/ui/HudCard'

export function EntitiesPanel({ enabled }: { enabled: boolean }) {
  const scenarioId = useSandboxStore((s) => s.scenarioId)
  const selectItem = useSandboxStore((s) => s.selectItem)
  const selectVehicle = useSandboxStore((s) => s.selectVehicle)
  const selectNode = useSandboxStore((s) => s.selectNode)
  const selectedItemId = useSandboxStore((s) => s.selectedItemId)
  const selectedVehicleId = useSandboxStore((s) => s.selectedVehicleId)
  const selectedNodeId = useSandboxStore((s) => s.selectedNodeId)

  const itemsQuery = useQuery({
    queryKey: ['items', scenarioId],
    queryFn: hermesApi.getItems,
    enabled: enabled && !!scenarioId,
  })

  const vehiclesQuery = useQuery({
    queryKey: ['vehicles', scenarioId],
    queryFn: hermesApi.getVehicles,
    enabled: enabled && !!scenarioId,
  })

  const nodesQuery = useQuery({
    queryKey: ['nodes', scenarioId],
    queryFn: hermesApi.getNodes,
    enabled: enabled && !!scenarioId,
  })

  const itemsError = itemsQuery.error instanceof ApiError ? itemsQuery.error.message : itemsQuery.error ? String(itemsQuery.error) : null
  const vehiclesError =
    vehiclesQuery.error instanceof ApiError ? vehiclesQuery.error.message : vehiclesQuery.error ? String(vehiclesQuery.error) : null
  const nodesError = nodesQuery.error instanceof ApiError ? nodesQuery.error.message : nodesQuery.error ? String(nodesQuery.error) : null

  return (
    <HudCard>
      <Card.Header>
        <Card.Title>Entities</Card.Title>
        <Card.Description>Items / Vehicles / Nodes (click to highlight on map).</Card.Description>
      </Card.Header>
      <Card.Content style={{ display: 'grid', gap: 12 }}>
        <section>
          <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 }}>
            <h3 style={{ margin: 0, fontSize: 14 }}>Items</h3>
            <span style={{ opacity: 0.7, fontSize: 12 }}>{itemsQuery.isFetching ? 'loading…' : ''}</span>
          </div>
          {itemsError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{itemsError}</div> : null}
          <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
            {(itemsQuery.data ?? []).slice(0, 12).map((item) => (
              <Button
                key={item.id}
                size="sm"
                variant={selectedItemId === item.id ? 'primary' : 'secondary'}
                onPress={() => selectItem(item.id)}
              >
                #{item.id} {item.title}
              </Button>
            ))}
            {(itemsQuery.data ?? []).length > 12 ? <div style={{ opacity: 0.7, fontSize: 12 }}>…more in SQL</div> : null}
          </div>
        </section>

        <section>
          <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 }}>
            <h3 style={{ margin: 0, fontSize: 14 }}>Nodes</h3>
            <span style={{ opacity: 0.7, fontSize: 12 }}>{nodesQuery.isFetching ? 'loading…' : ''}</span>
          </div>
          {nodesError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{nodesError}</div> : null}
          <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
            {(nodesQuery.data ?? []).slice(0, 14).map((n) => (
              <Button key={n.id} size="sm" variant={selectedNodeId === n.id ? 'primary' : 'secondary'} onPress={() => selectNode(n.id)}>
                #{n.id} {n.name} ({n.kind})
              </Button>
            ))}
            {(nodesQuery.data ?? []).length > 14 ? <div style={{ opacity: 0.7, fontSize: 12 }}>…more in SQL</div> : null}
          </div>
        </section>

        <section>
          <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 }}>
            <h3 style={{ margin: 0, fontSize: 14 }}>Vehicles</h3>
            <span style={{ opacity: 0.7, fontSize: 12 }}>{vehiclesQuery.isFetching ? 'loading…' : ''}</span>
          </div>
          {vehiclesError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{vehiclesError}</div> : null}
          <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
            {(vehiclesQuery.data ?? []).slice(0, 12).map((v) => (
              <Button
                key={v.id}
                size="sm"
                variant={selectedVehicleId === v.id ? 'primary' : 'secondary'}
                onPress={() => selectVehicle(v.id)}
              >
                #{v.id} {v.name} ({v.status})
              </Button>
            ))}
            {(vehiclesQuery.data ?? []).length > 12 ? <div style={{ opacity: 0.7, fontSize: 12 }}>…more in SQL</div> : null}
          </div>
        </section>
      </Card.Content>
      <Card.Footer style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
        <Button size="sm" variant="ghost" onPress={() => selectItem(null)}>
          Clear Item
        </Button>
        <Button size="sm" variant="ghost" onPress={() => selectNode(null)}>
          Clear Node
        </Button>
        <Button size="sm" variant="ghost" onPress={() => selectVehicle(null)}>
          Clear Vehicle
        </Button>
      </Card.Footer>
    </HudCard>
  )
}
