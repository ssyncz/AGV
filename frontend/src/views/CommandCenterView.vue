<script setup>
import { computed, onActivated, onDeactivated, onMounted, onUnmounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { api } from '../api'
import StatCard from '../components/StatCard.vue'
import StatusBadge from '../components/StatusBadge.vue'
import InkEmptyState from '../components/InkEmptyState.vue'

const emit = defineEmits(['notify'])
const data = ref({ kpis: {}, alerts: [], work_orders: [], events: [], recent_dispatches: [] })
const loading = ref(true)
const loadError = ref(false)
const busyAlert = ref(null)
const activeFeed = ref('alerts')
let timer = null

const kpis = computed(() => data.value.kpis || {})

function formatTime(value) {
  if (!value) return '--'
  return new Date(value).toLocaleString('zh-CN', { hour12: false })
}

async function load(silent = false) {
  if (!silent) loading.value = true
  try {
    data.value = await api.commandCenter()
    loadError.value = false
  } catch (error) {
    loadError.value = true
    if (!silent) emit('notify', { message: `驾驶舱加载失败：${error.message}`, type: 'error' })
  } finally {
    loading.value = false
  }
}

async function handleAlert(alert, action) {
  busyAlert.value = `${alert.id}-${action}`
  try {
    await api.alertAction(alert.id, action)
    emit('notify', { message: action === 'resolve' ? '告警已解决' : '告警已确认' })
    await load(true)
  } catch (error) {
    emit('notify', { message: error.message, type: 'error' })
  } finally {
    busyAlert.value = null
  }
}

onMounted(() => {
  load()
})

onActivated(() => {
  clearInterval(timer)
  timer = setInterval(() => load(true), 15000)
})

onDeactivated(() => {
  clearInterval(timer)
  timer = null
})

onUnmounted(() => clearInterval(timer))
</script>

<template>
  <div class="command">
    <!-- ① 四张主 KPI：页面视觉锚点 -->
    <div class="grid stats-grid">
      <StatCard label="活动工单" :value="kpis.active_work_orders || 0" icon="▤" accent="blue" />
      <StatCard label="阻塞工单" :value="kpis.blocked_work_orders || 0" icon="!" accent="amber" />
      <StatCard label="开放告警" :value="kpis.open_alerts || 0" icon="◉" accent="cyan" />
      <StatCard label="严重告警" :value="kpis.critical_alerts || 0" icon="▲" accent="red" />
    </div>

    <!-- ② 六项指标压成一条状态带：只做导航与速览，不与主卡争视觉 -->
    <section class="status-strip">
      <RouterLink class="status-item" to="/work-orders" title="创建、下达与追溯">
        <span class="status-label">工单主线</span>
        <strong>{{ kpis.work_order_total || 0 }}</strong>
      </RouterLink>
      <RouterLink class="status-item" to="/tasks" :title="`${kpis.pending_tasks || 0} 个待调度`">
        <span class="status-label">运输任务</span>
        <strong>{{ kpis.active_tasks || 0 }}</strong>
      </RouterLink>
      <RouterLink class="status-item" to="/agvs" title="空闲车辆 / 车队总数">
        <span class="status-label">可用 AGV</span>
        <strong>{{ kpis.agv_available || 0 }}<em>/{{ kpis.agv_total || 0 }}</em></strong>
      </RouterLink>
      <RouterLink class="status-item" to="/equipment" :title="`${kpis.equipment_faults || 0} 故障 · ${kpis.equipment_warnings || 0} 预警`">
        <span class="status-label">设备异常</span>
        <strong>{{ (kpis.equipment_faults || 0) + (kpis.equipment_warnings || 0) }}</strong>
      </RouterLink>
      <RouterLink class="status-item" to="/work-orders?quality_status=fail" title="需要返工或复检">
        <span class="status-label">质量不合格</span>
        <strong>{{ kpis.quality_failed || 0 }}</strong>
      </RouterLink>
      <RouterLink class="status-item" to="/tasks" title="已超过交期的任务">
        <span class="status-label">交期风险</span>
        <strong>{{ kpis.overdue_tasks || 0 }}</strong>
      </RouterLink>
    </section>

    <!-- ③ 工单执行主线提前：首屏就能看到业务主线 -->
    <section class="panel accent accent-teal">
      <div class="panel-head">
        <div><div class="panel-title">工单执行主线</div></div>
        <RouterLink class="btn btn-sm btn-primary" to="/work-orders">进入工单中心</RouterLink>
      </div>
      <div class="panel-body">
        <div class="table-wrap">
          <table>
            <thead><tr><th>工单</th><th>产品</th><th>状态</th><th>质检</th><th>任务进度</th><th>开放告警</th><th>交期</th></tr></thead>
            <tbody>
              <tr v-for="order in data.work_orders" :key="order.id">
                <td><RouterLink class="cell-main mono" :to="{ path: '/work-orders', query: { work_order: order.id } }">{{ order.order_no }}</RouterLink><div class="cell-sub">{{ order.title }}</div></td>
                <td>{{ order.product_detail?.name || '--' }}<div class="cell-sub">{{ order.quantity }} {{ order.product_detail?.unit || '件' }}</div></td>
                <td><StatusBadge :status="order.status" :label="order.status_display" /></td>
                <td><span class="tag" :class="`quality-${order.quality_status}`">{{ order.quality_status_display }}</span></td>
                <td>{{ order.completed_task_count || 0 }}/{{ order.task_count || 0 }}</td>
                <td><span :class="{ 'text-danger': order.open_alert_count }">{{ order.open_alert_count || 0 }}</span></td>
                <td class="small">{{ formatTime(order.due_at) }}</td>
              </tr>
              <tr v-if="!data.work_orders.length"><td colspan="7">
                <InkEmptyState image="orders" :title="loading ? '正在读取工单…' : loadError ? '工单加载失败' : '还没有工单'">
                  <RouterLink v-if="!loading && !loadError" class="btn btn-sm btn-primary" to="/work-orders?view=create">去创建工单</RouterLink>
                </InkEmptyState>
              </td></tr>
            </tbody>
          </table>
        </div>
      </div>
    </section>

    <!-- ④ 异常与事件：单区切换，避免左右并列产生空白 -->
    <section class="panel command-feed">
      <div class="command-feed-head">
        <div class="feed-tabs">
          <button type="button" :class="{ active: activeFeed === 'alerts' }" @click="activeFeed = 'alerts'">
            异常处理 <span>{{ data.alerts.length }}</span>
          </button>
          <button type="button" :class="{ active: activeFeed === 'events' }" @click="activeFeed = 'events'">
            业务动态 <span>{{ data.events.length }}</span>
          </button>
        </div>
        <RouterLink v-if="activeFeed === 'alerts'" class="link-btn" to="/alerts">查看全部告警</RouterLink>
      </div>
      <div class="command-feed-body">
        <div class="feed-content">
          <template v-if="activeFeed === 'alerts'">
          <div v-if="data.alerts.length" class="alert-list">
            <article v-for="alert in data.alerts" :key="alert.id" class="alert-card" :class="`severity-${alert.severity}`">
              <div class="alert-card-main">
                <div class="alert-title-row">
                  <span class="alert-source">{{ alert.source_type_display }}</span>
                  <strong>{{ alert.title }}</strong>
                  <span class="tag">{{ alert.severity_display }}</span>
                </div>
                <p>{{ alert.message }}</p>
                <div class="cell-sub">
                  {{ formatTime(alert.created_at) }}
                  <span v-if="alert.work_order_no"> · 工单 {{ alert.work_order_no }}</span>
                  <span v-if="alert.equipment_code"> · 设备 {{ alert.equipment_code }}</span>
                </div>
              </div>
              <div class="alert-actions">
                <button v-if="alert.status === 'open'" class="btn btn-sm" :disabled="busyAlert === `${alert.id}-acknowledge`" @click="handleAlert(alert, 'acknowledge')">确认</button>
                <button class="btn btn-sm btn-primary" :disabled="busyAlert === `${alert.id}-resolve`" @click="handleAlert(alert, 'resolve')">解决</button>
              </div>
            </article>
          </div>
          <InkEmptyState v-else image="alerts" :title="loading ? '正在读取告警…' : loadError ? '告警加载失败' : '暂无待处理告警'" compact>
            <RouterLink class="btn btn-sm" to="/alerts">查看历史告警</RouterLink>
          </InkEmptyState>
          </template>

          <template v-else>
          <div v-if="data.events.length" class="event-timeline">
            <div v-for="event in data.events" :key="event.id" class="event-row">
              <span class="event-dot"></span>
              <div>
                <div class="strong">{{ event.summary }}</div>
                <div class="cell-sub">{{ event.event_type }} · {{ event.actor }} · {{ formatTime(event.created_at) }}</div>
              </div>
            </div>
          </div>
          <InkEmptyState v-else image="orders" :title="loading ? '正在读取业务事件…' : loadError ? '业务事件加载失败' : '还没有操作记录'" compact>
            <RouterLink class="btn btn-sm btn-primary" to="/work-orders">去下达工单</RouterLink>
          </InkEmptyState>
          </template>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
/* ---------- 页面节奏：统一垂直间距，由父容器控制 ---------- */
.command { display: grid; gap: 16px; }

/* ---------- 状态带：一行速览，不与主卡争视觉 ---------- */
.status-strip {
  display: grid;
  grid-template-columns: repeat(6, minmax(0, 1fr));
  border: 1px solid var(--line);
  border-radius: 12px;
  background: var(--glass);
  backdrop-filter: blur(14px);
  overflow: hidden;
}
.status-item {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 8px;
  padding: 12px 16px;
  border-right: 1px solid var(--line);
  text-decoration: none;
  transition: background 150ms ease;
}
.status-item:last-child { border-right: 0; }
.status-item:hover { background: var(--row-hover); }
.status-label { color: var(--muted); font-size: var(--type-caption); white-space: nowrap; }
.status-item strong {
  color: var(--text);
  font-size: 19px;
  font-weight: 700;
  line-height: 1.1;
  font-variant-numeric: tabular-nums;
}
.status-item em { color: var(--muted); font-size: var(--type-caption); font-style: normal; font-weight: 500; }

/* ---------- 统一运营动态区 ---------- */
.command-feed { overflow: hidden; }
.command-feed-body {
  max-height: 360px;
  min-height: 0;
}
.command-feed-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 16px;
  border-bottom: 1px solid var(--line);
}
.feed-tabs { display: flex; align-items: center; gap: 5px; }
.feed-tabs button {
  min-height: 32px;
  padding: 6px 12px;
  border: 1px solid transparent;
  border-radius: 8px;
  color: var(--muted);
  background: transparent;
  font-size: 11.5px;
  font-weight: 650;
}
.feed-tabs button span {
  margin-left: 5px;
  padding: 2px 6px;
  border-radius: 999px;
  background: var(--fill-2);
  font-size: 10px;
}
.feed-tabs button:hover { color: var(--text); background: var(--row-hover); }
.feed-tabs button.active {
  color: var(--nav-active-fg);
  border-color: var(--nav-active-line);
  background: var(--nav-active-bg);
}
.feed-content { min-height: 0; max-height: 300px; overflow-y: auto; padding: 14px 16px; }

