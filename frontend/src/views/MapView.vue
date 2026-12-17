<script setup>
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, onUnmounted, ref, watch } from 'vue'
import { api } from '../api'
import StatusBadge from '../components/StatusBadge.vue'

const props = defineProps({ mapData: { type: Object, default: () => ({}) } })
const emit = defineEmits(['notify'])
const selectedRoute = ref(null)
const playbackActive = ref(false)
const playbackPlaying = ref(false)
const playbackElapsedMs = ref(0)
const playbackSpeed = ref(0.5)
let playbackFrame = null
let playbackLastTimestamp = null
const hoveredNode = ref(null)
const width = 920
const height = 880
const padding = 36
const colors = ['#2ec9b4', '#5f95ea', '#a383e0', '#e0a83a', '#46c07c', '#e2675e']

const nodes = computed(() => props.mapData.nodes || [])
const edges = computed(() => props.mapData.edges || [])
const agvs = computed(() => props.mapData.agvs || [])
const routes = computed(() => props.mapData.active_routes || [])
const executingRoutes = computed(() => routes.value.filter((item) => ['assigned', 'in_progress'].includes(item.status)))
const onlineAgvs = computed(() => agvs.value.filter((item) => !['offline', 'error'].includes(item.status)))
const averageBattery = computed(() => {
  if (!agvs.value.length) return 0
  return Math.round(agvs.value.reduce((total, item) => total + Number(item.battery_percent || 0), 0) / agvs.value.length)
})
const selectedWorkOrderId = ref('')
const routeGroups = computed(() => {
  const grouped = new Map()
  for (const route of executingRoutes.value) {
    const key = String(route.work_order_id || `unlinked-${route.production_plan_id || 'none'}`)
    if (!grouped.has(key)) {
      grouped.set(key, {
        id: key,
        work_order_id: route.work_order_id,
        work_order_no: route.work_order_no || '未关联工单',
        production_plan_no: route.production_plan_no || '',
        routes: [],
      })
    }
    grouped.get(key).routes.push(route)
  }
  return [...grouped.values()]
    .map((group) => ({ ...group, routes: group.routes.sort(compareRoutes) }))
    .sort((left, right) => left.work_order_no.localeCompare(right.work_order_no, 'zh-CN'))
})
const selectedRouteGroup = computed(
  () => routeGroups.value.find((group) => group.id === selectedWorkOrderId.value) || null,
)
const selectedRouteDetail = computed(
  () => executingRoutes.value.find((route) => route.task_id === selectedRoute.value) || null,
)
const visibleRoutes = computed(() => selectedRouteDetail.value ? [selectedRouteDetail.value] : [])
const playbackRoutes = computed(() => selectedRouteGroup.value?.routes || [])
const displayedRoutes = computed(() => playbackActive.value ? playbackRoutes.value : visibleRoutes.value)
const playbackDurations = computed(() => playbackRoutes.value.map((route) => {
  const nodeCount = route.route?.nodes?.length || 2
  return Math.max(1400, Math.min(3800, 800 + nodeCount * 85))
}))
const playbackTotalMs = computed(() => playbackDurations.value.reduce((total, value) => total + value, 0))
const playbackState = computed(() => {
  if (!playbackRoutes.value.length) return { index: 0, routeProgress: 0 }
  let elapsed = Math.max(0, Math.min(playbackElapsedMs.value, playbackTotalMs.value || 0))
  for (let index = 0; index < playbackDurations.value.length; index += 1) {
    const duration = playbackDurations.value[index]
    if (elapsed <= duration || index === playbackDurations.value.length - 1) {
      return { index, routeProgress: duration ? Math.min(elapsed / duration, 1) : 1 }
    }
    elapsed -= duration
  }
  return { index: playbackRoutes.value.length - 1, routeProgress: 1 }
})
const playbackCurrentRoute = computed(() => playbackRoutes.value[playbackState.value.index] || null)
const playbackMarker = computed(() => {
  if (!playbackActive.value || !playbackCurrentRoute.value) return null
  const position = positionAlongRoute(playbackCurrentRoute.value, playbackState.value.routeProgress)
  if (!position) return null
  return {
    ...position,
    color: routeColor(playbackState.value.index),
    stage: playbackStage(playbackCurrentRoute.value, playbackState.value.routeProgress),
  }
})
const shownRouteDetail = computed(() => (
  playbackActive.value && playbackCurrentRoute.value ? playbackCurrentRoute.value : selectedRouteDetail.value
))
const playbackPercent = computed(() => {
  if (!playbackTotalMs.value) return 0
  return Math.min(100, Math.round((playbackElapsedMs.value / playbackTotalMs.value) * 100))
})
const obstacles = computed(() => props.mapData.obstacles || [])
const nodeMap = computed(() => Object.fromEntries(nodes.value.map((node) => [node.id, node])))
const extent = computed(() => {
  const nodeXs = nodes.value.map((node) => node.x)
  const nodeYs = nodes.value.map((node) => node.y)
  const obstacleXs = obstacles.value.map((item) => item.x + item.width)
  const obstacleYs = obstacles.value.map((item) => item.y + item.height)
  const rawMinX = Math.min(...nodeXs, ...obstacleXs, 0)
  const rawMaxX = Math.max(...nodeXs, ...obstacleXs, 1)
  const rawMinY = Math.min(...nodeYs, ...obstacleYs, 0)
  const rawMaxY = Math.max(...nodeYs, ...obstacleYs, 1)
  return {
    minX: rawMinX - 0.5,
    maxX: rawMaxX + 0.5,
    minY: rawMinY - 0.5,
    maxY: rawMaxY + 0.5,
  }
})

const gridXs = computed(() => {
  const count = Math.round(extent.value.maxX - extent.value.minX)
  return Array.from({ length: count + 1 }, (_, index) => extent.value.minX + index)
})
const gridYs = computed(() => {
  const count = Math.round(extent.value.maxY - extent.value.minY)
  return Array.from({ length: count + 1 }, (_, index) => extent.value.minY + index)
})

