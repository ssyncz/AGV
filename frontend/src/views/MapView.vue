<script setup>
import DispatchMap3D from '../components/DispatchMap3D.vue'
import InkMetric from '../components/InkMetric.vue'
import InkEmptyState from '../components/InkEmptyState.vue'
import StatusBadge from '../components/StatusBadge.vue'
import { useLinkedTask } from '../useLinkedTask'
import { computed, onUnmounted, ref, watch } from 'vue'
import { api } from '../api'

const props = defineProps({
  mapData: { type: Object, default: () => ({}) },
  tasks: { type: Array, default: () => [] },
})
const { linkedTaskId, linkedTask, taskLoading, taskError } = useLinkedTask(() => props.tasks)
const emit = defineEmits(['notify'])
const selectedRoute = ref(null)
const playbackActive = ref(false)
const playbackPlaying = ref(false)
const playbackElapsedMs = ref(0)
const playbackSpeed = ref(0.5)
let playbackFrame = null
let playbackLastTimestamp = null
const colors = ['#2ec9b4', '#5f95ea', '#a383e0', '#e0a83a', '#46c07c', '#e2675e']

const nodes = computed(() => props.mapData.nodes || [])
const edges = computed(() => props.mapData.edges || [])
const agvs = computed(() => props.mapData.agvs || [])
const routes = computed(() => props.mapData.active_routes || [])
const executingRoutes = computed(() => routes.value.filter((item) => ['assigned', 'in_progress'].includes(item.status)))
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
const linkedRoute = computed(() => {
  if (!linkedTaskId.value) return null
  const active = executingRoutes.value.find(route => String(route.task_id) === linkedTaskId.value)
  if (active) return active
  const task = linkedTask.value
  return task && {
    ...task,
    task_id: task.id,
    agv_id: task.assigned_agv,
    agv_code: task.assigned_agv_detail?.code,
  }
})
const selectedRouteDetail = computed(() => linkedTaskId.value
  ? linkedRoute.value
  : executingRoutes.value.find(route => route.task_id === selectedRoute.value) || null)
const visibleRoutes = computed(() => selectedRouteDetail.value ? [selectedRouteDetail.value] : [])
const playbackRoutes = computed(() => linkedTaskId.value
  ? visibleRoutes.value.filter(route => route.route?.nodes?.length)
  : selectedRouteGroup.value?.routes || [])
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
const playbackIndex = computed(() => playbackState.value.index)
const playbackCurrentRoute = computed(() => playbackRoutes.value[playbackIndex.value] || null)
const playbackTrack = computed(() => buildTrack(playbackCurrentRoute.value))
const playbackMarker = computed(() => {
  const route = playbackCurrentRoute.value
  if (!playbackActive.value || !route) return null
  const position = positionAlongRoute(playbackTrack.value, playbackState.value.routeProgress)
  return position && {
    ...position,
    code: route.agv_code || agvs.value.find(vehicle => vehicle.id === route.agv_id)?.code || 'AGV',
    color: routeColor(playbackIndex.value),
  }
})
const sceneRoutes = computed(() => displayedRoutes.value.map((route, index) => {
  const active = !playbackActive.value || index === playbackIndex.value
  return {
    ...routeParts(route),
    color: routeColor(index),
    opacity: active ? 1 : index < playbackIndex.value ? .36 : .16,
    showMarkers: active,
  }
}))
const shownRouteDetail = computed(() => (
  playbackActive.value && playbackCurrentRoute.value ? playbackCurrentRoute.value : selectedRouteDetail.value
))
const playbackPercent = computed(() => {
  if (!playbackTotalMs.value) return 0
  return Math.min(100, Math.round((playbackElapsedMs.value / playbackTotalMs.value) * 100))
})
const obstacles = computed(() => props.mapData.obstacles || [])
const nodeMap = computed(() => Object.fromEntries(nodes.value.map((node) => [node.id, node])))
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

function buildTrack(route) {
  const ids = route?.route?.nodes || []
  const path = ids.map(id => nodeMap.value[id])
  if (!path.length || path.some(node => !node)) return null

  const pickupIndex = Math.max(ids.indexOf(route.pickup_node ?? route.route.pickup_node), 0)
  const timeline = route.route.timeline || []
  const legs = route.route.legs || []
  let duration = 0
  const segments = path.slice(1).map((end, index) => {
    const start = path[index]
    const dx = end.x - start.x
    const dy = end.y - start.y
    const wait = Math.max(0, Number(timeline[index + 1]?.wait_seconds) || 0)
    const startWait = index === 0 ? Math.max(0, Number(timeline[0]?.wait_seconds) || 0) : 0
    const travel = Math.max(.01, (Number(legs[index]?.seconds) - wait) || Math.hypot(dx, dy))
    const hold = wait + startWait
    const segment = { start, dx, dy, hold, travel, begin: duration, heading: Math.atan2(dx, -dy) }
    duration += hold + travel
    return segment
  })
  return { segments, duration, pickupIndex, end: path.at(-1) }
}

