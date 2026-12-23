<script setup>
import InkMetric from './InkMetric.vue'
import { computed } from 'vue'
import { RouterLink } from 'vue-router'

const props = defineProps({
  result: { type: Object, default: null },
})

const evaluation = computed(() => props.result?.evaluation || {})
const baseline = computed(() => props.result?.baseline || {})
const taskMap = computed(() => Object.fromEntries((evaluation.value.tasks || []).map((task) => [task.task_id, task])))
const groups = computed(() => (evaluation.value.agv_summary || [])
  .map((summary) => ({
    ...summary,
    tasks: (summary.task_ids || [])
      .map((taskId) => taskMap.value[taskId])
      .filter(Boolean)
      .sort((left, right) => Number(left.sequence_number || 0) - Number(right.sequence_number || 0)),
  }))
  .sort((left, right) => String(left.agv_code).localeCompare(String(right.agv_code), 'zh-CN')))
const planId = computed(() => props.result?.plan?.id || props.result?.run?.production_plan || null)

function timeValue(value) {
  const valueMs = new Date(value).getTime()
  return Number.isFinite(valueMs) ? valueMs : null
}

const timeRange = computed(() => {
  const starts = [
    ...groups.value.map((group) => timeValue(group.start_time)),
    ...(evaluation.value.tasks || []).map((task) => timeValue(task.start_time)),
  ].filter((value) => value !== null)
  const ends = [
    ...groups.value.map((group) => timeValue(group.end_time)),
    ...(evaluation.value.tasks || []).map((task) => timeValue(task.end_time)),
  ].filter((value) => value !== null)
  const min = starts.length ? Math.min(...starts) : Date.now()
  const max = ends.length ? Math.max(...ends) : min + 1000
  const duration = Math.max(max - min, 1000)
  return {
    min,
    max,
    duration,
    startLabel: formatDateTime(min),
    endLabel: formatDateTime(max),
    ticks: Array.from({ length: 9 }, (_, index) => {
      const ratio = index / 8
      return {
        left: ratio * 100,
        label: formatDateTime(min + duration * ratio),
      }
    }),
  }
})

function taskStyle(task) {
  const start = timeValue(task.start_time) ?? timeRange.value.min
  const end = timeValue(task.end_time) ?? start + Number(task.duration_seconds || 0) * 1000
  const left = Math.max(0, Math.min(99.4, ((start - timeRange.value.min) / timeRange.value.duration) * 100))
  const width = Math.max(0.6, Math.min(100 - left, ((end - start) / timeRange.value.duration) * 100))
  return { left: `${left}%`, width: `${width}%` }
}

function formatDateTime(value) {
  const date = value instanceof Date ? value : new Date(value)
  if (Number.isNaN(date.getTime())) return '--'
  return date.toLocaleString('zh-CN', {
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  })
}

function formatDuration(value) {
  const seconds = Math.max(0, Number(value || 0))
  if (seconds < 60) return `${seconds.toFixed(seconds < 10 ? 1 : 0)} 秒`
  const days = Math.floor(seconds / 86400)
  const hours = Math.floor((seconds % 86400) / 3600)
  const minutes = Math.floor((seconds % 3600) / 60)
  if (days) return `${days} 天 ${hours} 小时`
  if (hours) return `${hours} 小时 ${minutes} 分`
  return `${minutes} 分 ${Math.round(seconds % 60)} 秒`
}

function taskAria(group, task, index) {
  const result = task.is_late ? `拖期 ${formatDuration(task.tardiness_seconds)}` : '准点'
  return `${group.agv_code} 第 ${index + 1} 个任务 ${task.task_no}，${formatDateTime(task.start_time)} 至 ${formatDateTime(task.end_time)}，用时 ${formatDuration(task.duration_seconds)}，${result}`
}
</script>

