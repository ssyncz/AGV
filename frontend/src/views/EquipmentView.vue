<script setup>
import InkMetric from '../components/InkMetric.vue'
import StatusBadge from '../components/StatusBadge.vue'
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { api } from '../api'
import DecisionFlow from '../components/DecisionFlow.vue'

const props = defineProps({ focus: { type: String, default: '' } })
const emit = defineEmits(['notify', 'refresh'])
const router = useRouter()
const isToolOnly = computed(() => props.focus === 'tools')

const FEATURES = [
  { key: 'temperature_c', label: '温度 ℃', threshold: 74, color: 'var(--amber)' },
  { key: 'vibration_mm_s', label: '振动 mm/s', threshold: 3.1, color: 'var(--red)' },
  { key: 'current_a', label: '电流 A', threshold: 6.2, color: 'var(--blue)' },
  { key: 'spindle_speed_rpm', label: '主轴转速 rpm', threshold: null, color: 'var(--green)' },
  { key: 'tool_wear', label: '刀具磨损', threshold: 0.78, color: 'var(--purple)' },
]
const STATE_LABELS = { normal: '正常', worn: '磨损', fault: '故障' }
const STATE_COLORS = {
  normal: 'var(--ok-fg)',
  worn: 'var(--warn-fg)',
  fault: 'var(--danger-fg)',
}

const tools = ref([])
const nextTaskMinutes = ref(90)
const toolAdvice = ref(null)
const lastToolTask = ref(null)
const lastChangeRecord = ref(null)
const inMachineTools = computed(() => tools.value.filter(
  (tool) => Boolean(tool.equipment_code) && !['changed', 'retired'].includes(tool.status),
))

const sortedTools = computed(() => {
  const rank = (tool) => (tool.status === 'pending_change' ? 0 : 1)
  return [...inMachineTools.value].sort((a, b) => rank(a) - rank(b) || String(a.code).localeCompare(String(b.code)))
})

const machineSummary = computed(() => ({
  onMachine: inMachineTools.value,
  offMachine: [],
}))

function isOffMachine(tool) {
  return ['changed', 'retired'].includes(tool.status)
}

function isSpareTool(tool) {
  return tool.status === 'in_use' && !tool.equipment_code
}

function toolStatusLabel(tool) {
  return isSpareTool(tool) ? '库存备用' : tool.status_display
}

function toolStatusKey(tool) {
  return isSpareTool(tool) ? 'pending' : tool.status
}

const toolRecords = ref([])
const lastReturnTask = ref(null)

async function loadToolRecords() {
  try {
    toolRecords.value = await api.toolChanges()
  } catch (err) {
    notify(`换刀记录加载失败：${err.message}`, 'error')
  }
}

async function loadActiveOrders() {
  try {
    const orders = await api.workOrders()
    activeOrders.value = (orders || []).filter((order) =>
      ['released', 'in_progress', 'quality_check'].includes(order.status))
    if (!linkWorkOrderId.value && activeOrders.value.length) {
      linkWorkOrderId.value = String(activeOrders.value[0].id)
    }
  } catch {
    activeOrders.value = []
  }
}

async function createReturnTask(record) {
  toolBusy.value = `return-${record.id}`
  try {
    const data = await api.toolReturn(record.id)
    lastReturnTask.value = data.task
    notify(`已生成旧刀回收任务 ${data.task.task_no}，去调度中心派车`)
    await loadToolRecords()
    emit('refresh')
  } catch (err) {
    notify(err.message, 'error')
  } finally {
    toolBusy.value = ''
  }
}

const toolBusy = ref('')
const linkWorkOrderId = ref('')
const activeOrders = ref([])

async function loadTools() {
  try {
    tools.value = await api.equipmentTools()
  } catch (err) {
    notify(`刀具列表加载失败：${err.message}`, 'error')
  }
}

function pendingChangeFor(tool) {
  return toolRecords.value.find((record) => record.old_tool === tool.id && record.status === 'pending') || null
}

function changeTaskReady(tool) {
  const record = pendingChangeFor(tool)
  return !record?.change_task || record.change_task_status === 'completed'
}

// 每把刀只露一个主按钮：待换且配送完成→换刀完成；配送未完成→查看任务；超阈值→生成配送任务；其余→换刀建议
function toolPrimary(tool) {
  if (['changed', 'retired'].includes(tool.status)) return null
  if (isSpareTool(tool)) return { key: 'advice', label: '检查备用刀' }
  if (tool.status === 'pending_change') {
    if (!changeTaskReady(tool)) return { key: 'wait-task', label: '查看新刀配送任务' }
    return { key: 'change', label: '换刀完成' }
  }
  if (tool.wear_alert) return { key: 'dispatch', label: '生成配送任务' }
  return { key: 'advice', label: '换刀建议' }
}

function toolMenu(tool) {
  const primary = toolPrimary(tool)
  if (!primary || primary.key === 'advice') return []
  return [{ key: 'advice', label: '查看换刀建议' }]
}

// 只要不是在待换状态，「生成配送任务」都直接露出来，不用翻菜单
function showDispatch(tool) {
  if (!toolPrimary(tool) || isSpareTool(tool)) return false
  return tool.status !== 'pending_change' && toolPrimary(tool).key !== 'dispatch'
}

async function runToolAction(tool, key) {
  toolBusy.value = `${tool.id}-${key}`
  try {
    if (key === 'advice') {
      const data = await api.toolAdvice(tool.id, nextTaskMinutes.value)
      toolAdvice.value = { ...data, tool_code: tool.code }
      notify(`换刀建议：${data.decision_label}`)
    } else if (key === 'dispatch') {
      const data = await api.toolDispatch(tool.id, linkWorkOrderId.value || null)
      lastToolTask.value = data.task
      lastChangeRecord.value = null
      toolAdvice.value = null
      notify(`已生成新刀配送任务 ${data.task.task_no}，去「调度中心」派车`)
      await Promise.all([loadTools(), loadToolRecords()])
      emit('refresh')
    } else if (key === 'change') {
      if (!changeTaskReady(tool)) {
        notify('新刀配送任务尚未完成，请先在运输任务中完成配送，再执行换刀。', 'error')
        return
      }
      const data = await api.toolChange(tool.id)
      toolAdvice.value = null
      lastToolTask.value = null
      const record = data.record
      lastChangeRecord.value = record
      notify(record
        ? `换刀完成：${record.old_tool_code} 已换下，${record.new_tool_code} 已装上`
        : '换刀完成：磨损与寿命已复位')
      await Promise.all([loadTools(), loadToolRecords()])
      emit('refresh')
    }
  } catch (err) {
    notify(err.message, 'error')
  } finally {
    toolBusy.value = ''
  }
}

