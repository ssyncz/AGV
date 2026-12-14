<script setup>
import { computed, nextTick, onMounted, onUnmounted, ref } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { api } from '../api'

const route = useRoute()
const captureMode = route.query.capture === '1'
const loading = ref(true)
const running = ref(false)
const paused = ref(false)
const error = ref('')
const activity = ref('等待开始')
const demoOrder = ref(null)
const timeline = ref(null)
const mapData = ref({ nodes: [], edges: [], obstacles: [], agvs: [], active_routes: [] })
const sampleCatalog = ref({ crack: [], free: [] })
const transportProgress = ref(0)
let routeFrame = null
let destroyed = false

const DEMO_ORDER_NO = 'WO-DEMO-AGV-CLOSED'
const DEMO_AGV_CODE = 'AGV-DEMO'
const width = 900
const height = 620
const padding = 34

const nodes = computed(() => mapData.value.nodes || [])
const obstacles = computed(() => mapData.value.obstacles || [])
const nodeMap = computed(() => Object.fromEntries(nodes.value.map((node) => [node.id, node])))
const demoTask = computed(() => timeline.value?.transport_tasks?.[0] || null)
const demoAgv = computed(
  () => mapData.value.agvs?.find((agv) => agv.code === DEMO_AGV_CODE) || null,
)
const demoRoute = computed(() => {
  const task = demoTask.value
  if (!task?.route?.nodes?.length) return null
  return mapData.value.active_routes?.find((item) => item.task_id === task.id) || task
})
const routeNodes = computed(() => demoRoute.value?.route?.nodes || [])
const pickupNodeId = computed(
  () => demoRoute.value?.pickup_node ?? demoOrder.value?.transport_tasks?.[0]?.pickup_node,
)
const dropoffNodeId = computed(
  () => demoRoute.value?.dropoff_node ?? demoOrder.value?.transport_tasks?.[0]?.dropoff_node,
)

const extent = computed(() => {
  const xValues = [
    ...nodes.value.map((node) => node.x),
    ...obstacles.value.map((item) => item.x + item.width),
    0,
  ]
  const yValues = [
    ...nodes.value.map((node) => node.y),
    ...obstacles.value.map((item) => item.y + item.height),
    0,
  ]
  return {
    minX: Math.min(...xValues) - 0.45,
    maxX: Math.max(...xValues, 1) + 0.45,
    minY: Math.min(...yValues) - 0.45,
    maxY: Math.max(...yValues, 1) + 0.45,
  }
})

function coordinatePoint(x, y) {
  const range = extent.value
  return {
    x: padding + ((x - range.minX) / Math.max(range.maxX - range.minX, 1)) * (width - padding * 2),
    y: height - padding - ((y - range.minY) / Math.max(range.maxY - range.minY, 1)) * (height - padding * 2),
  }
}

function point(nodeId) {
  const node = nodeMap.value[nodeId]
  return node ? coordinatePoint(node.x, node.y) : { x: 0, y: 0 }
}

function points(nodeIds) {
  return nodeIds.map((id) => point(id)).map((item) => `${item.x},${item.y}`).join(' ')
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
  return {
    pickup: '#46d88a',
    dropoff: '#f1bd55',
    charging: '#9e7ce5',
    parking: '#80998c',
    intersection: '#5f8172',
  }[type] || '#5f8172'
}

const geometry = computed(() => {
  const pathNodes = routeNodes.value
  let distance = 0
  return pathNodes.map((nodeId, index) => {
    const current = point(nodeId)
    const previous = index ? point(pathNodes[index - 1]) : null
    if (previous) distance += Math.hypot(current.x - previous.x, current.y - previous.y)
    return { ...current, nodeId, distance }
  })
})

const pickupFraction = computed(() => {
  const pickupIndex = routeNodes.value.indexOf(pickupNodeId.value)
  const total = geometry.value.at(-1)?.distance || 1
  if (pickupIndex <= 0) return 0
  return Math.min((geometry.value[pickupIndex]?.distance || 0) / total, 1)
})

const vehicle = computed(() => {
  const path = geometry.value
  if (path.length < 2) return null
  const total = path.at(-1)?.distance || 1
  const fraction = Math.min(Math.max(transportProgress.value, 0), 1)
  const target = total * fraction
  const endIndex = path.findIndex((item, index) => index > 0 && item.distance >= target)
  const segmentIndex = Math.max((endIndex < 0 ? path.length - 1 : endIndex) - 1, 0)
  const start = path[segmentIndex]
  const end = path[Math.min(segmentIndex + 1, path.length - 1)]
  const length = Math.max(end.distance - start.distance, 0.001)
  const segmentProgress = Math.min(Math.max((target - start.distance) / length, 0), 1)
  return {
    x: start.x + (end.x - start.x) * segmentProgress,
    y: start.y + (end.y - start.y) * segmentProgress,
    angle: Math.atan2(end.y - start.y, end.x - start.x) * (180 / Math.PI),
    loaded: fraction >= pickupFraction.value,
    fraction,
  }
})

const routePhase = computed(() => {
  if (!demoRoute.value) return '路线待生成'
  if (transportProgress.value >= 0.985) return '到达放货点'
  if (transportProgress.value >= pickupFraction.value) return '载货运输中'
  return '前往取货点'
})

const visionRecords = computed(() => timeline.value?.vision_records || [])
const failRecord = computed(
  () => visionRecords.value.find((record) => record.quality_result === 'fail') || null,
)
const passRecord = computed(
  () => visionRecords.value.find((record) => record.quality_result === 'pass') || null,
)
const latestVision = computed(() => passRecord.value || failRecord.value || visionRecords.value[0] || null)
const qualityAlert = computed(
  () => (timeline.value?.alerts || []).find((alert) => alert.source_type === 'quality') || null,
)
const openAlertCount = computed(
  () => (timeline.value?.alerts || []).filter((alert) => alert.status !== 'resolved').length,
)
const taskCode = computed(() => demoTask.value?.task_no || '等待创建')
const agvCode = computed(
  () => demoTask.value?.assigned_agv_detail?.code || demoAgv.value?.code || DEMO_AGV_CODE,
)
const totalDistance = computed(
  () => Number(demoTask.value?.total_distance || demoRoute.value?.total_distance || 0),
)
const estimatedDuration = computed(
  () => Number(demoTask.value?.estimated_duration || demoRoute.value?.estimated_duration || 0),
)
const currentEvent = computed(
  () => timeline.value?.events?.[0] || null,
)