const hoverTooltip = computed(() => {
  const node = hoveredNode.value
  if (!node) return null
  const label = node.name ? `${node.code} · ${node.name}` : node.code
  // 11px 字号下全角字符约 11px、半角约 6.4px，再加左右内边距
  const fullWidth = /[\u2e80-\u9fff\uff00-\uffef]/
  const textWidth = [...label].reduce(
    (sum, char) => sum + (fullWidth.test(char) ? 11 : 6.4),
    0,
  )
  const boxWidth = Math.max(150, Math.round(textWidth) + 24)
  const anchor = point(node.id)
  return {
    label,
    width: boxWidth,
    // 贴边时向内收，避免 tooltip 被 viewBox 裁掉
    x: Math.min(Math.max(anchor.x + 12, padding), width - boxWidth - 4),
    y: Math.min(Math.max(anchor.y - 42, 4), height - 34),
  }
})

const startNodeId = ref('')
const endNodeId = ref('')
const plannerAgvId = ref('')
const pathResult = ref(null)
const pathPlanning = ref(false)

watch([routeGroups, selectedWorkOrderId], ([groups, workOrderId]) => {
  if (!groups.length) {
    selectedWorkOrderId.value = ''
    selectedRoute.value = null
    return
  }
  if (!groups.some((group) => group.id === workOrderId)) {
    selectedWorkOrderId.value = groups[0].id
    return
  }
  const group = groups.find((item) => item.id === workOrderId)
  if (!group.routes.some((route) => route.task_id === selectedRoute.value)) {
    selectedRoute.value = group.routes[0]?.task_id || null
  }
}, { immediate: true })

watch(nodes, (items) => {
  if (!items.length) return
  if (!startNodeId.value) startNodeId.value = items.find((item) => item.code === 'S2')?.id || items[0].id
  if (!endNodeId.value) endNodeId.value = items.find((item) => item.code === 'S6')?.id || items[items.length - 1].id
}, { immediate: true })

function coordinatePoint(x, y) {
  const { minX, maxX, minY, maxY } = extent.value
  return {
    x: padding + ((x - minX) / Math.max(maxX - minX, 1)) * (width - padding * 2),
    y: height - padding - ((y - minY) / Math.max(maxY - minY, 1)) * (height - padding * 2),
  }
}

// 一条任务路线 = 空驶段（AGV 当前 → 取货点）+ 载货段（取货点 → 放货点）
// 拆分后地图上就能一眼看出哪段是空跑、哪段是拉货
function routeParts(route) {
  const nodes = route?.route?.nodes || []
  const legs = route?.route?.legs || []
  const pickup = route?.pickup_node ?? route?.route?.pickup_node
  const index = nodes.indexOf(pickup)
  const cut = index > 0 ? index : 0
  const sum = (from, to) => legs.slice(from, to).reduce((total, leg) => total + (Number(leg.distance) || 0), 0)
  return {
    deadheadNodes: cut > 0 ? nodes.slice(0, cut + 1) : [],
    loadedNodes: nodes.slice(cut),
    deadheadMeters: Math.round(sum(0, cut)),
    loadedMeters: Math.round(sum(cut, legs.length)),
    startNode: route?.route?.start_node ?? nodes[0],
    pickupNode: pickup,
    dropoffNode: route?.dropoff_node ?? route?.route?.dropoff_node,
  }
}

function point(nodeId) {
  const node = nodeMap.value[nodeId]
  if (!node) return { x: 0, y: 0 }
  return coordinatePoint(node.x, node.y)
}

function points(path) {
  return (path || []).map((id) => point(id)).map((item) => item.x + ',' + item.y).join(' ')
}

function positionAlongRoute(route, progress) {
  const path = (route?.route?.nodes || []).map((id) => point(id)).filter((item) => item.x || item.y)
  if (!path.length) return null
  if (path.length === 1) return { ...path[0], segmentIndex: 0, heading: 0 }
  const ratio = Math.max(0, Math.min(1, Number(progress) || 0))
  const segments = path.slice(1).map((end, index) => {
    const start = path[index]
    return { start, end, length: Math.hypot(end.x - start.x, end.y - start.y) }
  })
  const totalLength = segments.reduce((total, segment) => total + segment.length, 0)
  if (!totalLength) return { ...path[0], segmentIndex: 0, heading: 0 }
  let remaining = ratio * totalLength
  for (let index = 0; index < segments.length; index += 1) {
    const segment = segments[index]
    if (remaining <= segment.length || index === segments.length - 1) {
      const localRatio = segment.length ? Math.min(remaining / segment.length, 1) : 1
      return {
        x: segment.start.x + (segment.end.x - segment.start.x) * localRatio,
        y: segment.start.y + (segment.end.y - segment.start.y) * localRatio,
        segmentIndex: index,
        heading: Math.atan2(segment.end.y - segment.start.y, segment.end.x - segment.start.x) * 180 / Math.PI + 90,
      }
    }
    remaining -= segment.length
  }
  return { ...path[path.length - 1], segmentIndex: segments.length - 1, heading: 0 }
}

function playbackStage(route, progress) {
  const routeNodes = route?.route?.nodes || []
  const pickup = route?.pickup_node ?? route?.route?.pickup_node
  const pickupIndex = Math.max(0, routeNodes.indexOf(pickup))
  const segmentPosition = progress * Math.max(routeNodes.length - 1, 1)
  if (progress >= 0.995) return '已到达放货点'
  if (pickupIndex > 0 && segmentPosition < pickupIndex) return '空驶前往取货点'
  if (segmentPosition < pickupIndex + 0.45) return '正在取货'
  return '载货前往放货点'
}

function routePlaybackClass(index) {
  if (!playbackActive.value) return ''
  if (index < playbackState.value.index) return 'route-completed'
  if (index === playbackState.value.index) return 'route-playing'
  return 'route-upcoming'
}

function routeMarkVisible(index) {
  return !playbackActive.value || index === playbackState.value.index
}

function playbackTick(timestamp) {
  if (!playbackPlaying.value) return
  if (playbackLastTimestamp === null) playbackLastTimestamp = timestamp
  const delta = Math.min(timestamp - playbackLastTimestamp, 120) * playbackSpeed.value
  playbackLastTimestamp = timestamp
  playbackElapsedMs.value = Math.min(playbackTotalMs.value, playbackElapsedMs.value + delta)
  if (playbackElapsedMs.value >= playbackTotalMs.value) {
    playbackPlaying.value = false
    playbackLastTimestamp = null
    playbackFrame = null
    return
  }
  playbackFrame = window.requestAnimationFrame(playbackTick)
}

