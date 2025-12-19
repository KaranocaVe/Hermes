import { useQuery } from '@tanstack/react-query'
import { Card, Button } from '@heroui/react'
import dayjs from 'dayjs'
import { useMemo } from 'react'

import { hermesApi } from '@/shared/api/hermesApi'
import { ApiError } from '@/shared/api/http'
import { useSandboxStore } from '@/features/sandbox/sandboxStore'
import { HudCard } from '@/shared/ui/HudCard'
import styles from '@/features/entities/EntitiesPanel.module.css'
import {
  itemCategoryLabel,
  itemStatusLabel,
  nodeKindLabel,
  planTypeLabel,
  vehicleStatusLabel,
  vehicleTypeLabel,
  yesNoLabel,
} from '@/shared/i18n/labels'

export function EntitiesPanel({ enabled }: { enabled: boolean }) {
  const scenarioId = useSandboxStore((s) => s.scenarioId)
  const selectItem = useSandboxStore((s) => s.selectItem)
  const selectVehicle = useSandboxStore((s) => s.selectVehicle)
  const selectNode = useSandboxStore((s) => s.selectNode)
  const selectedItemId = useSandboxStore((s) => s.selectedItemId)
  const selectedVehicleId = useSandboxStore((s) => s.selectedVehicleId)
  const selectedNodeId = useSandboxStore((s) => s.selectedNodeId)
  const followSelectedVehicle = useSandboxStore((s) => s.followSelectedVehicle)
  const setFollowSelectedVehicle = useSandboxStore((s) => s.setFollowSelectedVehicle)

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

  const nodesById = useMemo(() => new Map((nodesQuery.data ?? []).map((n) => [n.id, n])), [nodesQuery.data])
  const selectedItem = useMemo(
    () => (itemsQuery.data ?? []).find((i) => i.id === selectedItemId) ?? null,
    [itemsQuery.data, selectedItemId],
  )
  const selectedVehicle = useMemo(
    () => (vehiclesQuery.data ?? []).find((v) => v.id === selectedVehicleId) ?? null,
    [selectedVehicleId, vehiclesQuery.data],
  )
  const selectedNode = useMemo(
    () => (nodesQuery.data ?? []).find((n) => n.id === selectedNodeId) ?? null,
    [nodesQuery.data, selectedNodeId],
  )

  return (
    <HudCard>
      <Card.Header>
        <Card.Title>实体</Card.Title>
        <Card.Description>物品 / 车辆 / 节点（点击可在地图高亮定位）。</Card.Description>
      </Card.Header>
      <Card.Content style={{ display: 'grid', gap: 12 }}>
        {selectedItem || selectedVehicle || selectedNode ? (
          <div className={styles.inspector} data-testid="entity-inspector">
            <div className={styles.inspectorTitleRow}>
              <div style={{ display: 'grid', gap: 2 }}>
                <h3 className={styles.inspectorTitle}>
                  {selectedItem ? `物品 #${selectedItem.id}` : selectedVehicle ? `车辆 #${selectedVehicle.id}` : `节点 #${selectedNode?.id}`}
                </h3>
                <div className={styles.inspectorSubtitle}>
                  {selectedItem
                    ? `${selectedItem.title} · ${itemStatusLabel(selectedItem.status)} · ${planTypeLabel(selectedItem.planType)}`
                    : selectedVehicle
                      ? `${selectedVehicle.name} · ${vehicleStatusLabel(selectedVehicle.status)} · ${vehicleTypeLabel(selectedVehicle.vehicleType)}`
                      : `${selectedNode?.name ?? ''} · ${nodeKindLabel(selectedNode?.kind ?? '')}`}
                </div>
              </div>
              <Button
                size="sm"
                variant="secondary"
                data-testid="entity-clear"
                onPress={() => {
                  selectItem(null)
                  selectVehicle(null)
                  selectNode(null)
                  setFollowSelectedVehicle(false)
                }}
              >
                清除
              </Button>
            </div>

            <div className={styles.kv}>
              {selectedItem ? (
                <>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>类别</span>
                    <span className={styles.kvValue}>{itemCategoryLabel(selectedItem.category)}</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>优先级</span>
                    <span className={styles.kvValue}>{selectedItem.priority.toFixed(1)}</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>截止时间</span>
                    <span className={styles.kvValue}>{dayjs(selectedItem.deadlineAtMs).format('MM-DD HH:mm')}</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>起点 → 终点</span>
                    <span className={styles.kvValue}>
                      {nodesById.get(selectedItem.fromNodeId)?.name ?? `#${selectedItem.fromNodeId}`} →{' '}
                      {nodesById.get(selectedItem.toNodeId)?.name ?? `#${selectedItem.toNodeId}`}
                    </span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>分配车辆</span>
                    <span className={styles.kvValue}>{selectedItem.assignedVehicleId ?? '-'}</span>
                  </div>
                </>
              ) : null}

              {selectedVehicle ? (
                <>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>速度</span>
                    <span className={styles.kvValue}>{selectedVehicle.speedKmph.toFixed(0)} 公里/小时</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>载重</span>
                    <span className={styles.kvValue}>{selectedVehicle.payloadKg.toFixed(0)} 千克</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>当前物品</span>
                    <span className={styles.kvValue}>{selectedVehicle.currentItemId ?? '-'}</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>更新时间</span>
                    <span className={styles.kvValue}>{dayjs(selectedVehicle.updatedAtMs).format('HH:mm:ss')}</span>
                  </div>
                </>
              ) : null}

              {selectedNode ? (
                <>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>启用</span>
                    <span className={styles.kvValue}>{yesNoLabel(selectedNode.enabled)}</span>
                  </div>
                  <div className={styles.kvRow}>
                    <span className={styles.kvKey}>经纬度</span>
                    <span className={styles.kvValue}>
                      {selectedNode.lng.toFixed(5)}, {selectedNode.lat.toFixed(5)}
                    </span>
                  </div>
                </>
              ) : null}
            </div>

            {selectedVehicle ? (
              <div className={styles.inspectorActions}>
                <Button
                  size="sm"
                  variant={followSelectedVehicle ? 'primary' : 'secondary'}
                  onPress={() => setFollowSelectedVehicle(!followSelectedVehicle)}
                  data-testid="entity-follow"
                >
                  {followSelectedVehicle ? '已跟随' : '跟随车辆'}
                </Button>
              </div>
            ) : null}
          </div>
        ) : null}

        <section>
          <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 }}>
            <h3 style={{ margin: 0, fontSize: 14 }}>物品</h3>
            <span style={{ opacity: 0.7, fontSize: 12 }}>{itemsQuery.isFetching ? '加载中…' : ''}</span>
          </div>
          {itemsError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{itemsError}</div> : null}
          <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
            {(itemsQuery.data ?? []).slice(0, 12).map((item) => (
              <Button
                key={item.id}
                size="sm"
                variant={selectedItemId === item.id ? 'primary' : 'secondary'}
                onPress={() => selectItem(item.id)}
                data-testid={`entity-item-${item.id}`}
              >
                #{item.id} {item.title}
              </Button>
            ))}
            {(itemsQuery.data ?? []).length > 12 ? <div style={{ opacity: 0.7, fontSize: 12 }}>更多请在 SQL 中查看</div> : null}
          </div>
        </section>

        <section>
          <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 }}>
            <h3 style={{ margin: 0, fontSize: 14 }}>节点</h3>
            <span style={{ opacity: 0.7, fontSize: 12 }}>{nodesQuery.isFetching ? '加载中…' : ''}</span>
          </div>
          {nodesError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{nodesError}</div> : null}
          <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
            {(nodesQuery.data ?? []).slice(0, 14).map((n) => (
              <Button
                key={n.id}
                size="sm"
                variant={selectedNodeId === n.id ? 'primary' : 'secondary'}
                onPress={() => selectNode(n.id)}
                data-testid={`entity-node-${n.id}`}
              >
                #{n.id} {n.name}（{nodeKindLabel(n.kind)}）
              </Button>
            ))}
            {(nodesQuery.data ?? []).length > 14 ? <div style={{ opacity: 0.7, fontSize: 12 }}>更多请在 SQL 中查看</div> : null}
          </div>
        </section>

        <section>
          <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 }}>
            <h3 style={{ margin: 0, fontSize: 14 }}>车辆</h3>
            <span style={{ opacity: 0.7, fontSize: 12 }}>{vehiclesQuery.isFetching ? '加载中…' : ''}</span>
          </div>
          {vehiclesError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{vehiclesError}</div> : null}
          <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
            {(vehiclesQuery.data ?? []).slice(0, 12).map((v) => (
              <Button
                key={v.id}
                size="sm"
                variant={selectedVehicleId === v.id ? 'primary' : 'secondary'}
                onPress={() => selectVehicle(v.id)}
                data-testid={`entity-vehicle-${v.id}`}
              >
                #{v.id} {v.name}（{vehicleStatusLabel(v.status)}）
              </Button>
            ))}
            {(vehiclesQuery.data ?? []).length > 12 ? <div style={{ opacity: 0.7, fontSize: 12 }}>更多请在 SQL 中查看</div> : null}
          </div>
        </section>
      </Card.Content>
      <Card.Footer style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
        <Button size="sm" variant="ghost" onPress={() => selectItem(null)}>
          清除物品
        </Button>
        <Button size="sm" variant="ghost" onPress={() => selectNode(null)}>
          清除节点
        </Button>
        <Button size="sm" variant="ghost" onPress={() => selectVehicle(null)}>
          清除车辆
        </Button>
      </Card.Footer>
    </HudCard>
  )
}
