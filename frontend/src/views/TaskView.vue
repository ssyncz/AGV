<script setup>
import InkEmptyState from '../components/InkEmptyState.vue'
import InkMark from '../components/InkMark.vue'
import { computed, ref } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { api } from '../api'
import StatusBadge from '../components/StatusBadge.vue'
import ActionMenu from '../components/ActionMenu.vue'
import { useLinkedTask } from '../useLinkedTask'

const props = defineProps({
  tasks: { type: Array, default: () => [] },
  nodes: { type: Array, default: () => [] },
})
const route = useRoute()
const { linkedTaskId, linkedTask, taskLoading, taskError, reloadLinkedTask } = useLinkedTask(() => props.tasks)
const emit = defineEmits(['refresh', 'notify'])
const query = ref('')
const statusFilter = ref('')
const expanded = ref(null)
const busyId = ref(null)
const planFilter = computed(() => String(route.query.plan || ''))
const workOrderFilter = computed(() => String(route.query.work_order || ''))
const isGroupView = computed(() => !linkedTaskId.value && !planFilter.value && !workOrderFilter.value)
const nodeMap = computed(() => Object.fromEntries(props.nodes.map((node) => [node.id, node])))

function compareTasks(left, right) {
  const leftOrder = left.dispatch_order || Number.MAX_SAFE_INTEGER
  const rightOrder = right.dispatch_order || Number.MAX_SAFE_INTEGER
  if (leftOrder !== rightOrder) return leftOrder - rightOrder
  const leftStart = left.scheduled_start ? new Date(left.scheduled_start).getTime() : Number.MAX_SAFE_INTEGER
  const rightStart = right.scheduled_start ? new Date(right.scheduled_start).getTime() : Number.MAX_SAFE_INTEGER
  if (leftStart !== rightStart) return leftStart - rightStart
  return new Date(left.created_at).getTime() - new Date(right.created_at).getTime() || left.id - right.id
}

function groupKey(task) {
  return task.work_order ? String(task.work_order) : 'unlinked'
}

const workOrderGroups = computed(() => {
  const grouped = new Map()
  for (const task of props.tasks) {
    const key = groupKey(task)
    if (!grouped.has(key)) {
      grouped.set(key, {
        id: key,
        work_order: task.work_order || null,
        work_order_no: task.work_order_no || '未关联工单',
        planNumbers: new Set(),
        tasks: [],
      })
    }
    const group = grouped.get(key)
    if (task.production_plan_no) group.planNumbers.add(task.production_plan_no)
    group.tasks.push(task)
  }
  return [...grouped.values()]
    .map((group) => {
      const tasks = [...group.tasks].sort(compareTasks)
      return {
        ...group,
        planNumbers: [...group.planNumbers],
        tasks,
        pendingCount: tasks.filter((task) => task.status === 'pending').length,
        assignedCount: tasks.filter((task) => task.status === 'assigned').length,
        inProgressCount: tasks.filter((task) => task.status === 'in_progress').length,
        completedCount: tasks.filter((task) => task.status === 'completed').length,
        scheduledCount: tasks.filter((task) => task.dispatch_order > 0).length,
        scheduleRunCount: new Set(tasks.map((task) => task.schedule_run).filter(Boolean)).size,
      }
    })
    .sort((left, right) => left.work_order_no.localeCompare(right.work_order_no, 'zh-CN'))
})

const filtered = computed(() => {
  if (linkedTaskId.value) return linkedTask.value ? [linkedTask.value] : []
  const keyword = query.value.trim().toLowerCase()
  return props.tasks
    .filter((task) => {
      const matchesText = !keyword || `${task.task_no} ${task.cargo_name} ${task.assigned_agv_detail?.code || ''} ${task.work_order_no || ''}`.toLowerCase().includes(keyword)
      const matchesStatus = !statusFilter.value || task.status === statusFilter.value
      const matchesPlan = !planFilter.value || String(task.production_plan || '') === planFilter.value
      const matchesWorkOrder = !workOrderFilter.value || groupKey(task) === workOrderFilter.value
      return matchesText && matchesStatus && matchesPlan && matchesWorkOrder
    })
    .sort(compareTasks)
})