const stages = computed(() => {
  const task = demoTask.value
  const order = demoOrder.value
  const qualityStep = timeline.value?.operation_steps?.find((step) => step.step_type === 'quality')
  const transportState = !task
    ? 'pending'
    : ['assigned', 'in_progress'].includes(task.status)
      ? 'active'
      : task.status === 'completed'
        ? 'complete'
        : 'pending'
  const agvState = !task || task.status === 'pending'
    ? 'pending'
    : ['assigned', 'in_progress'].includes(task.status)
      ? 'active'
      : task.status === 'completed'
        ? 'complete'
        : 'pending'
  const qualityState = passRecord.value
    ? 'complete'
    : failRecord.value
      ? 'error'
      : qualityStep?.status === 'in_progress'
        ? 'active'
        : 'pending'
  const gateState = order?.status === 'blocked' || (failRecord.value && !passRecord.value)
    ? 'error'
    : passRecord.value
      ? 'complete'
      : 'pending'
  const recoveryState = order?.status === 'completed'
    ? 'complete'
    : passRecord.value
      ? 'active'
      : 'pending'
  return [
    {
      key: 'transport',
      number: '01',
      title: '运输任务',
      state: transportState,
      detail: task ? task.task_no : '等待演示工单',
    },
    {
      key: 'agv',
      number: '02',
      title: 'AGV 执行',
      state: agvState,
      detail: task?.status === 'in_progress'
        ? `${agvCode.value} · ${routePhase.value}`
        : task?.status === 'completed'
          ? `${agvCode.value} · 已送达`
          : `${agvCode.value} · 等待调度`,
    },
    {
      key: 'quality',
      number: '03',
      title: '视觉质检',
      state: qualityState,
      detail: passRecord.value
        ? `复检合格 · ${Math.round(Number(passRecord.value.elapsed_ms || 0))} ms`
        : failRecord.value
          ? `检出缺陷 · ${Math.round(Number(failRecord.value.elapsed_ms || 0))} ms`
          : '等待到达质检门禁',
    },
    {
      key: 'gate',
      number: '04',
      title: '质量门禁',
      state: gateState,
      detail: order?.status === 'blocked'
        ? '工单阻塞 · 严重告警'
        : passRecord.value
          ? '告警解除 · 门禁放行'
          : '等待视觉结论',
    },
    {
      key: 'recovery',
      number: '05',
      title: '恢复完成',
      state: recoveryState,
      detail: order?.status === 'completed'
        ? '工单完成 · 全链路闭合'
        : passRecord.value
          ? '后续工序继续执行'
          : '等待复检结果',
    },
  ]
})

const currentStage = computed(
  () => stages.value.find((stage) => ['active', 'error'].includes(stage.state)) || stages.value.at(-1),
)

const eventRows = computed(() => (timeline.value?.events || []).slice(0, 5))

function formatTime(value) {
  return value
    ? new Date(value).toLocaleTimeString('zh-CN', { hour12: false })
    : '--:--:--'
}

async function loadPresentation() {
  error.value = ''
  try {
    const [orders, graph, samples] = await Promise.all([
      api.workOrders(`?q=${encodeURIComponent(DEMO_ORDER_NO)}`),
      api.map(),
      api.visionSamples(),
    ])
    const order = orders.find((item) => item.order_no === DEMO_ORDER_NO)
    if (!order) {
      throw new Error(
        `未找到演示工单 ${DEMO_ORDER_NO}。请先执行 `
        + '`python manage.py presentation_demo --rebuild`。',
      )
    }
    const detail = await api.workOrderTimeline(order.id)
    demoOrder.value = detail.work_order
    timeline.value = detail
    mapData.value = graph
    sampleCatalog.value = samples.samples || { crack: [], free: [] }
    if (detail.work_order.status === 'completed') activity.value = '异常闭环完成'
    else if (detail.work_order.status === 'blocked') activity.value = '质量异常已阻断工单'
    else if (detail.work_order.status === 'quality_check') activity.value = '视觉门禁正在判定'
    else if (detail.transport_tasks?.[0]?.status === 'in_progress') activity.value = 'AGV 正在执行运输'
    else if (detail.transport_tasks?.[0]?.status === 'assigned') activity.value = '调度方案已生成'
  } catch (reason) {
    error.value = reason.message || String(reason)
  } finally {
    loading.value = false
  }
}

async function refreshPresentation() {
  const [orders, graph] = await Promise.all([
    api.workOrders(`?q=${encodeURIComponent(DEMO_ORDER_NO)}`),
    api.map(),
  ])
  const order = orders.find((item) => item.order_no === DEMO_ORDER_NO)
  if (!order) throw new Error('演示工单在运行过程中被删除。')
  const detail = await api.workOrderTimeline(order.id)
  demoOrder.value = detail.work_order
  timeline.value = detail
  mapData.value = graph
}

function wait(ms) {
  return new Promise((resolve) => {
    let remaining = ms
    let previous = performance.now()
    const frame = (timestamp) => {
      if (destroyed) return resolve()
      const delta = Math.min(timestamp - previous, 80)
      previous = timestamp
      if (!paused.value) remaining -= delta
      if (remaining <= 0) resolve()
      else requestAnimationFrame(frame)
    }
    requestAnimationFrame(frame)
  })
}

function animateTransport(duration = 5200) {
  transportProgress.value = 0
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
    transportProgress.value = 1
    return wait(350)
  }
  return new Promise((resolve) => {
    let previous = performance.now()
    let elapsed = 0
    const frame = (timestamp) => {
      if (destroyed) return resolve()
      const delta = Math.min(timestamp - previous, 80)
      previous = timestamp
      if (!paused.value) elapsed += delta
      transportProgress.value = Math.min(elapsed / duration, 1)
      if (transportProgress.value >= 1) resolve()
      else requestAnimationFrame(frame)
    }
    routeFrame = requestAnimationFrame(frame)
  })
}

function visionPayload(sample, qualityResult, note) {
  const payload = new FormData()
  payload.append('sample', sample)
  payload.append('work_order_id', String(demoOrder.value.id))
  payload.append('quality_result', qualityResult)
  payload.append('quality_note', note)
  return payload
}

function stepByType(type) {
  return timeline.value?.operation_steps?.find((step) => step.step_type === type) || null
}

async function ensureTransportStarted() {
  let task = demoTask.value
  if (!task) throw new Error('演示工单没有运输任务。')
  if (task.status === 'pending') {
    activity.value = '正在生成运输调度方案'
    if (!demoAgv.value) throw new Error('演示专用 AGV 不存在，请重建演示场景。')
    await api.singleDispatch({ task_ids: [task.id], agv_id: demoAgv.value.id })
    await refreshPresentation()
    task = demoTask.value
  }
  if (task.status === 'assigned') {
    activity.value = 'AGV 正在执行运输'
    await api.taskAction(task.id, 'start')
    await refreshPresentation()
    await nextTick()
  }
  return task
}

async function finishTransport(task) {
  if (task?.status === 'in_progress') {
    await animateTransport()
    await api.taskAction(task.id, 'complete')
    await refreshPresentation()
  } else if (task?.status === 'completed') {
    transportProgress.value = 1
  }
}

async function runProductionStep() {
  const production = stepByType('production')
  if (!production || production.status === 'completed') return
  if (production.status === 'ready') {
    activity.value = '运输完成，生产工序启动'
    await api.operationStepAction(production.id, 'start')
    await refreshPresentation()
  }
  const current = stepByType('production')
  if (current?.status === 'in_progress') {
    await wait(900)
    await api.operationStepAction(current.id, 'complete')
    await refreshPresentation()
  }
}

async function enterQualityGate() {
  if (demoOrder.value?.status !== 'in_progress') return
  activity.value = '生产完成，提交视觉质检'
  await api.workOrderAction(demoOrder.value.id, 'quality-check')
  await refreshPresentation()
}

async function submitFailure() {
  if (demoOrder.value?.quality_status !== 'pending') return
  const sample = sampleCatalog.value.crack?.[0]
  if (!sample) throw new Error('视觉裂纹样例不存在。')
  activity.value = '视觉检测判定中'
  await api.visionCrack(
    visionPayload(
      `crack/${sample}`,
      'fail',
      '表面裂纹超过质量门禁阈值，工单停止流转。',
    ),
  )
  await refreshPresentation()
  activity.value = '质量异常已阻断工单'
  await wait(2100)
  const alert = (timeline.value?.alerts || []).find(
    (item) => item.source_type === 'quality' && item.status === 'open',
  )
  if (alert) {
    await api.alertAction(alert.id, 'acknowledge')
    await refreshPresentation()
    await wait(850)
  }
}

