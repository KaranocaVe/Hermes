/** 实体面板：查看 items/vehicles/nodes 列表并支持选择联动。 */
import {useEffect, useMemo, useState} from 'react'
import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query'
import {Accordion, Button, Card, Chip, Input, Tabs, Tooltip} from '@heroui/react'
import dayjs from 'dayjs'
import {FolderTree, MapPin, Package, Truck, X} from 'lucide-react'
import toast from 'react-hot-toast'

import {hermesApi} from '@/shared/api/hermesApi'
import {ApiError} from '@/shared/api/http'
import {useSandboxStore} from '@/features/sandbox/sandboxStore'
import {ITEM_STATUSES, PLAN_TYPES, VEHICLE_STATUSES} from '@/shared/domain/constants'
import {HudCard} from '@/shared/ui/HudCard'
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

const REROUTE_PLAN_TYPES = [
    {id: PLAN_TYPES.FASTEST, label: '最短时间', short: '时效'},
    {id: PLAN_TYPES.CHEAPEST, label: '最低成本', short: '成本'},
    {id: PLAN_TYPES.BEST, label: '综合最优', short: '综合'},
    {id: PLAN_TYPES.AIR_ONLY, label: '航空优先', short: '航空'},
] as const

type ReroutePlanType = (typeof REROUTE_PLAN_TYPES)[number]['id']

