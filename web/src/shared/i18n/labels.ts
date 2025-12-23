/** 简单的 label 映射：把协议/状态码转换为中文 UI 文案。 */
import {
    ITEM_CATEGORIES,
    ITEM_STATUSES,
    NETWORK_EVENT_TYPES,
    PLAN_TYPES,
    VEHICLE_STATUSES
} from '@/shared/domain/constants'

export function connectionStatusLabel(status: string) {
    if (status === 'connected') return '已连接'
    if (status === 'connecting') return '连接中'
    if (status === 'error') return '异常'
    if (status === 'disconnected') return '未连接'
    return status
}

export function planTypeLabel(planType: string) {
    if (planType === PLAN_TYPES.FASTEST) return '最短时间'
    if (planType === PLAN_TYPES.CHEAPEST) return '最低成本'
    if (planType === PLAN_TYPES.BEST) return '综合最优'
    if (planType === PLAN_TYPES.AIR_ONLY) return '航空优先'
    return planType
}

export function itemStatusLabel(status: string) {
    if (status === ITEM_STATUSES.CREATED) return '已创建'
    if (status === ITEM_STATUSES.ASSIGNED) return '已分配'
    if (status === ITEM_STATUSES.IN_TRANSIT) return '运输中'
    if (status === ITEM_STATUSES.DELIVERED) return '已送达'
    if (status === ITEM_STATUSES.CANCELLED) return '已取消'
    return status
}

export function vehicleStatusLabel(status: string) {
    if (status === VEHICLE_STATUSES.IDLE) return '空闲'
    if (status === VEHICLE_STATUSES.TO_PICKUP) return '前往取货'
    if (status === VEHICLE_STATUSES.DELIVERING) return '配送中'
    if (status === VEHICLE_STATUSES.STUCK) return '受阻'
    if (status === VEHICLE_STATUSES.FAULTED) return '故障'
    return status
}

export function vehicleTypeLabel(vehicleType: string) {
    if (vehicleType === 'van') return '面包车'
    if (vehicleType === 'truck') return '卡车'
    if (vehicleType === 'bike') return '骑手'
    if (vehicleType === 'drone') return '无人机'
    return vehicleType
}

export function itemCategoryLabel(category: string) {
    if (category === ITEM_CATEGORIES.MEDICAL) return '医疗'
    if (category === ITEM_CATEGORIES.VENUE) return '场馆'
    if (category === ITEM_CATEGORIES.RELIEF) return '应急'
    return category
}

export function eventTypeLabel(eventType: string) {
    if (eventType === NETWORK_EVENT_TYPES.ROAD_CLOSURE) return '封路'
    if (eventType === NETWORK_EVENT_TYPES.SPEED_LIMIT) return '限速/拥堵'
    if (eventType === NETWORK_EVENT_TYPES.PRIORITY_LANE) return '优先通道'
    if (eventType === NETWORK_EVENT_TYPES.NO_FLY_ZONE) return '禁飞区'
    if (eventType === NETWORK_EVENT_TYPES.NEW_ORDERS) return '新增订单'
    return eventType
}

export function nodeKindLabel(kind: string) {
    if (kind === 'warehouse') return '仓库'
    if (kind === 'hospital') return '医院'
    if (kind === 'venue') return '场馆'
    if (kind === 'relief') return '应急点'
    if (kind === 'drone_pad') return '无人机起降点'
    if (kind === 'hub') return '集散点'
    if (kind === 'shelter') return '安置点'
    if (kind === 'service') return '维修点'
    return kind
}

export function yesNoLabel(value: boolean) {
    return value ? '是' : '否'
}