const subTab = ref(isToolOnly.value ? 'tools' : 'diagnose')
const sourceKind = ref('dataset')
const scenario = ref('worn')
const equipmentCode = ref('CNC-01')
const workOrders = ref([])
const selectedWorkOrderId = ref('')
const file = ref(null)
const objectUrl = ref('')
const selectedFeature = ref('vibration_mm_s')
const result = ref(null)
const overview = ref({})
const records = ref([])
const running = ref(false)
const loadingRecords = ref(false)
const error = ref('')
// 磨损（worn）预警阈值：0.6 精确优先 / 0.1 高召回（宁可误报不漏报）
const wornThreshold = ref(0.6)
const WORN_PRESETS = [
  { value: 0.6, label: '0.6 精确优先（误报少）' },
  { value: 0.3, label: '0.3 平衡' },
  { value: 0.1, label: '0.1 高召回（宁可误报）' },
]
// 训练数据集对比（ai4i 46 条 worn vs NASA 铣削 760 条）
const datasetCompare = ref([])
const loadingCompare = ref(false)
const compareBest = ref('')

const feature = computed(
  () => FEATURES.find((item) => item.key === selectedFeature.value) || FEATURES[0],
)
const series = computed(() => result.value?.series || [])
const stateRows = computed(() => {
  const distribution = result.value?.state_distribution || {}
  return Object.entries(distribution).map(([key, value]) => ({
    key,
    label: value.label || STATE_LABELS[key] || key,
    count: value.count || 0,
    ratio: value.ratio || 0,
    color: STATE_COLORS[key] || 'var(--muted)',
  }))
})

const wornWarning = computed(() => result.value?.worn_warning || null)
const wornScorePct = computed(() => Math.round((wornWarning.value?.worn_score || 0) * 100))
const anomalyInfo = computed(() => {
  const a = result.value?.anomaly
  if (!a || !a.available) return null
  return a
})
const anomalyHigh = computed(() => {
  const a = anomalyInfo.value
  if (!a) return false
  const score = Number(a.latest_score || 0)
  const thr = Number(a.threshold_q95 || Infinity)
  const flagged = Number(a.flagged || 0)
  // 与后端一致：有点被判异常，或最新分超过 95% 分位阈值
  return flagged > 0 || score >= thr
})

const lineChart = computed(() => {
  const width = 760
  const height = 300
  const padding = { top: 24, right: 24, bottom: 58, left: 72 }
  const plotLeft = padding.left
  const plotRight = width - padding.right
  const plotTop = padding.top
  const plotBottom = height - padding.bottom
  const rows = series.value
  const values = rows.map((row) => Number(row[selectedFeature.value]))
  const empty = {
    points: '', width, height, padding, plotLeft, plotRight, plotTop, plotBottom,
    min: 0, max: 1, ticks: [], xTicks: [], thresholdY: null,
  }
  if (values.length < 2) return empty

  const minimum = Math.min(...values)
  const maximum = Math.max(...values)
  const span = maximum - minimum || 1
  const chartMin = minimum - span * 0.1
  const chartMax = maximum + span * 0.1
  const xAt = (index) => plotLeft + (index / (values.length - 1)) * (plotRight - plotLeft)
  const yAt = (value) => plotBottom - ((value - chartMin) / (chartMax - chartMin)) * (plotBottom - plotTop)
  const pointList = values.map((value, index) => `${xAt(index).toFixed(2)},${yAt(value).toFixed(2)}`)
  const yTickCount = 7
  const ticks = Array.from({ length: yTickCount }, (_, index) => {
    const ratio = index / (yTickCount - 1)
    return {
      y: plotTop + ratio * (plotBottom - plotTop),
      value: chartMax - ratio * (chartMax - chartMin),
    }
  })
  const xTickCount = Math.min(9, values.length)
  const xTickIndexes = Array.from({ length: xTickCount }, (_, index) =>
    Math.round((index / (xTickCount - 1)) * (values.length - 1)),
  )
  const xTicks = [...new Set(xTickIndexes)].map((index) => ({
    x: xAt(index),
    index,
    label: formatSampleTime(rows[index]?.timestamp, index, values.length),
    title: rows[index]?.timestamp || `第 ${index + 1} 个采样点`,
  }))
  const threshold = Number(feature.value.threshold)
  const thresholdY = Number.isFinite(threshold) && threshold >= chartMin && threshold <= chartMax
    ? yAt(threshold)
    : null
  return {
    points: pointList.join(' '),
    width,
    height,
    padding,
    plotLeft,
    plotRight,
    plotTop,
    plotBottom,
    min: chartMin,
    max: chartMax,
    ticks,
    xTicks,
    thresholdY,
  }
})

function formatSampleTime(value, index, total) {
  if (!value) return `#${index + 1}`
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return `#${index + 1}`
  if (total <= 10) {
    return date.toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit', hour12: false })
  }
  return date.toLocaleString('zh-CN', {
    month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hour12: false,
  })
}

function formatChartValue(value) {
  const number = Number(value)
  if (!Number.isFinite(number)) return '--'
  return number.toLocaleString('zh-CN', { maximumFractionDigits: Math.abs(number) >= 100 ? 0 : 2 })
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
    overview.value = await api.equipmentOverview()
  } catch (err) {
    notify(`设备概览加载失败：${err.message}`, 'error')
  }
}

async function loadDatasetCompare() {
  loadingCompare.value = true
  try {
    const data = await api.equipmentDatasetCompare()
    datasetCompare.value = data.datasets || []
    compareBest.value = data.best_worn || ''
  } catch (err) {
    notify(`数据集对比加载失败：${err.message}`, 'error')
  } finally {
    loadingCompare.value = false
  }
}

async function loadRecords() {
  loadingRecords.value = true
  try {
    records.value = await api.equipmentRecords()
  } catch (err) {
    notify(`诊断记录加载失败：${err.message}`, 'error')
  } finally {
    loadingRecords.value = false
  }
}

async function loadWorkOrders() {
  try {
    workOrders.value = await api.workOrders()
    const wanted = String(route.query.work_order || '')
    if (wanted) {
      selectedWorkOrderId.value = wanted
      linkWorkOrderId.value = wanted
    }
  } catch {
    workOrders.value = []
  }
}