function positionAlongRoute(track, progress) {
  if (!track) return null
  const { segments, duration, pickupIndex, end } = track
  const time = progress * duration
  const index = segments.findIndex(segment => time < segment.begin + segment.hold + segment.travel)
  if (index === -1) {
    return { x: end.x, y: end.y, heading: segments.at(-1)?.heading || 0, loaded: false, stage: '已到达放货点' }
  }

  const { start, dx, dy, begin, hold, travel, heading } = segments[index]
  const ratio = Math.min(1, Math.max(0, (time - begin - hold) / travel))
  const loaded = index >= pickupIndex
  return {
    x: start.x + dx * ratio,
    y: start.y + dy * ratio,
    heading,
    loaded,
    stage: time - begin < hold
      ? `计划避让等待 ${Number(hold.toFixed(2))} 秒`
      : loaded ? '载货前往放货点' : '空驶前往取货点',
  }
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

function routeColor(index) {
  return colors[index % colors.length]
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
watch(linkedTaskId, () => {
  resetPlayback()
  clearPath()
})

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
    <section class="panel">
      <div class="panel-head">
        <div><div class="panel-title">仓库地图</div></div>
        <div class="toolbar-right">
          <RouterLink class="btn btn-sm btn-primary" to="/twin">进入三维孪生</RouterLink>
          <RouterLink v-if="linkedTaskId" class="btn btn-sm" to="/map">查看所有路线</RouterLink>
          <span v-else-if="selectedRouteGroup" class="tag">{{ selectedRouteGroup.work_order_no }}</span>
          <span v-if="shownRouteDetail" class="tag">调度顺序 #{{ shownRouteDetail.dispatch_order || selectedRouteGroup.routes.indexOf(shownRouteDetail) + 1 }}</span>
          <span class="tag">节点 {{ nodes.length }}</span><span class="tag">道路 {{ edges.length }}</span><span class="tag">障碍 {{ obstacles.length }}</span>
        </div>
      </div>
      <div class="panel-body">
        <div v-if="playbackRoutes.length" class="workorder-playback">
          <div class="playback-head">
            <div class="playback-copy">
              <strong>{{ linkedTaskId ? '任务路线回放' : '工单路线回放' }}</strong>
              <span v-if="linkedTaskId">{{ linkedRoute.task_no }} · {{ linkedRoute.agv_code || '待派车' }}</span>
              <span v-else>{{ selectedRouteGroup.work_order_no }} · {{ playbackRoutes.length }} 段运输任务</span>
            </div>
            <div class="playback-actions">
              <button class="btn btn-primary btn-sm" type="button" @click="togglePlayback">
                {{ playbackPlaying ? '暂停动画' : playbackActive && playbackPercent < 100 ? '继续播放' : '播放全程' }}
              </button>
              <button class="btn btn-sm" type="button" @click="restartPlayback">重新播放</button>
              <button v-if="playbackActive" class="btn btn-sm" type="button" @click="resetPlayback">退出回放</button>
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
        </div>
        <p v-else-if="linkedTaskId" class="notice info">{{ linkedRoute ? '该任务暂无规划路线' : taskLoading ? '正在读取任务…' : taskError || '未找到运输任务' }}</p>
        <DispatchMap3D
          :nodes="nodes"
          :edges="edges"
          :obstacles="obstacles"
          :agvs="agvs"
          :routes="sceneRoutes"
          :manual-path="pathResult?.route?.nodes || null"
          :playback="playbackMarker"
          :focus-code="linkedRoute?.agv_code || ''"
        />
      </div>
    </section>

    <aside class="panel">
      <div class="panel-head"><div><div class="panel-title">{{ linkedTaskId ? '任务路线' : '路径规划' }}</div></div></div>
      <div class="panel-body">
        <div v-if="!linkedTaskId" class="path-planner">
          <div class="field"><label>起点</label><select v-model="startNodeId" class="select"><option v-for="node in nodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option></select></div>
          <div class="field"><label>终点</label><select v-model="endNodeId" class="select"><option v-for="node in nodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option></select></div>
          <div class="field"><label>执行 AGV（可选）</label><select v-model="plannerAgvId" class="select"><option value="">通用 AGV</option><option v-for="agv in agvs" :key="agv.id" :value="agv.id">{{ agv.code }} · 电量 {{ Math.round(agv.battery_percent) }}%</option></select></div>
          <div class="toolbar-row"><button class="btn btn-primary" :disabled="pathPlanning" @click="planPath">{{ pathPlanning ? '规划中...' : '规划最短路径' }}</button><button class="btn" @click="clearPath">清除</button></div>
        </div>
        <div v-if="pathResult" class="planner-result mt-16">
          <div class="planner-metrics">
            <InkMetric label="距离" icon="compass" tone="jade"><strong>{{ pathResult.distance }} m</strong></InkMetric>
            <InkMetric label="预计耗时" icon="calendar" tone="indigo"><strong>{{ pathResult.estimated_duration }} s</strong></InkMetric>
            <InkMetric label="节点数" icon="abacus" tone="violet"><strong>{{ pathResult.route.nodes.length }}</strong></InkMetric>
          </div>
          <div class="route-path mt-12">{{ routeText(pathResult) }}</div>
          <div v-if="pathResult.agv" class="notice mt-12" :class="pathResult.agv.battery_ok ? 'success' : 'warning'">预计耗电 {{ pathResult.agv.battery_required }}%，{{ pathResult.agv.battery_ok ? '电量满足约束' : '电量不足' }}</div>
        </div>
        <div class="legend-list mt-16">
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #6b8291"></span>货架障碍</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #369972"></span>取货点</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-dot" style="--dot: #bb8a37"></span>放货点</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-path"></span>载货段（实线）</span></div>
          <div class="legend-row"><span class="legend-name"><span class="legend-path dashed"></span>空驶段（虚线）</span></div>
        </div>
        <div class="executing-routes mt-16">
          <div v-if="!linkedTaskId" class="route-section-head"><strong>工单调度路线</strong><span>{{ routeGroups.length }} 个工单 · {{ executingRoutes.length }} 条路线</span></div>
          <div v-if="linkedRoute || (!linkedTaskId && routeGroups.length)" class="route-navigation">
            <div v-if="!linkedTaskId" class="field">
              <label>选择工单</label>
              <select v-model="selectedWorkOrderId" class="select">
                <option v-for="group in routeGroups" :key="group.id" :value="group.id">{{ group.work_order_no }} · {{ group.routes.length }} 个路线</option>
              </select>
            </div>
            <div v-if="!linkedTaskId" class="route-order-buttons">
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
                <StatusBadge :status="shownRouteDetail.status" :label="shownRouteDetail.status_display" />
              </div>
              <div class="route-path">{{ nodeMap[shownRouteDetail.pickup_node]?.code || '--' }} → {{ nodeMap[shownRouteDetail.dropoff_node]?.code || '--' }} · 全局第 {{ shownRouteDetail.dispatch_order || '-' }} 项 · 车内第 {{ shownRouteDetail.sequence_number || '-' }} 项</div>
              <div class="route-path">{{ shownRouteDetail.total_distance || 0 }} m · {{ shownRouteDetail.estimated_duration || 0 }} s</div>
              <div class="route-full-path">
                <span>完整路径（出发 → 取货 → 放货）</span>
                <code>{{ routeText(shownRouteDetail) || '暂无路径' }}</code>
                <span v-if="shownRouteDetail">空驶 {{ routeParts(shownRouteDetail).deadheadMeters }} m · 载货 {{ routeParts(shownRouteDetail).loadedMeters }} m</span>
              </div>
              <RouterLink v-if="linkedTaskId" class="link-btn" :to="{ path: '/tasks', query: { task: linkedTaskId } }">查看任务详情</RouterLink>
            </div>
          </div>
          <InkEmptyState v-else-if="!linkedTaskId" image="dispatch" title="暂无正在执行的任务路线" compact />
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
@media (max-width: 760px) {
  .playback-head { align-items: flex-start; flex-direction: column; }
  .playback-actions { width: 100%; }
  .playback-status { grid-template-columns: minmax(0, 1fr); gap: 9px; }
}
.legend-path { width: 22px; border-top: 2px solid var(--text-soft); }
.legend-path.dashed { border-top-style: dashed; }
.route-navigation { display: grid; gap: 12px; }
.route-order-buttons { display: grid; gap: 7px; max-height: 245px; overflow-y: auto; padding-right: 3px; }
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
</style>
