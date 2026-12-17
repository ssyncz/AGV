<script setup>
import InkMetric from '../components/InkMetric.vue'
import InkMark from '../components/InkMark.vue'
import StatusBadge from '../components/StatusBadge.vue'
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, nextTick, onMounted, onUnmounted, reactive, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { api } from '../api'
import ScheduleGantt from '../components/ScheduleGantt.vue'

const emit = defineEmits(['notify', 'refresh'])
const pageRoute = useRoute()
const router = useRouter()

const MODEL_LABELS = {
  auto: '按数据集回测选型',
  moving_average: '移动平均',
  holt_winters: 'Holt-Winters',
  arima: 'ARIMA/SARIMA',
  lightgbm: 'LightGBM（日历+滞后）',
}
const MODEL_MARKS = {
  moving_average: { icon: 'fan', tone: 'jade' },
  holt_winters: { icon: 'calendar', tone: 'gold' },
  arima: { icon: 'compass', tone: 'indigo' },
  lightgbm: { icon: 'dart', tone: 'violet' },
}
const modelMark = key => MODEL_MARKS[key] || { icon: 'abacus', tone: 'jade' }

const subTab = ref('predict')
const sourceKind = ref('dataset')
const seriesName = ref('synthetic')
const model = ref('auto')
const horizon = ref(14)
const file = ref(null)
const objectUrl = ref('')
const result = ref(null)
const overview = ref({})
const runs = ref([])
const running = ref(false)
const loadingRuns = ref(false)
const error = ref('')
const nodes = ref([])
const planResult = ref(null)
const scheduleResult = ref(null)
const planning = ref(false)
const scheduling = ref(false)
const routeMode = ref('single')
const planRoutes = reactive([])
const pageStep = computed(() => {
  const step = String(pageRoute.query.step || '')
  return ['result', 'plan', 'routes', 'schedule'].includes(step) ? step : 'forecast'
})
const routeConfigOpen = computed(() => pageStep.value === 'routes')
const stepTitle = computed(() => ({
  forecast: '订单需求预测',
  result: '预测结果',
  plan: '生产计划配置',
  routes: '路线配置',
  schedule: '生产排程',
})[pageStep.value])
const backStep = computed(() => pageStep.value === 'schedule' ? 'plan' : pageStep.value === 'plan' ? 'result' : 'forecast')
const backLabel = computed(() => ({
  result: '← 返回预测配置',
  plan: '← 返回预测结果',
  schedule: '← 返回生产计划',
})[pageStep.value] || '← 返回订单预测')

function isoLocalDate(offsetDays = 0) {
  const value = new Date()
  value.setDate(value.getDate() + offsetDays)
  const year = value.getFullYear()
  const month = String(value.getMonth() + 1).padStart(2, '0')
  const day = String(value.getDate()).padStart(2, '0')
  return `${year}-${month}-${day}`
}

const planConfig = reactive({
  name: '',
  planning_start_date: isoLocalDate(1),
  tasks_per_order: 0.01,
  demand_buffer_percent: 10,
  release_lead_hours: 24,
  due_hour: 18,
  max_tasks: 500,
  pickup_node_id: '',
  dropoff_node_id: '',
  cargo_name: '预测订单货物',
  cargo_weight: 30,
  priority: 2,
  strict_deadlines: false,
})

const pickupNodes = computed(() => nodes.value.filter((item) => item.node_type === 'pickup'))
const dropoffNodes = computed(() => nodes.value.filter((item) => item.node_type === 'dropoff'))
const routeShareTotal = computed(
  () => planRoutes.reduce((total, route) => total + (Number(route.share) || 0), 0),
)
const scheduleRun = computed(() => scheduleResult.value?.run || {})
const scheduleEvaluation = computed(() => scheduleResult.value?.evaluation || {})

const selectedMetrics = computed(() => result.value?.metrics || {})
const arimaCandidate = computed(() => result.value?.candidate_metrics?.arima)
const arimaDiagnostics = computed(() => arimaCandidate.value?.diagnostics)
const testLabels = {
  stationary: '通过平稳性检验',
  nonstationary: '未通过平稳性检验',
  constant: '常数序列',
  not_rejected: '未检出显著自相关',
  correlated: '检出显著自相关',
  unavailable: '无法检验',
}

function pValue(value) {
  if (value == null) return '—'
  return value < 0.001 ? 'p < 0.001' : `p = ${value.toFixed(4)}`
}

const availableSeries = computed(() => overview.value.available_series || [
  { name: 'synthetic', label: '内置合成订单' },
])
const selectedSeries = computed(() => availableSeries.value.find((item) => item.name === seriesName.value))
const resultUnit = computed(() =>
  availableSeries.value.find((item) => item.name === result.value?.series_name)?.unit || '',
)

watch([sourceKind, seriesName], () => {
  model.value = 'auto'
  result.value = null
  error.value = ''
})

const candidates = computed(() => {
  const metrics = result.value?.candidate_metrics || {}
  return Object.entries(metrics).map(([key, value]) => ({
    key,
    label: MODEL_LABELS[key] || key,
    ...value,
  }))
})

const chart = computed(() => {
  const history = (result.value?.history || []).slice(-120)
  const forecast = result.value?.forecast || []
  const width = 900
  const height = 340
  const padding = { top: 34, right: 24, bottom: 58, left: 76 }
  const empty = {
    historyPoints: '', forecastPoints: '', width, height, padding,
    plotLeft: padding.left, plotRight: width - padding.right,
    plotTop: padding.top, plotBottom: height - padding.bottom,
    ticks: [], xTicks: [], historyEndX: 0,
  }
  if (!history.length || !forecast.length) return empty

  const allValues = [...history, ...forecast].map((item) => Number(item.order_count))
  const minimum = Math.min(...allValues)
  const maximum = Math.max(...allValues)
  const span = maximum - minimum || 1
  const chartMin = minimum - span * 0.12
  const chartMax = maximum + span * 0.12
  const total = history.length + forecast.length
  const plotLeft = padding.left
  const plotRight = width - padding.right
  const plotTop = padding.top
  const plotBottom = height - padding.bottom
  const xAt = (index) => plotLeft + (index / (total - 1)) * (plotRight - plotLeft)
  const yAt = (value) => plotBottom - ((value - chartMin) / (chartMax - chartMin)) * (plotBottom - plotTop)

  const historyPoints = history
    .map((item, index) => `${xAt(index).toFixed(2)},${yAt(Number(item.order_count)).toFixed(2)}`)
    .join(' ')
  const forecastPoints = [
    `${xAt(history.length - 1).toFixed(2)},${yAt(Number(history.at(-1).order_count)).toFixed(2)}`,
    ...forecast.map((item, index) =>
      `${xAt(history.length + index).toFixed(2)},${yAt(Number(item.order_count)).toFixed(2)}`,
    ),
  ].join(' ')
  const ticks = [0, 0.25, 0.5, 0.75, 1].map((ratio) => ({
    y: plotTop + ratio * (plotBottom - plotTop),
    value: chartMax - ratio * (chartMax - chartMin),
  }))
  const dates = [...history, ...forecast].map((item) => item.date)
  const xTicks = [0, 0.25, 0.5, 0.75, 1].map((ratio) => {
    const index = Math.round(ratio * (total - 1))
    return {
      x: xAt(index),
      label: dates[index] ? String(dates[index]).slice(5) : '',
      title: dates[index] || '',
    }
  })

  return {
    historyPoints, forecastPoints, width, height, padding,
    plotLeft, plotRight, plotTop, plotBottom, ticks, xTicks,
    historyEndX: xAt(history.length - 1),
    startLabel: history[0]?.date,
    endLabel: forecast.at(-1)?.date,
  }
})

