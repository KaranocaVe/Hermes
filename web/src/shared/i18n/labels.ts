export function connectionStatusLabel(status: string) {
  if (status === 'connected') return '已连接'
  if (status === 'connecting') return '连接中'
  if (status === 'error') return '异常'
  if (status === 'disconnected') return '未连接'
  return status
}

export function planTypeLabel(planType: string) {
  if (planType === 'FASTEST') return '最短时间'
  if (planType === 'CHEAPEST') return '最低成本'
  if (planType === 'BEST') return '综合最优'
  if (planType === 'AIR_ONLY') return '航空优先'
  return planType
}

export function itemStatusLabel(status: string) {
  if (status === 'created') return '已创建'
  if (status === 'assigned') return '已分配'
  if (status === 'in_transit') return '运输中'
  if (status === 'delivered') return '已送达'
  if (status === 'cancelled') return '已取消'
  return status
}

export function vehicleStatusLabel(status: string) {
  if (status === 'idle') return '空闲'
  if (status === 'to_pickup') return '前往取货'
  if (status === 'delivering') return '配送中'
  if (status === 'stuck') return '受阻'
  if (status === 'faulted') return '故障'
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
  if (category === 'medical') return '医疗'
  if (category === 'venue') return '场馆'
  if (category === 'relief') return '应急'
  return category
}

export function eventTypeLabel(eventType: string) {
  if (eventType === 'RoadClosure') return '封路'
  if (eventType === 'SpeedLimit') return '限速/拥堵'
  if (eventType === 'PriorityLane') return '优先通道'
  if (eventType === 'NoFlyZone') return '禁飞区'
  if (eventType === 'NewOrders') return '新增订单'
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