async function submitRecovery() {
  if (demoOrder.value?.quality_status !== 'fail') return
  const sample = sampleCatalog.value.free?.[0]
  if (!sample) throw new Error('视觉无缺陷样例不存在。')
  activity.value = '复检样本进入视觉门禁'
  await api.visionCrack(
    visionPayload(
      `free/${sample}`,
      'pass',
      '复检未发现裂纹，质量门禁放行。',
    ),
  )
  await refreshPresentation()
  activity.value = '复检通过，工单恢复执行'
  await wait(1300)
}

async function finishWorkOrder() {
  const warehouse = stepByType('warehouse')
  if (warehouse?.status === 'ready') {
    await api.operationStepAction(warehouse.id, 'start')
    await refreshPresentation()
  }
  const currentWarehouse = stepByType('warehouse')
  if (currentWarehouse?.status === 'in_progress') {
    await wait(750)
    await api.operationStepAction(currentWarehouse.id, 'complete')
    await refreshPresentation()
  }
  if (demoOrder.value?.status !== 'completed') {
    await api.workOrderAction(demoOrder.value.id, 'complete')
    await refreshPresentation()
  }
  activity.value = '异常闭环完成'
}

async function runDemo() {
  if (running.value || error.value) return
  running.value = true
  paused.value = false
  try {
    const task = await ensureTransportStarted()
    await finishTransport(demoTask.value || task)
    await runProductionStep()
    await enterQualityGate()
    await submitFailure()
    await submitRecovery()
    await finishWorkOrder()
  } catch (reason) {
    error.value = reason.message || String(reason)
    activity.value = '演示已停止'
  } finally {
    running.value = false
    paused.value = false
  }
}

function togglePause() {
  if (running.value) paused.value = !paused.value
}

async function replayRoute() {
  if (running.value || !demoRoute.value) return
  await animateTransport(3200)
}

onMounted(async () => {
  await loadPresentation()
  if (captureMode && !error.value) {
    await nextTick()
    setTimeout(runDemo, 600)
  }
})

onUnmounted(() => {
  destroyed = true
  if (routeFrame !== null) cancelAnimationFrame(routeFrame)
})
</script>

<template>
  <div class="presentation-page" :class="{ 'capture-mode': captureMode }">
    <div class="presentation-glow presentation-glow-a"></div>
    <div class="presentation-glow presentation-glow-b"></div>

    <header class="presentation-header">
      <div class="presentation-brand">
        <img src="/dao-jian-logo.png" alt="" />
        <div>
          <span>AGV 智能调度与感知决策系统</span>
          <strong>一次运输触发的质量异常闭环</strong>
        </div>
      </div>
      <div class="presentation-header-right">
        <span class="data-source"><i></i>真实业务接口驱动</span>
        <span class="header-status" :class="demoOrder?.status">{{ demoOrder?.status_display || '等待场景' }}</span>
        <div v-if="!captureMode" class="presentation-controls">
          <button
            type="button"
            class="control-primary"
            :disabled="running || loading || Boolean(error) || demoOrder?.status === 'completed'"
            @click="runDemo"
          >
            {{ running ? '演示进行中' : demoOrder?.status === 'completed' ? '场景已闭合' : '开始闭环演示' }}
          </button>
          <button type="button" class="control-secondary" :disabled="!running" @click="togglePause">
            {{ paused ? '继续' : '暂停' }}
          </button>
          <button type="button" class="control-secondary" :disabled="running || !demoRoute" @click="replayRoute">
            重播路线
          </button>
          <RouterLink class="control-secondary presentation-back" to="/workbench">返回工作台</RouterLink>
        </div>
      </div>
    </header>

    <main v-if="!loading && demoOrder" class="presentation-main">
      <section class="transport-board">
        <div class="board-heading">
          <div>
            <span class="board-kicker">2.5D SCHEDULING SANDBOX</span>
            <h1>{{ activity }}</h1>
          </div>
          <div class="board-live">
            <span class="live-dot" :class="{ active: running }"></span>
            <div><strong>{{ currentStage?.title }}</strong><small>{{ currentEvent?.summary || '等待业务事件' }}</small></div>
          </div>
        </div>

        <div class="map-stage">
          <div class="map-stage-grid"></div>
          <svg :viewBox="`0 0 ${width} ${height}`" preserveAspectRatio="xMidYMid meet" role="img" aria-label="AGV 质量异常闭环调度沙盘">
            <g class="map-edges">
              <line
                v-for="edge in mapData.edges"
                :key="edge.id"
                :x1="point(edge.start_node).x"
                :y1="point(edge.start_node).y"
                :x2="point(edge.end_node).x"
                :y2="point(edge.end_node).y"
              />
            </g>

            <g class="map-obstacles">
              <rect
                v-for="item in obstacles"
                :key="`shadow-${item.id}`"
                v-bind="obstacleRect(item)"
                :x="obstacleRect(item).x"
                :y="obstacleRect(item).y + 8"
                class="obstacle-shadow"
                rx="7"
              />
              <rect
                v-for="item in obstacles"
                :key="item.id"
                v-bind="obstacleRect(item)"
                class="obstacle-top"
                rx="7"
              />
            </g>

            <g v-if="demoRoute" class="transport-route">
              <polyline class="route-glow" :points="points(routeNodes)" />
              <polyline class="route-dash" :points="points(routeNodes)" />
              <polyline class="route-progress" :points="points(routeNodes)" :style="{ strokeDashoffset: `${100 - Math.round(transportProgress * 100)}px` }" />
              <g v-if="pickupNodeId" class="waypoint pickup">
                <circle :cx="point(pickupNodeId).x" :cy="point(pickupNodeId).y" r="13" />
                <text :x="point(pickupNodeId).x" :y="point(pickupNodeId).y - 22">取货</text>
              </g>
              <g v-if="dropoffNodeId" class="waypoint dropoff">
                <circle :cx="point(dropoffNodeId).x" :cy="point(dropoffNodeId).y" r="13" />
                <text :x="point(dropoffNodeId).x" :y="point(dropoffNodeId).y - 22">放货</text>
              </g>
            </g>

            <g class="station-nodes">
              <g v-for="node in nodes.filter((item) => item.node_type !== 'intersection')" :key="node.id">
                <circle :cx="point(node.id).x" :cy="point(node.id).y" r="9" :fill="nodeColor(node.node_type)" />
                <text :x="point(node.id).x" :y="point(node.id).y + 24">{{ node.code }}</text>
              </g>
            </g>

            <g
              v-if="vehicle"
              class="demo-vehicle"
              :class="{ loaded: vehicle.loaded }"
              :transform="`translate(${vehicle.x} ${vehicle.y}) rotate(${vehicle.angle})`"
            >
              <circle class="vehicle-wave" r="28" />
              <circle class="vehicle-halo" r="20" />
              <rect class="vehicle-shadow" x="-12" y="-4" width="24" height="18" rx="6" />
              <rect class="vehicle-body" x="-13" y="-9" width="26" height="18" rx="5" />
              <rect class="vehicle-cargo" x="-5" y="-5" width="10" height="10" rx="2" />
              <circle class="vehicle-wheel" cx="-9" cy="-9" r="2.5" />
              <circle class="vehicle-wheel" cx="9" cy="-9" r="2.5" />
              <circle class="vehicle-wheel" cx="-9" cy="9" r="2.5" />
              <circle class="vehicle-wheel" cx="9" cy="9" r="2.5" />
              <path class="vehicle-heading" d="M13 0 L21 -5 L21 5 Z" />
            </g>
          </svg>

          <div class="map-hud">
            <span>{{ demoRoute ? `路线回放 · ${routePhase}` : '等待调度路线' }}</span>
            <strong>{{ Math.round(transportProgress * 100) }}%</strong>
            <div class="map-hud-track"><i :style="{ width: `${transportProgress * 100}%` }"></i></div>
          </div>
          <div class="task-float">
            <span>{{ taskCode }}</span>
            <strong>{{ agvCode }}</strong>
          </div>
        </div>

        <div class="metric-strip">
          <div><span>运输路线</span><strong>{{ nodeMap[pickupNodeId]?.code || 'S10' }} → {{ nodeMap[dropoffNodeId]?.code || 'S1' }}</strong></div>
          <div><span>规划里程</span><strong>{{ totalDistance || '--' }} m</strong></div>
          <div><span>预计耗时</span><strong>{{ estimatedDuration ? Math.round(estimatedDuration) : '--' }} s</strong></div>
          <div :class="{ danger: openAlertCount }"><span>开放告警</span><strong>{{ openAlertCount }}</strong></div>
        </div>
      </section>

      <aside class="decision-board">
        <div class="decision-heading">
          <div><span>CLOSED-LOOP STATE</span><h2>业务状态链</h2></div>
          <span class="order-no">{{ demoOrder.order_no }}</span>
        </div>

        <div class="stage-rail">
          <article
            v-for="stage in stages"
            :key="stage.key"
            class="stage-row"
            :class="stage.state"
          >
            <span class="stage-number">{{ stage.number }}</span>
            <div class="stage-copy">
              <strong>{{ stage.title }}</strong>
              <small>{{ stage.detail }}</small>
            </div>
            <i class="stage-state"></i>
          </article>
        </div>

        <article class="vision-panel" :class="{ failed: failRecord && !passRecord, passed: passRecord }">
          <div class="vision-panel-head">
            <div>
              <span>VISION QUALITY GATE</span>
              <h3>{{ passRecord ? '复检通过' : failRecord ? '检测不合格' : '等待视觉判定' }}</h3>
            </div>
            <span class="vision-verdict">{{ latestVision?.quality_result_display || '待检' }}</span>
          </div>
          <div class="vision-content">
            <img v-if="latestVision?.result_image_url" :src="latestVision.result_image_url" alt="视觉检测结果" />
            <div v-else class="vision-placeholder">
              <span>QC</span>
              <small>AGV 到达质检工位后自动执行</small>
            </div>
            <div class="vision-copy">
              <strong>{{ latestVision?.verdict_display || '质量门禁尚未触发' }}</strong>
              <p v-if="failRecord && !passRecord">视觉结论触发严重告警，工单立即停止后续流转。</p>
              <p v-else-if="passRecord">复检结论解除质量告警，剩余工序恢复执行。</p>
              <p v-else>系统等待运输与生产工序完成后提交质检。</p>
              <span v-if="latestVision">算法耗时 {{ Math.round(Number(latestVision.elapsed_ms || 0)) }} ms</span>
            </div>
          </div>
        </article>

        <article v-if="qualityAlert" class="alert-panel" :class="qualityAlert.status">
          <div class="alert-icon">!</div>
          <div>
            <span>{{ qualityAlert.severity_display }} · {{ qualityAlert.status_display }}</span>
            <strong>{{ qualityAlert.title }}</strong>
            <p>{{ qualityAlert.message }}</p>
          </div>
        </article>

        <article class="event-panel">
          <div class="event-panel-head"><h3>真实事件流</h3><span>{{ eventRows.length }} 条</span></div>
          <div class="event-list">
            <div v-for="event in eventRows" :key="event.id" class="event-row">
              <i></i>
              <div><strong>{{ event.summary }}</strong><span>{{ formatTime(event.created_at) }} · {{ event.actor }}</span></div>
            </div>
          </div>
        </article>
      </aside>
    </main>

    <section v-if="loading" class="presentation-loading">
      <div class="loading-orbit"></div>
      <strong>正在读取演示业务状态</strong>
    </section>

    <section v-else-if="error" class="presentation-error">
      <span>DEMO STOPPED</span>
      <h2>演示场景暂不可用</h2>
      <p>{{ error }}</p>
      <code>python manage.py presentation_demo --rebuild</code>
      <small>修复后刷新页面。系统不会用假状态继续播放。</small>
    </section>

    <footer v-if="demoOrder" class="presentation-footer">
      <span>演示工单 {{ demoOrder.order_no }} · 数据来自现有业务接口</span>
      <span>{{ paused ? '动画已暂停 · 业务状态保持真实' : running ? '闭环演示进行中' : '可重复运行的独立演示场景' }}</span>
    </footer>
  </div>
