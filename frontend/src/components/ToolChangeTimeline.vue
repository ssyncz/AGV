<script setup>
import { computed } from 'vue'
import StatusBadge from './StatusBadge.vue'

const props = defineProps({
  change: { type: Object, default: null },
  oldTool: { type: Object, default: null },
  delivery: { type: Object, default: null },
  recovery: { type: Object, default: null },
})

const formatter = new Intl.DateTimeFormat('zh-CN', {
  month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})
const arrived = task => task?.status === 'completed' || Boolean(task?.completed_at)
const vehicle = task => task?.assigned_agv_detail?.code || ''

const progress = computed(() => {
  const { change, oldTool, delivery, recovery } = props
  if (arrived(recovery)) return { state: 'completed', label: '换刀已完成', next: '旧刀已回收', index: -1 }
  if (change?.completed_at || change?.status === 'done') {
    if (recovery?.status === 'cancelled') return { state: 'cancelled', label: '回收已取消', next: '重新安排旧刀回收', index: 4 }
    if (recovery?.status === 'in_progress') return { state: 'in_progress', label: '旧刀回收中', next: '等待旧刀入库', index: 4 }
    if (recovery?.status === 'assigned') return { state: 'assigned', label: '回收车辆已分配', next: '等待车辆出发', index: 4 }
    if (change.return_task_no && !recovery) return { state: 'info', label: '回收任务已登记', next: '查看回收任务状态', index: 4 }
    if (recovery) return { state: 'pending', label: '旧刀待派车', next: '为回收任务分配车辆', index: 4 }
    return { state: 'pending', label: '已装机', next: '创建旧刀回收任务', index: 4 }
  }
  if (arrived(delivery)) return { state: 'warning', label: '待确认装机', next: '在设备监测确认换刀完成', index: 3 }
  if (delivery?.status === 'in_progress') return { state: 'in_progress', label: '新刀配送中', next: '等待新刀送达机床', index: 2 }
  if (delivery?.status === 'assigned') return { state: 'assigned', label: '配送车辆已分配', next: '等待车辆出发', index: 2 }
  if (delivery?.status === 'cancelled') return { state: 'cancelled', label: '配送已取消', next: '重新安排新刀配送', index: 1 }
  if (delivery) return { state: 'pending', label: '新刀待派车', next: '为配送任务分配车辆', index: 1 }
  if (change?.change_task_no) return { state: 'info', label: '配送任务已登记', next: '查看配送任务状态', index: 1 }
  if (change) return { state: 'pending', label: '换刀已登记', next: '安排新刀配送', index: 1 }
  if (oldTool?.alarm_at || oldTool?.wear_alert || oldTool?.status === 'pending_change') {
    return { state: 'warning', label: '待换刀', next: '发起新刀配送', index: 0 }
  }
  return { state: 'info', label: '未关联换刀记录', next: '', index: -1 }
})

const steps = computed(() => {
  const { change, oldTool, delivery, recovery } = props
  const wear = change?.old_wear ?? oldTool?.wear_ratio
  const hasAlarm = Boolean(oldTool?.alarm_at || (!change && oldTool?.wear_alert))
  return [
    { name: '磨损预警', done: hasAlarm, at: oldTool?.alarm_at, note: wear == null ? '暂无记录' : `磨损率 ${(wear * 100).toFixed(1)}%` },
    { name: '配送派车', done: Boolean(vehicle(delivery) && delivery?.status !== 'cancelled') || arrived(delivery), note: vehicle(delivery) },
    { name: '新刀送达', done: arrived(delivery), at: delivery?.completed_at, note: delivery?.dropoff_node_detail?.name },
    { name: '确认装机', done: Boolean(change?.completed_at || change?.status === 'done'), at: change?.completed_at, note: change?.equipment_code },
    { name: '旧刀回收', done: arrived(recovery), at: recovery?.completed_at, note: vehicle(recovery) },
  ]
})
</script>

<template>
  <section class="change-timeline" aria-label="换刀进度">
    <div class="change-heading">
      <strong>换刀进度</strong>
      <StatusBadge :status="progress.state" :label="progress.label" />
      <span v-if="progress.next" class="change-next">{{ progress.next }}</span>
    </div>
    <ol class="change-steps">
      <li v-for="(step, index) in steps" :key="step.name" :aria-current="progress.index === index ? 'step' : undefined"
          :class="{ 'step-done': step.done, 'step-current': progress.index === index }">
        <span class="step-marker" aria-hidden="true">{{ step.done ? '✓' : '' }}</span>
        <div>
          <strong>{{ step.name }}</strong>
          <time v-if="step.at" :datetime="step.at">{{ formatter.format(new Date(step.at)) }}</time>
          <small v-else-if="step.note">{{ step.note }}</small>
          <small v-else-if="step.done">已完成</small>
        </div>
      </li>
    </ol>
  </section>
</template>

<style scoped>
.change-timeline { background: var(--panel); border: 1px solid var(--line); border-radius: 10px; padding: 13px 15px; }
.change-heading { display: flex; flex-wrap: wrap; gap: 8px 10px; align-items: center; }
.change-heading > strong { font: 700 15px var(--font-ink); }
.change-next { color: var(--text-soft); font-size: 13px; }
.change-steps { display: grid; grid-template-columns: repeat(5, minmax(0, 1fr)); gap: 6px; margin: 12px 0 0; padding: 0; list-style: none; }
.change-steps li { display: flex; align-items: flex-start; gap: 7px; padding: 7px; border: 1px solid transparent; border-radius: 7px; color: var(--text-soft); }
.change-steps li > div { min-width: 0; }
.change-steps strong, .change-steps time, .change-steps small { display: block; overflow-wrap: anywhere; }
.change-steps strong { font-size: 13px; }
.change-steps time, .change-steps small { margin-top: 3px; color: var(--muted); font-size: 11.5px; }
.step-marker { width: 15px; height: 15px; margin-top: 2px; border: 1px solid var(--line-strong); border-radius: 50%; display: grid; place-items: center; flex: none; font-size: 11px; }
.step-done .step-marker { color: var(--ink-on-primary); background: var(--ink-primary); border-color: var(--ink-primary); }
.change-steps .step-current { color: var(--text); background: var(--fill-2); border-color: var(--accent-line); }
.step-current .step-marker { border: 4px solid var(--cyan); }
@media (max-width: 1050px) { .change-steps { grid-template-columns: repeat(auto-fit, minmax(105px, 1fr)); } }
</style>