function playPlayback() {
  if (!playbackRoutes.value.length) return
  if (!playbackActive.value || playbackElapsedMs.value >= playbackTotalMs.value) {
    playbackElapsedMs.value = 0
  }
  playbackActive.value = true
  playbackPlaying.value = true
  playbackLastTimestamp = null
  if (playbackFrame) window.cancelAnimationFrame(playbackFrame)
  playbackFrame = window.requestAnimationFrame(playbackTick)
}

function pausePlayback() {
  playbackPlaying.value = false
  playbackLastTimestamp = null
  if (playbackFrame) window.cancelAnimationFrame(playbackFrame)
  playbackFrame = null
}

function togglePlayback() {
  if (playbackPlaying.value) pausePlayback()
  else playPlayback()
}

function restartPlayback() {
  playbackActive.value = false
  playbackPlaying.value = false
  playbackElapsedMs.value = 0
  playbackLastTimestamp = null
  if (playbackFrame) window.cancelAnimationFrame(playbackFrame)
  playbackFrame = null
  playPlayback()
}

function resetPlayback() {
  playbackActive.value = false
  playbackPlaying.value = false
  playbackElapsedMs.value = 0
  playbackLastTimestamp = null
  if (playbackFrame) window.cancelAnimationFrame(playbackFrame)
  playbackFrame = null
}

function obstacleRect(item) {
  const topLeft = coordinatePoint(item.x, item.y)
  const bottomRight = coordinatePoint(item.x + item.width, item.y + item.height)
  return {
    x: Math.min(topLeft.x, bottomRight.x) + 6,
    y: Math.min(topLeft.y, bottomRight.y) + 6,
    width: Math.max(Math.abs(bottomRight.x - topLeft.x) - 12, 8),
    height: Math.max(Math.abs(bottomRight.y - topLeft.y) - 12, 8),
  }
}

function nodeColor(type) {
  return { parking: '#7f9a8b', pickup: '#2f9e63', dropoff: '#c98f1c', charging: '#7a55c0', intersection: '#6d8a7c' }[type] || '#6d8a7c'
}

function routeColor(index) {
  return colors[index % colors.length]
}

function sameRouteNode(route, left, right) {
  return left != null && right != null && String(left) === String(right)
}

function routeLabelText(route, role) {
  if (role === 'start') return '出发'
  if (role === 'dropoff') return '放货'
  const start = route?.route?.start_node ?? route?.route?.nodes?.[0]
  return sameRouteNode(route, start, route?.pickup_node) ? '出发 / 取货' : '取货'
}

function routeLabelPosition(route, nodeId, role) {
  const anchor = point(nodeId)
  const nodes = route?.route?.nodes || []
  const nodeIndex = nodes.indexOf(nodeId)
  const neighborIndex = role === 'dropoff'
    ? (nodeIndex > 0 ? nodeIndex - 1 : nodeIndex + 1)
    : (nodeIndex < nodes.length - 1 ? nodeIndex + 1 : nodeIndex - 1)
  const neighbor = nodes[neighborIndex] != null ? point(nodes[neighborIndex]) : anchor
  const horizontalRoute = Math.abs(neighbor.x - anchor.x) >= Math.abs(neighbor.y - anchor.y)
  const combined = role === 'pickup' && routeLabelText(route, role) === '出发 / 取货'
  const boxWidth = combined ? 112 : 68
  const boxHeight = 28
  const offset = 22
  let x
  let y
  if (role === 'pickup') {
    const placeBelow = anchor.y < height - 100
    y = placeBelow ? anchor.y + offset : anchor.y - offset - boxHeight
    if (horizontalRoute) {
      x = anchor.x - boxWidth / 2
    } else {
      const placeRight = anchor.x < width - boxWidth - offset - 8
      x = placeRight ? anchor.x + offset : anchor.x - offset - boxWidth
    }
  } else if (horizontalRoute) {
    x = anchor.x - boxWidth / 2
    y = anchor.y < 120 ? anchor.y + offset : anchor.y - offset - boxHeight
  } else {
    const placeRight = anchor.x < width - boxWidth - offset - 8
    x = placeRight ? anchor.x + offset : anchor.x - offset - boxWidth
    y = anchor.y - boxHeight / 2
  }
  x = Math.max(4, Math.min(width - boxWidth - 4, x))
  y = Math.max(4, Math.min(height - boxHeight - 4, y))
  return {
    box: { x, y, width: boxWidth, height: boxHeight, rx: 7 },
    textX: x + boxWidth / 2,
    textY: y + 19,
    line: {
      x1: anchor.x,
      y1: anchor.y,
      x2: Math.max(x, Math.min(anchor.x, x + boxWidth)),
      y2: Math.max(y, Math.min(anchor.y, y + boxHeight)),
    },
  }
}

function routeText(route) {
  return (route.route?.nodes || []).map((id) => nodeMap.value[id]?.code || id).join(' -> ')
}

function compareRoutes(left, right) {
  const leftStart = left.scheduled_start ? new Date(left.scheduled_start).getTime() : Number.MAX_SAFE_INTEGER
  const rightStart = right.scheduled_start ? new Date(right.scheduled_start).getTime() : Number.MAX_SAFE_INTEGER
  return (
    leftStart - rightStart
    || (left.dispatch_order || Number.MAX_SAFE_INTEGER) - (right.dispatch_order || Number.MAX_SAFE_INTEGER)
    || (left.sequence_number || Number.MAX_SAFE_INTEGER) - (right.sequence_number || Number.MAX_SAFE_INTEGER)
    || left.task_id - right.task_id
  )
}

function selectRoute(route) {
  resetPlayback()
  selectedRoute.value = route.task_id
  pathResult.value = null
}

watch(selectedWorkOrderId, () => resetPlayback())

async function planPath() {
  if (!startNodeId.value || !endNodeId.value) return
  pathPlanning.value = true
  try {
    pathResult.value = await api.planPath({
      start_node_id: Number(startNodeId.value),
      end_node_id: Number(endNodeId.value),
      agv_id: plannerAgvId.value ? Number(plannerAgvId.value) : null,
    })
    selectedRoute.value = null
    resetPlayback()
  } catch (error) {
    emit('notify', { message: error.message, type: 'error' })
  } finally {
    pathPlanning.value = false
  }
}