const historyLine = ref(null)
const forecastLine = ref(null)

async function playChartDraw() {
  await nextTick()
  const draw = (el, delay) => {
    if (!el || typeof el.getTotalLength !== 'function') return
    const len = el.getTotalLength()
    if (!Number.isFinite(len) || len <= 0) return
    el.style.transition = 'none'
    el.style.strokeDasharray = `${len}`
    el.style.strokeDashoffset = `${len}`
    // 强制一次重排，确保过渡生效
    void el.getBoundingClientRect()
    el.style.transition = `stroke-dashoffset 820ms cubic-bezier(0.22, 0.61, 0.36, 1) ${delay}ms`
    el.style.strokeDashoffset = '0'
  }
  draw(historyLine.value, 0)
  draw(forecastLine.value, 620)
  if (forecastLine.value) forecastLine.value.classList.add('is-visible')
}

const chartKey = computed(() => {
  const h = result.value?.history || []
  const f = result.value?.forecast || []
  return `${h.length}-${f.length}-${h[0]?.date || ''}-${f.at(-1)?.date || ''}`
})

watch(chartKey, () => { playChartDraw() }, { immediate: true, flush: 'post' })

function formatChartValue(value) {
  const number = Number(value)
  if (!Number.isFinite(number)) return '--'
  return number.toLocaleString('zh-CN', { maximumFractionDigits: Math.abs(number) >= 100 ? 0 : 1 })
}

function notify(message, type = 'success') {
  emit('notify', { message, type })
}

function formatTime(value) {
  if (!value) return '--'
  return String(value).replace('T', ' ').slice(0, 19)
}

function onFileChange(event) {
  const picked = event.target.files && event.target.files[0]
  if (objectUrl.value) URL.revokeObjectURL(objectUrl.value)
  file.value = picked || null
  objectUrl.value = picked ? URL.createObjectURL(picked) : ''
  result.value = null
  error.value = ''
}

async function loadOverview() {
  try {
    overview.value = await api.forecastOverview()
  } catch (err) {
    notify(`预测概览加载失败：${err.message}`, 'error')
  }
}

async function loadRuns() {
  loadingRuns.value = true
  try {
    runs.value = await api.forecastRuns()
  } catch (err) {
    notify(`预测记录加载失败：${err.message}`, 'error')
  } finally {
    loadingRuns.value = false
  }
}

function rebalanceRoutes() {
  if (!planRoutes.length) return
  const share = Number((100 / planRoutes.length).toFixed(2))
  planRoutes.forEach((route) => { route.share = share })
}

function nextAvailablePair() {
  const used = new Set(planRoutes.map((route) => `${route.pickup_node_id}|${route.dropoff_node_id}`))
  for (const pickup of pickupNodes.value) {
    for (const dropoff of dropoffNodes.value) {
      if (pickup.id === dropoff.id) continue
      const key = `${pickup.id}|${dropoff.id}`
      if (!used.has(key)) return { pickup, dropoff }
    }
  }
  return null
}

function newRoute(pair) {
  return {
    pickup_node_id: pair?.pickup?.id || '',
    dropoff_node_id: pair?.dropoff?.id || '',
    share: 0,
    cargo_name: planConfig.cargo_name || '预测订单货物',
    cargo_weight: Number(planConfig.cargo_weight || 30),
    priority: Number(planConfig.priority || 2),
  }
}

function initializeRoutes() {
  if (planRoutes.length) return
  const count = Math.min(4, pickupNodes.value.length, dropoffNodes.value.length)
  for (let index = 0; index < count; index += 1) {
    planRoutes.push(newRoute({
      pickup: pickupNodes.value[index],
      dropoff: dropoffNodes.value[index],
    }))
  }
  rebalanceRoutes()
}

function setRouteMode(mode) {
  routeMode.value = mode
  if (mode === 'multi') initializeRoutes()
}

function openRouteConfig() {
  setRouteMode('multi')
  router.push({ path: '/forecast', query: { step: 'routes' } })
}

function closeRouteConfig() {
  router.push({ path: '/forecast', query: { step: 'plan' } })
}

function goStep(step) {
  router.push({ path: '/forecast', query: step === 'forecast' ? {} : { step } })
}

function addPlanRoute() {
  const pair = nextAvailablePair()
  if (!pair) return notify('没有更多可用的取放货点组合', 'error')
  planRoutes.push(newRoute(pair))
  rebalanceRoutes()
}

function removePlanRoute(index) {
  if (planRoutes.length <= 2) return notify('多路线模式至少保留两条路线', 'error')
  planRoutes.splice(index, 1)
  rebalanceRoutes()
}

function validateMultiRoutes() {
  if (planRoutes.length < 2) return '多路线模式至少需要两条路线'
  const usedPairs = new Set()
  for (const [index, route] of planRoutes.entries()) {
    if (!route.pickup_node_id || !route.dropoff_node_id) return `路线 ${index + 1} 尚未选择取货点或放货点`
    if (String(route.pickup_node_id) === String(route.dropoff_node_id)) return `路线 ${index + 1} 的取货点和放货点不能相同`
    if (!route.cargo_name?.trim()) return `路线 ${index + 1} 缺少货物名称`
    if (Number(route.cargo_weight) <= 0) return `路线 ${index + 1} 的货物重量必须大于 0`
    if (Number(route.share) <= 0) return `路线 ${index + 1} 的任务份额必须大于 0`
    const key = `${route.pickup_node_id}|${route.dropoff_node_id}`
    if (usedPairs.has(key)) return `路线 ${index + 1} 与其他路线重复`
    usedPairs.add(key)
  }
  return ''
}

