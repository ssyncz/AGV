<script setup>
import { computed, reactive, ref, watch } from 'vue'
import { api } from '../api'
import { nodeLabel } from '../nodeLabels'
import ScheduleGantt from '../components/ScheduleGantt.vue'
import InkPageSummary from '../components/InkPageSummary.vue'
import InkEmptyState from '../components/InkEmptyState.vue'
import StatusBadge from '../components/StatusBadge.vue'
import { useRoute, useRouter } from 'vue-router'

const props = defineProps({
  tasks: { type: Array, default: () => [] },
  agvs: { type: Array, default: () => [] },
  nodes: { type: Array, default: () => [] },
  online: Boolean,
})
const emit = defineEmits(['refresh', 'notify'])
const route = useRoute()
const router = useRouter()

const scope = computed(() => String(route.query.scope || 'all') === 'tool' ? 'tool' : 'all')
const isToolTask = (task) => ['tool_change', 'tool_return'].includes(task.biz_type)
const pendingTasks = computed(() => props.tasks.filter((item) => item.status === 'pending'))
const scopedPendingTasks = computed(() => pendingTasks.value.filter((item) => scope.value !== 'tool' || isToolTask(item)))
function setScope(next) {
  router.replace({ path: '/dispatch', query: { ...route.query, scope: next === 'tool' ? 'tool' : undefined } })
}

const workflowNext = computed(() => result.value
  ? {
      to: { path: '/tasks', query: scope.value === 'tool' ? { scope: 'tool' } : {} },
      label: '查看运输任务',
      hint: '调度方案已生成，下一步进入运输任务执行，开始或完成任务并同步 AGV 状态。',
    }
  : {
      to: '/twin',
      label: '三维地图',
      hint: '调度结果会同步到三维地图；可查看车辆、路线与时间窗。',
    })
const idleAgvs = computed(() => props.agvs.filter((item) => item.status === 'idle'))
const pickupNodes = computed(() => props.nodes.filter((item) => ['pickup', 'intersection'].includes(item.node_type)))
const dropoffNodes = computed(() => props.nodes.filter((item) => ['dropoff', 'intersection'].includes(item.node_type)))
const singleSelection = ref([])
const batchSelection = ref([])
const singleAgvId = ref('')
const agvWeight = ref(30)
const strictDeadlines = ref(false)
const newTask = reactive({
  pickup_node: '', dropoff_node: '', cargo_name: '刀具', cargo_weight: 30,
  priority: 2, release_at: '', due_at: '',
})
// 交互瘦身：单台/多台合并为一个面板，用分段切换；新建任务默认折叠
const mode = ref('single')
const showCreate = ref(false)

const selection = computed(() => (mode.value === 'single' ? singleSelection.value : batchSelection.value))
const dispatchSummary = computed(() => [
  { label: scope.value === 'tool' ? '刀具待调度' : '待调度任务', value: props.online ? scopedPendingTasks.value.length : null, status: 'pending', icon: 'bell' },
  { label: '空闲 AGV', value: props.online ? idleAgvs.value.length : null, status: 'idle', icon: 'blade' },
  { label: '已选任务', value: selection.value.length, status: 'assigned', icon: 'insert' },
])
function isSelected(task) {
  return selection.value.includes(task.id)
}
function toggleTask(task) {
  const target = mode.value === 'single' ? singleSelection.value : batchSelection.value
  const index = target.indexOf(task.id)
  if (index >= 0) target.splice(index, 1)
  else target.push(task.id)
}
const dispatchDisabled = computed(() => {
  if (mode.value === 'single') return busy.single || !singleSelection.value.length
  return busy.batch || !scopedPendingTasks.value.length || !idleAgvs.value.length
})

const busy = reactive({ single: false, batch: false, create: false })
const result = ref(null)
const resultMode = ref('')
watch(scopedPendingTasks, (items) => {
  const ids = new Set(items.map((item) => item.id))
  singleSelection.value = singleSelection.value.filter((id) => ids.has(id))
  batchSelection.value = batchSelection.value.filter((id) => ids.has(id))
}, { immediate: true })

function notify(message, type = 'success') {
  emit('notify', { message, type })
}

async function runSingle() {
  if (!singleSelection.value.length) return notify('请至少选择一个任务', 'error')
  busy.single = true
  try {
    const data = await api.singleDispatch({
      task_ids: singleSelection.value,
      agv_id: singleAgvId.value ? Number(singleAgvId.value) : null,
      strict_deadlines: strictDeadlines.value,
    })
    result.value = data
    resultMode.value = 'single'
    notify(data.message)
    emit('refresh')
  } catch (error) {
    notify(error.message, 'error')
  } finally {
    busy.single = false
  }
}