const currentTaskGroup = computed(
  () => workOrderGroups.value.find((group) => group.id === workOrderFilter.value) || null,
)
const selectedPlanIds = computed(() => {
  if (!planFilter.value) return []
  return [...new Set(filtered.value.map((task) => task.production_plan).filter(Boolean))]
})

const scheduleRunGroups = computed(() => {
  const grouped = new Map()
  for (const task of filtered.value) {
    const key = task.schedule_run ? `run-${task.schedule_run}` : 'pending'
    if (!grouped.has(key)) {
      grouped.set(key, {
        key,
        schedule_run: task.schedule_run || null,
        algorithm: task.schedule_run_algorithm || '',
        created_at: task.schedule_run_created_at || '',
        task_count: task.schedule_run_task_count || 0,
        agv_count: task.schedule_run_agv_count || 0,
        makespan_seconds: task.schedule_run_makespan_seconds || 0,
        on_time_rate: task.schedule_run_on_time_rate ?? null,
        tasks: [],
      })
    }
    grouped.get(key).tasks.push(task)
  }
  return [...grouped.values()]
    .map((group) => {
      const tasks = [...group.tasks].sort(compareTasks)
      return {
        ...group,
        tasks,
        task_count: group.task_count || tasks.length,
        dispatch_order_start: Math.min(...tasks.map((task) => task.dispatch_order || Number.MAX_SAFE_INTEGER)),
        dispatch_order_end: Math.max(...tasks.map((task) => task.dispatch_order || 0)),
      }
    })
    .sort((left, right) => {
      if (!left.schedule_run) return 1
      if (!right.schedule_run) return -1
      return new Date(left.created_at).getTime() - new Date(right.created_at).getTime()
    })
})

function routeText(task) {
  return (task.route?.nodes || []).map((id) => nodeMap.value[id]?.code || id).join(' → ')
}

function formatDateTime(value) {
  if (!value) return '--'
  return new Date(value).toLocaleString('zh-CN', { hour12: false })
}

function deadlineState(task) {
  if (!task.due_at) return ''
  const expected = task.completed_at || task.scheduled_end
  if (expected && new Date(expected) > new Date(task.due_at)) return '逾期'
  if (task.status === 'in_progress' && new Date() > new Date(task.due_at)) return '逾期'
  return '正常'
}

function taskEntryLink(group) {
  return { path: '/tasks', query: { work_order: group.id } }
}

function orderRangeLabel(run) {
  if (!run.schedule_run) return '尚未生成排期'
  return `全局顺序 ${run.dispatch_order_start}-${run.dispatch_order_end}`
}

function durationLabel(seconds) {
  return `${Number(seconds || 0).toFixed(1)}s`
}

function runLastCompletion(run) {
  const times = (run.tasks || [])
    .map((task) => (task.scheduled_end ? new Date(task.scheduled_end).getTime() : null))
    .filter((value) => value !== null)
  return times.length ? new Date(Math.max(...times)).toISOString() : ''
}

function runWorkingSeconds(run) {
  return (run.tasks || []).reduce(
    (total, task) => total + Number(task.estimated_duration || 0),
    0,
  )
}

// 每个任务只暴露一个主按钮，其余（路线/取消）收进「更多」
function taskPrimary(task) {
  if (task.status === 'assigned') return { key: 'start', label: '开始' }
  if (task.status === 'in_progress') return { key: 'complete', label: '完成' }
  return null
}

function taskMenu(task) {
  const items = []
  if (task.route?.nodes?.length) items.push({ key: 'route', label: '查看路线' })
  if (['pending', 'assigned'].includes(task.status)) {
    items.push({ key: 'cancel', label: '取消任务', danger: true })
  }
  return items
}