async function runDiagnosis() {
  running.value = true
  error.value = ''
  try {
    let payload
    if (sourceKind.value === 'upload') {
      if (!file.value) throw new Error('请先选择传感器 CSV 文件')
      payload = new FormData()
      payload.append('file', file.value)
      payload.append('equipment_code', equipmentCode.value || 'CNC-01')
      payload.append('worn_threshold', String(wornThreshold.value))
      if (selectedWorkOrderId.value) payload.append('work_order_id', String(selectedWorkOrderId.value))
    } else {
      payload = {
        sample: scenario.value,
        equipment_code: equipmentCode.value || 'CNC-01',
        worn_threshold: wornThreshold.value,
        work_order_id: selectedWorkOrderId.value || null,
      }
    }
    result.value = await api.equipmentDiagnose(payload)
    const updates = result.value?.tool_updates || []
    if (updates.length) {
      const first = updates[0]
      notify(`已同步刀具 ${first.code}：磨损 ${(first.new_wear * 100).toFixed(0)}%，剩余 ${first.remaining_minutes.toFixed(0)} 分钟`)
      await loadTools()
    }
    notify(result.value.work_order_no
      ? `设备诊断完成并已关联工单 ${result.value.work_order_no}`
      : `设备诊断完成：${result.value.predicted_state_label}`)
    await loadOverview()
    await loadWorkOrders()
    if (subTab.value === 'records') await loadRecords()
    await router.replace({ path: '/equipment', query: { step: 'result' } })
  } catch (err) {
    error.value = err.message
    notify(err.message, 'error')
  } finally {
    running.value = false
  }
}

function loadRecordsView() {
  subTab.value = 'records'
  loadRecords()
}

function openRecords() {
  loadRecordsView()
  router.push({ path: '/equipment', query: { tab: 'records' } })
}

const route = useRoute()
const diagnosisResultPage = computed(() => subTab.value === 'diagnose' && route.query.step === 'result')
const pageTitle = computed(() => {
  if (isToolOnly.value || subTab.value === 'tools') return '换刀执行与记录'
  if (subTab.value === 'records') return '设备诊断记录'
  return diagnosisResultPage.value ? '设备诊断结果' : '设备状态监测'
})

const workflowNext = computed(() => {
  if (subTab.value !== 'tools') {
    return {
      to: '/tool-change',
      label: '换刀建议',
      hint: '完成设备监测后，依据刀具磨损率与剩余寿命进入换刀建议。',
    }
  }
  const pendingRecord = toolRecords.value.find((record) => record.status === 'pending')
  if (pendingRecord?.change_task_status === 'pending') {
    return {
      to: { path: '/dispatch', query: { scope: 'tool' } },
      label: '去调度派车',
      hint: `新刀配送任务 ${pendingRecord.change_task_no || ''} 已生成，下一步进入 AGV 调度分配车辆与路线。`,
    }
  }
  if (['assigned', 'in_progress'].includes(pendingRecord?.change_task_status)) {
    return {
      to: { path: '/tasks', query: { scope: 'tool' } },
      label: '执行新刀配送',
      hint: `新刀配送任务 ${pendingRecord.change_task_no || ''} 已派车，请在运输任务中开始并完成配送。`,
    }
  }
  if (pendingRecord) {
    return {
      to: null,
      label: '',
      hint: '新刀已送达，点击待换刀具卡片上的“换刀完成”。',
    }
  }
  const returnPending = toolRecords.value.find((record) => record.return_task_status === 'pending')
  if (returnPending) {
    return {
      to: { path: '/dispatch', query: { scope: 'tool' } },
      label: '去调度派车',
      hint: `旧刀回收任务 ${returnPending.return_task_no || ''} 已生成，下一步进入 AGV 调度。`,
    }
  }
  const movingReturn = toolRecords.value.find((record) => ['assigned', 'in_progress'].includes(record.return_task_status))
  if (movingReturn) {
    return {
      to: { path: '/tasks', query: { scope: 'tool' } },
      label: '执行旧刀回收',
      hint: `旧刀回收任务 ${movingReturn.return_task_no || ''} 已派车，请在运输任务中执行。`,
    }
  }
  const awaitingReturn = toolRecords.value.find((record) => record.status === 'done' && !record.return_task)
  if (awaitingReturn) {
    return {
      to: null,
      label: '',
      hint: '换刀已完成，请在下方换刀记录中点击“生成回收任务”。',
    }
  }
  return {
    to: '/tool-archive',
    label: '换刀档案',
    hint: '在刀具档案中追溯换刀记录、配送任务与旧刀回收任务。',
  }
})
function openDiagnosis() {
  subTab.value = 'diagnose'
  router.push({ path: '/equipment' })
}

async function loadToolsView() {
  subTab.value = 'tools'
  await Promise.all([loadTools(), loadToolRecords(), loadActiveOrders()])
  const wantedOrder = String(route.query.work_order || '')
  if (wantedOrder) linkWorkOrderId.value = wantedOrder
  const wanted = String(route.query.tool || '')
  if (wanted) {
    const target = tools.value.find((tool) => String(tool.id) === wanted || tool.code === wanted)
    if (target) await runToolAction(target, 'advice')
  }
}

function openTools() {
  router.push({ path: '/tool-change', query: route.query.work_order ? { work_order: route.query.work_order } : {} })
}

async function viewRecord(record) {
  try {
    const detail = await api.equipmentRecord(record.id)
    result.value = {
      ...detail,
      predicted_state_label: detail.state_display,
      state_distribution: detail.state_counts || {},
    }
    subTab.value = 'diagnose'
    await router.push({ path: '/equipment', query: { step: 'result' } })
  } catch (err) {
    notify(`诊断记录加载失败：${err.message}`, 'error')
  }
}

// 旧链接 /equipment?tab=tools 会自动跳转到独立换刀页面
watch(
  () => route.query.tab,
  (tab) => {
    if (isToolOnly.value) return
    if (tab === 'tools') {
      router.replace({ path: '/tool-change', query: route.query })
    } else if (tab === 'records') loadRecordsView()
    else if (tab !== undefined) {
      subTab.value = 'diagnose'
      loadOverview()
    }
  },
  { immediate: true },
)

watch(
  () => route.query.work_order,
  (workOrderId) => {
    if (!workOrderId) return
    selectedWorkOrderId.value = String(workOrderId)
    linkWorkOrderId.value = String(workOrderId)
  },
  { immediate: true },
)

onMounted(() => {
  if (isToolOnly.value) {
    loadToolsView()
    return
  }
  loadOverview()
  loadDatasetCompare()
  loadWorkOrders()
})

onUnmounted(() => {
  if (objectUrl.value) URL.revokeObjectURL(objectUrl.value)
})
</script>

<template>
  <div class="workflow-page">