async function runBatch() {
  if (!batchSelection.value.length && !scopedPendingTasks.value.length) return
  busy.batch = true
  try {
    const data = await api.batchDispatch({
      task_ids: batchSelection.value.length ? batchSelection.value : null,
      weights: { agv_weight: Number(agvWeight.value) },
      strict_deadlines: strictDeadlines.value,
    })
    result.value = data
    resultMode.value = 'batch'
    notify(data.message)
    emit('refresh')
  } catch (error) {
    notify(error.message, 'error')
  } finally {
    busy.batch = false
  }
}

async function createTask() {
  if (!newTask.pickup_node || !newTask.dropoff_node || !newTask.cargo_name) {
    return notify('请完整填写任务信息', 'error')
  }
  if (newTask.pickup_node === newTask.dropoff_node) return notify('取货点和放货点不能相同', 'error')
  if (newTask.release_at && newTask.due_at && new Date(newTask.release_at) >= new Date(newTask.due_at)) {
    return notify('要求完成时间必须晚于最早释放时间', 'error')
  }
  busy.create = true
  try {
    await api.createTask({
      ...newTask,
      release_at: newTask.release_at ? new Date(newTask.release_at).toISOString() : null,
      due_at: newTask.due_at ? new Date(newTask.due_at).toISOString() : null,
      cargo_weight: Number(newTask.cargo_weight),
      priority: Number(newTask.priority),
      pickup_node: Number(newTask.pickup_node),
      dropoff_node: Number(newTask.dropoff_node),
    })
    notify('刀具运输任务创建成功')
    Object.assign(newTask, {
      pickup_node: '', dropoff_node: '', cargo_name: '刀具', cargo_weight: 30,
      priority: 2, release_at: '', due_at: '',
    })
    emit('refresh')
  } catch (error) {
    notify(error.message, 'error')
  } finally {
    busy.create = false
  }
}
</script>

<template>
  <div class="grid dispatch-grid">