function onTaskMore(task, key) {
  if (key === 'route') {
    expanded.value = expanded.value === task.id ? null : task.id
    return
  }
  runAction(task, key)
}

async function runAction(task, action) {
  busyId.value = `${task.id}-${action}`
  try {
    await api.taskAction(task.id, action)
    const messages = { start: '任务已开始执行', complete: '任务已完成，AGV 位置和电量已更新', cancel: '任务已取消' }
    emit('notify', { message: messages[action] })
    emit('refresh')
    if (linkedTaskId.value) await reloadLinkedTask()
  } catch (error) {
    emit('notify', { message: error.message, type: 'error' })
  } finally {
    busyId.value = null
  }
}
</script>

<template>
  <section v-if="isGroupView" class="panel">
    <div class="panel-head">
      <div><div class="panel-title">按工单进入运输任务</div></div>
      <span class="tag">{{ workOrderGroups.length }} 个工单分组</span>
    </div>
    <div class="panel-body">
      <div v-if="workOrderGroups.length" class="workorder-entry-grid">
        <RouterLink v-for="group in workOrderGroups" :key="group.id" :to="taskEntryLink(group)" class="workorder-entry">
          <div class="workorder-entry-head">
            <div>
              <div class="workorder-entry-no mono">{{ group.work_order_no }}</div>
              <div class="cell-sub">{{ group.planNumbers.length ? `计划 ${group.planNumbers.join(' / ')}` : '未关联生产计划' }}</div>
            </div>
            <span class="workorder-entry-arrow">→</span>
          </div>
          <div class="workorder-entry-stats">
            <div><span class="ink-model-name"><InkMark icon="scroll" tone="violet" />任务</span><strong>{{ group.tasks.length }}</strong></div>
            <div class="status-tile badge-scheduled"><span class="ink-model-name"><InkMark icon="calendar" tone="indigo" />已排程</span><strong>{{ group.scheduledCount }}</strong></div>
            <div class="status-tile badge-pending"><span class="ink-model-name"><InkMark icon="bell" tone="gold" />待调度</span><strong>{{ group.pendingCount }}</strong></div>
            <div class="status-tile badge-completed"><span class="ink-model-name"><InkMark icon="blade" tone="green" />已完成</span><strong>{{ group.completedCount }}</strong></div>
          </div>
          <div class="workorder-entry-foot">
            <div class="workorder-entry-status">
              <StatusBadge v-if="group.pendingCount" status="pending" :label="`${group.pendingCount} 待调度`" />
              <StatusBadge v-if="group.assignedCount + group.inProgressCount" status="in_progress" :label="`${group.assignedCount + group.inProgressCount} 执行中`" />
              <StatusBadge v-if="group.completedCount" status="completed" :label="`${group.completedCount} 已完成`" />
            </div>
            <span class="link-btn">{{ group.scheduleRunCount }} 个排期 · 查看任务顺序</span>
          </div>
        </RouterLink>
      </div>
      <InkEmptyState v-else image="dispatch" title="暂无运输任务" />
    </div>
  </section>

  <section v-else class="panel">
    <div class="panel-head">
      <div>
        <div class="panel-title">{{ linkedTaskId ? linkedTask?.task_no || '运输任务详情' : workOrderFilter ? `工单 ${currentTaskGroup?.work_order_no || workOrderFilter}` : '生产计划运输任务' }}</div>
      </div>
      <div class="toolbar-right">
        <RouterLink class="btn btn-sm" to="/tasks">← 返回运输任务总览</RouterLink>
        <RouterLink v-if="linkedTask?.route?.nodes?.length" class="btn btn-sm" :to="{ path: '/map', query: { task: linkedTask.id } }">看路线</RouterLink>
        <span v-if="planFilter" class="tag">计划 ID {{ planFilter }}</span>
        <span v-if="workOrderFilter" class="tag">工单 {{ currentTaskGroup?.work_order_no || workOrderFilter }}</span>
        <input v-if="!linkedTaskId" v-model="query" class="input filter-input" placeholder="搜索任务、货物或 AGV..." />
        <select v-if="!linkedTaskId" v-model="statusFilter" class="select" style="width: 130px">
          <option value="">全部状态</option><option value="pending">待调度</option><option value="assigned">已分配</option><option value="in_progress">执行中</option><option value="completed">已完成</option><option value="cancelled">已取消</option>
        </select>
      </div>
    </div>
    <div class="panel-body">
      <div v-if="currentTaskGroup" class="workorder-context-strip">
        <div><span class="ink-model-name"><InkMark icon="scroll" tone="violet" />工单任务总数</span><strong>{{ currentTaskGroup.tasks.length }}</strong></div>
        <div><span class="ink-model-name"><InkMark icon="book" tone="violet" />排期批次</span><strong>{{ currentTaskGroup.scheduleRunCount }}</strong></div>
        <div class="status-tile badge-scheduled"><span class="ink-model-name"><InkMark icon="calendar" tone="indigo" />已生成调度顺序</span><strong>{{ currentTaskGroup.scheduledCount }}</strong></div>
        <div class="status-tile badge-pending"><span class="ink-model-name"><InkMark icon="bell" tone="gold" />待调度</span><strong>{{ currentTaskGroup.pendingCount }}</strong></div>
        <div class="status-tile badge-in_progress"><span class="ink-model-name"><InkMark icon="cart" tone="indigo" />已分配/执行中</span><strong>{{ currentTaskGroup.assignedCount + currentTaskGroup.inProgressCount }}</strong></div>
        <div class="status-tile badge-completed"><span class="ink-model-name"><InkMark icon="blade" tone="green" />已完成</span><strong>{{ currentTaskGroup.completedCount }}</strong></div>
      </div>
      <div v-if="selectedPlanIds.length" class="section-toolbar mt-12">
        <span class="muted small">当前计划：{{ selectedPlanIds.join(' / ') }}</span>
        <RouterLink class="link-btn" :to="{ path: '/tasks', query: workOrderFilter ? { work_order: workOrderFilter } : {} }">清除计划筛选</RouterLink>
      </div>
      <div v-if="scheduleRunGroups.length" class="schedule-run-stack mt-16">
        <section v-for="(run, runIndex) in scheduleRunGroups" :key="run.key" class="schedule-run-panel">
          <div v-if="!linkedTaskId" class="schedule-run-head">
            <div>
              <div class="schedule-run-title">排期批次 {{ runIndex + 1 }}<span v-if="run.schedule_run" class="tag">调度运行 #{{ run.schedule_run }}</span></div>
              <div class="cell-sub">{{ run.schedule_run ? `${run.algorithm} · ${formatDateTime(run.created_at)} · ${orderRangeLabel(run)}` : '这些任务尚未生成排期' }}</div>
            </div>
            <div v-if="run.schedule_run" class="schedule-run-metrics">
              <span>任务 <strong>{{ run.task_count }}</strong></span>
              <span>AGV <strong>{{ run.agv_count }}</strong></span>
              <span>最后完成 <strong>{{ formatDateTime(runLastCompletion(run)) }}</strong></span>
              <span>作业耗时 <strong>{{ durationLabel(runWorkingSeconds(run)) }}</strong></span>
              <span>准点 <strong>{{ run.on_time_rate ?? '--' }}%</strong></span>
            </div>
          </div>
          <div class="table-wrap schedule-run-table">
            <table>
              <thead><tr><th>调度顺序</th><th>任务</th><th>路线</th><th>时间约束</th><th>货物</th><th>AGV / 车内顺序</th><th>里程/耗时</th><th>状态</th><th>操作</th></tr></thead>
              <tbody>
                <template v-for="task in run.tasks" :key="task.id">
                  <tr class="status-row" :class="`badge-${task.status}`">
                    <td><span v-if="task.dispatch_order" class="dispatch-order-badge">#{{ task.dispatch_order }}</span><span v-else class="tag">待排程</span></td>
                    <td><div class="cell-main mono">{{ task.task_no }}<span v-if="task.biz_type && task.biz_type !== 'transport'" class="tag biz-tag" :class="task.biz_type">{{ task.biz_type_display }}</span></div><div class="cell-sub">{{ task.operation_step_name ? `工序 ${task.operation_step_name} · ` : '' }}<RouterLink v-if="task.work_order" class="link-btn" :to="{ path: '/work-orders', query: { work_order: task.work_order } }">工单 {{ task.work_order_no }}</RouterLink><span v-else>{{ task.production_plan_no ? `计划 ${task.production_plan_no}` : formatDateTime(task.created_at) }}</span></div></td>
                    <td><span class="strong">{{ task.pickup_node_detail?.code }}</span> → <span class="strong">{{ task.dropoff_node_detail?.code }}</span></td>
                    <td><div class="cell-sub">释放 {{ formatDateTime(task.release_at) }}</div><div class="cell-sub">交期 {{ formatDateTime(task.due_at) }}</div><span v-if="deadlineState(task)" class="badge" :class="deadlineState(task) === '逾期' ? 'badge-failed' : 'badge-completed'">{{ deadlineState(task) }}</span></td>
                    <td>{{ task.cargo_name }}<div class="cell-sub">{{ task.cargo_weight }} kg · P{{ task.priority }}</div></td>
                    <td>{{ task.assigned_agv_detail?.code || '--' }}<div class="cell-sub">{{ task.sequence_number ? `车内第 ${task.sequence_number} 项` : '未分配' }}</div></td>
                    <td>{{ task.total_distance || 0 }} m<div class="cell-sub">{{ task.estimated_duration || 0 }} s</div></td>
                    <td><StatusBadge :status="task.status" /></td>
                    <td>
                      <div class="action-bar">
                        <button
                          v-if="taskPrimary(task)"
                          class="btn btn-sm"
                          :class="task.status === 'in_progress' ? 'btn-success' : 'btn-primary'"
                          :disabled="Boolean(busyId)"
                          @click="runAction(task, taskPrimary(task).key)"
                        >{{ busyId === `${task.id}-${taskPrimary(task).key}` ? '处理中...' : taskPrimary(task).label }}</button>
                        <ActionMenu
                          v-if="taskMenu(task).length"
                          :items="taskMenu(task)"
                          @select="onTaskMore(task, $event)"
                        />
                        <span v-if="!taskPrimary(task) && !taskMenu(task).length" class="muted small">--</span>
                      </div>
                    </td>
                  </tr>
                  <tr v-if="linkedTaskId || expanded === task.id">
                    <td colspan="9">
                      <div class="route-detail">
                        <div><span class="muted">规划路线：</span><span class="mono">{{ routeText(task) || '暂无路线' }}</span></div>
                        <div class="mt-12"><span class="muted">约束窗口：</span>释放 {{ formatDateTime(task.release_at) }} · 交期 {{ formatDateTime(task.due_at) }} · 预测订单 {{ task.forecast_order_count ?? '--' }}</div>
                        <div class="mt-12"><span class="muted">预计时间：</span>{{ task.scheduled_start ? new Date(task.scheduled_start).toLocaleString('zh-CN', { hour12: false }) : '--' }} - {{ task.scheduled_end ? new Date(task.scheduled_end).toLocaleString('zh-CN', { hour12: false }) : '--' }}</div>
                        <div v-if="task.route?.waits?.length" class="notice warning mt-12"><span>!</span><div>检测到 {{ task.route.waits.length }} 次节点避碰等待，已自动加入时间窗约束。</div></div>
                      </div>
                    </td>
                  </tr>
                </template>
              </tbody>
            </table>
          </div>
        </section>
      </div>
      <InkEmptyState v-else class="mt-16" image="dispatch" :title="linkedTaskId ? taskLoading ? '正在读取任务…' : taskError || '未找到运输任务' : '该筛选条件下没有运输任务'" />
    </div>
  </section>