/* ---------- 告警卡片 ---------- */
.alert-list { display: grid; gap: 10px; }
.alert-card { display: flex; justify-content: space-between; gap: 16px; padding: 13px 14px; border: 1px solid var(--line); border-left: 3px solid var(--amber); border-radius: 10px; background: var(--fill-1); }
.alert-card.severity-critical { border-left-color: var(--red); background: color-mix(in srgb, var(--red) 9%, transparent); }
.alert-card-main { min-width: 0; }
.alert-title-row { display: flex; align-items: center; flex-wrap: wrap; gap: 7px; }
.alert-source { color: var(--cyan); font-size: var(--type-meta); font-weight: 700; letter-spacing: .08em; }
.alert-card p { margin: 6px 0 5px; color: var(--text-soft); font-size: var(--type-label); line-height: var(--type-body-line); }
.alert-actions { display: flex; align-items: flex-start; gap: 6px; }

/* ---------- 事件时间线 ---------- */
.event-timeline { display: grid; gap: 0; padding-right: 6px; }
.event-row { position: relative; display: grid; grid-template-columns: 18px 1fr; gap: 8px; padding: 0 0 16px; }
.event-row::before { content: ""; position: absolute; top: 8px; bottom: 0; left: 4px; width: 1px; background: var(--line); }
.event-row:last-child::before { display: none; }
.event-dot { width: 9px; height: 9px; margin-top: 4px; border-radius: 50%; background: var(--cyan); box-shadow: 0 0 0 3px var(--accent-tint-weak); z-index: 1; }

