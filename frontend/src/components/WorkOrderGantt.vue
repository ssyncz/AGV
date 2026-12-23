<script setup>
import { computed, ref } from 'vue'

const props = defineProps({
  tasks: { type: Array, default: () => [] },
  workOrderNo: { type: String, default: '' },
})

const STATUS_LABELS = {
  pending: '待调度',
  assigned: '已分配',
  in_progress: '执行中',
  completed: '已完成',
  cancelled: '已取消',
  failed: '失败',
}

const activeTask = ref(null)

function timeValue(value) {
  if (!value) return null
  const ms = new Date(value).getTime()
  return Number.isFinite(ms) ? ms : null
}

function taskKey(task) {
  return String(task.id ?? task.task_no ?? '')
}

const scheduledTasks = computed(() => props.tasks
  .map((task) => {
    const start = timeValue(task.scheduled_start)
    if (start === null) return null
    let end = timeValue(task.scheduled_end)
    if (end === null) {
      const estimate = Math.max(1, Number(task.estimated_duration || 0))
      end = start + estimate * 1000
    }
    if (end <= start) end = start + 60000
    const due = timeValue(task.due_at)
    const completed = timeValue(task.completed_at)
    const compareEnd = task.status === 'completed' && completed !== null ? completed : end
    return {
      ...task,
      _startMs: start,
      _endMs: end,
      _durationMs: end - start,
      _overdue: due !== null && compareEnd > due,
    }
  })
  .filter(Boolean)
  .sort((left, right) => left._startMs - right._startMs || Number(left.dispatch_order || 0) - Number(right.dispatch_order || 0)))

const scheduledKeySet = computed(() => new Set(scheduledTasks.value.map(taskKey)))
const unscheduledTasks = computed(() => props.tasks
  .filter((task) => !scheduledKeySet.value.has(taskKey(task)))
  .sort((left, right) => {
    const leftDue = timeValue(left.due_at) ?? Number.MAX_SAFE_INTEGER
    const rightDue = timeValue(right.due_at) ?? Number.MAX_SAFE_INTEGER
    return leftDue - rightDue || String(left.task_no || '').localeCompare(String(right.task_no || ''), 'zh-CN')
  }))

const rawWindow = computed(() => {
  if (!scheduledTasks.value.length) return null
  const starts = scheduledTasks.value.map((task) => task._startMs)
  const ends = scheduledTasks.value.map((task) => task._endMs)
  const min = Math.min(...starts)
  const max = Math.max(...ends)
  return { min, max, duration: Math.max(max - min, 60000) }
})

const timeRange = computed(() => {
  const raw = rawWindow.value || { min: Date.now(), max: Date.now() + 60000, duration: 60000 }
  const padding = Math.max(raw.duration * 0.06, 30000)
  const min = raw.min - padding
  const max = raw.max + padding
  const duration = Math.max(max - min, 60000)
  const ticks = Array.from({ length: 9 }, (_, index) => {
    const ratio = index / 8
    return {
      left: ratio * 100,
      label: formatAxisTime(min + duration * ratio, raw.duration >= 36 * 3600 * 1000),
    }
  })
  return {
    min,
    max,
    duration,
    rawStart: raw.min,
    rawEnd: raw.max,
    windowStartLabel: formatDateTime(raw.min),
    windowEndLabel: formatDateTime(raw.max),
    spanLabel: formatDuration(raw.duration / 1000),
    ticks,
  }
})

const dayDividers = computed(() => {
  if (!rawWindow.value) return []
  const lines = []
  const cursor = new Date(timeRange.value.min)
  cursor.setHours(24, 0, 0, 0)
  while (cursor.getTime() < timeRange.value.max) {
    const ratio = (cursor.getTime() - timeRange.value.min) / timeRange.value.duration
    if (ratio > 0.015 && ratio < 0.985) lines.push({ left: ratio * 100, key: cursor.getTime() })
    cursor.setDate(cursor.getDate() + 1)
  }
  return lines
})

const nowMarker = computed(() => {
  if (!rawWindow.value) return null
  const now = Date.now()
  if (now < timeRange.value.min || now > timeRange.value.max) return null
  return { left: ((now - timeRange.value.min) / timeRange.value.duration) * 100 }
})