</template>

<style scoped>
.workorder-entry-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px; }
.workorder-entry { display: grid; gap: 18px; padding: 20px; border: 1px solid var(--line); border-radius: 13px; background: var(--fill-1); color: inherit; text-decoration: none; transition: border-color 160ms ease, background 160ms ease, transform 160ms ease; }
.workorder-entry:hover { border-color: var(--accent-line); background: var(--fill-2); transform: translateY(-1px); }
.workorder-entry-head { display: flex; justify-content: space-between; gap: 12px; align-items: flex-start; }
.workorder-entry-no { color: var(--text); font-size: 14px; font-weight: 800; }
.workorder-entry-arrow { color: var(--cyan); font-size: 21px; line-height: 1; }
.workorder-entry-stats { display: grid; grid-template-columns: repeat(4, 1fr); gap: 7px; }
.workorder-entry-stats > div { display: grid; min-width: 0; gap: 4px; padding: 8px; }
.workorder-entry-stats > div:not(.status-tile) { border-radius: 8px; background: var(--fill-2); }
.workorder-entry-stats span { font-size: 12px; }
.workorder-entry-stats strong { font-size: 16px; }
.workorder-entry-foot { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
.workorder-context-strip { display: grid; grid-template-columns: repeat(6, minmax(0, 1fr)); gap: 8px; padding: 11px; border: 1px solid var(--line); border-radius: 10px; background: var(--fill-1); }
.workorder-context-strip > div { display: grid; gap: 3px; padding: 6px 8px; }
.workorder-context-strip span { font-size: 12px; }
.workorder-entry-stats .ink-mark, .workorder-context-strip .ink-mark { width: 20px; height: 20px; font-size: 10px; }
.workorder-context-strip strong { font-size: 15px; }

.workorder-entry-stats .tone-blue { --metric-tone: var(--blue); }
.workorder-entry-stats .tone-amber { --metric-tone: var(--amber); }
.workorder-entry-stats .tone-green { --metric-tone: var(--green); }
.workorder-context-strip .tone-blue { --metric-tone: var(--blue); }
.workorder-context-strip .tone-amber { --metric-tone: var(--amber); }
.workorder-context-strip .tone-purple { --metric-tone: var(--purple); }
.workorder-context-strip .tone-green { --metric-tone: var(--green); }
.dispatch-order-badge { display: inline-grid; place-items: center; min-width: 34px; padding: 4px 7px; border-radius: 8px; background: var(--tint-green); color: var(--ok-fg); font-size: 12px; font-weight: 800; }
.schedule-run-stack { display: grid; gap: 14px; }
.schedule-run-panel { overflow: hidden; border: 1px solid var(--line); border-radius: 12px; background: var(--fill-1); }
.schedule-run-head { display: flex; align-items: center; justify-content: space-between; gap: 18px; padding: 12px 14px; border-bottom: 1px solid var(--line); background: var(--fill-1); }
.schedule-run-title { display: flex; align-items: center; gap: 8px; color: var(--text); font-size: 14px; font-weight: 780; }
.schedule-run-metrics { display: flex; align-items: center; gap: 14px; color: var(--muted); font-size: 12px; flex-wrap: wrap; }
.schedule-run-metrics span { display: flex; align-items: baseline; gap: 4px; }
.schedule-run-metrics strong { color: var(--text); font-size: 13px; }
.schedule-run-table { border: 0; }
@media (max-width: 980px) { .workorder-entry-grid { grid-template-columns: 1fr; } .workorder-context-strip { grid-template-columns: repeat(3, 1fr); } .schedule-run-head { align-items: flex-start; flex-direction: column; } }
</style>
