<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { api } from '../api'
import ToolWorkflowNav from '../components/ToolWorkflowNav.vue'

const warning = ref('')
const forecasts = ref([])
const plans = ref([])
const workOrders = ref([])
const tools = ref([])
const changes = ref([])
const tasks = ref([])
const agvs = ref([])
const mapData = ref({ active_routes: [] })
let refreshTimer = null

const unwrap = (value) => (Array.isArray(value) ? value : (value?.results || []))
const isToolTask = (task) => ['tool_change', 'tool_return'].includes(task.biz_type)

async function loadState() {
  warning.value = ''
  const results = await Promise.allSettled([
    api.forecastRuns(),
    api.productionPlans(),
    api.workOrders(),
    api.equipmentTools(),
    api.toolChanges(),
    api.tasks(),
    api.agvs(),
    api.map(),
  ])
  const valueAt = (index, fallback) => (results[index].status === 'fulfilled' ? results[index].value : fallback)
  forecasts.value = unwrap(valueAt(0, []))
  plans.value = unwrap(valueAt(1, []))
  workOrders.value = unwrap(valueAt(2, []))
  tools.value = unwrap(valueAt(3, []))
  changes.value = unwrap(valueAt(4, []))
  tasks.value = unwrap(valueAt(5, []))
  agvs.value = unwrap(valueAt(6, []))
  mapData.value = valueAt(7, { active_routes: [] })
  if (results.some((result) => result.status === 'rejected')) {
    warning.value = '部分数据读取失败'
  }
}

const forecastCount = computed(() => forecasts.value.length)
const planCount = computed(() => plans.value.length)
const workOrderCount = computed(() => workOrders.value.length)
const toolCount = computed(() => tools.value.length)
const wearAlertCount = computed(() => tools.value.filter((tool) => !['changed', 'retired'].includes(tool.status) && (tool.wear_alert || tool.wear_ratio >= tool.threshold)).length)
const pendingChangeCount = computed(() => changes.value.filter((change) => change.status === 'pending').length)
const doneChangeCount = computed(() => changes.value.filter((change) => change.status === 'done').length)
const doneWithoutReturn = computed(() => changes.value.filter((change) => change.status === 'done' && !change.return_task_no))
const toolTasks = computed(() => tasks.value.filter(isToolTask))
const pendingToolTasks = computed(() => toolTasks.value.filter((task) => task.status === 'pending'))
const activeToolTasks = computed(() => toolTasks.value.filter((task) => ['assigned', 'in_progress'].includes(task.status)))
const idleAgvs = computed(() => agvs.value.filter((agv) => agv.status === 'idle'))
const toolRouteCount = computed(() => toolTasks.value.filter((task) => task.route?.nodes?.length).length)

const currentAction = computed(() => {
  if (pendingChangeCount.value) {
    const record = changes.value.find((change) => change.status === 'pending')
    if (record?.change_task_status === 'pending') {
      return { label: '去调度中心派车', to: { path: '/dispatch', query: { scope: 'tool' } } }
    }
    if (['assigned', 'in_progress'].includes(record?.change_task_status)) {
      return { label: '执行新刀配送', to: { path: '/tasks', query: { scope: 'tool' } } }
    }
    return { label: '完成换刀', to: '/tool-change' }
  }
  if (doneWithoutReturn.value.length) {
    return { label: '生成旧刀回收任务', to: '/tool-change' }
  }
  if (pendingToolTasks.value.length) {
    return { label: '去调度中心派车', to: { path: '/dispatch', query: { scope: 'tool' } } }
  }
  if (activeToolTasks.value.length) {
    return { label: '执行刀具运输', to: { path: '/tasks', query: { scope: 'tool' } } }
  }
  if (wearAlertCount.value) {
    return { label: '处理刀具预警', to: '/tool-change' }
  }
  if (toolTasks.value.some((task) => task.status === 'completed')) {
    return { label: '查看三维回放', to: '/twin' }
  }
  return { label: '查看换刀档案', to: '/tool-archive' }
})

