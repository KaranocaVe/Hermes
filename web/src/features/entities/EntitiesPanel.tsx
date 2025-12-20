import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Button, Card, Input, Tabs } from '@heroui/react'
import dayjs from 'dayjs'
import { X } from 'lucide-react'
import toast from 'react-hot-toast'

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

function includesInsensitive(value: string, search: string) {
  if (!search) return true
  return value.toLowerCase().includes(search.toLowerCase())
}

export function EntitiesPanel({ enabled, onClose }: { enabled: boolean; onClose?: () => void }) {
  const queryClient = useQueryClient()
  const scenarioId = useSandboxStore((s) => s.scenarioId)
  const setSnapshot = useSandboxStore((s) => s.setSnapshot)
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

  const cancelItemMutation = useMutation({
    mutationFn: (itemId: number) => hermesApi.cancelItem(itemId),
    onSuccess: (snapshot) => {
      setSnapshot(snapshot)
      toast.success('已取消运单')
      queryClient.invalidateQueries({ queryKey: ['items', scenarioId] })
      queryClient.invalidateQueries({ queryKey: ['vehicles', scenarioId] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const rerouteItemMutation = useMutation({
    mutationFn: (itemId: number) => hermesApi.rerouteItem(itemId),
    onSuccess: (snapshot) => {
      setSnapshot(snapshot)
      toast.success('已手动重算路线')
      queryClient.invalidateQueries({ queryKey: ['items', scenarioId] })
      queryClient.invalidateQueries({ queryKey: ['vehicles', scenarioId] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const faultVehicleMutation = useMutation({
    mutationFn: (vehicleId: number) => hermesApi.faultVehicle(vehicleId),
    onSuccess: (snapshot) => {
      setSnapshot(snapshot)
      toast.success('已标记车辆故障')
      queryClient.invalidateQueries({ queryKey: ['vehicles', scenarioId] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const recoverVehicleMutation = useMutation({
    mutationFn: (vehicleId: number) => hermesApi.recoverVehicle(vehicleId),
    onSuccess: (snapshot) => {
      setSnapshot(snapshot)
      toast.success('车辆已恢复')
      queryClient.invalidateQueries({ queryKey: ['vehicles', scenarioId] })
    },
    onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
  })

  const [search, setSearch] = useState('')
  const [tabKey, setTabKey] = useState<'items' | 'vehicles' | 'nodes'>('items')

  useEffect(() => {
    if (selectedVehicleId) setTabKey('vehicles')
    else if (selectedNodeId) setTabKey('nodes')
    else if (selectedItemId) setTabKey('items')
  }, [selectedItemId, selectedNodeId, selectedVehicleId])

  const items = useMemo(() => {
    const list = itemsQuery.data ?? []
    if (!search) return list
    return list.filter((i) => includesInsensitive(String(i.id), search) || includesInsensitive(i.title, search))
  }, [itemsQuery.data, search])

  const nodes = useMemo(() => {
    const list = nodesQuery.data ?? []
    if (!search) return list
    return list.filter((n) => includesInsensitive(String(n.id), search) || includesInsensitive(n.name, search))
  }, [nodesQuery.data, search])

  const vehicles = useMemo(() => {
    const list = vehiclesQuery.data ?? []
    if (!search) return list
    return list.filter((v) => includesInsensitive(String(v.id), search) || includesInsensitive(v.name, search))
  }, [search, vehiclesQuery.data])

  const selectedKind = selectedItemId !== null ? 'item' : selectedVehicleId !== null ? 'vehicle' : selectedNodeId !== null ? 'node' : null

  return (
    <HudCard>
      <Card.Header className={styles.stickyHeader}>
        <div className={styles.headerRow}>
          <div style={{ display: 'grid', gap: 2 }}>
            <Card.Title>实体</Card.Title>
            <Card.Description>物品 / 车辆 / 节点（点击可在地图高亮定位）。</Card.Description>
          </div>
          <Button
            size="sm"
            variant="secondary"
            isIconOnly
            aria-label="关闭实体面板"
            onPress={() => onClose?.()}
            isDisabled={!onClose}
          >
            <X size={16} />
          </Button>
        </div>

        <div className={styles.searchRow}>
          <Input
            className={styles.searchInput}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="搜索（ID / 名称）"
            aria-label="搜索实体"
            isOnSurface
            data-testid="entities-search"
          />
          <span className={styles.subtle}>
            {(itemsQuery.isFetching || nodesQuery.isFetching || vehiclesQuery.isFetching) && enabled ? '刷新中…' : ''}
          </span>
        </div>

      </Card.Header>

      <Card.Content style={{ display: 'grid', gap: 12 }}>
        {selectedKind ? (
          <div className={styles.inspector} data-testid="entity-inspector">
              <div className={styles.inspectorTitleRow}>
                <div style={{ display: 'grid', gap: 2 }}>
                  <h3 className={styles.inspectorTitle}>
                    {selectedKind === 'item'
                      ? `物品 #${selectedItem?.id ?? selectedItemId}`
                      : selectedKind === 'vehicle'
                        ? `车辆 #${selectedVehicle?.id ?? selectedVehicleId}`
                        : `节点 #${selectedNode?.id ?? selectedNodeId}`}
                  </h3>
                  <div className={styles.inspectorSubtitle}>
                    {selectedItem
                      ? `${selectedItem.title} · ${itemStatusLabel(selectedItem.status)} · ${planTypeLabel(selectedItem.planType)}`
                      : selectedVehicle
                        ? `${selectedVehicle.name} · ${vehicleStatusLabel(selectedVehicle.status)} · ${vehicleTypeLabel(selectedVehicle.vehicleType)}`
                        : selectedNode
                          ? `${selectedNode.name} · ${nodeKindLabel(selectedNode.kind)}`
                          : selectedKind === 'item' && itemsError
                            ? itemsError
                            : selectedKind === 'vehicle' && vehiclesError
                              ? vehiclesError
                              : selectedKind === 'node' && nodesError
                                ? nodesError
                                : '详情加载中…'}
                  </div>
                </div>
                <Button
                  size="sm"
                  variant="secondary"
                  data-testid="entity-clear"
                  onPress={() => {
                    selectItem(null)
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

              <div className={styles.inspectorActions}>
                {selectedItem ? (
                  <>
                    <Button
                      size="sm"
                      variant="secondary"
                      onPress={() => rerouteItemMutation.mutate(selectedItem.id)}
                      isDisabled={
                        !enabled ||
                        rerouteItemMutation.isPending ||
                        cancelItemMutation.isPending ||
                        selectedItem.status === 'delivered' ||
                        selectedItem.status === 'cancelled' ||
                        !selectedItem.assignedVehicleId
                      }
                      data-testid="item-reroute"
                    >
                      手动重算
                    </Button>
                    <Button
                      size="sm"
                      variant="danger-soft"
                      onPress={() => cancelItemMutation.mutate(selectedItem.id)}
                      isDisabled={
                        !enabled ||
                        cancelItemMutation.isPending ||
                        rerouteItemMutation.isPending ||
                        selectedItem.status === 'delivered' ||
                        selectedItem.status === 'cancelled'
                      }
                      data-testid="item-cancel"
                    >
                      取消运单
                    </Button>
                  </>
                ) : null}

                {selectedVehicle ? (
                  <>
                    <Button
                      size="sm"
                      variant={followSelectedVehicle ? 'primary' : 'secondary'}
                      onPress={() => setFollowSelectedVehicle(!followSelectedVehicle)}
                      data-testid="entity-follow"
                    >
                      {followSelectedVehicle ? '已跟随' : '跟随车辆'}
                    </Button>
                    {selectedVehicle.status === 'faulted' ? (
                      <Button
                        size="sm"
                        variant="secondary"
                        onPress={() => recoverVehicleMutation.mutate(selectedVehicle.id)}
                        isDisabled={!enabled || recoverVehicleMutation.isPending || faultVehicleMutation.isPending}
                        data-testid="vehicle-recover"
                      >
                        恢复
                      </Button>
                    ) : (
                      <Button
                        size="sm"
                        variant="danger-soft"
                        onPress={() => faultVehicleMutation.mutate(selectedVehicle.id)}
                        isDisabled={!enabled || faultVehicleMutation.isPending || recoverVehicleMutation.isPending}
                        data-testid="vehicle-fault"
                      >
                        设为故障
                      </Button>
                    )}
                  </>
                ) : null}
              </div>
          </div>
        ) : null}

        <Tabs
          aria-label="实体列表"
          selectedKey={tabKey}
          onSelectionChange={(key) => {
            if (key === 'items' || key === 'vehicles' || key === 'nodes') setTabKey(key)
          }}
          className={styles.tabs}
          data-testid="entities-tabs"
        >
          <Tabs.List>
            <Tabs.Tab id="items" data-testid="entities-tab-items">
              物品 {itemsQuery.data ? `(${itemsQuery.data.length})` : ''}
            </Tabs.Tab>
            <Tabs.Tab id="vehicles" data-testid="entities-tab-vehicles">
              车辆 {vehiclesQuery.data ? `(${vehiclesQuery.data.length})` : ''}
            </Tabs.Tab>
            <Tabs.Tab id="nodes" data-testid="entities-tab-nodes">
              节点 {nodesQuery.data ? `(${nodesQuery.data.length})` : ''}
            </Tabs.Tab>
          </Tabs.List>

          <Tabs.Panel id="items">
            {itemsError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{itemsError}</div> : null}
            <div className={styles.list}>
              {items.slice(0, 18).map((item) => (
                <Button
                  key={item.id}
                  size="sm"
                  variant={selectedItemId === item.id ? 'primary' : 'secondary'}
                  onPress={() => selectItem(item.id)}
                  data-testid={`entity-item-${item.id}`}
                  className={styles.listButton}
                >
                  <span className={styles.listButtonText} title={`#${item.id} ${item.title}`}>
                    #{item.id} {item.title}
                  </span>
                </Button>
              ))}
              {items.length > 18 ? <div className={styles.subtle}>更多请在 SQL 中查看</div> : null}
              {enabled && items.length === 0 ? <div className={styles.subtle}>暂无匹配物品</div> : null}
            </div>
          </Tabs.Panel>

          <Tabs.Panel id="vehicles">
            {vehiclesError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{vehiclesError}</div> : null}
            <div className={styles.list}>
              {vehicles.slice(0, 18).map((v) => (
                <Button
                  key={v.id}
                  size="sm"
                  variant={selectedVehicleId === v.id ? 'primary' : 'secondary'}
                  onPress={() => selectVehicle(v.id)}
                  data-testid={`entity-vehicle-${v.id}`}
                  className={styles.listButton}
                >
                  <span className={styles.listButtonText} title={`#${v.id} ${v.name}（${vehicleStatusLabel(v.status)}）`}>
                    #{v.id} {v.name}（{vehicleStatusLabel(v.status)}）
                  </span>
                </Button>
              ))}
              {vehicles.length > 18 ? <div className={styles.subtle}>更多请在 SQL 中查看</div> : null}
              {enabled && vehicles.length === 0 ? <div className={styles.subtle}>暂无匹配车辆</div> : null}
            </div>
          </Tabs.Panel>

          <Tabs.Panel id="nodes">
            {nodesError ? <div style={{ color: 'var(--danger)', fontSize: 12 }}>{nodesError}</div> : null}
            <div className={styles.list}>
              {nodes.slice(0, 18).map((n) => (
                <Button
                  key={n.id}
                  size="sm"
                  variant={selectedNodeId === n.id ? 'primary' : 'secondary'}
                  onPress={() => selectNode(n.id)}
                  data-testid={`entity-node-${n.id}`}
                  className={styles.listButton}
                >
                  <span className={styles.listButtonText} title={`#${n.id} ${n.name}（${nodeKindLabel(n.kind)}）`}>
                    #{n.id} {n.name}（{nodeKindLabel(n.kind)}）
                  </span>
                </Button>
              ))}
              {nodes.length > 18 ? <div className={styles.subtle}>更多请在 SQL 中查看</div> : null}
              {enabled && nodes.length === 0 ? <div className={styles.subtle}>暂无匹配节点</div> : null}
            </div>
          </Tabs.Panel>
        </Tabs>
      </Card.Content>
    </HudCard>
  )
}
