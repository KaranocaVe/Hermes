/** 领域字符串常量：与后端字符串契约保持一致（plan/status/category/eventType）。 */
export const PLAN_TYPES = {
    FASTEST: 'FASTEST',
    CHEAPEST: 'CHEAPEST',
    BEST: 'BEST',
    AIR_ONLY: 'AIR_ONLY',
} as const

export const ITEM_STATUSES = {
    CREATED: 'created',
    ASSIGNED: 'assigned',
    IN_TRANSIT: 'in_transit',
    DELIVERED: 'delivered',
    CANCELLED: 'cancelled',
} as const

export const VEHICLE_STATUSES = {
    IDLE: 'idle',
    TO_PICKUP: 'to_pickup',
    DELIVERING: 'delivering',
    STUCK: 'stuck',
    FAULTED: 'faulted',
} as const

export const ITEM_CATEGORIES = {
    MEDICAL: 'medical',
    VENUE: 'venue',
    RELIEF: 'relief',
} as const

export const NETWORK_EVENT_TYPES = {
    ROAD_CLOSURE: 'RoadClosure',
    SPEED_LIMIT: 'SpeedLimit',
    PRIORITY_LANE: 'PriorityLane',
    NO_FLY_ZONE: 'NoFlyZone',
    NEW_ORDERS: 'NewOrders',
} as const