/* ---------- 空状态：给状态说明 + 下一步动作 ---------- */
.empty {
  display: grid;
  justify-items: center;
  gap: 6px;
  padding: 30px 12px 26px;
  text-align: center;
}
.empty-icon {
  display: grid;
  place-items: center;
  width: 40px;
  height: 40px;
  margin-bottom: 2px;
  border-radius: 50%;
  background: var(--fill-2);
  color: var(--muted);
  font-size: 18px;
}
.empty-title { color: var(--text); font-size: var(--type-label); font-weight: 700; }
.empty .btn { margin-top: 6px; }

/* ---------- 表格与标签 ---------- */
.quality-fail { color: var(--danger-fg); background: var(--tint-red); }
.quality-pass { color: var(--ok-fg); background: var(--tint-green); }
.text-danger { color: var(--red); font-weight: 700; }

/* ---------- 响应式 ---------- */
@media (max-width: 1180px) {
  .status-strip { grid-template-columns: repeat(3, 1fr); }
  .status-item:nth-child(3n) { border-right: 0; }
  .status-item:nth-child(-n+3) { border-bottom: 1px solid var(--line); }
}
@media (max-width: 900px) {
  .command-feed-body { max-height: none; }
  .feed-content { overflow: visible; }
  .status-strip { grid-template-columns: repeat(2, 1fr); }
  .status-item:nth-child(2n) { border-right: 0; }
  .status-item { border-bottom: 1px solid var(--line); }
  .status-item:nth-last-child(-n+2) { border-bottom: 0; }
}
</style>