<template>
  <section v-if="result" class="panel mt-16 optimization-result">
    <div class="panel-head">
      <div><div class="panel-title">调度甘特图与任务明细</div></div>
      <div class="toolbar-right">
        <span class="tag">{{ result.run.algorithm_display }}</span>
        <RouterLink class="btn btn-sm" to="/plans">生产计划</RouterLink>
        <RouterLink v-if="planId" class="btn btn-sm btn-primary" :to="{ path: '/tasks', query: { plan: planId } }">进入运输任务</RouterLink>
      </div>
    </div>
    <div class="panel-body">
      <div class="grid metric-grid">
        <InkMetric class="optimization-metric" label="任务数量" icon="book" tone="indigo"><strong>{{ result.run.task_count }}</strong></InkMetric>
        <InkMetric class="optimization-metric" label="使用 AGV" icon="cart" tone="jade"><strong>{{ result.run.agv_count }} 台</strong></InkMetric>
        <InkMetric class="optimization-metric" label="总完工耗时" icon="calendar" tone="indigo"><strong>{{ formatDuration(result.run.makespan_seconds) }}</strong></InkMetric>
        <InkMetric class="optimization-metric" label="总里程" icon="cart" tone="jade"><strong>{{ Number(result.run.total_distance || 0).toFixed(1) }} m</strong></InkMetric>
        <InkMetric class="optimization-metric" label="避碰等待" icon="bell" tone="gold"><strong>{{ formatDuration(result.run.total_wait_seconds) }}</strong></InkMetric>
        <InkMetric class="optimization-metric" label="准点率" icon="fan" tone="green"><strong>{{ result.run.on_time_rate }}%</strong></InkMetric>
        <InkMetric class="optimization-metric" label="拖期任务" icon="bell" tone="gold"><strong>{{ result.run.late_task_count }}</strong></InkMetric>
        <InkMetric class="optimization-metric" label="总拖期" icon="bell" tone="gold"><strong>{{ formatDuration(result.run.total_tardiness_seconds) }}</strong></InkMetric>
        <InkMetric class="optimization-metric highlight" label="综合目标改进" icon="blade" tone="jade"><strong>{{ result.run.improvement_percent }}%</strong></InkMetric>
      </div>

      <div class="comparison-strip">
        <div><span class="muted">基准总完工时间</span><strong>{{ formatDuration(baseline.makespan_seconds || result.run.baseline_makespan_seconds) }}</strong></div>
        <div><span class="muted">优化总完工时间</span><strong>{{ formatDuration(result.run.makespan_seconds) }}</strong></div>
        <div><span class="muted">基准目标值</span><strong>{{ baseline.objective || result.run.metrics?.baseline_objective || '--' }}</strong></div>
        <div><span class="muted">优化目标值</span><strong>{{ evaluation.objective ?? '--' }}</strong></div>
        <div><span class="muted">搜索迭代</span><strong>{{ result.run.iteration_count }} 次</strong></div>
      </div>

      <div class="gantt-shell mt-16">
        <div class="gantt-caption">
          <div>
            <strong>车辆排程</strong>
          </div>
          <div class="gantt-window">
            <span>计划时间窗</span>
            <strong>{{ timeRange.startLabel }} → {{ timeRange.endLabel }}</strong>
            <small>共 {{ formatDuration(timeRange.duration / 1000) }}</small>
          </div>
        </div>

        <div class="gantt-legend">
          <span><i class="legend-swatch normal"></i>正常任务</span>
          <span><i class="legend-swatch late"></i>拖期任务</span>
          <span><i class="legend-swatch gap"></i>等待 / 转场</span>
        </div>

        <div class="gantt-chart">
          <div class="gantt-axis">
            <div class="gantt-axis-label">AGV / 执行顺序</div>
            <div class="gantt-axis-scale">
              <span
                v-for="tick in timeRange.ticks"
                :key="tick.left"
                :style="{ left: `${tick.left}%` }"
              >{{ tick.label }}</span>
            </div>
            <div class="gantt-axis-label end">最后完成</div>
          </div>

          <div v-for="group in groups" :key="group.agv_id" class="gantt-row">
            <div class="gantt-label">
              <strong>{{ group.agv_code }}</strong>
              <span>{{ group.tasks.length }} 个任务</span>
              <small>{{ formatDuration((timeValue(group.end_time) - timeValue(group.start_time)) / 1000) }} · {{ Number(group.distance || 0).toFixed(1) }} m</small>
            </div>
            <div class="gantt-track" :aria-label="`${group.agv_code} 的任务执行时间轴`">
              <span v-for="tick in timeRange.ticks" :key="tick.left" class="gantt-grid-line" :style="{ left: `${tick.left}%` }"></span>
              <div
                v-for="(task, index) in group.tasks"
                :key="task.task_id"
                class="gantt-bar"
                :class="{ late: task.is_late }"
                :style="taskStyle(task)"
                tabindex="0"
                :aria-label="taskAria(group, task, index)"
                :title="`${task.task_no} · ${formatDateTime(task.start_time)} → ${formatDateTime(task.end_time)} · 用时 ${formatDuration(task.duration_seconds)} · ${task.is_late ? `拖期 ${formatDuration(task.tardiness_seconds)}` : '准点'}`"
              >
                <span class="gantt-bar-index">#{{ index + 1 }}</span>
              </div>
            </div>
            <div class="gantt-end">
              <span>最后完成</span>
              <strong>{{ formatDateTime(group.end_time) }}</strong>
            </div>
          </div>
        </div>

        <div class="gantt-details">
          <div class="gantt-details-head">
            <strong>任务明细</strong>
            <span>表中的 #序号 与上方任务条一一对应</span>
          </div>
          <div class="table-wrap">
            <table class="gantt-task-table">
              <thead>
                <tr>
                  <th>AGV</th>
                  <th>顺序</th>
                  <th>任务号</th>
                  <th>开始</th>
                  <th>结束</th>
                  <th>用时</th>
                  <th>里程</th>
                  <th>避碰等待</th>
                  <th>交期</th>
                  <th>结果</th>
                </tr>
              </thead>
              <tbody>
                <template v-for="group in groups" :key="group.agv_id">
                  <tr v-for="(task, index) in group.tasks" :key="task.task_id">
                    <td class="mono">{{ group.agv_code }}</td>
                    <td><span class="sequence-chip">#{{ index + 1 }}</span></td>
                    <td class="mono cell-main">{{ task.task_no }}</td>
                    <td>{{ formatDateTime(task.start_time) }}</td>
                    <td>{{ formatDateTime(task.end_time) }}</td>
                    <td>{{ formatDuration(task.duration_seconds) }}</td>
                    <td>{{ Number(task.distance || 0).toFixed(1) }} m</td>
                    <td>{{ formatDuration(task.wait_seconds) }}</td>
                    <td>{{ task.due_time ? formatDateTime(task.due_time) : '无交期' }}</td>
                    <td>
                      <span class="task-result" :class="{ late: task.is_late }">
                        {{ task.is_late ? `拖期 ${formatDuration(task.tardiness_seconds)}` : '准点' }}
                      </span>
                    </td>
                  </tr>
                </template>
                <tr v-if="!groups.some((group) => group.tasks.length)">
                  <td colspan="10"><div class="empty">暂无可展示的排程任务</div></td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.gantt-shell {
  padding: 16px;
  border: 1px solid var(--line);
  border-radius: 14px;
  background:
    linear-gradient(90deg, color-mix(in srgb, var(--cyan) 5%, transparent), transparent 28%),
    var(--fill-1);
}
.gantt-caption { display: flex; align-items: flex-start; justify-content: space-between; gap: 20px; }
.gantt-caption > div:first-child { display: grid; gap: 4px; min-width: 0; }
.gantt-caption strong { color: var(--text); font-family: var(--font-title); font-size: 15px; }
.gantt-caption span { color: var(--muted); font-size: 11.5px; line-height: 1.55; }
.gantt-window {
  flex: 0 0 auto;
  min-width: 230px;
  display: grid;
  gap: 3px;
  padding: 10px 12px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: var(--glass);
}
.gantt-window span { font-size: 10px; letter-spacing: .06em; }
.gantt-window strong { font-family: var(--font-mono); font-size: 11.5px; color: var(--text); white-space: nowrap; }
.gantt-window small { color: var(--muted); font-size: 10.5px; }
.gantt-legend { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 18px; margin: 14px 0 9px; color: var(--text-soft); font-size: 11px; }
.gantt-legend > span { display: inline-flex; align-items: center; gap: 7px; }
.legend-swatch { width: 20px; height: 7px; border-radius: 3px; background: linear-gradient(90deg, var(--cyan), var(--green)); }
.legend-swatch.late { background: linear-gradient(90deg, var(--red), var(--amber)); }
.legend-swatch.gap { background: repeating-linear-gradient(135deg, var(--line-strong) 0 4px, transparent 4px 8px); border: 1px solid var(--line); }
.gantt-chart { display: grid; gap: 7px; }
.gantt-axis,
.gantt-row { display: grid; grid-template-columns: 138px minmax(0, 1fr) 104px; gap: 12px; align-items: center; }
.gantt-axis-label { color: var(--muted); font-size: 10px; font-weight: 700; letter-spacing: .04em; }
.gantt-axis-label.end { text-align: right; }
.gantt-axis-scale { position: relative; height: 24px; border-bottom: 1px solid var(--line-strong); }
.gantt-axis-scale span {
  position: absolute;
  bottom: 5px;
  transform: translateX(-50%);
  color: var(--muted);
  font-family: var(--font-mono);
  font-size: 9.5px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.gantt-axis-scale span:first-child { transform: none; }
.gantt-axis-scale span:last-child { transform: translateX(-100%); }
.gantt-label { min-width: 0; display: grid; gap: 2px; }
.gantt-label strong { color: var(--text); font-family: var(--font-title); font-size: 13px; }
.gantt-label span { color: var(--text-soft); font-size: 10.5px; }
.gantt-label small { color: var(--muted); font-size: 9.5px; white-space: nowrap; }
.gantt-track {
  position: relative;
  min-height: 48px;
  overflow: hidden;
  border: 1px solid var(--line);
  border-radius: 9px;
  background: var(--track-bg-deep);
}
.gantt-grid-line { position: absolute; inset: 0 auto 0; width: 1px; background: var(--line); opacity: .55; }
.gantt-grid-line:first-child { opacity: 0; }
.gantt-grid-line:last-of-type { opacity: 0; }
.gantt-bar {
  position: absolute;
  top: 8px;
  bottom: 8px;
  min-width: 7px;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: hidden;
  border: 1px solid color-mix(in srgb, var(--cyan) 40%, transparent);
  border-radius: 5px;
  color: var(--on-accent);
  background: linear-gradient(90deg, var(--cyan), var(--green));
  box-shadow: inset 0 1px 0 color-mix(in srgb, white 24%, transparent);
  font-size: 9px;
  font-weight: 800;
  white-space: nowrap;
  cursor: help;
  outline: none;
}
.gantt-bar:hover,
.gantt-bar:focus-visible { z-index: 2; box-shadow: 0 0 0 2px var(--focus-ring), inset 0 1px 0 color-mix(in srgb, white 24%, transparent); }
.gantt-bar.late { border-color: color-mix(in srgb, var(--red) 48%, transparent); background: linear-gradient(90deg, var(--red), var(--amber)); }
.gantt-bar-index { padding-inline: 2px; }
.gantt-end { display: grid; gap: 2px; text-align: right; }
.gantt-end span { color: var(--muted); font-size: 9.5px; }
.gantt-end strong { color: var(--text-soft); font-family: var(--font-mono); font-size: 10px; font-weight: 600; white-space: nowrap; }
.gantt-details { margin-top: 16px; padding-top: 14px; border-top: 1px solid var(--line); }
.gantt-details-head { display: flex; align-items: baseline; justify-content: space-between; gap: 14px; margin-bottom: 9px; }
.gantt-details-head strong { color: var(--text); font-family: var(--font-title); font-size: 14px; }
.gantt-details-head span { color: var(--muted); font-size: 10.5px; }
.gantt-task-table { min-width: 980px; font-size: 11px; }
.gantt-task-table th,
.gantt-task-table td { padding: 8px 10px; white-space: nowrap; }
.gantt-task-table th { font-size: 9.5px; }
.sequence-chip { display: inline-grid; place-items: center; min-width: 27px; padding: 2px 6px; border-radius: 999px; color: var(--text-soft); background: var(--fill-2); font-family: var(--font-mono); font-size: 10px; font-weight: 700; }
.task-result { display: inline-flex; padding: 3px 8px; border-radius: 999px; color: var(--ok-fg); background: var(--tint-green); font-size: 10px; font-weight: 700; }
.task-result.late { color: var(--danger-fg); background: var(--tint-red); }
@media (max-width: 820px) {
  .gantt-shell { padding: 13px; }
  .gantt-chart { overflow-x: auto; padding-bottom: 5px; }
  .gantt-caption { flex-direction: column; gap: 10px; }
  .gantt-window { width: 100%; min-width: 0; }
  .gantt-axis,
  .gantt-row {
    grid-template-columns: 92px minmax(0, 1fr);
    gap: 8px;
    min-width: 720px;
  }
  .gantt-axis-label.end,
  .gantt-end { display: none; }
  .gantt-axis-scale span { font-size: 8.5px; }
  .gantt-label small { white-space: normal; }
  .gantt-details-head { align-items: flex-start; flex-direction: column; gap: 3px; }
}
</style>