export function EntitiesPanel({enabled, onClose}: { enabled: boolean; onClose?: () => void }) {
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

    const planTreeQuery = useQuery({
        queryKey: ['plan-tree', scenarioId],
        queryFn: hermesApi.getPlanTree,
        enabled: enabled && !!scenarioId,
        refetchOnWindowFocus: false,
    })

    const itemsError = itemsQuery.error instanceof ApiError ? itemsQuery.error.message : itemsQuery.error ? String(itemsQuery.error) : null
    const vehiclesError =
        vehiclesQuery.error instanceof ApiError ? vehiclesQuery.error.message : vehiclesQuery.error ? String(vehiclesQuery.error) : null
    const nodesError = nodesQuery.error instanceof ApiError ? nodesQuery.error.message : nodesQuery.error ? String(nodesQuery.error) : null
    const planTreeError =
        planTreeQuery.error instanceof ApiError ? planTreeQuery.error.message : planTreeQuery.error ? String(planTreeQuery.error) : null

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
            queryClient.invalidateQueries({queryKey: ['items', scenarioId]})
            queryClient.invalidateQueries({queryKey: ['vehicles', scenarioId]})
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const rerouteItemMutation = useMutation({
        mutationFn: ({itemId, planType}: {
            itemId: number;
            planType: string
        }) => hermesApi.rerouteItem(itemId, planType),
        onSuccess: (snapshot) => {
            setSnapshot(snapshot)
            toast.success('已手动重算路线')
            queryClient.invalidateQueries({queryKey: ['items', scenarioId]})
            queryClient.invalidateQueries({queryKey: ['vehicles', scenarioId]})
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const faultVehicleMutation = useMutation({
        mutationFn: (vehicleId: number) => hermesApi.faultVehicle(vehicleId),
        onSuccess: (snapshot) => {
            setSnapshot(snapshot)
            toast.success('已标记车辆故障')
            queryClient.invalidateQueries({queryKey: ['vehicles', scenarioId]})
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const recoverVehicleMutation = useMutation({
        mutationFn: (vehicleId: number) => hermesApi.recoverVehicle(vehicleId),
        onSuccess: (snapshot) => {
            setSnapshot(snapshot)
            toast.success('车辆已恢复')
            queryClient.invalidateQueries({queryKey: ['vehicles', scenarioId]})
        },
        onError: (e) => toast.error(e instanceof ApiError ? e.message : String(e)),
    })

    const [search, setSearch] = useState('')
    const [tabKey, setTabKey] = useState<'items' | 'vehicles' | 'nodes' | 'plans'>('items')
    const [reroutePlanType, setReroutePlanType] = useState<ReroutePlanType>(PLAN_TYPES.FASTEST)

    useEffect(() => {
        if (tabKey === 'plans') return
        if (selectedVehicleId) setTabKey('vehicles')
        else if (selectedNodeId) setTabKey('nodes')
        else if (selectedItemId) setTabKey('items')
    }, [selectedItemId, selectedNodeId, selectedVehicleId])

    useEffect(() => {
        const plan = selectedItem?.planType
        if (plan === PLAN_TYPES.FASTEST || plan === PLAN_TYPES.CHEAPEST || plan === PLAN_TYPES.BEST || plan === PLAN_TYPES.AIR_ONLY)
            setReroutePlanType(plan)
        else if (selectedItem) setReroutePlanType(PLAN_TYPES.FASTEST)
    }, [selectedItem?.id, selectedItem?.planType])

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

    const planTree = useMemo(() => {
        const data = planTreeQuery.data
        if (!data) return null
        if (!search) return data
        const text = search.trim()
        if (!text) return data

        const plans = data.plans
            .map((plan) => {
                const buckets = plan.buckets
                    .map((bucket) => ({
                        ...bucket,
                        items: bucket.items.filter((item) => includesInsensitive(String(item.id), text) || includesInsensitive(item.title, text)),
                    }))
                    .filter((b) => b.items.length > 0)

                const totalCount = buckets.reduce((acc, b) => acc + b.items.length, 0)
                if (totalCount <= 0) return null
                return {...plan, totalCount, buckets}
            })
            .filter((p): p is NonNullable<typeof p> => !!p)

        return {...data, plans}
    }, [planTreeQuery.data, search])

    const selectedKind = selectedItemId !== null ? 'item' : selectedVehicleId !== null ? 'vehicle' : selectedNodeId !== null ? 'node' : null

    const itemCount = itemsQuery.data?.length ?? null
    const vehicleCount = vehiclesQuery.data?.length ?? null
    const nodeCount = nodesQuery.data?.length ?? null
    const planCount = planTreeQuery.data ? planTreeQuery.data.plans.reduce((acc, p) => acc + p.totalCount, 0) : null

    return (
        <HudCard scrollable data-testid="entities-card">
            <Card.Header className={styles.stickyHeader}>
                <div className={styles.headerRow}>
                    <div style={{display: 'grid', gap: 2}}>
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
                        <X size={16}/>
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

            <Card.Content style={{display: 'grid', gap: 12}}>
                {selectedKind ? (
                    <div className={styles.inspector} data-testid="entity-inspector">
                        <div className={styles.inspectorTitleRow}>
                            <div style={{display: 'grid', gap: 2}}>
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
                                        <span
                                            className={styles.kvValue}>{itemCategoryLabel(selectedItem.category)}</span>
                                    </div>
                                    <div className={styles.kvRow}>
                                        <span className={styles.kvKey}>优先级</span>
                                        <span className={styles.kvValue}>{selectedItem.priority.toFixed(1)}</span>
                                    </div>
                                    <div className={styles.kvRow}>
                                        <span className={styles.kvKey}>截止时间</span>
                                        <span
                                            className={styles.kvValue}>{dayjs(selectedItem.deadlineAtMs).format('MM-DD HH:mm')}</span>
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
                                        <span
                                            className={styles.kvValue}>{selectedVehicle.speedKmph.toFixed(0)} 公里/小时</span>
                                    </div>
                                    <div className={styles.kvRow}>
                                        <span className={styles.kvKey}>载重</span>
                                        <span
                                            className={styles.kvValue}>{selectedVehicle.payloadKg.toFixed(0)} 千克</span>
                                    </div>
                                    <div className={styles.kvRow}>
                                        <span className={styles.kvKey}>当前物品</span>
                                        <span className={styles.kvValue}>{selectedVehicle.currentItemId ?? '-'}</span>
                                    </div>
                                    <div className={styles.kvRow}>
                                        <span className={styles.kvKey}>更新时间</span>
                                        <span
                                            className={styles.kvValue}>{dayjs(selectedVehicle.updatedAtMs).format('HH:mm:ss')}</span>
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
                                    <div className={styles.planPick} data-testid="item-plan-picker">
                                        {REROUTE_PLAN_TYPES.map((p) => (
                                            <Button
                                                key={p.id}
                                                size="sm"
                                                variant={reroutePlanType === p.id ? 'primary' : 'secondary'}
                                                onPress={() => setReroutePlanType(p.id)}
                                                aria-label={p.label}
                                                isDisabled={
                                                    !enabled ||
                                                    rerouteItemMutation.isPending ||
                                                    cancelItemMutation.isPending ||
                                                    selectedItem.status === ITEM_STATUSES.DELIVERED ||
                                                    selectedItem.status === ITEM_STATUSES.CANCELLED ||
                                                    !selectedItem.assignedVehicleId
                                                }
                                                data-testid={`item-plan-${p.id}`}
                                            >
                                                {p.short}
                                            </Button>
                                        ))}
                                    </div>
                                    <Button
                                        size="sm"
                                        variant="secondary"
                                        onPress={() => rerouteItemMutation.mutate({
                                            itemId: selectedItem.id,
                                            planType: reroutePlanType
                                        })}
                                        isDisabled={
                                            !enabled ||
                                            rerouteItemMutation.isPending ||
                                            cancelItemMutation.isPending ||
                                            selectedItem.status === ITEM_STATUSES.DELIVERED ||
                                            selectedItem.status === ITEM_STATUSES.CANCELLED ||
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
                                            selectedItem.status === ITEM_STATUSES.DELIVERED ||
                                            selectedItem.status === ITEM_STATUSES.CANCELLED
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
                                    {selectedVehicle.status === VEHICLE_STATUSES.FAULTED ? (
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
                        if (key === 'items' || key === 'vehicles' || key === 'nodes' || key === 'plans') setTabKey(key)
                    }}
                    className={styles.tabs}
                    data-testid="entities-tabs"
                >
                    <Tabs.List>
                        <Tabs.Tab id="items" data-testid="entities-tab-items" aria-label="物品">
                            <Tooltip>
                                <Tooltip.Trigger asChild>
                  <span className={styles.tabLabel}>
                    <Package size={14} aria-hidden/>
                      {itemCount !== null ? (
                          <Chip size="sm" variant="secondary">
                              {itemCount}
                          </Chip>
                      ) : null}
                  </span>
                                </Tooltip.Trigger>
                                <Tooltip.Content>物品{itemCount !== null ? `：${itemCount}` : ''}</Tooltip.Content>
                            </Tooltip>
                        </Tabs.Tab>
                        <Tabs.Tab id="vehicles" data-testid="entities-tab-vehicles" aria-label="车辆">
                            <Tooltip>
                                <Tooltip.Trigger asChild>
                  <span className={styles.tabLabel}>
                    <Truck size={14} aria-hidden/>
                      {vehicleCount !== null ? (
                          <Chip size="sm" variant="secondary">
                              {vehicleCount}
                          </Chip>
                      ) : null}
                  </span>
                                </Tooltip.Trigger>
                                <Tooltip.Content>车辆{vehicleCount !== null ? `：${vehicleCount}` : ''}</Tooltip.Content>
                            </Tooltip>
                        </Tabs.Tab>
                        <Tabs.Tab id="nodes" data-testid="entities-tab-nodes" aria-label="节点">
                            <Tooltip>
                                <Tooltip.Trigger asChild>
                  <span className={styles.tabLabel}>
                    <MapPin size={14} aria-hidden/>
                      {nodeCount !== null ? (
                          <Chip size="sm" variant="secondary">
                              {nodeCount}
                          </Chip>
                      ) : null}
                  </span>
                                </Tooltip.Trigger>
                                <Tooltip.Content>节点{nodeCount !== null ? `：${nodeCount}` : ''}</Tooltip.Content>
                            </Tooltip>
                        </Tabs.Tab>
                        <Tabs.Tab id="plans" data-testid="entities-tab-plans" aria-label="方案树">
                            <Tooltip>
                                <Tooltip.Trigger asChild>
                  <span className={styles.tabLabel}>
                    <FolderTree size={14} aria-hidden/>
                      {planCount !== null ? (
                          <Chip size="sm" variant="secondary">
                              {planCount}
                          </Chip>
                      ) : null}
                  </span>
                                </Tooltip.Trigger>
                                <Tooltip.Content>方案树{planCount !== null ? `：${planCount}` : ''}</Tooltip.Content>
                            </Tooltip>
                        </Tabs.Tab>
                    </Tabs.List>

                    <Tabs.Panel id="items">
                        {itemsError ? <div style={{color: 'var(--danger)', fontSize: 12}}>{itemsError}</div> : null}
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
                        {vehiclesError ?
                            <div style={{color: 'var(--danger)', fontSize: 12}}>{vehiclesError}</div> : null}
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
                            {enabled && vehicles.length === 0 ?
                                <div className={styles.subtle}>暂无匹配车辆</div> : null}
                        </div>
                    </Tabs.Panel>

                    <Tabs.Panel id="nodes">
                        {nodesError ? <div style={{color: 'var(--danger)', fontSize: 12}}>{nodesError}</div> : null}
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

                    <Tabs.Panel id="plans">
                        {planTreeError ?
                            <div style={{color: 'var(--danger)', fontSize: 12}}>{planTreeError}</div> : null}
                        {!planTree ? (
                            <div
                                className={styles.subtle}>{enabled ? (planTreeQuery.isFetching ? '方案树加载中…' : '暂无方案树数据') : '未连接'}</div>
                        ) : planTree.plans.length === 0 ? (
                            <div className={styles.subtle}>暂无分类结果</div>
                        ) : (
                            <div className={styles.planTree} data-testid="plan-tree">
                                <Accordion allowsMultipleExpanded variant="surface">
                                    {planTree.plans.map((plan) => (
                                        <Accordion.Item id={String(plan.planType)} key={String(plan.planType)}>
                                            <Accordion.Heading>
                                                <Accordion.Trigger className={styles.planTrigger}
                                                                   data-testid={`plan-node-${String(plan.planType)}`}>
                                                    <span
                                                        className={styles.planTitle}>{planTypeLabel(plan.planType)}</span>
                                                    <Chip size="sm" variant="secondary">
                                                        {plan.totalCount}
                                                    </Chip>
                                                    <Accordion.Indicator/>
                                                </Accordion.Trigger>
                                            </Accordion.Heading>
                                            <Accordion.Panel>
                                                <Accordion.Body>
                                                    <Accordion allowsMultipleExpanded variant="default"
                                                               className={styles.planBuckets}>
                                                        {plan.buckets.map((bucket) => (
                                                            <Accordion.Item
                                                                id={`${String(plan.planType)}-${bucket.bucketId}`}
                                                                key={`${String(plan.planType)}-${bucket.bucketId}`}>
                                                                <Accordion.Heading>
                                                                    <Accordion.Trigger
                                                                        className={styles.bucketTrigger}
                                                                        data-testid={`plan-bucket-${String(plan.planType)}-${bucket.bucketId}`}
                                                                    >
                                                                        <span
                                                                            className={styles.bucketTitle}>{bucket.label}</span>
                                                                        <Chip size="sm" variant="secondary">
                                                                            {bucket.count}
                                                                        </Chip>
                                                                        <Accordion.Indicator/>
                                                                    </Accordion.Trigger>
                                                                </Accordion.Heading>
                                                                <Accordion.Panel>
                                                                    <Accordion.Body>
                                                                        <div className={styles.planItems}>
                                                                            {bucket.items.slice(0, 12).map((item) => (
                                                                                <Button
                                                                                    key={item.id}
                                                                                    size="sm"
                                                                                    variant={selectedItemId === item.id ? 'primary' : 'secondary'}
                                                                                    onPress={() => selectItem(item.id)}
                                                                                    className={styles.listButton}
                                                                                    data-testid={`plan-item-${item.id}`}
                                                                                >
                                          <span className={styles.planItemText} title={`#${item.id} ${item.title}`}>
                                            #{item.id} {item.title}
                                          </span>
                                                                                </Button>
                                                                            ))}
                                                                            {bucket.items.length > 12 ?
                                                                                <div className={styles.subtle}>更多请在
                                                                                    SQL 中查看</div> : null}
                                                                        </div>
                                                                    </Accordion.Body>
                                                                </Accordion.Panel>
                                                            </Accordion.Item>
                                                        ))}
                                                    </Accordion>
                                                </Accordion.Body>
                                            </Accordion.Panel>
                                        </Accordion.Item>
                                    ))}
                                </Accordion>
                            </div>
                        )}
                    </Tabs.Panel>
                </Tabs>
            </Card.Content>
        </HudCard>
    )
}