function clearPath() {
  pathResult.value = null
}

onUnmounted(() => resetPlayback())
</script>

<template>
  <div class="map-layout map-layout-wide">
    <section class="panel map-stage-panel">
      <div class="panel-head">
        <div><div class="panel-title">仓库障碍地图与路径规划</div></div>
        <div class="toolbar-right">
          <RouterLink class="btn btn-sm btn-primary" to="/twin">进入三维孪生</RouterLink>
          <span v-if="selectedRouteGroup" class="tag">{{ selectedRouteGroup.work_order_no }}</span>
          <span v-if="shownRouteDetail" class="tag">调度顺序 #{{ shownRouteDetail.dispatch_order || selectedRouteGroup.routes.indexOf(shownRouteDetail) + 1 }}</span>
          <span class="tag">节点 {{ nodes.length }}</span><span class="tag">道路 {{ edges.length }}</span><span class="tag">障碍 {{ obstacles.length }}</span>
        </div>
      </div>
      <div class="panel-body">
        <div v-if="selectedRouteGroup?.routes?.length" class="workorder-playback">
          <div class="playback-head">
            <div class="playback-copy">
              <strong>工单全程运输动画</strong>
              <span>{{ selectedRouteGroup.work_order_no }} · {{ playbackRoutes.length }} 段运输任务</span>
            </div>
            <div class="playback-actions">
              <button class="btn btn-primary btn-sm" type="button" @click="togglePlayback">
                {{ playbackPlaying ? '暂停动画' : playbackActive && playbackPercent < 100 ? '继续播放' : '播放全程' }}
              </button>
              <button class="btn btn-sm" type="button" @click="restartPlayback">重新播放</button>
              <select v-model.number="playbackSpeed" class="select select-sm playback-speed" aria-label="动画速度">
                <option :value="0.5">1×</option>
                <option :value="1">2×</option>
                <option :value="1.5">3×</option>
                <option :value="2">4×</option>
              </select>
            </div>
          </div>
          <div v-if="playbackActive" class="playback-status">
            <div class="playback-current">
              <span>当前任务</span>
              <strong class="mono">{{ playbackCurrentRoute?.task_no || '--' }}</strong>
              <small>{{ playbackCurrentRoute?.agv_code || '未分配' }} · {{ playbackMarker?.stage || '准备播放' }}</small>
            </div>
            <div class="playback-progress-wrap">
              <div class="playback-progress-track"><span :style="{ width: `${playbackPercent}%` }"></span></div>
              <div class="playback-progress-meta">
                <span>第 {{ playbackState.index + 1 }} / {{ playbackRoutes.length }} 段</span>
                <strong>{{ playbackPercent }}%</strong>
              </div>
            </div>
          </div>
          <p v-else class="playback-hint">从 AGV 出发开始，连续播放该工单全部任务的空驶、取货、载货和放货过程。</p>
        </div>
        <div class="map-workbench">
          <aside class="map-data-rail map-data-rail-left" aria-label="现场摘要">
            <div class="map-rail-heading">
              <span>LIVE FLOOR</span>
              <strong>现场摘要</strong>
            </div>
            <div class="map-rail-kpis">
              <div><span>活动路线</span><strong>{{ executingRoutes.length }}</strong></div>
              <div><span>在线车辆</span><strong>{{ onlineAgvs.length }}/{{ agvs.length }}</strong></div>
              <div><span>平均电量</span><strong>{{ averageBattery }}%</strong></div>
            </div>
            <div class="map-rail-section">
              <div class="map-rail-title">车辆状态</div>
              <div class="map-agv-list">
                <div v-for="agv in agvs" :key="agv.id" class="map-agv-row">
                  <span class="map-agv-dot" :class="agv.status"></span>
                  <div><strong>{{ agv.code }}</strong><small>{{ agv.current_node_detail?.code || '--' }}</small></div>
                  <span>{{ agv.battery_percent }}%</span>
                </div>
              </div>
            </div>
            <div class="map-rail-section map-rail-legend">
              <div class="map-rail-title">地图图例</div>
              <span><i class="legend-line loaded"></i>载货路线</span>
              <span><i class="legend-line deadhead"></i>空驶路线</span>
              <span><i class="legend-dot pickup"></i>取货节点</span>
              <span><i class="legend-dot dropoff"></i>放货节点</span>
            </div>
          </aside>

          <div class="map-canvas warehouse-map">
          <svg :viewBox="`0 0 ${width} ${height}`" preserveAspectRatio="xMidYMid meet" role="img" aria-label="AGV 路径规划地图">
            <defs>
              <g id="agv-vehicle-model">
                <rect class="agv-vehicle-body" x="-14" y="-17" width="28" height="34" rx="7" />
                <rect class="agv-vehicle-deck" x="-9" y="-12" width="18" height="23" rx="4" />
                <rect class="agv-vehicle-wheel" x="-17" y="-14" width="4" height="8" rx="2" />
                <rect class="agv-vehicle-wheel" x="-17" y="6" width="4" height="8" rx="2" />
                <rect class="agv-vehicle-wheel" x="13" y="-14" width="4" height="8" rx="2" />
                <rect class="agv-vehicle-wheel" x="13" y="6" width="4" height="8" rx="2" />
                <circle class="agv-vehicle-sensor" cx="0" cy="-8" r="3.2" />
                <path class="agv-vehicle-arrow" d="M0 -15 L4.5 -8 H-4.5 Z" />
                <circle class="agv-vehicle-light" cx="9" cy="12" r="2.2" />
              </g>
            </defs>
            <line v-for="x in gridXs" :key="`v-${x}`" class="map-grid-line" :x1="coordinatePoint(x, extent.minY).x" :y1="coordinatePoint(x, extent.minY).y" :x2="coordinatePoint(x, extent.maxY).x" :y2="coordinatePoint(x, extent.maxY).y" />
            <line v-for="y in gridYs" :key="`h-${y}`" class="map-grid-line" :x1="coordinatePoint(extent.minX, y).x" :y1="coordinatePoint(extent.minX, y).y" :x2="coordinatePoint(extent.maxX, y).x" :y2="coordinatePoint(extent.maxX, y).y" />
            <line v-for="edge in edges" :key="edge.id" class="map-edge" :x1="point(edge.start_node).x" :y1="point(edge.start_node).y" :x2="point(edge.end_node).x" :y2="point(edge.end_node).y" />
            <rect v-for="item in obstacles" :key="item.id" class="map-obstacle" v-bind="obstacleRect(item)" rx="3" />
            <g v-for="(route, index) in displayedRoutes" :key="route.task_id" class="route-group" :class="routePlaybackClass(index)">
              <!-- 空驶段：AGV 当前位置 → 取货点（虚线） -->
              <polyline
                v-if="routeParts(route).deadheadNodes.length"
                class="map-route-deadhead"
                :points="points(routeParts(route).deadheadNodes)"
                :style="{ stroke: routeColor(index) }"
              />
              <!-- 载货段：取货点 → 放货点（实线 + 流动） -->
              <polyline
                class="map-route route-selected"
                :points="points(routeParts(route).loadedNodes)"
                :style="{ stroke: routeColor(index), color: routeColor(index) }"
              />
              <!-- 关键点标注 -->
              <g v-if="routeParts(route).startNode && routeMarkVisible(index)" class="route-mark">
                <circle :cx="point(routeParts(route).startNode).x" :cy="point(routeParts(route).startNode).y" r="7"
                        fill="none" :stroke="routeColor(index)" stroke-width="2.5" />
                <template v-if="!sameRouteNode(route, routeParts(route).startNode, routeParts(route).pickupNode)">
                  <line class="route-label-line" v-bind="routeLabelPosition(route, routeParts(route).startNode, 'start').line" />
                  <rect class="route-label-bg" v-bind="routeLabelPosition(route, routeParts(route).startNode, 'start').box" />
                  <text :x="routeLabelPosition(route, routeParts(route).startNode, 'start').textX"
                        :y="routeLabelPosition(route, routeParts(route).startNode, 'start').textY"
                        text-anchor="middle" class="route-label-text">{{ routeLabelText(route, 'start') }}</text>
                </template>
              </g>
              <g v-if="routeParts(route).pickupNode && routeMarkVisible(index)" class="route-mark">
                <rect :x="point(routeParts(route).pickupNode).x - 6" :y="point(routeParts(route).pickupNode).y - 6"
                      width="12" height="12" rx="3" fill="#55e08c" stroke="#04150c" stroke-width="2" />
                <line class="route-label-line" v-bind="routeLabelPosition(route, routeParts(route).pickupNode, 'pickup').line" />
                <rect class="route-label-bg" v-bind="routeLabelPosition(route, routeParts(route).pickupNode, 'pickup').box" />
                <text :x="routeLabelPosition(route, routeParts(route).pickupNode, 'pickup').textX"
                      :y="routeLabelPosition(route, routeParts(route).pickupNode, 'pickup').textY"
                      text-anchor="middle" class="route-label-text">{{ routeLabelText(route, 'pickup') }}</text>
              </g>
              <g v-if="routeParts(route).dropoffNode && routeMarkVisible(index)" class="route-mark">
                <rect :x="point(routeParts(route).dropoffNode).x - 6" :y="point(routeParts(route).dropoffNode).y - 6"
                      width="12" height="12" rx="3" fill="#f3c04b" stroke="#04150c" stroke-width="2" />
                <line class="route-label-line" v-bind="routeLabelPosition(route, routeParts(route).dropoffNode, 'dropoff').line" />
                <rect class="route-label-bg" v-bind="routeLabelPosition(route, routeParts(route).dropoffNode, 'dropoff').box" />
                <text :x="routeLabelPosition(route, routeParts(route).dropoffNode, 'dropoff').textX"
                      :y="routeLabelPosition(route, routeParts(route).dropoffNode, 'dropoff').textY"
                      text-anchor="middle" class="route-label-text">{{ routeLabelText(route, 'dropoff') }}</text>
              </g>
            </g>
            <g v-if="playbackMarker" class="playback-marker" :style="{ color: playbackMarker.color }">
              <g :transform="`translate(${playbackMarker.x} ${playbackMarker.y}) rotate(${playbackMarker.heading || 0})`">
                <use href="#agv-vehicle-model" />
              </g>
              <text :x="playbackMarker.x" :y="playbackMarker.y - 27" text-anchor="middle" class="playback-marker-label">
                {{ playbackCurrentRoute?.agv_code || 'AGV' }}
              </text>
            </g>
            <polyline v-if="pathResult" class="map-route manual-route" :points="points(pathResult.route.nodes)" />
            <g v-for="node in nodes" :key="node.id" class="map-node-group" @mouseenter="hoveredNode = node" @mouseleave="hoveredNode = null">
              <circle class="map-node-hit" :cx="point(node.id).x" :cy="point(node.id).y" r="11" />
              <circle class="map-node" :cx="point(node.id).x" :cy="point(node.id).y" :r="node.node_type === 'intersection' ? 3 : 10" :fill="nodeColor(node.node_type)" />
              <text v-if="node.node_type !== 'intersection'" class="map-node-label" :x="point(node.id).x" :y="point(node.id).y + 23" text-anchor="middle">{{ node.code }}</text>
            </g>
            <g v-if="pathResult" class="planner-endpoints">
              <circle :cx="point(pathResult.route.nodes[0]).x" :cy="point(pathResult.route.nodes[0]).y" r="15" fill="none" stroke="var(--green)" stroke-width="4" />
              <circle :cx="point(pathResult.route.nodes[pathResult.route.nodes.length - 1]).x" :cy="point(pathResult.route.nodes[pathResult.route.nodes.length - 1]).y" r="15" fill="none" stroke="var(--red)" stroke-width="4" />
            </g>
            <g
              v-for="(agv, index) in agvs"
              :key="agv.id"
              class="map-agv"
              :transform="`translate(${point(agv.current_node).x + (index % 2) * 14 - 7} ${point(agv.current_node).y - 8 - Math.floor(index / 2) * 16})`"
            >
              <use href="#agv-vehicle-model" />
              <text class="map-agv-label" x="0" y="-24" text-anchor="middle">{{ agv.code }}</text>
            </g>
            <g v-if="hoverTooltip" class="map-node-tooltip" pointer-events="none">
              <rect :x="hoverTooltip.x" :y="hoverTooltip.y" :width="hoverTooltip.width" height="30" rx="6" />
              <text :x="hoverTooltip.x + 10" :y="hoverTooltip.y + 19">{{ hoverTooltip.label }}</text>
            </g>
          </svg>
          </div>

          <aside class="map-data-rail map-data-rail-right" aria-label="当前路线详情">
            <div class="map-rail-heading">
              <span>ACTIVE ROUTE</span>
              <strong>当前路线</strong>
            </div>
            <template v-if="selectedRouteDetail">
              <div class="map-route-focus">
                <span>{{ selectedRouteGroup?.work_order_no || '未关联工单' }}</span>
                <strong class="mono">{{ selectedRouteDetail.task_no }}</strong>
                <StatusBadge :status="selectedRouteDetail.status" :label="selectedRouteDetail.status === 'in_progress' ? '执行中' : '已分配'" />
              </div>
              <div class="map-rail-kpis route-kpis">
                <div><span>执行车辆</span><strong>{{ selectedRouteDetail.agv_code || '--' }}</strong></div>
                <div><span>总里程</span><strong>{{ selectedRouteDetail.total_distance || 0 }}m</strong></div>
                <div><span>预计耗时</span><strong>{{ selectedRouteDetail.estimated_duration || 0 }}s</strong></div>
              </div>
              <div class="map-rail-section">
                <div class="map-rail-title">路线节点</div>
                <div class="map-route-code">{{ routeText(selectedRouteDetail) || '暂无路径' }}</div>
              </div>
              <div class="map-rail-section route-progress">
                <div><span>空驶</span><strong>{{ routeParts(selectedRouteDetail).deadheadMeters }} m</strong></div>
                <div><span>载货</span><strong>{{ routeParts(selectedRouteDetail).loadedMeters }} m</strong></div>
              </div>
            </template>
            <InkEmptyState v-else image="dispatch" title="选择左侧路线查看详情" compact />
            <RouterLink v-if="selectedRouteGroup?.work_order_id" class="btn btn-sm btn-block map-route-link" :to="{ path: '/work-orders', query: { work_order: selectedRouteGroup.work_order_id } }">查看完整工单</RouterLink>
          </aside>
        </div>
      </div>
    </section>

    <aside class="panel map-side-panel">
      <div class="panel-head"><div><div class="panel-title">起点到终点路径规划</div></div></div>
      <div class="panel-body">
        <div class="path-planner">
          <div class="field"><label>起点</label><select v-model="startNodeId" class="select"><option v-for="node in nodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option></select></div>
          <div class="field"><label>终点</label><select v-model="endNodeId" class="select"><option v-for="node in nodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option></select></div>
          <div class="field"><label>执行 AGV（可选）</label><select v-model="plannerAgvId" class="select"><option value="">通用 AGV</option><option v-for="agv in agvs" :key="agv.id" :value="agv.id">{{ agv.code }} · 电量 {{ agv.battery_percent }}%</option></select></div>
          <div class="toolbar-row"><button class="btn btn-primary" :disabled="pathPlanning" @click="planPath">{{ pathPlanning ? '规划中...' : '规划最短路径' }}</button><button class="btn" @click="clearPath">清除</button></div>
        </div>
        <div v-if="pathResult" class="planner-result mt-16">
          <div class="planner-metrics"><div><span>距离</span><strong>{{ pathResult.distance }} m</strong></div><div><span>预计耗时</span><strong>{{ pathResult.estimated_duration }} s</strong></div><div><span>节点数</span><strong>{{ pathResult.route.nodes.length }}</strong></div></div>
          <div class="route-path mt-12">{{ routeText(pathResult) }}</div>
          <div v-if="pathResult.agv" class="notice mt-12" :class="pathResult.agv.battery_ok ? 'success' : 'warning'">预计耗电 {{ pathResult.agv.battery_required }}%，{{ pathResult.agv.battery_ok ? '电量满足约束' : '电量不足' }}</div>
        </div>
        <div class="legend-list mt-16">
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #7fa394"></span>障碍区域</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #55e08c"></span>取货点</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #f3c04b"></span>放货点</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #ff7a72"></span>载货段（实线）</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #7fa394"></span>空驶段（虚线）</span></div>
        </div>
        <div class="executing-routes mt-16">
          <div class="route-section-head"><strong>工单调度路线</strong><span>{{ routeGroups.length }} 个工单 · {{ executingRoutes.length }} 条路线</span></div>
          <div v-if="routeGroups.length" class="route-navigation">
            <div class="field">
              <label>选择工单</label>
              <select v-model="selectedWorkOrderId" class="select">
                <option v-for="group in routeGroups" :key="group.id" :value="group.id">{{ group.work_order_no }} · {{ group.routes.length }} 个路线</option>
              </select>
            </div>
            <div class="route-order-buttons">
              <button
                v-for="(route, index) in selectedRouteGroup?.routes || []"
                :key="route.task_id"
                class="route-order-button"
                :class="{ active: selectedRoute === route.task_id }"
                @click="selectRoute(route)"
              >
                <span class="route-order-index">{{ route.dispatch_order || index + 1 }}</span>
                <span class="route-order-main">
                  <strong class="mono">{{ route.task_no }}</strong>
                  <small>{{ route.agv_code || '未分配' }} · {{ nodeMap[route.pickup_node]?.code }}→{{ nodeMap[route.dropoff_node]?.code }} · 排期 #{{ route.schedule_run_id || '-' }}</small>
                </span>
              </button>
            </div>
            <div v-if="shownRouteDetail" class="route-card route-current">
              <div class="route-card-top">
                <div><span class="strong mono">{{ shownRouteDetail.task_no }}</span><span class="tag" style="margin-left: 7px">{{ shownRouteDetail.agv_code || '未分配' }}</span></div>
                <span class="badge" :class="shownRouteDetail.status === 'in_progress' ? 'badge-in_progress' : 'badge-assigned'">{{ shownRouteDetail.status === 'in_progress' ? '执行中' : '已分配' }}</span>
              </div>
              <div class="route-path">{{ nodeMap[shownRouteDetail.pickup_node]?.code || '--' }} → {{ nodeMap[shownRouteDetail.dropoff_node]?.code || '--' }} · 全局第 {{ shownRouteDetail.dispatch_order || '-' }} 项 · 车内第 {{ shownRouteDetail.sequence_number || '-' }} 项</div>
              <div class="route-path">{{ shownRouteDetail.total_distance || 0 }} m · {{ shownRouteDetail.estimated_duration || 0 }} s</div>
              <div class="route-full-path">
                <span>完整路径（出发 → 取货 → 放货）</span>
                <code>{{ routeText(shownRouteDetail) || '暂无路径' }}</code>
                <span v-if="shownRouteDetail">空驶 {{ routeParts(shownRouteDetail).deadheadMeters }} m · 载货 {{ routeParts(shownRouteDetail).loadedMeters }} m</span>
              </div>
            </div>
          </div>
          <InkEmptyState v-else image="dispatch" title="暂无正在执行的任务路线" compact />
        </div>
      </div>
    </aside>
  </div>