</template>

<style scoped>
.presentation-page {
  --demo-bg: #07100c;
  --demo-panel: rgba(11, 27, 20, 0.9);
  --demo-panel-soft: rgba(16, 38, 28, 0.74);
  --demo-line: rgba(127, 191, 158, 0.2);
  --demo-text: #eef8f1;
  --demo-muted: #8ca99a;
  --demo-green: #45d18c;
  --demo-amber: #f2bd58;
  --demo-red: #ff786b;
  --demo-cyan: #55d7d0;
  position: relative;
  min-height: 100vh;
  height: 100vh;
  overflow: hidden;
  display: flex;
  flex-direction: column;
  padding: clamp(18px, 2.2vw, 34px);
  color: var(--demo-text);
  background:
    radial-gradient(circle at 12% 15%, rgba(41, 124, 89, 0.2), transparent 28%),
    radial-gradient(circle at 86% 10%, rgba(195, 146, 55, 0.12), transparent 22%),
    linear-gradient(145deg, #07100c 0%, #0b1711 52%, #060c09 100%);
  font-family: var(--font-body);
}

.presentation-page::before {
  content: "";
  position: absolute;
  inset: 0;
  opacity: 0.07;
  background-image:
    linear-gradient(rgba(147, 207, 174, 0.32) 1px, transparent 1px),
    linear-gradient(90deg, rgba(147, 207, 174, 0.32) 1px, transparent 1px);
  background-size: 42px 42px;
  mask-image: linear-gradient(120deg, #000, transparent 68%);
  pointer-events: none;
}

.presentation-glow { position: absolute; border-radius: 50%; filter: blur(60px); pointer-events: none; }
.presentation-glow-a { width: 380px; height: 380px; left: -160px; bottom: -140px; background: rgba(52, 169, 113, 0.16); }
.presentation-glow-b { width: 310px; height: 310px; right: -100px; top: 22%; background: rgba(242, 189, 88, 0.09); }

.presentation-header {
  position: relative;
  z-index: 2;
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 28px;
  padding-bottom: 18px;
  border-bottom: 1px solid var(--demo-line);
}
.presentation-brand { display: flex; align-items: center; gap: 14px; }
.presentation-brand img { width: 44px; height: 44px; border-radius: 12px; box-shadow: 0 10px 30px rgba(0, 0, 0, 0.32); }
.presentation-brand div { display: grid; gap: 4px; }
.presentation-brand span { color: var(--demo-muted); font-size: 11px; font-weight: 700; letter-spacing: 0.14em; }
.presentation-brand strong { font-family: var(--font-kai); font-size: clamp(19px, 1.65vw, 28px); font-weight: 720; letter-spacing: 0.055em; }
.presentation-header-right { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; justify-content: flex-end; }
.data-source {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  padding: 7px 10px;
  border: 1px solid rgba(69, 209, 140, 0.22);
  border-radius: 999px;
  color: #a9d6bb;
  background: rgba(37, 102, 70, 0.16);
  font-size: 10.5px;
}
.data-source i { width: 6px; height: 6px; border-radius: 50%; background: var(--demo-green); box-shadow: 0 0 0 4px rgba(69, 209, 140, 0.12); }
.header-status { padding: 7px 11px; border: 1px solid var(--demo-line); border-radius: 999px; color: var(--demo-muted); font-size: 10.5px; }
.header-status.in_progress { color: #b8e7cd; border-color: rgba(69, 209, 140, 0.28); }
.header-status.blocked { color: #ffb2aa; border-color: rgba(255, 120, 107, 0.38); background: rgba(255, 120, 107, 0.08); }
.header-status.completed { color: #ffd88b; border-color: rgba(242, 189, 88, 0.34); }
.presentation-controls { display: flex; gap: 7px; }
.presentation-controls button,
.presentation-controls .presentation-back { min-height: 34px; padding: 0 13px; border-radius: 8px; font: inherit; font-size: 11px; font-weight: 720; cursor: pointer; }
.control-primary { border: 1px solid #4fcf91; background: #267b54; color: #f1fff6; }
.control-primary:hover { background: #319764; }
.control-secondary { border: 1px solid var(--demo-line); background: rgba(255, 255, 255, 0.035); color: #bfd4c8; }
.control-secondary:hover { border-color: rgba(85, 215, 208, 0.42); color: var(--demo-cyan); }
.presentation-controls button:disabled { opacity: 0.45; cursor: not-allowed; }
.presentation-back { display: inline-flex; align-items: center; justify-content: center; text-decoration: none; }

.presentation-main {
  position: relative;
  z-index: 1;
  flex: 1 1 auto;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1.72fr) minmax(350px, 0.78fr);
  gap: clamp(14px, 1.5vw, 24px);
  padding-top: clamp(14px, 1.4vw, 22px);
}
.transport-board, .decision-board {
  min-height: 0;
  border: 1px solid var(--demo-line);
  border-radius: 20px;
  background: linear-gradient(155deg, rgba(13, 31, 23, 0.94), rgba(7, 18, 13, 0.9));
  box-shadow: 0 28px 80px rgba(0, 0, 0, 0.34), inset 0 1px 0 rgba(255, 255, 255, 0.025);
}
.transport-board { display: flex; flex-direction: column; padding: clamp(15px, 1.4vw, 22px); }
.board-heading { flex: 0 0 auto; display: flex; align-items: flex-start; justify-content: space-between; gap: 20px; margin-bottom: 14px; }
.board-kicker { color: var(--demo-green); font-size: 9.5px; font-weight: 800; letter-spacing: 0.18em; }
.board-heading h1 { margin: 5px 0 0; font-family: var(--font-kai); font-size: clamp(24px, 2.4vw, 40px); font-weight: 720; letter-spacing: 0.045em; }
.board-live { display: flex; align-items: center; gap: 10px; max-width: 44%; padding: 8px 11px; border: 1px solid var(--demo-line); border-radius: 10px; background: rgba(255, 255, 255, 0.025); }
.live-dot { width: 8px; height: 8px; flex: 0 0 auto; border-radius: 50%; background: #5d776a; }
.live-dot.active { background: var(--demo-green); box-shadow: 0 0 0 5px rgba(69, 209, 140, 0.12); animation: live-pulse 1.4s ease-out infinite; }
.board-live div { min-width: 0; display: grid; gap: 2px; }
.board-live strong { font-size: 11.5px; }
.board-live small { overflow: hidden; color: var(--demo-muted); font-size: 9px; text-overflow: ellipsis; white-space: nowrap; }

.map-stage {
  position: relative;
  flex: 1 1 auto;
  min-height: 0;
  overflow: hidden;
  border: 1px solid rgba(143, 201, 169, 0.16);
  border-radius: 16px;
  background:
    radial-gradient(circle at 50% 70%, rgba(41, 126, 88, 0.08), transparent 50%),
    #07120d;
  box-shadow: inset 0 0 70px rgba(20, 78, 52, 0.14);
}
.map-stage::after {
  content: "";
  position: absolute;
  inset: auto 5% -12% 5%;
  height: 25%;
  background: radial-gradient(ellipse, rgba(52, 133, 95, 0.16), transparent 68%);
  filter: blur(20px);
  pointer-events: none;
}
.map-stage-grid {
  position: absolute;
  inset: 0;
  opacity: 0.2;
  background-image:
    linear-gradient(rgba(113, 179, 143, 0.2) 1px, transparent 1px),
    linear-gradient(90deg, rgba(113, 179, 143, 0.2) 1px, transparent 1px);
  background-size: 34px 34px;
  mask-image: linear-gradient(#000, transparent 88%);
}
.map-stage svg { position: relative; z-index: 1; width: 100%; height: 100%; min-height: 0; display: block; transform: perspective(1200px) rotateX(1.8deg); transform-origin: center 70%; }
.map-edges line { stroke: rgba(100, 151, 124, 0.34); stroke-width: 1.4; vector-effect: non-scaling-stroke; }
.obstacle-shadow { fill: rgba(0, 0, 0, 0.52); filter: blur(4px); }
.obstacle-top { fill: #1b2d24; stroke: rgba(129, 173, 150, 0.3); stroke-width: 1.5; filter: drop-shadow(0 6px 7px rgba(0, 0, 0, 0.28)); }
.route-glow { fill: none; stroke: rgba(69, 209, 140, 0.28); stroke-width: 18; stroke-linecap: round; stroke-linejoin: round; filter: blur(8px); }
.route-dash { fill: none; stroke: rgba(99, 224, 168, 0.82); stroke-width: 4; stroke-linecap: round; stroke-linejoin: round; stroke-dasharray: 9 8; animation: route-flow 1.2s linear infinite; }
.route-progress { fill: none; stroke: #7df0bd; stroke-width: 1.5; stroke-linecap: round; stroke-dasharray: 100px; stroke-dashoffset: 0; opacity: 0.76; }
.waypoint circle { fill: #0b1e15; stroke-width: 3; }
.waypoint.pickup circle { stroke: var(--demo-green); }
.waypoint.dropoff circle { stroke: var(--demo-amber); }
.waypoint text { font-size: 12px; font-weight: 750; fill: #cce3d7; text-anchor: middle; paint-order: stroke; stroke: #07100c; stroke-width: 3px; }
.station-nodes circle { stroke: #07100c; stroke-width: 2; filter: drop-shadow(0 4px 5px rgba(0, 0, 0, 0.35)); }
.station-nodes text { fill: #98b7a8; font-size: 9px; font-weight: 650; text-anchor: middle; }
.demo-vehicle { filter: drop-shadow(0 7px 8px rgba(0, 0, 0, 0.5)); }
.vehicle-wave { fill: none; stroke: var(--demo-cyan); stroke-width: 1.5; opacity: 0; animation: vehicle-wave 1.9s ease-out infinite; }
.vehicle-halo { fill: rgba(85, 215, 208, 0.17); stroke: rgba(85, 215, 208, 0.58); stroke-width: 1.5; }
.vehicle-shadow { fill: rgba(0, 0, 0, 0.5); transform: translateY(8px); filter: blur(3px); }
.vehicle-body { fill: var(--demo-cyan); stroke: #07100c; stroke-width: 2; }
.vehicle-cargo { fill: var(--demo-amber); stroke: #07100c; stroke-width: 1; opacity: 0; transition: opacity 180ms ease; }
.demo-vehicle.loaded .vehicle-cargo { opacity: 1; }
.demo-vehicle.loaded .vehicle-body, .demo-vehicle.loaded .vehicle-heading { fill: var(--demo-amber); }
.vehicle-wheel { fill: #07100c; }
.vehicle-heading { fill: var(--demo-cyan); }
.map-hud {
  position: absolute;
  z-index: 2;
  top: 14px;
  left: 14px;
  width: min(290px, calc(100% - 28px));
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: 7px 12px;
  padding: 10px 12px;
  border: 1px solid rgba(85, 215, 208, 0.22);
  border-radius: 11px;
  background: rgba(6, 18, 12, 0.78);
  backdrop-filter: blur(12px);
}
.map-hud span { color: #a7caba; font-size: 10px; font-weight: 650; }
.map-hud strong { color: var(--demo-text); font-size: 11px; font-variant-numeric: tabular-nums; }
.map-hud-track { grid-column: 1 / -1; height: 3px; overflow: hidden; border-radius: 999px; background: rgba(255, 255, 255, 0.08); }
.map-hud-track i { display: block; height: 100%; border-radius: inherit; background: linear-gradient(90deg, var(--demo-cyan), var(--demo-green), var(--demo-amber)); }
.task-float {
  position: absolute;
  z-index: 2;
  right: 14px;
  bottom: 13px;
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 10px;
  border: 1px solid var(--demo-line);
  border-radius: 9px;
  background: rgba(6, 18, 12, 0.76);
  backdrop-filter: blur(10px);
}
.task-float span { color: var(--demo-muted); font-family: var(--font-mono); font-size: 9px; }
.task-float strong { color: var(--demo-cyan); font-size: 10px; }

.metric-strip { flex: 0 0 auto; display: grid; grid-template-columns: 1.25fr repeat(3, 0.75fr); gap: 10px; margin-top: 12px; }
.metric-strip > div { display: grid; gap: 4px; padding: 10px 12px; border: 1px solid var(--demo-line); border-radius: 10px; background: rgba(255, 255, 255, 0.022); }
.metric-strip span { color: var(--demo-muted); font-size: 9px; }
.metric-strip strong { font-size: 13px; font-variant-numeric: tabular-nums; }
.metric-strip .danger strong { color: var(--demo-red); }

.decision-board { display: flex; flex-direction: column; gap: 12px; padding: clamp(14px, 1.2vw, 19px); overflow: hidden; }
.decision-heading { display: flex; align-items: flex-start; justify-content: space-between; gap: 14px; }
.decision-heading span { color: var(--demo-green); font-size: 8.5px; font-weight: 800; letter-spacing: 0.17em; }
.decision-heading h2 { margin: 4px 0 0; font-family: var(--font-ink); font-size: 21px; }
.order-no { color: var(--demo-muted) !important; font-family: var(--font-mono); font-size: 8px !important; letter-spacing: 0 !important; }
.stage-rail { display: grid; gap: 5px; }
.stage-row { position: relative; display: grid; grid-template-columns: 34px minmax(0, 1fr) 10px; gap: 10px; align-items: center; min-height: 46px; padding: 7px 9px; border: 1px solid transparent; border-radius: 9px; background: rgba(255, 255, 255, 0.018); }
.stage-row.complete { background: rgba(69, 209, 140, 0.055); }
.stage-row.active { border-color: rgba(85, 215, 208, 0.24); background: rgba(85, 215, 208, 0.07); }
.stage-row.error { border-color: rgba(255, 120, 107, 0.3); background: rgba(255, 120, 107, 0.075); }
.stage-number { width: 30px; height: 30px; display: grid; place-items: center; border-radius: 8px; background: rgba(255, 255, 255, 0.05); color: #789486; font-size: 9px; font-weight: 800; }
.stage-row.complete .stage-number { background: var(--demo-green); color: #06120c; }
.stage-row.active .stage-number { background: var(--demo-cyan); color: #06120c; }
.stage-row.error .stage-number { background: var(--demo-red); color: #1d0806; }
.stage-copy { min-width: 0; display: grid; gap: 2px; }
.stage-copy strong { font-size: 11.5px; }
.stage-copy small { overflow: hidden; color: var(--demo-muted); font-size: 9px; text-overflow: ellipsis; white-space: nowrap; }
.stage-state { width: 7px; height: 7px; border-radius: 50%; background: #526b5e; }
.stage-row.complete .stage-state { background: var(--demo-green); box-shadow: 0 0 8px rgba(69, 209, 140, 0.6); }
.stage-row.active .stage-state { background: var(--demo-cyan); box-shadow: 0 0 8px rgba(85, 215, 208, 0.7); animation: state-pulse 1.2s ease-out infinite; }
.stage-row.error .stage-state { background: var(--demo-red); box-shadow: 0 0 9px rgba(255, 120, 107, 0.7); }

.vision-panel { border: 1px solid var(--demo-line); border-radius: 12px; padding: 12px; background: rgba(255, 255, 255, 0.025); transition: border-color 180ms ease, background 180ms ease; }
.vision-panel.failed { border-color: rgba(255, 120, 107, 0.42); background: rgba(255, 120, 107, 0.07); }
.vision-panel.passed { border-color: rgba(69, 209, 140, 0.32); background: rgba(69, 209, 140, 0.055); }
.vision-panel-head { display: flex; justify-content: space-between; gap: 10px; align-items: flex-start; }
.vision-panel-head span { color: var(--demo-muted); font-size: 8.5px; font-weight: 750; letter-spacing: 0.12em; }
.vision-panel-head h3 { margin: 3px 0 0; font-size: 16px; }
.vision-verdict { padding: 5px 8px; border: 1px solid var(--demo-line); border-radius: 999px; color: var(--demo-text) !important; letter-spacing: 0 !important; }
.vision-panel.failed .vision-verdict { color: #ffc1ba !important; border-color: rgba(255, 120, 107, 0.35); }
.vision-panel.passed .vision-verdict { color: #bff1d5 !important; border-color: rgba(69, 209, 140, 0.32); }
.vision-content { display: grid; grid-template-columns: 104px minmax(0, 1fr); gap: 11px; align-items: stretch; margin-top: 10px; }
.vision-content img, .vision-placeholder { width: 100%; min-height: 82px; max-height: 112px; object-fit: cover; border-radius: 8px; border: 1px solid var(--demo-line); background: #050b08; }
.vision-placeholder { display: grid; place-items: center; align-content: center; gap: 5px; color: #557364; }
.vision-placeholder span { font-family: var(--font-mono); font-size: 21px; font-weight: 800; }
.vision-placeholder small { padding: 0 8px; text-align: center; font-size: 8px; line-height: 1.55; }
.vision-copy { min-width: 0; display: flex; flex-direction: column; justify-content: center; gap: 5px; }
.vision-copy strong { font-size: 12px; }
.vision-copy p { margin: 0; color: var(--demo-muted); font-size: 9.5px; line-height: 1.55; }
.vision-copy span { color: #6d8d7c; font-family: var(--font-mono); font-size: 8.5px; }

.alert-panel { display: grid; grid-template-columns: 30px minmax(0, 1fr); gap: 10px; padding: 11px; border: 1px solid rgba(255, 120, 107, 0.38); border-radius: 11px; background: rgba(255, 120, 107, 0.08); animation: alert-in 220ms ease-out; }
.alert-panel.resolved { border-color: rgba(69, 209, 140, 0.3); background: rgba(69, 209, 140, 0.055); }
.alert-icon { width: 30px; height: 30px; display: grid; place-items: center; border-radius: 8px; background: var(--demo-red); color: #1d0806; font-size: 16px; font-weight: 900; }
.alert-panel.resolved .alert-icon { background: var(--demo-green); }
.alert-panel > div:last-child { min-width: 0; display: grid; gap: 3px; }
.alert-panel span { color: #ffaba3; font-size: 8.5px; }
.alert-panel.resolved span { color: #9de1bc; }
.alert-panel strong { font-size: 11.5px; }
.alert-panel p { margin: 0; color: var(--demo-muted); font-size: 9px; line-height: 1.45; }
.event-panel { min-height: 0; flex: 1 1 auto; overflow: hidden; border-top: 1px solid var(--demo-line); padding-top: 10px; }
.event-panel-head { display: flex; align-items: center; justify-content: space-between; }
.event-panel-head h3 { margin: 0; font-size: 11px; }
.event-panel-head span { color: var(--demo-muted); font-size: 8.5px; }
.event-list { display: grid; gap: 0; margin-top: 6px; max-height: 150px; overflow: hidden; }
.event-row { display: grid; grid-template-columns: 10px minmax(0, 1fr); gap: 7px; padding: 6px 0; border-bottom: 1px solid rgba(127, 191, 158, 0.09); }
.event-row i { width: 5px; height: 5px; margin-top: 5px; border-radius: 50%; background: var(--demo-green); }
.event-row div { min-width: 0; display: grid; gap: 2px; }
.event-row strong { overflow: hidden; font-size: 9px; font-weight: 600; text-overflow: ellipsis; white-space: nowrap; }
.event-row span { color: #5f7c6e; font-family: var(--font-mono); font-size: 7.5px; }

.presentation-loading, .presentation-error {
  position: relative;
  z-index: 1;
  flex: 1 1 auto;
  display: grid;
  place-items: center;
  align-content: center;
  gap: 14px;
  text-align: center;
}
.presentation-loading strong { color: var(--demo-muted); font-size: 13px; }
.loading-orbit { width: 38px; height: 38px; border: 2px solid rgba(85, 215, 208, 0.15); border-top-color: var(--demo-cyan); border-radius: 50%; animation: spin 0.8s linear infinite; }
.presentation-error span { color: var(--demo-red); font-size: 9px; font-weight: 800; letter-spacing: 0.2em; }
.presentation-error h2 { margin: 0; font-family: var(--font-kai); font-size: 30px; letter-spacing: 0.04em; }
.presentation-error p { max-width: 700px; margin: 0; color: #c6d9ce; font-size: 13px; line-height: 1.7; }
.presentation-error code { padding: 10px 14px; border: 1px solid var(--demo-line); border-radius: 8px; background: #07110c; color: #a8d9c0; font-family: var(--font-mono); font-size: 11px; }
.presentation-error small { color: var(--demo-muted); font-size: 10px; }

.presentation-footer {
  position: relative;
  z-index: 1;
  flex: 0 0 auto;
  display: flex;
  justify-content: space-between;
  gap: 20px;
  padding-top: 10px;
  color: #5f7c6e;
  font-size: 8.5px;
}

@keyframes route-flow { to { stroke-dashoffset: -17; } }
@keyframes live-pulse { 0% { box-shadow: 0 0 0 0 rgba(69, 209, 140, 0.38); } 100% { box-shadow: 0 0 0 9px transparent; } }
@keyframes state-pulse { 0% { box-shadow: 0 0 0 0 rgba(85, 215, 208, 0.42); } 100% { box-shadow: 0 0 0 7px transparent; } }
@keyframes vehicle-wave { 0% { opacity: 0.65; transform: scale(0.55); } 100% { opacity: 0; transform: scale(1.25); } }
@keyframes alert-in { from { opacity: 0; transform: translateY(5px); } }
@keyframes spin { to { transform: rotate(360deg); } }

@media (max-width: 1450px) {
  .presentation-page { padding: 20px; }
  .presentation-main { grid-template-columns: minmax(0, 1.55fr) minmax(330px, 0.75fr); }
  .vision-content { grid-template-columns: 88px minmax(0, 1fr); }
  .decision-board { gap: 9px; }
  .stage-row { min-height: 42px; }
  .event-list { max-height: 100px; }
}

@media (max-height: 820px) {
  .presentation-header { padding-bottom: 12px; }
  .presentation-main { padding-top: 12px; }
  .board-heading { margin-bottom: 9px; }
  .board-heading h1 { font-size: 28px; }
  .metric-strip { margin-top: 8px; }
  .metric-strip > div { padding-block: 7px; }
  .decision-board { gap: 7px; }
  .stage-row { min-height: 39px; padding-block: 5px; }
  .vision-content img, .vision-placeholder { min-height: 64px; max-height: 80px; }
  .event-panel { padding-top: 7px; }
  .event-list { max-height: 72px; }
}

@media (prefers-reduced-motion: reduce) {
  .route-dash, .live-dot.active, .stage-row.active .stage-state, .vehicle-wave, .loading-orbit {
    animation: none !important;
  }
}

@media (max-width: 1080px) {
  .presentation-page { height: auto; min-height: 100vh; overflow: auto; }
  .presentation-main { grid-template-columns: 1fr; }
  .transport-board { min-height: 720px; }
  .decision-board { min-height: 640px; }
}

/* Keep the presentation inside the project's warm paper-and-ink visual system. */
.presentation-page {
  --demo-bg: #f3efe3;
  --demo-panel: rgba(250, 247, 237, 0.9);
  --demo-panel-soft: rgba(246, 242, 230, 0.84);
  --demo-line: rgba(38, 70, 54, 0.16);
  --demo-text: #17221c;
  --demo-muted: #68746d;
  --demo-green: #19734f;
  --demo-amber: #aa681c;
  --demo-red: #a23a1a;
  --demo-cyan: #156f65;
  color: var(--demo-text);
  background:
    linear-gradient(100deg, rgba(243, 239, 227, 0.96), rgba(243, 239, 227, 0.8)),
    url("/dao-jian-wuxia-banner.webp") 92% 80% / 900px auto no-repeat,
    #f3efe3;
}
.presentation-page::before {
  opacity: 0.08;
  background-image:
    linear-gradient(rgba(45, 78, 61, 0.2) 1px, transparent 1px),
    linear-gradient(90deg, rgba(45, 78, 61, 0.2) 1px, transparent 1px);
  mask-image: linear-gradient(115deg, #000, transparent 72%);
}
.presentation-glow-a { background: rgba(58, 120, 86, 0.08); }
.presentation-glow-b { background: rgba(162, 58, 26, 0.06); }
.presentation-header { border-bottom-color: rgba(38, 70, 54, 0.18); }
.presentation-brand img { box-shadow: 0 8px 22px rgba(35, 51, 40, 0.16); }
.presentation-brand span { color: #65746b; }
.presentation-brand strong { color: #17221c; }
.data-source {
  border-color: rgba(25, 115, 79, 0.24);
  color: #366c53;
  background: rgba(255, 255, 255, 0.48);
}
.data-source i { background: var(--demo-green); box-shadow: 0 0 0 4px rgba(25, 115, 79, 0.1); }
.header-status {
  color: #68746d;
  border-color: rgba(38, 70, 54, 0.17);
  background: rgba(255, 255, 255, 0.42);
}
.header-status.in_progress { color: #176248; border-color: rgba(25, 115, 79, 0.26); background: rgba(35, 122, 83, 0.07); }
.header-status.blocked { color: #8f3217; border-color: rgba(162, 58, 26, 0.34); background: rgba(162, 58, 26, 0.07); }
.header-status.completed { color: #8c5a16; border-color: rgba(170, 104, 28, 0.28); background: rgba(170, 104, 28, 0.07); }
.control-primary { border-color: #245b45; background: #285342; color: #fff9ea; }
.control-primary:hover { background: #1f4436; }
.control-secondary { border-color: rgba(38, 70, 54, 0.2); background: rgba(255, 255, 255, 0.54); color: #41584b; }
.control-secondary:hover { border-color: rgba(21, 111, 101, 0.38); color: #156f65; background: rgba(255, 255, 255, 0.76); }
.transport-board,
.decision-board {
  border-color: rgba(38, 70, 54, 0.16);
  background: linear-gradient(150deg, rgba(252, 250, 244, 0.94), rgba(244, 240, 228, 0.88));
  box-shadow: 0 20px 60px rgba(51, 57, 49, 0.1), inset 0 1px 0 rgba(255, 255, 255, 0.72);
}
.board-kicker { color: #2f7659; }
.board-heading h1 { color: #17221c; }
.board-live {
  border-color: rgba(38, 70, 54, 0.15);
  background: rgba(255, 255, 255, 0.46);
}
.live-dot { background: #8d9b92; }
.live-dot.active { background: var(--demo-green); box-shadow: 0 0 0 5px rgba(25, 115, 79, 0.1); }
.board-live small { color: #718078; }
.map-stage {
  border-color: rgba(38, 70, 54, 0.15);
  background:
    radial-gradient(circle at 50% 68%, rgba(54, 118, 84, 0.055), transparent 50%),
    #eee9db;
  box-shadow: inset 0 0 65px rgba(88, 81, 58, 0.045);
}
.map-stage::after { background: radial-gradient(ellipse, rgba(54, 98, 73, 0.09), transparent 68%); }
.map-stage-grid {
  opacity: 0.2;
  background-image:
    linear-gradient(rgba(72, 94, 80, 0.2) 1px, transparent 1px),
    linear-gradient(90deg, rgba(72, 94, 80, 0.2) 1px, transparent 1px);
}
.map-edges line { stroke: rgba(62, 89, 73, 0.34); }
.obstacle-shadow { fill: rgba(65, 55, 42, 0.16); }
.obstacle-top {
  fill: #ded8c9;
  stroke: rgba(68, 84, 73, 0.28);
  filter: drop-shadow(0 5px 5px rgba(68, 57, 43, 0.12));
}
.route-glow { stroke: rgba(21, 111, 101, 0.18); }
.route-dash { stroke: rgba(21, 111, 101, 0.84); }
.route-progress { stroke: #a23a1a; opacity: 0.66; }
.waypoint circle { fill: #f5f1e6; }
.waypoint.pickup circle { stroke: #19734f; }
.waypoint.dropoff circle { stroke: #aa681c; }
.waypoint text { fill: #3b4b41; stroke: #eee9db; }
.station-nodes circle { stroke: #eee9db; filter: drop-shadow(0 3px 4px rgba(68, 57, 43, 0.18)); }
.station-nodes text { fill: #53675a; }
.vehicle-wave { stroke: var(--demo-cyan); }
.vehicle-halo { fill: rgba(21, 111, 101, 0.12); stroke: rgba(21, 111, 101, 0.46); }
.vehicle-shadow { fill: rgba(64, 52, 39, 0.25); }
.vehicle-body { fill: var(--demo-cyan); stroke: #f4f0e4; }
.vehicle-cargo { stroke: #f4f0e4; }
.vehicle-wheel { fill: #f4f0e4; }
.vehicle-heading { fill: var(--demo-cyan); }
.map-hud {
  border-color: rgba(21, 111, 101, 0.18);
  background: rgba(250, 247, 237, 0.82);
  box-shadow: 0 7px 20px rgba(47, 54, 47, 0.08);
}
.map-hud span { color: #50675a; }
.map-hud strong { color: #22342a; }
.map-hud-track { background: rgba(39, 68, 53, 0.12); }
.task-float {
  border-color: rgba(38, 70, 54, 0.15);
  background: rgba(250, 247, 237, 0.84);
  box-shadow: 0 7px 20px rgba(47, 54, 47, 0.08);
}
.task-float span { color: #758279; }
.task-float strong { color: #156f65; }
.metric-strip > div {
  border-color: rgba(38, 70, 54, 0.14);
  background: rgba(255, 255, 255, 0.45);
}
.metric-strip span { color: #748078; }
.metric-strip strong { color: #1f3027; }
.decision-heading span { color: #2f7659; }
.decision-heading h2 { color: #17221c; }
.order-no { color: #76837a !important; }
.stage-row { background: rgba(255, 255, 255, 0.36); }
.stage-row.complete { background: rgba(25, 115, 79, 0.06); }
.stage-row.active { border-color: rgba(21, 111, 101, 0.22); background: rgba(21, 111, 101, 0.065); }
.stage-row.error { border-color: rgba(162, 58, 26, 0.27); background: rgba(162, 58, 26, 0.065); }
.stage-number { background: rgba(38, 70, 54, 0.07); color: #6b7d72; }
.stage-row.complete .stage-number { background: #19734f; color: #fffaf0; }
.stage-row.active .stage-number { background: #156f65; color: #fffaf0; }
.stage-row.error .stage-number { background: #a23a1a; color: #fffaf0; }
.stage-copy small { color: #748078; }
.stage-state { background: #a7b1aa; }
.stage-row.complete .stage-state { background: #19734f; box-shadow: 0 0 8px rgba(25, 115, 79, 0.38); }
.stage-row.active .stage-state { background: #156f65; box-shadow: 0 0 8px rgba(21, 111, 101, 0.4); }
.stage-row.error .stage-state { background: #a23a1a; box-shadow: 0 0 9px rgba(162, 58, 26, 0.38); }
.vision-panel {
  border-color: rgba(38, 70, 54, 0.15);
  background: rgba(255, 255, 255, 0.42);
}
.vision-panel.failed { border-color: rgba(162, 58, 26, 0.34); background: rgba(162, 58, 26, 0.055); }
.vision-panel.passed { border-color: rgba(25, 115, 79, 0.28); background: rgba(25, 115, 79, 0.05); }
.vision-panel-head span { color: #718078; }
.vision-verdict { color: #384c40 !important; border-color: rgba(38, 70, 54, 0.16); background: rgba(255, 255, 255, 0.46); }
.vision-panel.failed .vision-verdict { color: #8f3217 !important; border-color: rgba(162, 58, 26, 0.28); }
.vision-panel.passed .vision-verdict { color: #176248 !important; border-color: rgba(25, 115, 79, 0.26); }
.vision-content img,
.vision-placeholder { border-color: rgba(38, 70, 54, 0.14); background: #e8e2d3; }
.vision-placeholder { color: #7e8f84; }
.vision-copy p { color: #66786d; }
.vision-copy span { color: #7d8a82; }
.alert-panel { border-color: rgba(162, 58, 26, 0.3); background: rgba(162, 58, 26, 0.07); box-shadow: 0 6px 20px rgba(92, 45, 28, 0.06); }
.alert-panel.resolved { border-color: rgba(25, 115, 79, 0.25); background: rgba(25, 115, 79, 0.055); }
.alert-icon { background: #a23a1a; color: #fff8ed; }
.alert-panel.resolved .alert-icon { background: #19734f; }
.alert-panel span { color: #8f3217; }
.alert-panel.resolved span { color: #176248; }
.alert-panel p { color: #6d7a71; }
.event-panel { border-top-color: rgba(38, 70, 54, 0.14); }
.event-panel-head span { color: #79867e; }
.event-row { border-bottom-color: rgba(38, 70, 54, 0.09); }
.event-row i { background: #19734f; }
.event-row span { color: #849087; }
.presentation-loading strong { color: #56695e; }
.loading-orbit { border-color: rgba(21, 111, 101, 0.14); border-top-color: #156f65; }
.presentation-error span { color: #a23a1a; }
.presentation-error h2 { color: #17221c; }
.presentation-error p { color: #506258; }
.presentation-error code { border-color: rgba(38, 70, 54, 0.15); background: #f8f4e8; color: #385b49; }
.presentation-error small { color: #748078; }
.presentation-footer { color: #7b877f; }
</style>