async function loadNodes() {
  try {
    nodes.value = await api.nodes()
    if (!planConfig.pickup_node_id && pickupNodes.value.length) {
      planConfig.pickup_node_id = pickupNodes.value[0].id
    }
    if (!planConfig.dropoff_node_id && dropoffNodes.value.length) {
      planConfig.dropoff_node_id = dropoffNodes.value[0].id
    }
    initializeRoutes()
  } catch (err) {
    notify(`地图节点加载失败：${err.message}`, 'error')
  }
}

async function runForecast() {
  running.value = true
  error.value = ''
  try {
    let payload
    if (sourceKind.value === 'upload') {
      if (!file.value) throw new Error('请先选择订单 CSV 文件')
      payload = new FormData()
      payload.append('file', file.value)
      payload.append('horizon', String(horizon.value))
      payload.append('model', model.value)
    } else {
      payload = { series: seriesName.value, horizon: Number(horizon.value), model: model.value }
    }
    result.value = await api.forecastPredict(payload)
    planResult.value = null
    scheduleResult.value = null
    planConfig.name = `预测生产计划 #${result.value.record_id}`
    notify(`预测完成，采用 ${result.value.selected_model_label}`)
    await loadOverview()
    if (subTab.value === 'records') await loadRuns()
    await router.replace({ path: '/forecast', query: { step: 'result' } })
  } catch (err) {
    error.value = err.message
    notify(err.message, 'error')
  } finally {
    running.value = false
  }
}

async function generatePlan() {
  if (!result.value?.record_id) return notify('请先完成一次预测', 'error')
  let routePayload
  if (routeMode.value === 'multi') {
    const routeError = validateMultiRoutes()
    if (routeError) return notify(routeError, 'error')
    routePayload = {
      routes: planRoutes.map((route) => ({
        pickup_node_id: Number(route.pickup_node_id),
        dropoff_node_id: Number(route.dropoff_node_id),
        cargo_name: route.cargo_name,
        cargo_weight: Number(route.cargo_weight),
        priority: Number(route.priority),
        share: Number(route.share),
      })),
    }
  } else {
    if (!planConfig.pickup_node_id || !planConfig.dropoff_node_id) {
      return notify('请选择取货点和放货点', 'error')
    }
    if (planConfig.pickup_node_id === planConfig.dropoff_node_id) {
      return notify('取货点和放货点不能相同', 'error')
    }
    routePayload = {
      pickup_node_id: Number(planConfig.pickup_node_id),
      dropoff_node_id: Number(planConfig.dropoff_node_id),
      cargo_name: planConfig.cargo_name,
      cargo_weight: Number(planConfig.cargo_weight),
      priority: Number(planConfig.priority),
    }
  }
  planning.value = true
  try {
    const response = await api.generateProductionPlan({
      forecast_run_id: result.value.record_id,
      name: planConfig.name || `预测生产计划 #${result.value.record_id}`,
      planning_start_date: planConfig.planning_start_date,
      tasks_per_order: Number(planConfig.tasks_per_order),
      demand_buffer_percent: Number(planConfig.demand_buffer_percent),
      release_lead_hours: Number(planConfig.release_lead_hours),
      due_hour: Number(planConfig.due_hour),
      max_tasks: Number(planConfig.max_tasks),
      ...routePayload,
    })
    planResult.value = response.plan
    scheduleResult.value = null
    notify(response.message)
    emit('refresh')
    await router.replace({ path: '/forecast', query: { step: 'schedule' } })
  } catch (err) {
    notify(err.message, 'error')
  } finally {
    planning.value = false
  }
}

async function schedulePlan() {
  if (!planResult.value?.id) return notify('请先生成生产计划', 'error')
  scheduling.value = true
  try {
    const response = await api.scheduleProductionPlan(planResult.value.id, {
      strict_deadlines: Boolean(planConfig.strict_deadlines),
      weights: { agv_weight: 30 },
    })
    scheduleResult.value = response
    planResult.value = response.plan
    notify(response.message)
    emit('refresh')
  } catch (err) {
    notify(err.message, 'error')
  } finally {
    scheduling.value = false
  }
}

function openRuns() {
  subTab.value = 'records'
  loadRuns()
}

async function viewRun(run) {
  try {
    const record = await api.forecastRun(run.id)
    result.value = {
      ...record,
      record_id: record.id,
      selected_model_label: MODEL_LABELS[record.selected_model] || record.selected_model,
      model_requested: record.model_name,
      metrics: {
        ...record.metrics?.[record.selected_model],
        mae: record.mae,
        rmse: record.rmse,
        mape: record.mape,
      },
      candidate_metrics: record.metrics || {},
    }
    planResult.value = null
    scheduleResult.value = null
    subTab.value = 'predict'
    await router.push({ path: '/forecast', query: { step: 'result' } })
  } catch (err) {
    notify(`预测记录加载失败：${err.message}`, 'error')
  }
}

onMounted(() => {
  loadOverview()
  loadNodes()
})

onUnmounted(() => {
  if (objectUrl.value) URL.revokeObjectURL(objectUrl.value)
})
</script>