<section class="panel">
      <div class="panel-head">
      <div>
        <div class="panel-title">{{ pageTitle }}</div>
      </div>
      <div class="toolbar-right">
        <template v-if="isToolOnly">
          <RouterLink class="btn btn-sm" to="/equipment">设备监测</RouterLink>
          <RouterLink class="btn btn-sm" to="/tool-archive">查看刀具档案</RouterLink>
          <button class="btn btn-sm" :disabled="Boolean(toolBusy)" @click="loadToolsView">刷新</button>
        </template>
        <template v-else>
          <button class="btn btn-sm" :class="{ 'btn-primary': subTab === 'diagnose' }" @click="openDiagnosis">在线诊断</button>
          <button class="btn btn-sm" :class="{ 'btn-primary': subTab === 'records' }" @click="openRecords">诊断记录</button>
          <RouterLink class="btn btn-sm" :to="{ path: '/tool-change', query: route.query.work_order ? { work_order: route.query.work_order } : {} }">换刀建议</RouterLink>
        </template>
      </div>
    </div>

      <div class="panel-body">
        <div v-if="subTab === 'diagnose' && !diagnosisResultPage" class="grid stats-grid">
        <InkMetric class="mini-stat panel" label="累计诊断" icon="book" tone="indigo"><strong>{{ overview.total || 0 }}</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="平均置信度" icon="lens" tone="violet"><strong>{{ ((overview.average_confidence || 0) * 100).toFixed(1) }}%</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="模型准确率" icon="dart" tone="jade"><strong>{{ ((overview.model_metrics?.accuracy || 0) * 100).toFixed(1) }}%</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="状态类别" icon="insert" tone="gold"><strong>3</strong></InkMetric>
      </div>

      <!-- 训练数据集对比：ai4i（46 条 worn）vs NASA 铣削（760 条 worn） -->
      <section v-if="subTab === 'diagnose' && !diagnosisResultPage" class="panel mt-16">
        <div class="panel-head">
          <div>
            <div class="panel-title">训练数据集对比（worn 类效果）</div>
          </div>
          <div class="toolbar-right">
            <span v-if="compareBest" class="tag">worn-F1 最优：{{ compareBest }}</span>
            <button class="btn btn-sm" :disabled="loadingCompare" @click="loadDatasetCompare">
              {{ loadingCompare ? '计算中...' : '重新对比' }}
            </button>
          </div>
        </div>
        <div class="panel-body">
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>数据集</th><th>样本数</th><th>worn 样本</th><th>特征数</th>
                  <th>准确率</th><th>macro-F1</th><th>worn-F1</th><th>fault F1</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="row in datasetCompare" :key="row.dataset">
                  <td class="cell-main">{{ row.dataset }}</td>
                  <td>{{ row.rows ?? '--' }}</td>
                  <td>{{ row.worn_count ?? '--' }}</td>
                  <td>{{ row.features ?? '--' }}</td>
                  <td>{{ row.accuracy != null ? (row.accuracy * 100).toFixed(1) + '%' : '--' }}</td>
                  <td>{{ row.macro_f1 ?? '--' }}</td>
                  <td>
                    <strong :style="{ color: row.dataset === compareBest ? 'var(--green)' : 'var(--text-soft)' }">
                      {{ row.worn_f1 ?? '--' }}
                    </strong>
                  </td>
                  <td>{{ row.fault_f1 ?? '--' }}</td>
                </tr>
                <tr v-if="!datasetCompare.length">
                  <td colspan="8"><InkEmptyState image="inspection" :title="loadingCompare ? '正在比较数据集…' : '暂无对比数据'" compact /></td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </section>

      <div v-if="subTab === 'diagnose'" class="grid equipment-grid mt-16" :class="{ 'diagnosis-config-stage': !diagnosisResultPage, 'diagnosis-result-stage': diagnosisResultPage }">
        <section v-if="!diagnosisResultPage" class="panel">
          <div class="panel-head"><div><div class="panel-title">数据配置</div></div></div>
          <div class="panel-body">
            <div class="form-grid">
              <div class="field">
                <label>设备编号</label>
                <input v-model="equipmentCode" class="input" type="text" />
              </div>
              <div class="field">
                <label>关联生产工单（可选）</label>
                <select v-model="selectedWorkOrderId" class="select">
                  <option value="">不关联工单</option>
                  <option v-for="order in workOrders.filter(item => !['completed', 'cancelled'].includes(item.status))" :key="order.id" :value="order.id">{{ order.order_no }} · {{ order.title }} · {{ order.status_display }}</option>
                </select>
              </div>
              <div class="field">
                <label>数据来源</label>
                <select v-model="sourceKind" class="select">
                  <option value="dataset">内置样例</option>
                  <option value="upload">上传 CSV</option>
                </select>
              </div>
              <div v-if="sourceKind === 'dataset'" class="field">
                <label>设备场景</label>
                <select v-model="scenario" class="select">
                  <option value="normal">正常运行</option>
                  <option value="worn">刀具磨损</option>
                  <option value="fault">设备故障</option>
                </select>
              </div>
              <div class="field">
                <label>磨损灵敏度（worn 阈值）</label>
                <select v-model.number="wornThreshold" class="select">
                  <option v-for="item in WORN_PRESETS" :key="item.value" :value="item.value">{{ item.label }}</option>
                </select>
              </div>
              <div v-if="sourceKind === 'upload'" class="field full">
                <label>传感器 CSV（温度、振动、电流、转速、磨损列）</label>
                <input class="input" type="file" accept=".csv,text/csv" @change="onFileChange" />
              </div>
            </div>

            <div class="notice mt-12">
              必需列：<span class="mono">temperature_c, vibration_mm_s, current_a, spindle_speed_rpm, tool_wear</span>
            </div>
            <div class="toolbar-row mt-16">
              <button class="btn btn-primary" :disabled="running" @click="runDiagnosis">
                {{ running ? '正在诊断...' : '开始诊断' }}
              </button>
              <span class="muted small">模型：{{ result?.algorithm || 'LightGBM' }} + 规则告警 + 磨损检测头</span>
            </div>
            <div v-if="error" class="notice warning mt-12">{{ error }}</div>
          </div>
        </section>

        <section v-if="diagnosisResultPage" class="panel">
          <div class="panel-head">
            <div><div class="panel-title">诊断结果</div></div>
            <div class="toolbar-right">
              <button class="btn btn-sm" @click="openDiagnosis">← 返回诊断配置</button>
              <StatusBadge v-if="result" :status="result.predicted_state" :label="result.predicted_state_label" />
            </div>
          </div>
          <div class="panel-body">
            <div v-if="result" class="grid metric-grid diagnosis-metrics">
              <InkMetric class="optimization-metric status-tile" label="综合状态" :icon="result.predicted_state === 'fault' ? 'dart' : 'blade'" :tone="result.predicted_state === 'fault' ? 'red' : result.predicted_state === 'worn' ? 'gold' : 'jade'" :class="`badge-${result.predicted_state}`"><strong>{{ result.predicted_state_label }}</strong></InkMetric>
              <InkMetric class="optimization-metric" label="样本数量" icon="book" tone="indigo"><strong>{{ result.sample_count }}</strong></InkMetric>
              <InkMetric class="optimization-metric" label="末样本置信度" icon="lens" tone="violet"><strong>{{ (result.confidence * 100).toFixed(1) }}%</strong></InkMetric>
              <InkMetric class="optimization-metric" label="规则告警" icon="bell" tone="gold"><strong>{{ result.rule_alerts.length }}</strong></InkMetric>
            </div>
            <div v-if="result" class="decision-flow-wrap mt-12">
              <DecisionFlow
                :state="result.predicted_state"
                :rule-count="(result.rule_alerts || []).length"
                :anomaly-ratio="anomalyInfo?.flagged_ratio ?? null"
                :anomaly-high="anomalyHigh"
                :anomaly-method="anomalyInfo?.method || 'ECOD'"
              />
            </div>
            <InkEmptyState v-else image="inspection" title="暂无诊断结果" />

            <div v-if="wornWarning" class="worn-card mt-12" :class="{ alarm: wornWarning.worn_alert }">
              <div class="worn-head">
                <span class="worn-lamp" :class="{ on: wornWarning.worn_alert }"></span>
                <strong>刀具磨损预警</strong>
                <span class="worn-state" :class="{ on: wornWarning.worn_alert || wornWarning.error }">
                  {{ wornWarning.error ? '磨损检测不可用' : wornWarning.worn_alert ? '磨损预警' : '未触发磨损预警' }}
                </span>
                <span v-if="!wornWarning.error" class="muted small">检测头 AUROC {{ wornWarning.detector_metrics?.auroc ?? '--' }}</span>
              </div>
              <div v-if="!wornWarning.error" class="worn-score-row">
                <span class="muted small">磨损得分</span>
                <div class="worn-track">
                  <div class="worn-fill" :style="{ width: `${wornScorePct}%` }"></div>
                  <div class="worn-threshold-mark" :style="{ left: `${(wornWarning.worn_threshold || 0.6) * 100}%` }"></div>
                </div>
                <strong>{{ wornScorePct }}%</strong>
              </div>
              <div class="worn-foot">
                <span v-if="!wornWarning.error" class="muted small">阈值 {{ wornWarning.worn_threshold }}</span>
                <span v-if="wornWarning.error" class="small" style="color: var(--red)">{{ wornWarning.error }}</span>
              </div>
            </div>

            <div v-if="anomalyInfo" class="anomaly-card mt-12" :class="{ alarm: anomalyHigh }">
              <div class="anomaly-head">
                <span class="anomaly-lamp" :class="{ on: anomalyHigh }"></span>
                <strong>无监督异常检测（{{ anomalyInfo.method || 'PyOD' }}）</strong>
                <span class="anomaly-state" :class="{ on: anomalyHigh }">
                  {{ anomalyHigh ? '偏离正常分布' : '接近正常分布' }}
                </span>
              </div>
              <div class="anomaly-grid">
                <div><span class="muted small">最新异常分</span><strong>{{ anomalyInfo.latest_score ?? '--' }}</strong></div>
                <div><span class="muted small">异常阈值</span><strong>{{ anomalyInfo.threshold_q95 ?? '--' }}</strong></div>
                <div><span class="muted small">越线点数</span><strong>{{ anomalyInfo.flagged ?? 0 }} / {{ result?.sample_count ?? 0 }}</strong></div>
                <div><span class="muted small">越线占比</span><strong>{{ ((anomalyInfo.flagged_ratio || 0) * 100).toFixed(1) }}%</strong></div>
              </div>
            </div>

            <template v-if="result">
              <div class="section-toolbar mt-16">
                <select v-model="selectedFeature" class="select">
                  <option v-for="item in FEATURES" :key="item.key" :value="item.key">{{ item.label }}</option>
                </select>
              </div>
              <div class="equipment-chart-legend">
                <span><i class="equipment-legend-line" :style="{ background: feature.color }"></i>{{ feature.label }}实际采样</span>
                <span v-if="feature.threshold != null"><i class="equipment-legend-threshold"></i>告警阈值 {{ feature.threshold }}</span>
                <span class="muted">横轴：采样时间 · 纵轴：{{ feature.label }}</span>
              </div>
              <div class="equipment-chart-scroll">
                <svg
                  class="equipment-chart"
                  :viewBox="`0 0 ${lineChart.width} ${lineChart.height}`"
                  role="img"
                  :aria-label="`${feature.label}传感器趋势图，横轴为采样时间，纵轴为${feature.label}`"
                >
                  <line :x1="lineChart.plotLeft" :x2="lineChart.plotLeft" :y1="lineChart.plotTop" :y2="lineChart.plotBottom" class="equipment-axis-line" />
                  <line :x1="lineChart.plotLeft" :x2="lineChart.plotRight" :y1="lineChart.plotBottom" :y2="lineChart.plotBottom" class="equipment-axis-line" />
                  <g v-for="tick in lineChart.ticks" :key="tick.y">
                    <line :x1="lineChart.plotLeft" :x2="lineChart.plotRight" :y1="tick.y" :y2="tick.y" class="chart-grid" />
                    <text :x="lineChart.plotLeft - 10" :y="tick.y + 4" text-anchor="end" class="equipment-chart-tick">{{ formatChartValue(tick.value) }}</text>
                  </g>
                  <text
                    class="equipment-axis-title"
                    x="18"
                    :y="(lineChart.plotTop + lineChart.plotBottom) / 2"
                    text-anchor="middle"
                    :transform="`rotate(-90 18 ${(lineChart.plotTop + lineChart.plotBottom) / 2})`"
                  >{{ feature.label }}</text>
                  <g v-for="tick in lineChart.xTicks" :key="tick.index">
                    <line :x1="tick.x" :x2="tick.x" :y1="lineChart.plotBottom" :y2="lineChart.plotBottom + 5" class="equipment-axis-line" />
                    <text :x="tick.x" :y="lineChart.plotBottom + 20" text-anchor="middle" class="equipment-chart-tick">
                      <title>{{ tick.title }}</title>{{ tick.label }}
                    </text>
                  </g>
                  <text :x="(lineChart.plotLeft + lineChart.plotRight) / 2" :y="lineChart.height - 8" text-anchor="middle" class="equipment-axis-title">采样时间</text>
                  <template v-if="lineChart.thresholdY != null">
                    <line :x1="lineChart.plotLeft" :x2="lineChart.plotRight" :y1="lineChart.thresholdY" :y2="lineChart.thresholdY" class="equipment-threshold-line" />
                    <text :x="lineChart.plotRight - 4" :y="lineChart.thresholdY - 5" text-anchor="end" class="equipment-threshold-label">阈值 {{ feature.threshold }}</text>
                  </template>
                  <polyline :points="lineChart.points" fill="none" :stroke="feature.color" stroke-width="4" stroke-linecap="round" stroke-linejoin="round" />
                </svg>
              </div>

              <div class="state-bars mt-12">
                <div v-for="item in stateRows" :key="item.key" class="state-bar-row">
                  <span>{{ item.label }}</span>
                  <div class="progress-track"><div class="progress-bar" :style="{ width: `${item.ratio * 100}%`, background: item.color }"></div></div>
                  <strong>{{ item.count }}</strong>
                </div>
              </div>

              <div v-if="result.rule_alerts.length" class="notice warning mt-16">
                <strong>规则告警：</strong>
                <span>{{ result.rule_alerts.map((item) => item.message).join('；') }}</span>
              </div>
            </template>
          </div>
        </section>
      </div>

      <div v-else-if="subTab === 'tools'" class="mt-16">
        <div class="section-toolbar toolbar-bar">
          <div class="toolbar-right">
            <RouterLink class="btn btn-sm" to="/tool-archive">查看刀具档案</RouterLink>
            <button class="btn btn-sm" :disabled="toolBusy" @click="loadTools">刷新刀具</button>
          </div>
        </div>

        <div class="grid tool-grid mt-12">
          <article v-for="tool in sortedTools" :key="tool.id" class="panel tool-card" :class="{ 'tool-card-off': isOffMachine(tool) }">
            <div class="tool-card-head">
              <div>
                <div class="cell-main mono">{{ tool.code }}</div>
                <div class="cell-sub">{{ tool.name || '未命名刀具' }} · {{ tool.equipment_code || '未装夹' }}</div>
              </div>
              <StatusBadge :status="tool.wear_alert ? 'worn' : toolStatusKey(tool)" :label="toolStatusLabel(tool)" />
            </div>
            <div class="tool-wear">
              <div class="tool-wear-labels">
                <span>磨损率</span>
                <strong :class="{ danger: tool.wear_alert }">{{ (tool.wear_ratio * 100).toFixed(0) }}%</strong>
              </div>
              <div class="progress-track">
                <div class="progress-bar" :class="{ danger: tool.wear_alert }" :style="{ width: `${Math.min(tool.wear_ratio * 100, 100)}%` }"></div>
                <span class="tool-threshold" :style="{ left: `${Math.min(tool.threshold * 100, 100)}%` }"></span>
              </div>
            </div>
            <div class="tool-metrics">
              <div><span>剩余寿命</span><strong>{{ tool.remaining_minutes.toFixed(0) }} 分钟</strong></div>
              <div><span>累计切削</span><strong>{{ tool.used_minutes.toFixed(0) }} / {{ tool.life_minutes.toFixed(0) }}</strong></div>
              <div><span>上次换刀</span><strong>{{ tool.changed_at ? formatTime(tool.changed_at) : '--' }}</strong></div>
            </div>
            <div v-if="isOffMachine(tool)" class="cell-sub mt-12">
              已下机，磨损 {{ (tool.wear_ratio * 100).toFixed(0) }}% 已归档 · 去向见换刀记录
            </div>
            <div v-else class="action-bar mt-12">
              <RouterLink v-if="toolPrimary(tool)?.key === 'wait-task'" class="btn btn-sm btn-primary"
                          :to="{ path: '/tasks', query: pendingChangeFor(tool)?.change_task ? { task: pendingChangeFor(tool).change_task } : { scope: 'tool' } }">
                {{ toolPrimary(tool).label }}
              </RouterLink>
              <button v-else-if="toolPrimary(tool)" class="btn btn-sm btn-primary"
                      :disabled="Boolean(toolBusy)"
                      @click="runToolAction(tool, toolPrimary(tool).key)">
                {{ toolBusy === `${tool.id}-${toolPrimary(tool).key}` ? '处理中...' : toolPrimary(tool).label }}
              </button>
              <button v-if="showDispatch(tool)" class="btn btn-sm"
                      :disabled="Boolean(toolBusy)"
                      @click="runToolAction(tool, 'dispatch')">
                {{ toolBusy === `${tool.id}-dispatch` ? '生成中...' : '生成配送任务' }}
              </button>
              <button v-for="item in toolMenu(tool)" :key="item.key" class="btn btn-sm"
                      :disabled="Boolean(toolBusy)"
                      @click="runToolAction(tool, item.key)">
                {{ toolBusy === `${tool.id}-${item.key}` ? '处理中...' : item.label }}
              </button>
            </div>
          </article>
          <InkEmptyState v-if="!sortedTools.length" image="inspection" title="暂无在机刀具" />
        </div>

        <section v-if="toolAdvice" class="panel mt-16">
          <div class="panel-head">
            <div>
              <div class="panel-title">换刀建议 · {{ toolAdvice.tool_code }}</div>
            </div>
            <span class="tag" :class="{ danger: toolAdvice.decision !== 'continue' }">{{ toolAdvice.decision_label }}</span>
          </div>
          <div class="panel-body">
            <div class="grid metric-grid">
              <InkMetric class="optimization-metric" label="剩余寿命" icon="blade" tone="jade"><strong>{{ toolAdvice.remaining_minutes }} 分钟</strong></InkMetric>
              <InkMetric class="optimization-metric" label="下一单需求" icon="cart" tone="jade"><strong>{{ toolAdvice.required_minutes }} 分钟</strong></InkMetric>
              <InkMetric class="optimization-metric" label="建议窗口" icon="calendar" tone="indigo"><strong>{{ toolAdvice.suggested_window }}</strong></InkMetric>
            </div>
            <ul v-if="toolAdvice.reasons?.length" class="tool-reasons mt-12">
              <li v-for="reason in toolAdvice.reasons" :key="reason">{{ reason }}</li>
            </ul>
            <div v-if="toolAdvice.decision !== 'continue'" class="action-bar mt-12">
              <button class="btn btn-sm btn-primary" :disabled="Boolean(toolBusy)"
                      @click="runToolAction(tools.find((item) => item.code === toolAdvice.tool_code) || tools[0], 'dispatch')">
                按建议生成配送任务
              </button>
            </div>
          </div>
        </section>

        <section v-if="toolRecords.length" id="tool-records" class="panel mt-16">
          <div class="panel-head">
            <div>
              <div class="panel-title">换刀记录</div>
            </div>
            <button class="btn btn-sm" :disabled="Boolean(toolBusy)" @click="loadToolRecords">刷新</button>
          </div>
          <div class="panel-body">
            <div class="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>时间</th><th>设备</th><th>换刀</th><th>旧刀磨损</th>
                    <th>状态</th><th>操作人</th><th>配送任务</th><th>回收任务</th><th>操作</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="record in toolRecords" :key="record.id">
                    <td class="small">{{ formatTime(record.created_at) }}</td>
                    <td class="cell-main">{{ record.equipment_code || '--' }}</td>
                    <td><span class="mono">{{ record.old_tool_code }}</span> → <span class="mono strong">{{ record.new_tool_code }}</span></td>
                    <td>{{ (record.old_wear * 100).toFixed(0) }}%</td>
                    <td><StatusBadge :status="record.status" :label="record.status_display" /></td>
                    <td>{{ record.operator || '--' }}</td>
                    <td class="mono small">
                      <RouterLink v-if="record.change_task_no" class="link-btn" :to="{ path: '/tool-archive', query: { task: record.change_task_no } }">{{ record.change_task_no }}</RouterLink>
                      <span v-else>--</span>
                    </td>
                    <td class="mono small">
                      <RouterLink v-if="record.return_task_no" class="link-btn" :to="{ path: '/tool-archive', query: { task: record.return_task_no } }">{{ record.return_task_no }}</RouterLink>
                      <span v-else>--</span>
                    </td>
                    <td>
                      <div class="action-bar">
                        <button v-if="record.status === 'done' && !record.return_task_no"
                                class="btn btn-sm"
                                :disabled="Boolean(toolBusy)"
                                @click="createReturnTask(record)">
                          {{ toolBusy === `return-${record.id}` ? '生成中...' : '生成回收任务' }}
                        </button>
                        <RouterLink class="btn btn-sm" :to="{ path: '/tool-archive', query: { task: record.change_task_no || record.return_task_no || '' } }">查看换刀档案</RouterLink>
                      </div>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </section>

        <div v-if="lastReturnTask" class="notice success mt-12">
          已生成旧刀回收任务 <strong class="mono">{{ lastReturnTask.task_no }}</strong>
          （{{ lastReturnTask.pickup_node_detail?.code }} → {{ lastReturnTask.dropoff_node_detail?.code }}）。
          <RouterLink class="link-btn" :to="{ path: '/tasks', query: { task: lastReturnTask.id } }">查看回收任务</RouterLink>
          <RouterLink class="link-btn" :to="{ path: '/tool-archive', query: { task: lastReturnTask.task_no } }">换刀档案</RouterLink>
          <RouterLink class="link-btn" :to="{ path: '/dispatch', query: { scope: 'tool' } }">去调度中心</RouterLink>
          <RouterLink class="link-btn" to="/twin">三维地图</RouterLink>
        </div>

        <div v-if="lastChangeRecord" class="notice success mt-12">
          换刀完成：<strong class="mono">{{ lastChangeRecord.old_tool_code }}</strong> 已换下，
          <strong class="mono">{{ lastChangeRecord.new_tool_code }}</strong> 已装上。下一步请在下方换刀记录中生成旧刀回收任务。
          <RouterLink class="link-btn" :to="{ path: '/tool-archive', query: { task: lastChangeRecord.change_task_no || lastChangeRecord.return_task_no || '' } }">查看换刀档案</RouterLink>
        </div>

        <div v-if="lastToolTask" class="notice success mt-12">
          已生成新刀配送任务 <strong class="mono">{{ lastToolTask.task_no }}</strong>（{{ lastToolTask.pickup_node_detail?.code }} → {{ lastToolTask.dropoff_node_detail?.code }}）。
          <RouterLink class="link-btn" :to="{ path: '/tasks', query: { task: lastToolTask.id } }">查看配送任务</RouterLink>
          <RouterLink class="link-btn" :to="{ path: '/tool-archive', query: { task: lastToolTask.task_no } }">换刀档案</RouterLink>
          <RouterLink class="link-btn" :to="{ path: '/dispatch', query: { scope: 'tool' } }">去调度中心</RouterLink>
          <RouterLink class="link-btn" to="/twin">三维地图</RouterLink>
        </div>
      </div>

      <div v-else class="mt-16">
        <div class="section-toolbar">
          <span class="muted small">共 {{ records.length }} 条诊断记录</span>
          <button class="btn btn-sm" :disabled="loadingRecords" @click="loadRecords">{{ loadingRecords ? '加载中...' : '刷新记录' }}</button>
        </div>
        <div class="table-wrap">
          <table>
            <thead><tr><th>ID</th><th>工单</th><th>设备</th><th>来源</th><th>样本数</th><th>状态</th><th>置信度</th><th>告警</th><th>时间</th><th>操作</th></tr></thead>
            <tbody>
              <tr v-for="record in records" :key="record.id">
                <td class="mono">{{ record.id }}</td>
                <td><RouterLink v-if="record.work_order" class="link-btn" :to="{ path: '/work-orders', query: { work_order: record.work_order } }">{{ record.work_order_no }}</RouterLink><span v-else class="muted">--</span></td>
                <td class="cell-main">{{ record.equipment_code }}</td>
                <td>{{ record.source_display }}</td>
                <td>{{ record.sample_count }}</td>
                <td><StatusBadge :status="record.predicted_state" :label="record.state_display" /></td>
                <td>{{ (record.confidence * 100).toFixed(1) }}%</td>
                <td>{{ record.rule_alerts.length }}</td>
                <td class="small">{{ formatTime(record.created_at) }}</td>
                <td><button class="btn btn-sm" @click="viewRecord(record)">查看曲线</button></td>
              </tr>
              <tr v-if="!records.length"><td colspan="10"><InkEmptyState image="inspection" :title="loadingRecords ? '正在读取诊断记录…' : '暂无诊断记录'" /></td></tr>
            </tbody>
          </table>
        </div>
      </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
