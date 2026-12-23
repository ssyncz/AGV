<script setup>
import InkMetric from '../components/InkMetric.vue'
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, ref } from 'vue'
import { api } from '../api'
import { nodeLabel } from '../nodeLabels'
import StatusBadge from '../components/StatusBadge.vue'

const props = defineProps({ agvs: { type: Array, default: () => [] } })
const emit = defineEmits(['refresh', 'notify'])
const query = ref('')

const filtered = computed(() => {
  const text = query.value.trim().toLowerCase()
  if (!text) return props.agvs
  return props.agvs.filter((item) => `${item.code} ${item.name} ${item.current_node_detail?.name}`.toLowerCase().includes(text))
})

async function changeStatus(agv, event) {
  try {
    await api.updateAgv(agv.id, { status: event.target.value })
    emit('notify', { message: `${agv.code} 状态已更新` })
    emit('refresh')
  } catch (error) {
    emit('notify', { message: error.message, type: 'error' })
    emit('refresh')
  }
}
</script>

<template>
  <section class="panel">
    <div class="panel-head">
      <div><div class="panel-title">AGV 车队管理</div></div>
      <input v-model="query" class="input filter-input" placeholder="搜索编号、名称或位置..." />
    </div>
    <div class="panel-body">
      <div class="grid stats-grid fleet-stats">
        <InkMetric class="mini-stat panel status-tile badge-idle" label="空闲车辆" icon="fan" tone="green"><strong>{{ agvs.filter(v => v.status === 'idle').length }}</strong></InkMetric>
        <InkMetric class="mini-stat panel status-tile badge-busy" label="执行任务" icon="cart" tone="jade"><strong>{{ agvs.filter(v => v.status === 'busy').length }}</strong></InkMetric>
        <InkMetric class="mini-stat panel status-tile badge-charging" label="充电车辆" icon="bell" tone="gold"><strong>{{ agvs.filter(v => v.status === 'charging').length }}</strong></InkMetric>
        <InkMetric class="mini-stat panel status-tile badge-fault" label="异常/离线" icon="dart" tone="red"><strong>{{ agvs.filter(v => ['error', 'offline'].includes(v.status)).length }}</strong></InkMetric>
      </div>
      <div class="table-wrap mt-16">
        <table>
          <thead><tr><th>AGV</th><th>型号</th><th>当前位置</th><th>状态</th><th>电量</th><th>额定载重</th><th>运行速度</th><th>任务数</th><th>状态控制</th></tr></thead>
          <tbody>
            <tr v-for="agv in filtered" :key="agv.id" class="status-row" :class="`badge-${agv.status}`">
              <td><div class="cell-main mono">{{ agv.code }}</div><div class="cell-sub">{{ agv.name }}</div></td>
              <td>{{ agv.model_name || '--' }}</td>
              <td>{{ nodeLabel(agv.current_node_detail) }}</td>
              <td><StatusBadge :status="agv.status" /></td>
              <td>
                <div class="battery">{{ agv.battery_percent }}%<div class="progress-track"><div class="progress-bar" :class="{ warn: agv.battery_percent < 30 }" :style="{ width: `${agv.battery_percent}%` }"></div></div></div>
              </td>
              <td>{{ agv.payload_capacity }} kg</td>
              <td>{{ agv.speed }} m/s</td>
              <td>{{ agv.active_task_count || 0 }}</td>
              <td>
                <select class="select btn-sm" :value="agv.status" @change="changeStatus(agv, $event)">
                  <option value="idle">空闲</option><option value="busy">执行任务</option><option value="charging">充电中</option><option value="offline">离线</option><option value="error">故障</option>
                </select>
              </td>
            </tr>
            <tr v-if="!filtered.length"><td colspan="9"><InkEmptyState image="dispatch" title="没有匹配的 AGV" /></td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </section>
</template>