<template>
  <section v-if="routeConfigOpen" class="panel route-config-page">
    <div class="panel-head">
      <div>
        <div class="panel-title">多路线任务分配</div>
        <div class="panel-desc">为同一个生产计划配置多条取货和放货路线，并按份额分配运输任务</div>
      </div>
      <button type="button" class="btn btn-sm" @click="closeRouteConfig">← 返回计划参数</button>
    </div>
    <div class="panel-body">
      <div class="route-page-summary">
        <span>路线数量 <strong>{{ planRoutes.length }}</strong></span>
        <span>任务份额 <strong>{{ routeShareTotal.toFixed(2) }}</strong></span>
        <span>每条路线需设置起终点、货物、重量、优先级和份额</span>
      </div>
      <div class="route-edit-list route-config-page-list">
        <article v-for="(route, index) in planRoutes" :key="index" class="route-edit-card">
          <div class="route-edit-card-head">
            <strong>路线 {{ index + 1 }}</strong>
            <button type="button" class="link-btn danger" @click="removePlanRoute(index)">删除</button>
          </div>
          <div class="route-edit-grid">
            <div class="field">
              <label>取货点</label>
              <select v-model="route.pickup_node_id" class="select">
                <option v-for="node in pickupNodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option>
              </select>
            </div>
            <div class="field">
              <label>放货点</label>
              <select v-model="route.dropoff_node_id" class="select">
                <option v-for="node in dropoffNodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option>
              </select>
            </div>
            <div class="field">
              <label>任务份额</label>
              <input v-model.number="route.share" type="number" min="0.01" step="1" class="input" />
            </div>
            <div class="field">
              <label>货物名称</label>
              <input v-model="route.cargo_name" class="input" />
            </div>
            <div class="field">
              <label>单任务重量 (kg)</label>
              <input v-model.number="route.cargo_weight" type="number" min="0.1" step="0.1" class="input" />
            </div>
            <div class="field">
              <label>优先级</label>
              <select v-model.number="route.priority" class="select">
                <option :value="1">低</option><option :value="2">普通</option><option :value="3">高</option><option :value="4">紧急</option>
              </select>
            </div>
          </div>
        </article>
      </div>
      <div class="route-page-actions">
        <div>
          <button type="button" class="btn btn-sm" @click="rebalanceRoutes">平均分配</button>
          <button type="button" class="btn btn-sm btn-primary" @click="addPlanRoute">新增路线</button>
        </div>
        <div>
          <button type="button" class="btn btn-sm" @click="closeRouteConfig">取消</button>
          <button type="button" class="btn btn-primary" :disabled="planning" @click="generatePlan">
            {{ planning ? '正在生成...' : '保存并生成生产计划' }}
          </button>
        </div>
      </div>
    </div>
  </section>

  <section v-else class="panel">
    <div class="panel-head">
      <div>
        <div class="panel-title">{{ stepTitle }}</div>
      </div>
      <div class="toolbar-right">
        <template v-if="pageStep === 'forecast'">
          <button class="btn btn-sm" :class="{ 'btn-primary': subTab === 'predict' }" @click="subTab = 'predict'">在线预测</button>
          <button class="btn btn-sm" :class="{ 'btn-primary': subTab === 'records' }" @click="openRuns">预测记录</button>
        </template>
        <button
          v-else
          class="btn btn-sm"
          @click="goStep(backStep)"
        >{{ backLabel }}</button>
      </div>
    </div>

    <div class="panel-body">
      <div v-if="pageStep === 'forecast'" class="grid stats-grid">
        <InkMetric class="mini-stat panel" label="累计预测" icon="book" tone="indigo"><strong>{{ overview.total || 0 }}</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="平均 MAPE" icon="lens" tone="violet"><strong>{{ overview.average_mape || 0 }}%</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="历史预测总量" icon="cart" tone="jade"><strong>{{ Math.round(overview.predicted_total || 0) }}</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="候选模型" icon="abacus" tone="gold"><strong>{{ Object.keys(MODEL_LABELS).length - 1 }}</strong></InkMetric>
      </div>

      <div
        v-if="subTab === 'predict' && (pageStep === 'forecast' || pageStep === 'result')"
        class="grid forecast-grid mt-16"
        :class="{ 'forecast-config-stage': pageStep === 'forecast', 'forecast-result-stage': pageStep === 'result' }"
      >
        <section v-if="pageStep === 'forecast'" class="panel">
          <div class="panel-head"><div><div class="panel-title">预测配置</div></div></div>
          <div class="panel-body">
            <div class="form-grid forecast-config-grid">
              <div class="field">
                <label>数据来源</label>
                <select v-model="sourceKind" class="select" :disabled="running">
                  <option value="dataset">内置数据集</option>
                  <option value="upload">上传 CSV</option>
                </select>
              </div>
              <div v-if="sourceKind === 'dataset'" class="field">
                <label>订单数据集</label>
                <select v-model="seriesName" class="select" :disabled="running">
                  <option v-for="item in availableSeries" :key="item.name" :value="item.name">
                    {{ item.label || item.name }}{{ item.points ? `（${item.points} 期）` : '' }}
                  </option>
                </select>
              </div>
              <div class="field">
                <label>预测算法</label>
                <select v-model="model" class="select" :disabled="running">
                  <option v-for="(label, key) in MODEL_LABELS" :key="key" :value="key">{{ label }}</option>
                </select>
              </div>
              <div class="field">
                <label>预测期数</label>
                <input v-model.number="horizon" class="input" type="number" min="1" max="120" :disabled="running" />
              </div>
              <div v-if="sourceKind === 'upload'" class="field full">
                <label>订单 CSV</label>
                <input class="input" type="file" accept=".csv,text/csv" :disabled="running" @change="onFileChange" />
              </div>
            </div>

            <div v-if="sourceKind === 'upload'" class="notice mt-12">
              必需列：<span class="mono">date + order_count</span>（或 date + sales，多序列自动汇总）
            </div>
            <div v-else-if="selectedSeries?.source" class="notice mt-12">{{ selectedSeries.source }}</div>
            <div class="toolbar-row mt-16">
              <button class="btn btn-primary" :disabled="running" @click="runForecast">
                {{ running ? '正在预测...' : '开始预测' }}
              </button>
              <span v-if="running && model === 'auto' && sourceKind === 'dataset' && selectedSeries?.points > 1000" role="status" class="muted small">
                正在逐模型回测，长序列可能需要几分钟。
              </span>
            </div>
            <div v-if="error" class="notice warning mt-12">{{ error }}</div>
          </div>
        </section>

        <section v-if="pageStep === 'result' && result" class="panel">
          <div class="panel-head">
            <div><div class="panel-title">预测结果</div></div>
            <div v-if="result" class="ink-model-name"><InkMark v-bind="modelMark(result.selected_model)" /><strong>{{ result.selected_model_label }}</strong></div>
          </div>
          <div class="panel-body">
            <div v-if="result && result.aggregation && result.aggregation.aggregated" class="notice mt-12">
              数据来源：{{ result.aggregation.note }}（数值列：{{ result.aggregation.value_column }}），共 {{ result.history_count }} 天历史数据
            </div>
            <div v-if="result" class="grid metric-grid">
              <InkMetric class="optimization-metric" label="预测模型" v-bind="modelMark(result.selected_model)"><strong>{{ result.selected_model_label }}</strong></InkMetric>
              <InkMetric class="optimization-metric" :label="`预测总量${resultUnit ? `（${resultUnit}）` : ''}`" icon="cart" tone="jade"><strong>{{ Math.round(result.predicted_total) }}</strong></InkMetric>
              <InkMetric class="optimization-metric" label="MAE" icon="abacus" tone="indigo"><strong>{{ selectedMetrics.mae }}</strong></InkMetric>
              <InkMetric class="optimization-metric" label="RMSE" icon="compass" tone="violet"><strong>{{ selectedMetrics.rmse }}</strong></InkMetric>
              <InkMetric class="optimization-metric" label="MAPE" icon="lens" tone="gold"><strong>{{ selectedMetrics.mape }}%</strong></InkMetric>
              <InkMetric v-if="selectedMetrics.wape != null" class="optimization-metric" label="WAPE（含零订单期）" icon="compass" tone="indigo"><strong>{{ selectedMetrics.wape }}%</strong></InkMetric>
              <InkMetric v-if="selectedMetrics.mean_bias != null" class="optimization-metric" label="平均偏差（预测−实际）" icon="abacus" tone="jade"><strong>{{ selectedMetrics.mean_bias > 0 ? '+' : '' }}{{ selectedMetrics.mean_bias }}</strong></InkMetric>
              <InkMetric class="optimization-metric" label="预测期数" icon="calendar" tone="green"><strong>{{ result.horizon }}</strong></InkMetric>
            </div>
            <InkEmptyState v-else image="forecast" title="暂无预测结果" />

            <template v-if="result">
              <div class="forecast-legend" aria-label="曲线图例与坐标轴说明">
                <span><i class="legend-line history"></i>历史实际订单量</span>
                <span><i class="legend-line forecast"></i>未来预测订单量</span>
                <span class="forecast-axis-note">横轴：日期</span>
                <span class="forecast-axis-note">纵轴：订单量{{ resultUnit ? `（${resultUnit}）` : '' }}</span>
                <span class="forecast-legend-note">竖虚线右侧为预测区间</span>
              </div>
              <div class="forecast-chart-scroll">
                <svg
                  class="forecast-chart"
                  :viewBox="`0 0 ${chart.width} ${chart.height}`"
                  role="img"
                  :aria-label="`订单预测曲线，横轴为日期，纵轴为订单量${resultUnit ? `，单位${resultUnit}` : ''}`"
                >
                  <line :x1="chart.plotLeft" :x2="chart.plotLeft" :y1="chart.plotTop" :y2="chart.plotBottom" class="chart-axis-line" />
                  <line :x1="chart.plotLeft" :x2="chart.plotRight" :y1="chart.plotBottom" :y2="chart.plotBottom" class="chart-axis-line" />
                  <g v-for="tick in chart.ticks" :key="tick.y">
                    <line :x1="chart.plotLeft" :x2="chart.plotRight" :y1="tick.y" :y2="tick.y" class="chart-grid" />
                    <text :x="chart.plotLeft - 10" :y="tick.y + 4" text-anchor="end" class="chart-tick-label">{{ formatChartValue(tick.value) }}</text>
                  </g>
                  <text
                    class="chart-axis-title"
                    x="20"
                    :y="(chart.plotTop + chart.plotBottom) / 2"
                    text-anchor="middle"
                    :transform="`rotate(-90 20 ${(chart.plotTop + chart.plotBottom) / 2})`"
                  >订单量{{ resultUnit ? `（${resultUnit}）` : '' }}</text>
                  <g v-for="tick in chart.xTicks" :key="tick.x">
                    <line :x1="tick.x" :x2="tick.x" :y1="chart.plotBottom" :y2="chart.plotBottom + 5" class="chart-axis-line" />
                    <text :x="tick.x" :y="chart.plotBottom + 20" text-anchor="middle" class="chart-tick-label">
                      <title>{{ tick.title }}</title>{{ tick.label }}
                    </text>
                  </g>
                  <text :x="(chart.plotLeft + chart.plotRight) / 2" :y="chart.height - 8" text-anchor="middle" class="chart-axis-title">日期</text>
                  <polyline ref="historyLine" :key="`h-${chartKey}`" class="trend-line" :points="chart.historyPoints" fill="none" stroke="var(--cyan)" stroke-width="4" stroke-linecap="round" stroke-linejoin="round" />
                  <polyline ref="forecastLine" :key="`f-${chartKey}`" class="trend-forecast" :points="chart.forecastPoints" fill="none" stroke="var(--red)" stroke-width="4" stroke-dasharray="9 7" stroke-linecap="round" stroke-linejoin="round" />
                  <line :x1="chart.historyEndX" :x2="chart.historyEndX" :y1="chart.plotTop" :y2="chart.plotBottom" class="forecast-divider" />
                  <text :x="chart.historyEndX + 9" :y="chart.plotTop + 13" class="forecast-divider-label">预测起点</text>
                </svg>
              </div>

              <section v-if="arimaDiagnostics" class="disclosure mt-16" aria-labelledby="arima-diagnostics-title">
                <div class="panel-head">
                  <h3 id="arima-diagnostics-title" class="panel-title">ARIMA 建模诊断</h3>
                  <span class="tag">{{ arimaCandidate.param_label }}</span>
                </div>
                <div class="panel-body">
                  <div class="grid arima-diagnostic-grid">
                    <InkMetric class="optimization-metric" label="ADF 平稳性检验" icon="blade" tone="jade">
                      <div v-for="attempt in arimaDiagnostics.stationarity" :key="attempt.d">
                        差分 {{ attempt.d }} 次 · {{ testLabels[attempt.status] }}<span v-if="attempt.p_value != null"> · {{ pValue(attempt.p_value) }}</span>
                      </div>
                    </InkMetric>
                    <InkMetric class="optimization-metric" label="平稳序列 · Ljung–Box" icon="scroll" tone="indigo">
                      <div>{{ testLabels[arimaDiagnostics.series_test.status] }}</div>
                      <small v-if="arimaDiagnostics.series_test.lag != null">
                        滞后 {{ arimaDiagnostics.series_test.lag }} 期 · {{ pValue(arimaDiagnostics.series_test.p_value) }}
                      </small>
                    </InkMetric>
                    <InkMetric class="optimization-metric" label="拟合残差 · Ljung–Box" icon="lens" tone="violet">
                      <template v-if="arimaDiagnostics.residual_test">
                        <div>{{ testLabels[arimaDiagnostics.residual_test.status] }}</div>
                        <small v-if="arimaDiagnostics.residual_test.lag != null">
                          滞后 {{ arimaDiagnostics.residual_test.lag }} 期 · {{ pValue(arimaDiagnostics.residual_test.p_value) }}
                        </small>
                      </template>
                      <div v-else>采用均值或差分漂移预测</div>
                    </InkMetric>
                  </div>
                  <p v-if="arimaDiagnostics.candidates_tried" class="small muted">
                    共尝试 {{ arimaDiagnostics.candidates_tried }} 个阶数组合，
                    {{ arimaDiagnostics.candidates_passed }} 个通过残差检验，显著性水平 {{ arimaDiagnostics.alpha * 100 }}%。
                  </p>
                  <p v-if="arimaCandidate.selection_warning" class="notice warning">{{ arimaCandidate.selection_warning }}</p>
                  <p v-else-if="arimaDiagnostics.status.startsWith('residuals_')" class="notice warning">
                    本次 ARIMA 残差检验未通过或无法确认，预测结果仅供参考。
                  </p>
                </div>
              </section>
              <p v-else-if="arimaCandidate?.error" class="notice warning mt-16">ARIMA：{{ arimaCandidate.error }}</p>

              <div class="table-wrap mt-16">
                <p v-if="result.tuning" class="muted small">
                  {{ result.tuning.folds }} 个评分窗口，每窗 {{ result.tuning.validation_horizon }} 期。
                  各折只用评分窗口之前的数据建模。表中参数用于预测未来。
                </p>
                <table>
                  <thead><tr><th>模型</th><th>评分 MAE</th><th>评分 RMSE</th><th>评分 MAPE</th><th>预测参数</th><th>状态</th></tr></thead>
                  <tbody>
                    <tr v-for="item in candidates" :key="item.key">
                      <td class="cell-main"><span class="ink-model-name"><InkMark v-bind="modelMark(item.key)" />{{ item.label }}</span></td>
                      <td>{{ item.mae ?? '--' }}</td>
                      <td>{{ item.rmse ?? '--' }}</td>
                      <td>{{ item.mape != null ? `${item.mape}%` : '--' }}</td>
                      <td>{{ item.param_label || '—' }}</td>
                      <td>
                        <span v-if="item.selection_warning" class="badge badge-warning" :title="item.selection_warning">未通过检验</span>
                        <span v-else-if="item.diagnostics?.status.startsWith('residuals_')" class="badge badge-warning">参考预测</span>
                        <span v-else-if="item.key === result.selected_model" class="badge badge-completed">已采用</span>
                        <span v-else-if="item.error" class="badge badge-failed" :title="item.error">不可用</span>
                        <span v-else class="tag">对比模型</span>
                      </td>
                    </tr>
                  </tbody>
                </table>
              </div>
              <div class="forecast-next-row mt-16">
                <span>预测已完成，下一步配置生产计划和运输路线。</span>
                <button class="btn btn-primary" @click="goStep('plan')">配置生产计划 →</button>
              </div>
            </template>
          </div>
        </section>
      </div>

      <InkEmptyState v-if="pageStep === 'result' && !result" class="mt-16" image="forecast" title="暂无预测结果"><button class="btn btn-sm" type="button" @click="goStep('forecast')">返回预测配置</button></InkEmptyState>

      <div
        v-if="subTab === 'predict' && pageStep === 'plan' && result"
        class="plan-step-page mt-16"
      >
        <section class="panel">
          <div class="panel-head">
            <div>
              <div class="panel-title">预测转生产计划</div>
            </div>
            <span class="tag">需求 → 任务</span>
          </div>
          <div class="panel-body">
            <div class="form-grid plan-config-grid">
              <div class="field full">
                <label>计划名称</label>
                <input v-model="planConfig.name" class="input" placeholder="例如：11 月第 1 周生产补货计划" />
              </div>
              <div class="field">
                <label>计划开始日期</label>
                <input v-model="planConfig.planning_start_date" type="date" class="input" />
              </div>
              <div class="field">
                <label>任务/订单换算比例</label>
                <input v-model.number="planConfig.tasks_per_order" type="number" min="0.001" max="100" step="0.001" class="input" />
              </div>
              <div class="field">
                <label>需求缓冲 (%)</label>
                <input v-model.number="planConfig.demand_buffer_percent" type="number" min="0" max="200" step="1" class="input" />
              </div>
              <div class="field">
                <label>提前释放 (小时)</label>
                <input v-model.number="planConfig.release_lead_hours" type="number" min="0" max="720" step="1" class="input" />
              </div>
              <div class="field">
                <label>交期时刻</label>
                <input v-model.number="planConfig.due_hour" type="number" min="0" max="23" step="1" class="input" />
              </div>
              <div class="field">
                <label>最大生成任务数</label>
                <input v-model.number="planConfig.max_tasks" type="number" min="1" max="2000" step="1" class="input" />
              </div>

              <div class="field full">
                <label>运输路线模式</label>
                <div class="route-mode-switch">
                  <button type="button" :class="{ active: routeMode === 'single' }" @click="setRouteMode('single')">单一路线</button>
                  <button type="button" :class="{ active: routeMode === 'multi' }" @click="setRouteMode('multi')">多路线分配</button>
                </div>
              </div>

              <template v-if="routeMode === 'single'">
                <div class="field">
                  <label>取货点</label>
                  <select v-model="planConfig.pickup_node_id" class="select">
                    <option value="">请选择</option>
                    <option v-for="node in pickupNodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option>
                  </select>
                </div>
                <div class="field">
                  <label>放货点</label>
                  <select v-model="planConfig.dropoff_node_id" class="select">
                    <option value="">请选择</option>
                    <option v-for="node in dropoffNodes" :key="node.id" :value="node.id">{{ node.code }} · {{ node.name }}</option>
                  </select>
                </div>
                <div class="field">
                  <label>货物名称</label>
                  <input v-model="planConfig.cargo_name" class="input" />
                </div>
                <div class="field">
                  <label>单任务重量 (kg)</label>
                  <input v-model.number="planConfig.cargo_weight" type="number" min="0.1" step="0.1" class="input" />
                </div>
                <div class="field">
                  <label>优先级</label>
                  <select v-model.number="planConfig.priority" class="select">
                    <option :value="1">低</option><option :value="2">普通</option><option :value="3">高</option><option :value="4">紧急</option>
                  </select>
                </div>
              </template>

              <div v-else class="field full route-config-entry">
                <div>
                  <strong>多路线配置</strong>
                  <span>已配置 {{ planRoutes.length }} 条路线，任务份额合计 {{ routeShareTotal.toFixed(2) }}</span>
                </div>
                <button type="button" class="btn btn-sm btn-primary" @click="openRouteConfig">进入路线配置 →</button>
              </div>
            </div>
            <button
              class="btn btn-primary btn-block mt-16"
              :disabled="planning"
              @click="routeMode === 'single' ? generatePlan() : openRouteConfig()"
            >
              {{ routeMode === 'multi' ? '进入路线配置 →' : (planning ? '正在生成生产任务...' : '生成生产计划与运输任务') }}
            </button>
          </div>
        </section>

      </div>

      <InkEmptyState v-if="pageStep === 'plan' && !result" class="mt-16" image="forecast" title="请先完成订单预测，再配置生产计划"><button class="btn btn-sm" type="button" @click="goStep('forecast')">前往订单预测</button></InkEmptyState>

      <div v-if="pageStep === 'schedule' && planResult" class="schedule-step-page mt-16">
        <section class="panel">
          <div class="panel-head">
            <div>
              <div class="panel-title">生产排程</div>
            </div>
            <StatusBadge v-if="planResult" :status="planResult.status" :label="planResult.status_display" />
          </div>
          <div class="panel-body">
            <template v-if="planResult">
              <div class="grid planner-metrics">
                <InkMetric label="计划编号" icon="scroll" tone="indigo"><strong class="mono">{{ planResult.plan_no }}</strong></InkMetric>
                <InkMetric label="计划期" icon="calendar" tone="green"><strong>{{ planResult.planning_start }} → {{ planResult.planning_end }}</strong></InkMetric>
                <InkMetric label="生成任务" icon="cart" tone="jade"><strong>{{ planResult.task_count }}</strong></InkMetric>
                <InkMetric label="路线数量" icon="compass" tone="indigo"><strong>{{ planResult.route_count || 0 }} 条</strong></InkMetric>
                <InkMetric label="预测订单" icon="book" tone="violet"><strong>{{ Math.round(planResult.forecast_order_total) }}</strong></InkMetric>
                <InkMetric label="需求缓冲" icon="insert" tone="gold"><strong>{{ planResult.demand_buffer_percent }}%</strong></InkMetric>
                <InkMetric label="换算比例" icon="abacus" tone="violet"><strong>{{ planResult.tasks_per_order }} 任务/单</strong></InkMetric>
              </div>
              <RouterLink v-if="planResult.work_order" class="notice success mt-12" :to="{ path: '/work-orders', query: { work_order: planResult.work_order } }">
                已同步创建执行工单 <strong class="mono">{{ planResult.work_order_no }}</strong>，点击查看工单主线与质量/设备记录。
              </RouterLink>
              <label class="deadline-option mt-16">
                <input v-model="planConfig.strict_deadlines" type="checkbox" />
                <span><strong>硬交期模式</strong></span>
              </label>
              <button class="btn btn-primary btn-block mt-16" :disabled="scheduling || planResult.status !== 'planned'" @click="schedulePlan">
                {{ scheduling ? '正在联合排程...' : planResult.status === 'planned' ? '执行生产排程' : '该计划已完成排程' }}
              </button>
            </template>
            <template v-if="scheduleResult">
              <div class="notice success mt-16">
                已完成排程：{{ scheduleRun.agv_count }} 台 AGV、{{ scheduleRun.task_count }} 个任务；准点率 {{ scheduleRun.on_time_rate }}%。
              </div>
              <div v-if="scheduleRun.late_task_count" class="notice warning mt-12">
                {{ scheduleRun.late_task_count }} 个任务拖期，总拖期 {{ Number(scheduleRun.total_tardiness_seconds || 0).toFixed(1) }} 秒。请增加车辆、放宽交期或降低需求缓冲。
              </div>
              <div class="grid planner-metrics mt-16">
                <InkMetric label="使用 AGV" icon="cart" tone="jade"><strong>{{ scheduleRun.agv_count }} 台</strong></InkMetric>
                <InkMetric label="计划跨度" icon="calendar" tone="indigo"><strong>{{ Number(scheduleRun.makespan_seconds || 0).toFixed(1) }} s</strong></InkMetric>
                <InkMetric label="准点率" icon="fan" tone="green"><strong>{{ scheduleRun.on_time_rate }}%</strong></InkMetric>
                <InkMetric label="拖期任务" icon="bell" tone="gold"><strong>{{ scheduleRun.late_task_count }}</strong></InkMetric>
                <InkMetric label="总拖期" icon="dart" tone="gold"><strong>{{ Number(scheduleRun.total_tardiness_seconds || 0).toFixed(1) }} s</strong></InkMetric>
                <InkMetric label="总里程" icon="compass" tone="violet"><strong>{{ Number(scheduleRun.total_distance || 0).toFixed(1) }} m</strong></InkMetric>
              </div>
            </template>
          </div>
        </section>
      </div>
      <InkEmptyState v-else-if="pageStep === 'schedule'" class="mt-16" image="dispatch" title="请先生成生产计划，再执行生产排程" />

      <ScheduleGantt v-if="pageStep === 'schedule' && scheduleResult" :result="scheduleResult" />

      <div v-if="subTab === 'records' && pageStep === 'forecast'" class="mt-16">
        <div class="section-toolbar">
          <span class="muted small">共 {{ runs.length }} 条预测记录</span>
          <button class="btn btn-sm" :disabled="loadingRuns" @click="loadRuns">{{ loadingRuns ? '加载中...' : '刷新记录' }}</button>
        </div>
        <div class="table-wrap">
          <table>
            <thead><tr><th>ID</th><th>请求模型</th><th>采用模型</th><th>来源</th><th>历史量</th><th>预测期数</th><th>预测总量</th><th>MAPE</th><th>时间</th><th>操作</th></tr></thead>
            <tbody>
              <tr v-for="run in runs" :key="run.id">
                <td class="mono">{{ run.id }}</td>
                <td>{{ run.model_display }}</td>
                <td class="cell-main"><span class="ink-model-name"><InkMark v-bind="modelMark(run.selected_model)" />{{ MODEL_LABELS[run.selected_model] || run.selected_model }}</span></td>
                <td>{{ run.source_display }}</td>
                <td>{{ run.history_count }}</td>
                <td>{{ run.horizon }}</td>
                <td>{{ Math.round(run.predicted_total) }}</td>
                <td>{{ run.mape }}%</td>
                <td class="small">{{ formatTime(run.created_at) }}</td>
                <td><button class="btn btn-sm" @click="viewRun(run)">查看曲线</button></td>
              </tr>
              <tr v-if="!runs.length"><td colspan="10"><InkEmptyState image="forecast" :title="loadingRuns ? '正在读取预测记录…' : '暂无预测记录'" /></td></tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.arima-diagnostic-grid { grid-template-columns: repeat(auto-fit, minmax(min(100%, 210px), 1fr)); }