const groups = computed(() => {
  const map = new Map()
  for (const task of scheduledTasks.value) {
    const agv = task.assigned_agv_detail
    const key = agv?.id ? `agv-${agv.id}` : agv?.code ? `agv-${agv.code}` : 'unassigned'
    if (!map.has(key)) {
      map.set(key, {
        key,
        code: agv?.code || '未分配',
        name: agv?.name || agv?.model_name || '等待调度分配',
        tasks: [],
      })
    }
    map.get(key).tasks.push(task)
  }

  return [...map.values()]
    .map((group) => {
      const laneEnds = []
      const bars = group.tasks.map((task, index) => {
        const leftPct = ((task._startMs - timeRange.value.min) / timeRange.value.duration) * 100
        const widthPct = (task._durationMs / timeRange.value.duration) * 100
        let lane = 0
        while (laneEnds[lane] !== undefined && laneEnds[lane] > leftPct + 0.08) lane += 1
        laneEnds[lane] = leftPct + Math.max(widthPct, 6)
        return {
          task,
          index,
          lane,
          leftPct: Math.max(0, Math.min(100, leftPct)),
          widthPct: Math.max(0.2, widthPct),
          order: task.dispatch_order || index + 1,
        }
      })
      const firstStart = Math.min(...group.tasks.map((task) => task._startMs))
      const lastEnd = Math.max(...group.tasks.map((task) => task._endMs))
      const lanes = Math.max(1, laneEnds.length)
      return {
        ...group,
        bars,
        firstStart,
        lastEnd,
        lanes,
        trackHeight: lanes * 36 + 18,
        duration: (lastEnd - firstStart) / 1000,
      }
    })
    .sort((left, right) => {
      if (left.key === 'unassigned') return 1
      if (right.key === 'unassigned') return -1
      return left.code.localeCompare(right.code, 'zh-CN')
    })
})

const summary = computed(() => ({
  scheduled: scheduledTasks.value.length,
  unscheduled: unscheduledTasks.value.length,
  agvs: new Set(scheduledTasks.value.map((task) => task.assigned_agv_detail?.code).filter(Boolean)).size,
  overdue: scheduledTasks.value.filter((task) => task._overdue).length,
}))

