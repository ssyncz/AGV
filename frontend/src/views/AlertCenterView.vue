<script setup>
import StatusBadge from '../components/StatusBadge.vue'
import { computed, onMounted, reactive, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { api } from '../api'
import InkPageSummary from '../components/InkPageSummary.vue'
import InkEmptyState from '../components/InkEmptyState.vue'

const emit = defineEmits(['notify'])
const alerts = ref([])
const loading = ref(false)
const busy = ref('')
const loadError = ref(false)
const filters = reactive({ status: '', severity: '', source_type: '' })
const summary = computed(() => [
  { label: '待处理', value: count((item) => item.status === 'open'), status: 'warning', icon: 'bell' },
  { label: '未解决的严重告警', value: count((item) => item.status !== 'resolved' && item.severity === 'critical'), status: 'critical', icon: 'dart' },
  { label: '已解决', value: count((item) => item.status === 'resolved'), status: 'resolved', icon: 'blade' },
])
const emptyTitle = computed(() => {
  if (loading.value) return '正在读取告警…'
  if (loadError.value) return '告警加载失败，请刷新重试'
  return Object.values(filters).some(Boolean) ? '没有符合筛选条件的告警' : '暂无告警记录'
})

function count(predicate) {
  return loading.value || loadError.value ? null : alerts.value.filter(predicate).length
}

function formatTime(value) {
  return value ? new Date(value).toLocaleString('zh-CN', { hour12: false }) : '--'
}

function queryString() {
  const params = new URLSearchParams()
  Object.entries(filters).forEach(([key, value]) => {
    if (value) params.set(key, value)
  })
  const text = params.toString()
  return text ? `?${text}` : ''
}

async function load() {
  loading.value = true
  loadError.value = false
  try {
    alerts.value = await api.alerts(queryString())
  } catch (error) {
    loadError.value = true
    emit('notify', { message: `告警加载失败：${error.message}`, type: 'error' })
  } finally {
    loading.value = false
  }
}

async function handle(alert, action) {
  busy.value = `${alert.id}-${action}`
  try {
    await api.alertAction(alert.id, action)
    emit('notify', { message: action === 'resolve' ? '告警已解决' : '告警已确认' })
    await load()
  } catch (error) {
    emit('notify', { message: error.message, type: 'error' })
  } finally {
    busy.value = ''
  }
}

onMounted(load)
</script>

<template>
  <InkPageSummary title="本页告警概况" icon="bell" image="/ink-alerts.webp" :metrics="summary" />
  <section class="panel">
    <div class="panel-head">
      <div><div class="panel-title">运营告警中心</div></div>
      <div class="toolbar-right">
        <select v-model="filters.status" class="select" @change="load"><option value="">全部状态</option><option value="open">待处理</option><option value="acknowledged">已确认</option><option value="resolved">已解决</option></select>
        <select v-model="filters.severity" class="select" @change="load"><option value="">全部级别</option><option value="critical">严重</option><option value="warning">警告</option><option value="info">提示</option></select>
        <select v-model="filters.source_type" class="select" @change="load"><option value="">全部来源</option><option value="equipment">设备</option><option value="quality">质量</option><option value="agv">AGV</option><option value="deadline">交期</option><option value="system">系统</option></select>
        <button class="btn btn-sm" :disabled="loading" @click="load">{{ loading ? '加载中...' : '刷新' }}</button>
      </div>
    </div>
    <div class="panel-body">
      <div class="table-wrap">
        <table>
          <thead><tr><th>级别</th><th>来源</th><th>告警</th><th>关联对象</th><th>状态</th><th>时间</th><th>操作</th></tr></thead>
          <tbody>
            <tr v-for="alert in alerts" :key="alert.id">
              <td><StatusBadge :status="alert.severity" :label="alert.severity_display" /></td>
              <td>{{ alert.source_type_display }}</td>
              <td><div class="cell-main">{{ alert.title }}</div><div class="cell-sub">{{ alert.message }}</div></td>
              <td>
                <RouterLink v-if="alert.work_order" class="link-btn" :to="{ path: '/work-orders', query: { work_order: alert.work_order } }">{{ alert.work_order_no }}</RouterLink>
                <div v-if="alert.equipment_code" class="cell-sub">设备 {{ alert.equipment_code }}</div>
              </td>
              <td><StatusBadge :status="alert.status" :label="alert.status_display" /><div v-if="alert.resolved_by" class="cell-sub">{{ alert.resolved_by }}</div></td>
              <td class="small">{{ formatTime(alert.created_at) }}</td>
              <td>
                <div class="table-actions">
                  <button v-if="alert.status === 'open'" class="btn btn-sm" :disabled="busy === `${alert.id}-acknowledge`" @click="handle(alert, 'acknowledge')">确认</button>
                  <button v-if="alert.status !== 'resolved'" class="btn btn-sm btn-primary" :disabled="busy === `${alert.id}-resolve`" @click="handle(alert, 'resolve')">解决</button>
                  <span v-else class="muted small">已关闭</span>
                </div>
              </td>
            </tr>
            <tr v-if="!alerts.length"><td colspan="7"><InkEmptyState image="alerts" :title="emptyTitle" /></td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </section>
</template>

<style scoped>
.toolbar-right { display: flex; gap: 8px; flex-wrap: wrap; }
.severity-pill { display: inline-flex; align-items: center; gap: 5px; padding: 4px 9px; border-radius: 999px; font-size: 12px; background: var(--fill-2); border: 1px solid var(--line); color: var(--muted); }
.severity-critical { color: var(--danger-fg); background: var(--tint-red); border-color: var(--tint-red-line); }
.severity-warning { color: var(--warn-fg); background: var(--tint-amber); border-color: var(--tint-amber-line); }
.severity-info { color: var(--info-fg); background: var(--tint-blue); border-color: var(--tint-blue-line); }
</style>