.arima-diagnostic-grid .optimization-metric > div { font-size: 13px; }
.forecast-grid {
  grid-template-columns: minmax(0, 1fr);
  grid-template-rows: auto;
  height: auto;
  min-height: 0;
  align-items: stretch;
}
.forecast-config-grid { grid-template-columns: repeat(4, minmax(0, 1fr)); }
.forecast-legend {
  display: flex;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
  margin: 12px 0 2px;
  color: var(--text-soft);
  font-size: 11px;
}
.forecast-legend span { display: inline-flex; align-items: center; gap: 6px; }
.forecast-axis-note { color: var(--text-soft); font-weight: 700; }
.forecast-legend-note { margin-left: auto; color: var(--muted); }
.legend-line { display: inline-block; width: 22px; height: 3px; border-radius: 999px; background: var(--cyan); }
.legend-line.forecast { background: repeating-linear-gradient(90deg, var(--red) 0 7px, transparent 7px 11px); }
.forecast-chart-scroll { overflow-x: auto; overflow-y: hidden; margin-top: 4px; border-radius: 10px; }
.forecast-chart { width: 100%; min-width: 760px; min-height: 340px; border-radius: 10px; background: var(--chart-bg); border: 1px solid var(--line); }
.forecast-next-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 12px 14px;
  border: 1px solid var(--line);
  border-radius: 10px;
  color: var(--text-soft);
  background: var(--fill-1);
  font-size: 11.5px;
}
.forecast-next-row .btn { flex: 0 0 auto; }
.chart-grid { stroke: var(--chart-grid); stroke-width: 1; }
.chart-axis-line { stroke: var(--line-strong); stroke-width: 1; }
.chart-tick-label { fill: var(--muted); font-family: var(--font-mono); font-size: 10px; font-variant-numeric: tabular-nums; }
.chart-axis-title { fill: var(--text-soft); font-family: var(--font-title); font-size: 12px; font-weight: 700; letter-spacing: .04em; }
.forecast-divider { stroke: var(--chart-divider); stroke-width: 1; stroke-dasharray: 4 5; }
.forecast-divider-label { fill: var(--muted); font-size: 10px; }
.production-chain-grid {
  grid-template-columns: minmax(0, 1.08fr) minmax(0, 0.92fr);
  align-items: stretch;
}
.production-chain-grid.has-result {
  height: clamp(500px, calc(100dvh - 330px), 780px);
  min-height: 0;
}
.production-chain-grid.is-empty { grid-template-columns: minmax(0, 1fr); }
.production-chain-grid > .panel {
  min-height: 0;
  display: flex;
  flex-direction: column;
}
.production-chain-grid > .panel > .panel-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  scrollbar-width: thin;
}
.plan-config-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); }
.production-chain-grid.has-result .plan-config-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
.plan-step-page,
.schedule-step-page { display: grid; gap: 14px; }
.route-config-entry {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 13px 14px;
  border: 1px solid var(--line);
  border-radius: 11px;
  background: var(--fill-1);
}
.route-config-entry > div { display: grid; gap: 3px; }
.route-config-entry strong { color: var(--text); font-size: 12.5px; }
.route-config-entry span { color: var(--muted); font-size: 11px; }
.route-config-page > .panel-body { padding: 16px 18px 18px; }
.route-page-summary {
  display: flex; align-items: center; gap: 18px; flex-wrap: wrap;
  padding: 11px 14px; border: 1px solid var(--line); border-radius: 10px;
  color: var(--text-soft); background: var(--fill-1); font-size: 11.5px;
}
.route-page-summary strong { color: var(--text); font-size: 14px; }
.route-config-page-list { grid-template-columns: repeat(2, minmax(0, 1fr)); align-items: start; }
.route-config-page .route-edit-card { min-width: 0; }
.route-page-actions {
  display: flex; align-items: center; justify-content: space-between; gap: 16px;
  margin-top: 16px; padding-top: 14px; border-top: 1px solid var(--line);
}
.route-page-actions > div { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.deadline-option { display: flex; gap: 10px; align-items: flex-start; padding: 12px 13px; border: 1px solid var(--line); border-radius: 10px; background: var(--fill-1); cursor: pointer; }
.deadline-option input { margin-top: 2px; accent-color: var(--cyan); }
.deadline-option span { display: flex; flex-direction: column; gap: 3px; }
.deadline-option small { color: var(--muted); font-size: 10px; line-height: 1.5; }
.route-mode-switch { display: inline-flex; width: fit-content; padding: 3px; border: 1px solid var(--line); border-radius: 9px; background: var(--track-bg-deep); }
.route-mode-switch button { padding: 7px 14px; border: 0; border-radius: 7px; background: transparent; color: var(--muted); font-size: 11px; font-weight: 650; }
.route-mode-switch button.active { color: var(--ink-on-primary); background: var(--ink-primary); font-weight: 700; }
.route-editor-field { gap: 10px; }
.route-editor-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; }
.route-editor-head > div:first-child { display: grid; gap: 3px; }
.route-editor-actions { display: flex; align-items: center; gap: 7px; flex-wrap: wrap; justify-content: flex-end; }
.route-edit-list { display: grid; gap: 10px; margin-top: 4px; }
.route-edit-card { padding: 13px; border: 1px solid var(--line); border-radius: 11px; background: var(--fill-1); }
.route-edit-card-head { display: flex; justify-content: space-between; margin-bottom: 9px; font-size: 11px; }
.route-edit-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 9px; }
.link-btn.danger { color: var(--red); }
@media (max-width: 980px) {
  .forecast-grid, .production-chain-grid { grid-template-columns: minmax(0, 1fr); height: auto; }
  .forecast-config-grid, .plan-config-grid,
  .production-chain-grid.has-result .plan-config-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .route-config-page-list { grid-template-columns: minmax(0, 1fr); }
  .route-edit-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .route-editor-head { flex-direction: column; }
  .route-editor-actions { justify-content: flex-start; }
}
@media (max-width: 620px) {
  .forecast-config-grid, .plan-config-grid,
  .production-chain-grid.has-result .plan-config-grid,
  .route-edit-grid { grid-template-columns: 1fr; }
  .route-config-entry, .route-page-actions { align-items: stretch; flex-direction: column; }
  .forecast-next-row { align-items: stretch; flex-direction: column; }
}

/* ---- ⑩ 预测曲线逐点绘制 ---- */
.trend-line {
  stroke-linejoin: round;
}
.trend-forecast {
  opacity: 0;
  transition: opacity 420ms ease;
}
.trend-forecast.is-visible {
  opacity: 1;
}
@media (prefers-reduced-motion: reduce) {
  .trend-forecast { opacity: 1; transition: none; }
}
</style>