.workflow-page { display: grid; gap: 14px; }
.workflow-page > .tool-flow { margin-bottom: 0; }
.diagnosis-metrics { grid-template-columns: repeat(auto-fit, minmax(min(100%, 170px), 1fr)); }
.tool-grid { grid-template-columns: repeat(auto-fit, minmax(280px, 1fr)); }
.tool-card { padding: 14px 16px; display: grid; gap: 12px; }
.tool-card-off { opacity: 0.62; }
.tool-card-off .progress-bar { background: var(--faint); }
.tool-summary { display: flex; gap: 16px; flex-wrap: wrap; font-size: var(--type-caption); color: var(--text-soft); }
.tool-card-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 10px; }
.tool-wear-labels { display: flex; align-items: baseline; justify-content: space-between; font-size: var(--type-caption); color: var(--muted); }
.tool-wear-labels strong { font-size: 15px; color: var(--text); }
.tool-wear-labels .danger, .tag.danger { color: var(--danger-fg); }
.progress-track { position: relative; margin-top: 6px; }
.progress-bar.danger { background: var(--red); }
.tool-threshold { position: absolute; top: -3px; bottom: -3px; width: 2px; background: var(--text-soft); opacity: 0.65; border-radius: 2px; }
.tool-metrics { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
.tool-metrics div { display: grid; gap: 2px; }
.tool-metrics span { font-size: var(--type-meta); color: var(--muted); }
.tool-metrics strong { font-size: var(--type-label); }
.tool-reasons { margin: 0; padding-left: 18px; display: grid; gap: 4px; color: var(--text-soft); font-size: var(--type-label); }
.inline-field { white-space: nowrap; }
.inline-field { display: inline-flex; align-items: center; gap: 6px; font-size: var(--type-caption); color: var(--muted); }
.input-sm { width: 76px; padding: 5px 8px; }
.equipment-grid { grid-template-columns: minmax(0, 1fr); align-items: start; }
.diagnosis-config-stage .form-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); }
.diagnosis-config-stage .form-grid .field.full { grid-column: 1 / -1; }
.diagnosis-result-stage > .panel { min-width: 0; }
.equipment-chart-legend { display: flex; align-items: center; gap: 16px; flex-wrap: wrap; margin-top: 8px; color: var(--text-soft); font-size: 11px; }
.equipment-chart-legend > span { display: inline-flex; align-items: center; gap: 6px; }
.equipment-legend-line { width: 22px; height: 3px; border-radius: 999px; }
.equipment-legend-threshold { width: 22px; height: 0; border-top: 2px dashed var(--amber); }
.equipment-chart-scroll { overflow-x: auto; overflow-y: hidden; margin-top: 4px; border-radius: 10px; }
.equipment-chart { width: 100%; min-width: 720px; min-height: 300px; border-radius: 10px; background: var(--chart-bg); border: 1px solid var(--line); }
.chart-grid { stroke: var(--chart-grid); stroke-width: 1; }
.equipment-axis-line { stroke: var(--line-strong); stroke-width: 1; }
.equipment-chart-tick { fill: var(--muted); font-family: var(--font-mono); font-size: 9.5px; font-variant-numeric: tabular-nums; }
.equipment-axis-title { fill: var(--text-soft); font-family: var(--font-title); font-size: 11px; font-weight: 700; letter-spacing: .03em; }
.equipment-threshold-line { stroke: var(--amber); stroke-width: 1.5; stroke-dasharray: 5 5; opacity: .8; }
.equipment-threshold-label { fill: var(--warn-fg); font-size: 9.5px; font-weight: 700; }
.state-bars { display: grid; gap: 9px; }
.state-bar-row { display: grid; grid-template-columns: 56px minmax(0, 1fr) 40px; gap: 10px; align-items: center; color: var(--text-soft); font-size: var(--type-meta); }
@media (max-width: 980px) {
  .equipment-grid { grid-template-columns: minmax(0, 1fr); }
  .diagnosis-config-stage .form-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
}
@media (max-width: 620px) {
  .diagnosis-config-stage .form-grid { grid-template-columns: 1fr; }
}