</template>

<style scoped>
.workorder-playback {
  margin-bottom: 12px;
  padding: 13px 14px;
  border: 1px solid var(--line);
  border-radius: 12px;
  background:
    radial-gradient(circle at 92% 10%, color-mix(in srgb, var(--cyan) 10%, transparent), transparent 34%),
    var(--fill-1);
}
.playback-head { display: flex; align-items: center; justify-content: space-between; gap: 14px; }
.playback-copy { display: grid; gap: 3px; min-width: 0; }
.playback-copy strong { color: var(--text); font-family: var(--font-title); font-size: 15px; }
.playback-copy span { color: var(--muted); font-size: 11px; }
.playback-actions { display: flex; align-items: center; gap: 7px; flex-wrap: wrap; }
.playback-speed { width: 82px; min-height: 34px; }
.playback-status {
  display: grid;
  grid-template-columns: minmax(210px, 0.8fr) minmax(0, 1.2fr);
  gap: 16px;
  align-items: center;
  margin-top: 12px;
  padding-top: 12px;
  border-top: 1px solid var(--line);
}
.playback-current { display: grid; gap: 2px; min-width: 0; }
.playback-current span { color: var(--muted); font-size: 10px; }
.playback-current strong { overflow: hidden; color: var(--text); font-size: 12px; text-overflow: ellipsis; white-space: nowrap; }
.playback-current small { color: var(--text-soft); font-size: 10.5px; }
.playback-progress-wrap { display: grid; gap: 5px; }
.playback-progress-track { height: 8px; overflow: hidden; border-radius: 999px; background: var(--track-bg-deep); }
.playback-progress-track span { display: block; height: 100%; border-radius: inherit; background: linear-gradient(90deg, var(--cyan), var(--green)); transition: width 100ms linear; }
.playback-progress-meta { display: flex; justify-content: space-between; gap: 12px; color: var(--muted); font-size: 10px; }
.playback-progress-meta strong { color: var(--text-soft); font-family: var(--font-mono); }
.playback-hint { margin: 9px 0 0; color: var(--muted); font-size: 10.5px; }
.route-group { transition: opacity 160ms ease; }
.route-completed { opacity: .3; }
.route-upcoming { opacity: .12; }
.route-playing { opacity: 1; }
.route-playing .map-route { stroke-width: 6px; filter: drop-shadow(0 0 5px currentColor); }
.map-agv { color: var(--cyan); }
.playback-marker { pointer-events: none; filter: drop-shadow(0 3px 5px rgba(10, 30, 20, .28)); }
.agv-vehicle-body {
  fill: currentColor;
  stroke: var(--map-node-stroke);
  stroke-width: 1.5px;
}
.agv-vehicle-deck {
  fill: color-mix(in srgb, currentColor 55%, var(--glass-strong));
  stroke: color-mix(in srgb, var(--map-node-stroke) 70%, transparent);
  stroke-width: 1px;
}
.agv-vehicle-wheel { fill: var(--text-soft); opacity: .8; }
.agv-vehicle-sensor { fill: var(--lime); stroke: var(--map-node-stroke); stroke-width: 1px; }
.agv-vehicle-arrow { fill: var(--on-accent); opacity: .9; }
.agv-vehicle-light { fill: var(--ok-fg); stroke: var(--map-node-stroke); stroke-width: .8px; }
.playback-marker-label {
  fill: var(--text);
  font-size: 12px;
  font-weight: 800;
  paint-order: stroke;
  stroke: var(--map-node-stroke);
  stroke-width: 3px;
  stroke-linejoin: round;
}
@media (max-width: 760px) {
  .playback-head { align-items: flex-start; flex-direction: column; }
  .playback-actions { width: 100%; }
  .playback-status { grid-template-columns: minmax(0, 1fr); gap: 9px; }
}
.map-route-deadhead {
  fill: none;
  stroke-width: 3;
  stroke-dasharray: 7 6;
  stroke-linecap: round;
  opacity: 0.55;
}
.route-label-line {
  stroke: var(--line-strong);
  stroke-width: 1.2px;
  stroke-dasharray: 3 3;
  vector-effect: non-scaling-stroke;
}
.route-label-bg {
  fill: var(--glass-strong);
  stroke: var(--line-strong);
  stroke-width: 1px;
  filter: drop-shadow(0 3px 7px rgba(10, 30, 20, 0.2));
}
.route-label-text {
  fill: var(--text);
  font-size: 18px;
  font-weight: 820;
  letter-spacing: .03em;
  paint-order: stroke;
  stroke: var(--glass-strong);
  stroke-width: 2.5px;
  stroke-linejoin: round;
}
.map-agv-label {
  fill: var(--map-label);
  font-size: 13px;
  font-weight: 780;
  paint-order: stroke;
  stroke: var(--map-node-stroke);
  stroke-width: 3px;
  stroke-linejoin: round;
}
.map-layout-wide {
  height: calc(100dvh - 208px);
  min-height: 480px;
  align-items: stretch;
}
.map-stage-panel,
.map-side-panel {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}
.map-stage-panel > .panel-head,
.map-side-panel > .panel-head {
  flex: 0 0 auto;
}
.map-stage-panel > .panel-body {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: hidden;
  padding: 12px;
}
.workorder-playback { flex: 0 0 auto; }
.map-workbench {
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(140px, 0.18fr) minmax(0, 1fr) minmax(140px, 0.18fr);
  gap: 12px;
}
.map-stage-panel .map-canvas {
  min-width: 0;
  width: 100%;
  height: 100%;
  min-height: 0;
}
.map-stage-panel .map-canvas svg {
  height: 100%;
  min-height: 0;
}
.map-data-rail {
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding: 14px;
  overflow-y: auto;
  border: 1px solid var(--line);
  border-radius: 12px;
  background:
    linear-gradient(160deg, color-mix(in srgb, var(--cyan) 6%, transparent), transparent 46%),
    var(--fill-1);
  scrollbar-width: thin;
}
.map-rail-heading { display: grid; gap: 3px; }
.map-rail-heading > span { color: var(--cyan); font: 9px/1.2 var(--font-mono); letter-spacing: .14em; }
.map-rail-heading > strong { color: var(--text); font: 700 16px var(--font-ink); }
.map-rail-kpis { display: grid; gap: 8px; }
.map-rail-kpis > div { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 9px 10px; border: 1px solid var(--hairline); border-radius: 8px; background: var(--fill-2); }
.map-rail-kpis span { color: var(--metric-label-fg); font-size: 11px; font-weight: 700; }
.map-rail-kpis strong { color: var(--text); font-size: 15px; font-variant-numeric: tabular-nums; }
.map-rail-section { display: grid; gap: 8px; padding-top: 12px; border-top: 1px solid var(--line); }
.map-rail-title { color: var(--metric-label-fg); font-size: 11px; font-weight: 750; }
.map-agv-list { display: grid; gap: 7px; }
.map-agv-row { display: grid; grid-template-columns: 8px minmax(0, 1fr) auto; gap: 8px; align-items: center; padding: 8px 9px; border: 1px solid var(--hairline); border-radius: 8px; background: color-mix(in srgb, var(--ink-surface) 70%, transparent); }
.map-agv-row > div { min-width: 0; display: grid; gap: 2px; }
.map-agv-row strong { color: var(--text); font-size: 11px; }
.map-agv-row small { color: var(--muted); font-size: 9px; }
.map-agv-row > span:last-child { color: var(--text-soft); font-size: 10px; font-variant-numeric: tabular-nums; }
.map-agv-dot { width: 7px; height: 7px; border-radius: 50%; background: var(--muted); }
.map-agv-dot.busy { background: var(--violet-fg); box-shadow: 0 0 0 3px var(--tint-purple); }
.map-agv-dot.idle { background: var(--green); box-shadow: 0 0 0 3px var(--tint-green); }
.map-agv-dot.charging { background: var(--amber); box-shadow: 0 0 0 3px var(--tint-amber); }
.map-agv-dot.error { background: var(--red); box-shadow: 0 0 0 3px var(--tint-red); }
.map-agv-dot.offline { background: var(--muted); }
.map-rail-legend span { display: flex; align-items: center; gap: 8px; color: var(--text-soft); font-size: 10.5px; }
.legend-line { width: 24px; height: 3px; border-radius: 3px; }
.legend-line.loaded { background: var(--cyan); }
.legend-line.deadhead { background: repeating-linear-gradient(90deg, var(--muted) 0 5px, transparent 5px 9px); }
.legend-dot { width: 9px; height: 9px; border-radius: 2px; }
.legend-dot.pickup { background: #2f9e63; }
.legend-dot.dropoff { background: #c98f1c; }
.map-route-focus { display: grid; gap: 7px; align-items: start; }
.map-route-focus > span { color: var(--muted); font-size: 10px; }
.map-route-focus > strong { color: var(--text); font-size: 13px; word-break: break-all; }
.map-route-focus .badge { justify-self: start; }
.route-kpis { gap: 6px; }
.map-route-code { max-height: 180px; overflow: auto; color: var(--code-fg); font: 10px/1.7 var(--font-mono); overflow-wrap: anywhere; }
.route-progress { grid-template-columns: repeat(2, minmax(0, 1fr)); }
.route-progress > div { display: grid; gap: 3px; padding: 8px; border-radius: 8px; background: var(--fill-2); }
.route-progress span { color: var(--metric-label-fg); font-size: 9px; font-weight: 700; }
.route-progress strong { color: var(--text); font-size: 12px; }
.map-route-link { margin-top: auto; }
.map-side-panel > .panel-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  scrollbar-width: thin;
}
.route-navigation { display: grid; gap: 12px; }
.route-order-buttons { display: grid; gap: 9px; max-height: none; overflow: visible; padding-right: 3px; }
.route-order-button { display: grid; grid-template-columns: 28px minmax(0, 1fr); gap: 9px; align-items: center; width: 100%; padding: 8px 9px; border: 1px solid var(--line); border-radius: 9px; background: var(--fill-1); color: inherit; text-align: left; transition: background 150ms ease, border-color 150ms ease; }
.route-order-button:hover { background: var(--fill-2); }
.route-order-button.active { border-color: var(--accent-line); background: var(--accent-tint-weak); box-shadow: inset 3px 0 0 var(--cyan); }
.route-order-index { width: 28px; height: 28px; display: grid; place-items: center; border-radius: 50%; background: var(--fill-3); color: var(--text-soft); font-size: 12px; font-weight: 800; }
.route-order-button.active .route-order-index { background: var(--cyan); color: var(--on-accent); }
html[data-theme="light"] .route-order-button.active .route-order-index { color: var(--text-on-dark); }
.route-order-main { min-width: 0; display: grid; gap: 2px; }
.route-order-main strong { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 12px; }
.route-order-main small { color: var(--muted); font-size: 12px; }
.route-current { border: 1px solid var(--line); border-radius: 10px; background: var(--fill-1); }
@media (max-width: 1180px) {
  .map-layout-wide {
    height: auto;
    min-height: 0;
  }
  .map-stage-panel {
    height: min(680px, calc(100dvh - 150px));
    min-height: 500px;
  }
  .map-side-panel {
    height: auto;
  }
  .map-side-panel > .panel-body {
    overflow: visible;
  }
}
@media (max-width: 1420px) {
  .map-workbench {
    grid-template-columns: minmax(128px, 0.16fr) minmax(0, 1fr) minmax(128px, 0.16fr);
    gap: 9px;
  }
  .map-data-rail { padding: 11px; gap: 11px; }
}
@media (max-width: 1080px) {
  .map-workbench {
    grid-template-columns: minmax(0, 1fr);
  }
  .map-data-rail {
    display: none;
  }
}
</style>