const statusMetrics = computed(() => [
  { label: '刀具订单', value: forecastCount.value, unit: '条' },
  { label: '生产计划', value: planCount.value, unit: '个' },
  { label: '加工工单', value: workOrderCount.value, unit: '个' },
  { label: '刀具档案', value: toolCount.value, unit: '把' },
  { label: '磨损预警', value: wearAlertCount.value, unit: '把' },
  { label: '换刀完成', value: doneChangeCount.value, unit: '条' },
  { label: '刀具运输', value: toolTasks.value.length, unit: '条' },
  { label: '待调度', value: pendingToolTasks.value.length, unit: '条' },
  { label: '空闲 AGV', value: idleAgvs.value.length, unit: '台' },
  { label: '可回放路线', value: toolRouteCount.value, unit: '条' },
])

onMounted(() => {
  loadState()
  refreshTimer = window.setInterval(() => {
    if (!document.hidden) loadState()
  }, 30000)
})

onUnmounted(() => {
  if (refreshTimer) window.clearInterval(refreshTimer)
})
</script>

<template>
  <div class="workflow-home">
    <div class="workflow-layout">
      <section class="workflow-panel panel">
        <div class="section-heading">
          <h2>全链路逻辑树</h2>
          <span v-if="warning">{{ warning }}</span>
        </div>

        <div class="tree-canvas">
          <ToolWorkflowNav embedded />
        </div>
      </section>

      <section class="current-panel panel">
        <div class="current-heading">
          <h2>当前情况表</h2>
        </div>

        <div class="current-table-wrap">
          <table class="current-table">
            <thead>
              <tr>
                <th v-for="metric in statusMetrics" :key="metric.label">{{ metric.label }}</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td v-for="metric in statusMetrics" :key="metric.label">
                  <strong>{{ metric.value }}</strong><small>{{ metric.unit }}</small>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped>
.workflow-home {
  height: calc(100dvh - 208px);
  min-height: 600px;
}

.workflow-layout {
  height: 100%;
  display: grid;
  grid-template-rows: minmax(0, 2fr) minmax(0, 1fr);
  gap: 12px;
}

.panel {
  border: 1px solid var(--line);
  border-radius: 13px;
  background: var(--panel);
  box-shadow: var(--shadow-sm);
}

.workflow-panel {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  padding: 10px 12px 12px;
  overflow: hidden;
}

.section-heading,
.current-heading {
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.section-heading {
  position: relative;
  justify-content: center;
  margin-bottom: 2px;
}

.section-heading h2,
.current-heading h2 {
  margin: 0;
  color: var(--text);
  font: 800 clamp(22px, 1.65vw, 32px)/1.3 var(--font-title);
  letter-spacing: .02em;
}

.section-heading > span {
  position: absolute;
  right: 4px;
  color: var(--amber);
  font-size: 12px;
}

.tree-canvas {
  flex: 1;
  min-height: 0;
  display: grid;
  place-items: center;
  overflow: hidden;
}

.current-panel {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  padding: 9px 14px 12px;
  overflow: hidden;
}

.current-heading {
  margin-bottom: 7px;
}

.current-table-wrap {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: var(--fill-1);
}

.current-table {
  width: 100%;
  height: 100%;
  table-layout: fixed;
  border-collapse: collapse;
}

.current-table th,
.current-table td {
  border-right: 1px solid var(--line);
  text-align: center;
}

.current-table th:last-child,
.current-table td:last-child {
  border-right: none;
}

.current-table th {
  height: 36%;
  padding: 6px 4px;
  border-bottom: 1px solid var(--line);
  color: var(--text-soft);
  background: var(--fill-2);
  font-size: clamp(13px, 1.05vw, 18px);
  font-weight: 800;
  white-space: nowrap;
}

.current-table td {
  padding: 4px 3px;
  color: var(--text);
  font: 800 clamp(24px, 2.25vw, 40px)/1 Consolas, monospace;
  vertical-align: middle;
}

.current-table td small {
  margin-left: 3px;
  color: var(--text-soft);
  font: 700 clamp(12px, 0.9vw, 16px)/1.2 var(--font-body);
}

@media (max-width: 900px) {
  .workflow-home { height: auto; min-height: 0; }
  .workflow-layout { grid-template-rows: auto auto; }
  .workflow-panel, .current-panel { overflow: visible; }
  .tree-canvas, .current-table-wrap { overflow-x: auto; }
  .current-table { min-width: 920px; }
}
</style>