<InkPageSummary title="调度概况" icon="dart" image="/ink-dispatch.webp" :metrics="dispatchSummary" class="dispatch-summary" />
    <section class="panel">
      <div class="panel-head">
        <div>
          <div class="panel-title">{{ mode === 'single' ? '单台 AGV 任务顺序优化' : '多台 AGV 联合调度' }}</div>
        </div>
        <div class="toolbar-right">
          <div class="segmented">
            <button type="button" :class="{ active: scope === 'all' }" @click="setScope('all')">全部任务</button>
            <button type="button" :class="{ active: scope === 'tool' }" @click="setScope('tool')">刀具物流</button>
          </div>
          <div class="segmented">
            <button type="button" :class="{ active: mode === 'single' }" @click="mode = 'single'">单台顺序</button>
            <button type="button" :class="{ active: mode === 'multi' }" @click="mode = 'multi'">多台联合</button>
          </div>
          <RouterLink class="btn btn-primary btn-sm" :to="{ name: 'twin' }">查看三维调度地图</RouterLink>
        </div>
      </div>
      <div class="panel-body">
        <div class="task-select-list compact-list">
          <label
            v-for="task in scopedPendingTasks"
            :key="task.id"
            class="task-select-row"
            :class="{ selected: isSelected(task) }"
            @click.prevent="toggleTask(task)"
          >
            <input type="checkbox" :checked="isSelected(task)" tabindex="-1" />
            <span class="select-main">
              <span class="mono strong">{{ task.task_no }}</span>
              <span v-if="task.biz_type && task.biz_type !== 'transport'" class="tag biz-tag" :class="task.biz_type">{{ task.biz_type_display }}</span>
              <span class="cell-sub">{{ task.cargo_name }} · {{ task.cargo_weight }}kg</span>
              <span v-if="task.due_at" class="cell-sub">交期 {{ new Date(task.due_at).toLocaleString('zh-CN', { hour12: false }) }}</span>
            </span>
            <span class="tag">{{ task.pickup_node_detail?.code }} → {{ task.dropoff_node_detail?.code }}</span>
            <StatusBadge :status="task.status" :label="task.status_display" />
            <span class="priority-chip" :class="`priority-${task.priority}`">P{{ task.priority }}</span>
          </label>
          <InkEmptyState v-if="!scopedPendingTasks.length" image="dispatch" :title="online ? '暂无待调度任务' : '暂无法读取调度任务'" />
        </div>

        <div v-if="mode === 'single'" class="field mt-16">
          <label>执行车辆</label>
          <select v-model="singleAgvId" class="select">
            <option value="">自动选车</option>
            <option v-for="agv in idleAgvs" :key="agv.id" :value="agv.id">{{ agv.code }} · 电量 {{ agv.battery_percent }}% · 载重 {{ agv.payload_capacity }}kg</option>
          </select>
        </div>
        <div v-else class="form-grid mt-16">
          <div class="field"><label>AGV 数量权重</label><input v-model.number="agvWeight" type="number" min="0" max="200" class="input" /></div>
          <div class="field"><label>交期约束</label><label class="check-inline"><input v-model="strictDeadlines" type="checkbox" /> 硬交期：不接受拖期</label></div>
        </div>

        <div class="toolbar-row mt-16">
          <span class="muted small">
            已选 {{ selection.length }} 项<span v-if="mode === 'multi'"> · 提高权重可减少用车</span>
          </span>
          <button
            class="btn btn-primary"
            :disabled="dispatchDisabled"
            @click="mode === 'single' ? runSingle() : runBatch()"
          >
            {{ mode === 'single'
              ? (busy.single ? '优化中…' : '优化任务顺序')
              : (busy.batch ? '优化中…' : '运行联合调度') }}
          </button>
        </div>
      </div>
    </section>

    <section class="panel">
      <button type="button" class="disclosure-head" @click="showCreate = !showCreate">
        <span><strong>新建刀具运输任务</strong></span>
        <span class="caret">{{ showCreate ? '收起' : '展开' }}</span>
      </button>
      <div v-if="showCreate" class="disclosure-body">
        <div class="form-grid">
          <div class="field full"><label>刀具名称</label><input v-model="newTask.cargo_name" class="input" placeholder="例如：硬质合金立铣刀" /></div>
          <div class="field"><label>取货点</label><select v-model="newTask.pickup_node" class="select"><option value="">请选择</option><option v-for="node in pickupNodes" :key="node.id" :value="node.id">{{ nodeLabel(node) }}</option></select></div>
          <div class="field"><label>放货点</label><select v-model="newTask.dropoff_node" class="select"><option value="">请选择</option><option v-for="node in dropoffNodes" :key="node.id" :value="node.id">{{ nodeLabel(node) }}</option></select></div>
          <div class="field"><label>重量 (kg)</label><input v-model.number="newTask.cargo_weight" type="number" min="0.1" step="0.1" class="input" /></div>
          <div class="field"><label>优先级</label><select v-model.number="newTask.priority" class="select"><option :value="1">低</option><option :value="2">普通</option><option :value="3">高</option><option :value="4">紧急</option></select></div>
          <div class="field"><label>最早释放时间（可选）</label><input v-model="newTask.release_at" type="datetime-local" class="input" /></div>
          <div class="field"><label>要求完成时间（可选）</label><input v-model="newTask.due_at" type="datetime-local" class="input" /></div>
        </div>
        <button class="btn btn-block mt-16" :disabled="busy.create" @click="createTask">{{ busy.create ? '创建中...' : '创建运输任务' }}</button>
      </div>
    </section>
  </div>

  <ScheduleGantt :result="result" />
  <section v-if="result" class="panel dispatch-next-panel">
    <div>
      <strong>调度方案已生成</strong>
      <span>下一步进入运输任务执行：按调度顺序开始 / 完成任务，随后在三维地图中查看运行过程。</span>
    </div>
    <div class="action-bar">
      <RouterLink class="btn btn-sm btn-primary" :to="{ path: '/tasks', query: scope === 'tool' ? { scope: 'tool' } : {} }">查看运输任务</RouterLink>
      <RouterLink class="btn btn-sm" to="/twin">打开三维地图</RouterLink>
    </div>
  </section>
</template>
<style scoped>
/* 调度页只保留一个主面板：单台/多台用分段切换，任务列表整行铺满 */
.dispatch-grid.grid { grid-template-columns: minmax(0, 1fr); }
.dispatch-summary { margin-bottom: 0; }
.dispatch-grid.grid > .panel,
.dispatch-grid.grid > .panel:last-child { grid-column: 1 / -1; }
.dispatch-grid .task-select-list { max-height: 470px; }
.dispatch-grid .panel-body { padding: 18px; }
.dispatch-next-panel { display: flex; align-items: center; justify-content: space-between; gap: 14px; margin-top: 14px; padding: 14px 16px; }
.dispatch-next-panel > div:first-child { display: grid; gap: 4px; }
.dispatch-next-panel strong { color: var(--text); font-size: 13px; }
.dispatch-next-panel span { color: var(--muted); font-size: 11.5px; line-height: 1.55; }
@media (max-width: 760px) { .dispatch-next-panel { align-items: flex-start; flex-direction: column; } }
@media (max-width: 760px) {
  .task-select-row { grid-template-columns: 22px minmax(0, 1fr) auto; }
  .task-select-row .tag,
  .task-select-row .badge { grid-column: 2; justify-self: start; }
  .task-select-row .priority-chip { grid-column: 3; grid-row: 1; }
}
</style>