/* ---- 磨损（worn）预警卡片 ---- */
.worn-card { border: 1px solid var(--line); border-radius: 10px; padding: 12px 14px; background: var(--fill-1); display: grid; gap: 9px; }
.worn-card.alarm { border-color: var(--tint-red-line); background: color-mix(in srgb, var(--red) 9%, transparent); }
.worn-head { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: var(--type-label); }
.worn-lamp { width: 11px; height: 11px; border-radius: 50%; background: var(--green); box-shadow: 0 0 0 3px var(--tint-green); }
.worn-lamp.on { background: var(--red); box-shadow: 0 0 0 3px var(--tint-red); animation: worn-blink 1.2s infinite; }
.worn-state { font-size: var(--type-meta); color: var(--green); }
.worn-state.on { color: var(--warn-fg); font-weight: 600; }
.worn-score-row { display: grid; grid-template-columns: 60px minmax(0,1fr) 48px; gap: 10px; align-items: center; font-size: var(--type-label); color: var(--text-soft); }
.worn-track { position: relative; height: 10px; border-radius: 6px; background: var(--track-bg); overflow: hidden; }
.worn-fill { height: 100%; border-radius: 6px; background: linear-gradient(90deg, var(--green), var(--amber) 60%, var(--red)); transition: width .3s ease; }
.worn-threshold-mark { position: absolute; top: -2px; bottom: -2px; width: 2px; background: var(--text-soft); opacity: .55; }
.worn-foot { display: flex; justify-content: space-between; gap: 10px; flex-wrap: wrap; }
@keyframes worn-blink { 0%,100% { opacity: 1 } 50% { opacity: .45 } }

/* ---- 无监督异常（PyOD ECOD）卡片 ---- */
.anomaly-card { border: 1px solid var(--line); border-radius: 10px; padding: 12px 14px; background: var(--fill-1); display: grid; gap: 9px; }
.anomaly-card.alarm { border-color: var(--tint-amber-line); background: color-mix(in srgb, var(--amber) 9%, transparent); }
.anomaly-head { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: var(--type-label); }
.anomaly-lamp { width: 11px; height: 11px; border-radius: 50%; background: var(--green); box-shadow: 0 0 0 3px var(--tint-green); }
.anomaly-lamp.on { background: var(--amber); box-shadow: 0 0 0 3px var(--tint-amber); }
.anomaly-state { font-size: var(--type-meta); color: var(--green); }
.anomaly-state.on { color: var(--amber); font-weight: 600; }
.anomaly-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
.anomaly-grid > div { display: grid; gap: 2px; font-size: var(--type-label); }
.anomaly-grid strong { font-size: 15px; color: var(--text); font-variant-numeric: tabular-nums; }
@media (max-width: 980px) { .anomaly-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
.inline-field .select { width: 150px; }
</style>