function formatDateTime(value) {
  const ms = timeValue(value)
  if (ms === null) return '--'
  return new Date(ms).toLocaleString('zh-CN', {
    month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hour12: false,
  }).replace(/\//g, '/')
}

function formatAxisTime(value, includeDate) {
  const date = new Date(value)
  const hour = String(date.getHours()).padStart(2, '0')
  const minute = String(date.getMinutes()).padStart(2, '0')
  if (includeDate) {
    return `${String(date.getMonth() + 1).padStart(2, '0')}/${String(date.getDate()).padStart(2, '0')} ${hour}:${minute}`
  }
  return `${hour}:${minute}`
}

function formatDuration(secondsValue) {
  const seconds = Math.max(0, Number(secondsValue || 0))
  if (seconds < 60) return `${seconds.toFixed(seconds < 10 ? 1 : 0)} 秒`
  const days = Math.floor(seconds / 86400)
  const hours = Math.floor((seconds % 86400) / 3600)
  const minutes = Math.floor((seconds % 3600) / 60)
  if (days) return `${days} 天 ${hours} 小时`
  if (hours) return `${hours} 小时 ${minutes} 分`
  return `${minutes} 分 ${Math.round(seconds % 60)} 秒`
}

function statusLabel(task) {
  return task.status_display || STATUS_LABELS[task.status] || task.status || '未知'
}

function taskStatusClass(task) {
  return [`status-${task.status || 'pending'}`, { overdue: task._overdue }]
}

function barStyle(bar) {
  return {
    left: `${bar.leftPct}%`,
    width: `max(34px, ${bar.widthPct}%)`,
    top: `${9 + bar.lane * 36}px`,
  }
}

function barTitle(bar, group) {
  const task = bar.task
  const lines = [
    `${task.task_no} · ${task.cargo_name || '刀具'}`,
    `${group.code} · 调度顺序 #${bar.order}${task.sequence_number ? ` · 车内第 ${task.sequence_number} 项` : ''}`,
    `${formatDateTime(task._startMs)} → ${formatDateTime(task._endMs)} · ${formatDuration(task._durationMs / 1000)}`,
    `状态：${statusLabel(task)}${task._overdue ? ' · 已超交期' : ''}`,
  ]
  if (task.route?.processing_node_code) lines.push(`中间加工站点：${task.route.processing_node_code}`)
  return lines.join('\n')
}

function barAria(bar, group) {
  return `${group.code} 调度顺序 ${bar.order}，任务 ${bar.task.task_no}，${bar.task.cargo_name || '刀具'}，${formatDateTime(bar.task._startMs)} 至 ${formatDateTime(bar.task._endMs)}，${statusLabel(bar.task)}${bar.task._overdue ? '，已超交期' : ''}`
}

function activate(task) {
  activeTask.value = task
}

</script>

<template>
  <section class="work-order-gantt mt-16">
    <div class="panel-head">
      <div>
        <div class="panel-title">工单运输甘特图</div>
        <div class="gantt-subtitle">{{ workOrderNo || '当前工单' }} · 按 AGV 与时间查看运输排程</div>
      </div>
      <div class="gantt-stats">
        <div class="gantt-stat"><strong>{{ summary.scheduled }}</strong><span>已排程</span></div>
        <div class="gantt-stat"><strong>{{ summary.unscheduled }}</strong><span>待调度</span></div>
        <div class="gantt-stat"><strong>{{ summary.agvs }}</strong><span>使用 AGV</span></div>
        <div class="gantt-stat" :class="{ danger: summary.overdue > 0 }"><strong>{{ summary.overdue }}</strong><span>超期</span></div>
      </div>
    </div>

    <div class="panel-body">
      <template v-if="scheduledTasks.length">
        <div class="gantt-caption">
          <div class="gantt-window">
            <span>计划时间窗</span>
            <strong>{{ timeRange.windowStartLabel }} → {{ timeRange.windowEndLabel }}</strong>
            <small>排程跨度 {{ timeRange.spanLabel }}</small>
          </div>
          <div class="gantt-legend" aria-label="任务状态图例">
            <span><i class="legend-swatch assigned"></i>已分配</span>
            <span><i class="legend-swatch progress"></i>执行中</span>
            <span><i class="legend-swatch completed"></i>已完成</span>
            <span><i class="legend-swatch pending"></i>待调度</span>
            <span><i class="legend-swatch overdue"></i>超交期</span>
          </div>
        </div>

        <div class="gantt-scroll">
          <div class="gantt-board">
            <div class="gantt-axis">
              <div class="axis-label">AGV / 执行顺序</div>
              <div class="axis-scale">
                <span v-for="tick in timeRange.ticks" :key="tick.left" :style="{ left: `${tick.left}%` }">{{ tick.label }}</span>
              </div>
              <div class="axis-label axis-end">最后完成</div>
            </div>

            <div v-for="group in groups" :key="group.key" class="gantt-row">
              <div class="agv-label">
                <strong>{{ group.code }}</strong>
                <span>{{ group.name }}</span>
                <small>{{ group.bars.length }} 项 · {{ formatDuration(group.duration) }}</small>
              </div>

              <div class="gantt-track" :style="{ height: `${group.trackHeight}px` }" :aria-label="`${group.code} 的任务时间轴`">
                <span v-for="tick in timeRange.ticks" :key="tick.left" class="grid-line" :style="{ left: `${tick.left}%` }"></span>
                <span v-for="line in dayDividers" :key="line.key" class="day-divider" :style="{ left: `${line.left}%` }"></span>
                <span v-if="nowMarker" class="now-line" :style="{ left: `${nowMarker.left}%` }"><em>当前</em></span>

                <button
                  v-for="bar in group.bars"
                  :key="taskKey(bar.task)"
                  type="button"
                  class="task-bar"
                  :class="[taskStatusClass(bar.task), { 'number-only': bar.widthPct < 7 }]"
                  :style="barStyle(bar)"
                  :title="barTitle(bar, group)"
                  :aria-label="barAria(bar, group)"
                  @mouseenter="activate(bar.task)"
                  @focus="activate(bar.task)"
                  @click="activate(bar.task)"
                >
                  <span class="bar-order">#{{ bar.order }}</span>
                  <span v-if="bar.widthPct >= 7" class="bar-name">{{ bar.task.cargo_name || '刀具' }}</span>
                  <span v-if="bar.task._overdue" class="overdue-dot" aria-hidden="true"></span>
                </button>
              </div>

              <div class="end-time">
                <span>最后完成</span>
                <strong>{{ formatDateTime(group.lastEnd) }}</strong>
              </div>
            </div>
          </div>
        </div>

        <div class="task-inspector" :class="{ empty: !activeTask }">
          <template v-if="activeTask">
            <div class="inspector-id">
              <span class="order-pill">#{{ activeTask.dispatch_order || '-' }}</span>
              <strong>{{ activeTask.task_no }}</strong>
              <span class="inspector-cargo">{{ activeTask.cargo_name || '刀具' }}</span>
            </div>
            <div class="inspector-facts">
              <span><small>AGV</small><strong>{{ activeTask.assigned_agv_detail?.code || '未分配' }}</strong></span>
              <span><small>计划时段</small><strong>{{ formatDateTime(activeTask._startMs) }} → {{ formatDateTime(activeTask._endMs) }}</strong></span>
              <span><small>用时</small><strong>{{ formatDuration(activeTask._durationMs / 1000) }}</strong></span>
              <span><small>状态</small><strong :class="{ 'fact-danger': activeTask._overdue }">{{ statusLabel(activeTask) }}{{ activeTask._overdue ? ' · 已超交期' : '' }}</strong></span>
              <span v-if="activeTask.route?.processing_node_code"><small>中间加工站点</small><strong>{{ activeTask.route.processing_node_code }}</strong></span>
            </div>
          </template>
          <span v-else>悬停或将焦点移到任务条上，可查看任务号、刀具、时段、状态和加工站点。</span>
        </div>
      </template>

      <div v-else class="gantt-empty">
        <strong>{{ tasks.length ? '该工单还没有已排程任务' : '当前工单暂无运输任务' }}</strong>
        <span>{{ tasks.length ? '执行 AGV 调度后，任务会按车辆与时间自动显示在甘特图中。' : '生成加工工单和运输任务后，可在这里查看排程。' }}</span>
      </div>

      <div v-if="unscheduledTasks.length" class="unscheduled-section">
        <div class="unscheduled-head">
          <div>
            <strong>尚未排程 · {{ unscheduledTasks.length }} 项</strong>
            <span>生成调度后会自动进入上方时间轴</span>
          </div>
        </div>
        <div class="unscheduled-list">
          <div
            v-for="task in unscheduledTasks"
            :key="taskKey(task)"
            class="unscheduled-chip"
            :title="`${task.task_no} · ${task.cargo_name || '刀具'} · 交期 ${formatDateTime(task.due_at)} · ${statusLabel(task)}`"
          >
            <span class="chip-dot" :class="`status-${task.status || 'pending'}`"></span>
            <strong>{{ task.task_no }}</strong>
            <span>{{ task.cargo_name || '刀具' }}</span>
            <small>交期 {{ formatDateTime(task.due_at) }}</small>
          </div>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.work-order-gantt {
  overflow: hidden;
  border: 1px solid var(--line);
  border-radius: 12px;
  background: var(--fill-1);
  box-shadow: var(--shadow-sm);
}
.work-order-gantt > .panel-head {
  align-items: center;
  gap: 18px;
  padding: 13px 16px;
  border-bottom: 1px solid var(--line);
  background:
    linear-gradient(105deg, color-mix(in srgb, var(--blue) 14%, transparent), transparent 46%),
    var(--fill-1);
}
.gantt-subtitle {
  margin-top: 3px;
  color: var(--muted);
  font-size: 13px;
  font-weight: 600;
}
.gantt-stats { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 8px; }
.gantt-stat {
  display: grid;
  min-width: 76px;
  place-items: center;
  gap: 2px;
  padding: 6px 10px 7px;
  border: 1px solid var(--line);
  border-radius: 9px;
  background: color-mix(in srgb, var(--fill-3) 76%, transparent);
}
.gantt-stat strong {
  color: var(--text);
  font-family: var(--font-num);
  font-size: 20px;
  line-height: 1;
  font-variant-numeric: tabular-nums;
}
.gantt-stat span { color: var(--muted); font-size: 11.5px; font-weight: 700; }
.gantt-stat.danger { border-color: color-mix(in srgb, var(--red) 52%, var(--line)); background: var(--tint-red); }
.gantt-stat.danger strong { color: var(--danger-fg); }

.gantt-caption {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 18px;
  margin-bottom: 12px;
}
.gantt-window { display: grid; gap: 2px; }
.gantt-window > span { color: var(--muted); font-size: 11.5px; font-weight: 700; }
.gantt-window strong {
  color: var(--text);
  font-family: var(--font-num);
  font-size: 16px;
  font-variant-numeric: tabular-nums;
}
.gantt-window small { color: var(--muted); font-size: 12px; }
.gantt-legend { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 8px 15px; color: var(--text-soft); font-size: 12px; font-weight: 650; }
.gantt-legend > span { display: inline-flex; align-items: center; gap: 6px; white-space: nowrap; }
.legend-swatch { width: 20px; height: 9px; border: 1px solid transparent; border-radius: 4px; }
.legend-swatch.assigned { background: color-mix(in srgb, var(--blue) 58%, var(--fill-3)); border-color: color-mix(in srgb, var(--blue) 74%, var(--line)); }
.legend-swatch.progress { background: color-mix(in srgb, var(--cyan) 60%, var(--fill-3)); border-color: var(--cyan); }
.legend-swatch.completed { background: color-mix(in srgb, var(--green) 58%, var(--fill-3)); border-color: var(--green); }
.legend-swatch.pending { background: repeating-linear-gradient(135deg, color-mix(in srgb, var(--amber) 46%, var(--fill-3)) 0 4px, color-mix(in srgb, var(--amber) 18%, var(--fill-3)) 4px 8px); border-color: var(--amber); }
.legend-swatch.overdue { background: transparent; border: 2px solid var(--red); }

.gantt-scroll { overflow-x: auto; padding: 1px 1px 5px; }
.gantt-board { display: grid; min-width: 880px; gap: 8px; }
.gantt-axis,
.gantt-row {
  display: grid;
  grid-template-columns: 132px minmax(0, 1fr) 118px;
  align-items: center;
  gap: 12px;
}
.axis-label { color: var(--muted); font-size: 11px; font-weight: 750; letter-spacing: .02em; }
.axis-label.axis-end { text-align: right; }
.axis-scale { position: relative; height: 26px; border-bottom: 1px solid var(--line-strong); }
.axis-scale span {
  position: absolute;
  bottom: 6px;
  transform: translateX(-50%);
  color: var(--muted);
  font-family: var(--font-num);
  font-size: 10.5px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.axis-scale span:first-child { transform: none; }
.axis-scale span:last-child { transform: translateX(-100%); }

.agv-label { display: grid; min-width: 0; gap: 2px; }
.agv-label strong { color: var(--text); font-family: var(--font-num); font-size: 15px; font-weight: 800; }
.agv-label span { overflow: hidden; color: var(--text-soft); font-size: 11.5px; text-overflow: ellipsis; white-space: nowrap; }
.agv-label small { color: var(--muted); font-size: 10.5px; white-space: nowrap; }

.gantt-track {
  position: relative;
  min-height: 54px;
  overflow: hidden;
  border: 1px solid var(--line);
  border-radius: 9px;
  background:
    linear-gradient(180deg, color-mix(in srgb, var(--fill-3) 50%, transparent), transparent 42%),
    var(--track-bg-deep);
}
.grid-line { position: absolute; inset: 0 auto 0; width: 1px; background: var(--line); opacity: .38; pointer-events: none; }
.grid-line:first-child, .grid-line:last-of-type { opacity: 0; }
.day-divider { position: absolute; inset: 0 auto 0; width: 1px; background: color-mix(in srgb, var(--line-strong) 74%, transparent); opacity: .75; pointer-events: none; }
.day-divider::after { content: ""; position: absolute; inset: 0 auto 0 -1px; width: 1px; background: var(--fill-1); }
.now-line { position: absolute; top: 0; bottom: 0; z-index: 4; width: 1px; background: var(--red); pointer-events: none; }
.now-line em {
  position: absolute;
  top: 2px;
  left: 3px;
  padding: 1px 5px;
  border-radius: 4px;
  color: var(--on-accent);
  background: var(--red);
  font-size: 9px;
  font-style: normal;
  font-weight: 800;
  line-height: 1.35;
  white-space: nowrap;
}

.task-bar {
  position: absolute;
  z-index: 2;
  display: flex;
  height: 28px;
  min-width: 34px;
  align-items: center;
  gap: 5px;
  overflow: hidden;
  padding: 0 7px;
  border: 1px solid color-mix(in srgb, var(--amber) 70%, var(--line));
  border-radius: 6px;
  color: var(--text);
  background: repeating-linear-gradient(
    135deg,
    color-mix(in srgb, var(--amber) 42%, var(--fill-3)) 0 7px,
    color-mix(in srgb, var(--amber) 20%, var(--fill-3)) 7px 14px
  );
  box-shadow: inset 0 1px 0 color-mix(in srgb, white 18%, transparent), 0 1px 3px var(--ink-shadow);
  font: inherit;
  text-align: left;
  cursor: pointer;
  transition: transform 120ms ease, box-shadow 120ms ease, filter 120ms ease;
}
.task-bar:hover,
.task-bar:focus-visible {
  z-index: 6;
  outline: none;
  transform: translateY(-1px);
  filter: brightness(1.06);
  box-shadow: 0 0 0 2px var(--focus-ring), 0 4px 10px var(--ink-shadow);
}
.task-bar.number-only { justify-content: center; padding-inline: 4px; }
.task-bar.status-assigned {
  border-color: color-mix(in srgb, var(--blue) 78%, var(--line));
  background: linear-gradient(135deg, color-mix(in srgb, var(--blue) 58%, var(--fill-3)), color-mix(in srgb, var(--blue) 40%, var(--fill-3)));
}
.task-bar.status-in_progress {
  border-color: var(--cyan);
  background: linear-gradient(135deg, color-mix(in srgb, var(--cyan) 64%, var(--fill-3)), color-mix(in srgb, var(--green) 46%, var(--fill-3)));
}
.task-bar.status-completed {
  border-color: color-mix(in srgb, var(--green) 82%, var(--line));
  background: linear-gradient(135deg, color-mix(in srgb, var(--green) 60%, var(--fill-3)), color-mix(in srgb, var(--green) 40%, var(--fill-3)));
}
.task-bar.status-cancelled {
  border-style: dashed;
  border-color: var(--line-strong);
  color: var(--muted);
  background: repeating-linear-gradient(135deg, var(--fill-2) 0 6px, var(--fill-1) 6px 12px);
  opacity: .76;
}
.task-bar.status-failed {
  border-color: var(--red);
  background: color-mix(in srgb, var(--red) 38%, var(--fill-3));
}
.task-bar.overdue {
  border-color: var(--red);
  box-shadow: inset 0 0 0 1px var(--red), 0 0 0 2px color-mix(in srgb, var(--red) 16%, transparent);
}
.bar-order {
  flex: 0 0 auto;
  color: inherit;
  font-family: var(--font-num);
  font-size: 12.5px;
  font-weight: 850;
  line-height: 1;
  white-space: nowrap;
}
.bar-name {
  min-width: 0;
  overflow: hidden;
  color: color-mix(in srgb, currentColor 82%, transparent);
  font-size: 11.5px;
  font-weight: 700;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.overdue-dot {
  flex: 0 0 auto;
  width: 7px;
  height: 7px;
  margin-left: auto;
  border-radius: 50%;
  background: var(--red);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--red) 22%, transparent);
}
.end-time { display: grid; gap: 2px; text-align: right; }
.end-time span { color: var(--muted); font-size: 10.5px; }
.end-time strong { color: var(--text-soft); font-family: var(--font-num); font-size: 11px; font-variant-numeric: tabular-nums; white-space: nowrap; }

.task-inspector {
  display: grid;
  gap: 8px;
  min-height: 62px;
  margin-top: 12px;
  padding: 10px 12px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: var(--fill-2);
}
.task-inspector.empty { align-items: center; color: var(--muted); font-size: 12px; font-weight: 600; }
.inspector-id { display: flex; min-width: 0; align-items: center; gap: 9px; }
.inspector-id strong { overflow: hidden; color: var(--text); font-family: var(--font-num); font-size: 14px; text-overflow: ellipsis; white-space: nowrap; }
.inspector-cargo { overflow: hidden; color: var(--text-soft); font-size: 12.5px; font-weight: 650; text-overflow: ellipsis; white-space: nowrap; }
.order-pill {
  flex: 0 0 auto;
  padding: 3px 8px;
  border-radius: 999px;
  color: var(--on-accent);
  background: var(--blue);
  font-family: var(--font-num);
  font-size: 12px;
  font-weight: 850;
}
.inspector-facts { display: flex; flex-wrap: wrap; gap: 8px 18px; }
.inspector-facts > span { display: grid; gap: 1px; }
.inspector-facts small { color: var(--muted); font-size: 10.5px; font-weight: 650; }
.inspector-facts strong { color: var(--text); font-family: var(--font-num); font-size: 12.5px; font-variant-numeric: tabular-nums; }
.inspector-facts strong.fact-danger { color: var(--danger-fg); }

.gantt-empty {
  display: grid;
  min-height: 112px;
  place-items: center;
  align-content: center;
  gap: 6px;
  border: 1px dashed var(--line-strong);
  border-radius: 10px;
  background: var(--fill-2);
  text-align: center;
}
.gantt-empty strong { color: var(--text); font-size: 15px; }
.gantt-empty span { color: var(--muted); font-size: 12.5px; }

.unscheduled-section { margin-top: 14px; padding-top: 13px; border-top: 1px solid var(--line); }
.unscheduled-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-bottom: 9px; }
.unscheduled-head > div { display: flex; align-items: baseline; flex-wrap: wrap; gap: 8px; }
.unscheduled-head strong { color: var(--text); font-size: 14px; }
.unscheduled-head span { color: var(--muted); font-size: 12px; }
.unscheduled-list { display: grid; grid-template-columns: repeat(auto-fill, minmax(255px, 1fr)); gap: 8px; max-height: 176px; overflow: auto; padding-right: 3px; }
.unscheduled-chip {
  display: grid;
  grid-template-columns: 9px minmax(0, 1fr) auto;
  align-items: center;
  gap: 8px;
  min-width: 0;
  padding: 8px 10px;
  border: 1px solid var(--line);
  border-radius: 8px;
  background: var(--fill-2);
}
.unscheduled-chip:hover { border-color: var(--accent-line); }
.chip-dot { width: 8px; height: 8px; border-radius: 50%; background: var(--amber); box-shadow: 0 0 0 2px color-mix(in srgb, var(--amber) 18%, transparent); }
.chip-dot.status-assigned { background: var(--blue); box-shadow: 0 0 0 2px color-mix(in srgb, var(--blue) 18%, transparent); }
.chip-dot.status-in_progress { background: var(--cyan); }
.chip-dot.status-completed { background: var(--green); }
.chip-dot.status-cancelled { background: var(--muted); }
.unscheduled-chip strong { overflow: hidden; color: var(--text); font-family: var(--font-num); font-size: 12px; text-overflow: ellipsis; white-space: nowrap; }
.unscheduled-chip > span:not(.chip-dot) { overflow: hidden; color: var(--text-soft); font-size: 12px; font-weight: 600; text-overflow: ellipsis; white-space: nowrap; }
.unscheduled-chip small { color: var(--muted); font-family: var(--font-num); font-size: 10.5px; white-space: nowrap; }

@media (max-width: 900px) {
  .work-order-gantt > .panel-head { align-items: flex-start; flex-direction: column; }
  .gantt-stats { justify-content: flex-start; }
  .gantt-caption { align-items: flex-start; flex-direction: column; gap: 9px; }
  .gantt-legend { justify-content: flex-start; }
}
@media (prefers-reduced-motion: reduce) {
  .task-bar { transition: none; }
  .task-bar:hover, .task-bar:focus-visible { transform: none; }
}
</style>
