<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { api } from '../api'
import ToolWorkflowNav from '../components/ToolWorkflowNav.vue'

const warning = ref('')
const workOrders = ref([])
const tools = ref([])
const changes = ref([])
const tasks = ref([])
const agvs = ref([])
let refreshTimer = null
const onlineLabel = computed(() => warning.value ? '部分数据离线' : '实时运行')

const unwrap = (value) => (Array.isArray(value) ? value : (value?.results || []))
const isToolTask = (task) => ['tool_change', 'tool_return'].includes(task.biz_type)

async function loadState() {
  warning.value = ''
  const results = await Promise.allSettled([
    api.workOrders(),
    api.equipmentTools(),
    api.toolChanges(),
    api.tasks(),
    api.agvs(),
  ])
  const valueAt = (index, fallback) => (results[index].status === 'fulfilled' ? results[index].value : fallback)
  workOrders.value = unwrap(valueAt(0, []))
  tools.value = unwrap(valueAt(1, []))
  changes.value = unwrap(valueAt(2, []))
  tasks.value = unwrap(valueAt(3, []))
  agvs.value = unwrap(valueAt(4, []))
  if (results.some((result) => result.status === 'rejected')) {
    warning.value = '部分数据读取失败'
  }
}

const workOrderCount = computed(() => workOrders.value.length)
const toolCount = computed(() => tools.value.length)
const wearAlertCount = computed(() => tools.value.filter((tool) => !['changed', 'retired'].includes(tool.status) && (tool.wear_alert || tool.wear_ratio >= tool.threshold)).length)
const pendingChangeCount = computed(() => changes.value.filter((change) => change.status === 'pending').length)
const doneWithoutReturn = computed(() => changes.value.filter((change) => change.status === 'done' && !change.return_task_no))
const toolTasks = computed(() => tasks.value.filter(isToolTask))
const pendingToolTasks = computed(() => toolTasks.value.filter((task) => task.status === 'pending'))
const activeToolTasks = computed(() => toolTasks.value.filter((task) => ['assigned', 'in_progress'].includes(task.status)))
const idleAgvs = computed(() => agvs.value.filter((agv) => agv.status === 'idle'))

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
  { label: '加工工单', value: workOrderCount.value, unit: '个' },
  { label: '刀具档案', value: toolCount.value, unit: '把' },
  { label: '磨损预警', value: wearAlertCount.value, unit: '把' },
  { label: '刀具运输', value: toolTasks.value.length, unit: '条' },
  { label: '待调度', value: pendingToolTasks.value.length, unit: '条' },
  { label: '空闲 AGV', value: idleAgvs.value.length, unit: '台' },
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
    <section class="hero-stage" aria-labelledby="home-hero-title">
      <img class="hero-image" src="/nev/cnc-facility.jpg" alt="新能源汽车三电壳体 CNC 智能制造车间" />
      <div class="hero-wash" aria-hidden="true"></div>
      <div class="hero-content">
        <p class="hero-kicker">NEV THREE-ELECTRIC PRECISION MANUFACTURING</p>
        <h1 id="home-hero-title">三电壳体<br /><span>精密智造</span></h1>
        <p class="hero-copy">
          面向新能源汽车电池、电机与电控系统，以精密机加工为主线，连接需求预测、生产计划、刀具全生命周期、AGV 物流与质量检测。
        </p>
        <div class="hero-actions">
          <RouterLink class="hero-button primary" to="/forecast">进入预测</RouterLink>
          <RouterLink class="hero-button quiet" :to="currentAction.to">{{ currentAction.label }}</RouterLink>
        </div>
      </div>
      <dl class="hero-metrics" aria-label="当前运营数据">
        <div><dt>加工工单</dt><dd>{{ workOrderCount }}</dd></div>
        <div><dt>刀具档案</dt><dd>{{ toolCount }}</dd></div>
        <div><dt>在线物流任务</dt><dd>{{ toolTasks.length }}</dd></div>
        <div><dt>空闲 AGV</dt><dd>{{ idleAgvs.length }}</dd></div>
      </dl>
      <div class="hero-index" aria-hidden="true"><span>01</span><i></i><span>06</span></div>
    </section>

    <section class="capabilities" aria-labelledby="capabilities-title">
      <header class="section-intro">
        <p class="section-kicker">PRODUCT SYSTEMS</p>
        <h2 id="capabilities-title">为三电系统，制造每一处精密边界。</h2>
        <p>围绕电池托盘、电机壳体与电控壳体，建立从毛坯到成品的精密加工、刀具配送和质量闭环。</p>
      </header>

      <div class="capability-grid">
        <RouterLink class="capability-card" to="/forecast">
          <img src="/nev/battery-pack-2.jpg" alt="新能源汽车动力电池包与托盘结构" />
          <span class="capability-shade" aria-hidden="true"></span>
          <span class="capability-content">
            <small>01 / BATTERY SYSTEM</small>
            <strong>电池系统壳体</strong>
            <span>电池托盘 · 下箱体 · 端板 · 液冷板</span>
          </span>
        </RouterLink>
        <RouterLink class="capability-card" to="/equipment">
          <img src="/nev/tesla-motor.jpg" alt="新能源汽车驱动电机精密部件" />
          <span class="capability-shade" aria-hidden="true"></span>
          <span class="capability-content">
            <small>02 / MOTOR SYSTEM</small>
            <strong>驱动电机壳体</strong>
            <span>电机壳体 · 端盖 · 减速器壳体</span>
          </span>
        </RouterLink>
        <RouterLink class="capability-card" to="/vision">
          <img src="/nev/battery-pack.jpg" alt="新能源汽车电控与高压电气模块" />
          <span class="capability-shade" aria-hidden="true"></span>
          <span class="capability-content">
            <small>03 / CONTROL SYSTEM</small>
            <strong>电控系统壳体</strong>
            <span>逆变器壳体 · 控制器壳体 · 配电单元</span>
          </span>
        </RouterLink>
        <RouterLink class="capability-card" to="/work-orders">
          <img src="/nev/cnc-aluminum.jpg" alt="CNC 精密铣削铝合金壳体" />
          <span class="capability-shade" aria-hidden="true"></span>
          <span class="capability-content">
            <small>04 / CNC PRECISION</small>
            <strong>五轴精密机加工</strong>
            <span>铣削 · 钻孔 · 镗孔 · 攻丝</span>
          </span>
        </RouterLink>
      </div>
    </section>

    <section class="workflow-panel panel" aria-labelledby="workflow-tree-title">
      <div class="section-heading">
        <div>
          <p class="section-kicker">END-TO-END FLOW</p>
          <h2 id="workflow-tree-title">全链路逻辑树</h2>
        </div>
        <span v-if="warning" class="tree-warning">{{ warning }}</span>
      </div>
      <div class="tree-canvas">
        <ToolWorkflowNav embedded />
      </div>
    </section>

    <section class="current-panel panel" aria-labelledby="current-status-title">
      <div class="current-heading">
        <div>
          <p class="section-kicker">LIVE OPERATIONS</p>
          <h2 id="current-status-title">当前情况</h2>
        </div>
        <span class="live-indicator"><i></i>{{ onlineLabel }}</span>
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
</template>

<style scoped>
.workflow-home {
  margin: 0 -36px;
  padding: 0 0 56px;
  color: #f4f2ed;
}

.hero-stage {
  position: relative;
  isolation: isolate;
  min-height: min(760px, calc(100dvh - 106px));
  display: flex;
  align-items: flex-end;
  overflow: hidden;
  background: #050607;
}

.hero-image {
  position: absolute;
  inset: 0;
  z-index: -3;
  width: 100%;
  height: 100%;
  object-fit: cover;
  object-position: center 48%;
  filter: grayscale(.2) saturate(.72) brightness(.56) contrast(1.15);
  transform: scale(1.035);
  animation: hero-drift 16s cubic-bezier(.22, .61, .36, 1) both;
}

.hero-wash {
  position: absolute;
  inset: 0;
  z-index: -2;
  background:
    linear-gradient(180deg, rgba(5, 6, 7, .2) 0%, rgba(5, 6, 7, .08) 34%, rgba(5, 6, 7, .82) 76%, #050607 100%),
    linear-gradient(90deg, rgba(5, 6, 7, .88) 0%, rgba(5, 6, 7, .5) 43%, rgba(5, 6, 7, .12) 76%, rgba(5, 6, 7, .38) 100%);
}

.hero-wash::after {
  content: "";
  position: absolute;
  inset: 0;
  opacity: .17;
  background-image: url("data:image/svg+xml,%3Csvg viewBox='0 0 180 180' xmlns='http://www.w3.org/2000/svg'%3E%3Cfilter id='n'%3E%3CfeTurbulence type='fractalNoise' baseFrequency='.85' numOctaves='3' stitchTiles='stitch'/%3E%3C/filter%3E%3Crect width='100%25' height='100%25' filter='url(%23n)' opacity='.24'/%3E%3C/svg%3E");
  mix-blend-mode: soft-light;
  pointer-events: none;
}

.hero-content {
  width: min(820px, calc(100% - 72px));
  margin: 0 0 clamp(72px, 10vh, 122px) clamp(28px, 6vw, 96px);
  animation: hero-rise 780ms cubic-bezier(.22, .61, .36, 1) both;
}

.hero-kicker,
.section-kicker {
  margin: 0;
  color: #d7bb91;
  font-family: var(--font-sans);
  font-size: 10.5px;
  font-weight: 700;
  letter-spacing: .24em;
}

.hero-content h1 {
  margin: 18px 0 22px;
  color: #f7f5ef;
  font-family: var(--font-display);
  font-size: clamp(64px, 8vw, 118px);
  font-weight: 500;
  line-height: .92;
  letter-spacing: -.035em;
  text-shadow: 0 8px 42px rgba(0, 0, 0, .42);
}

.hero-content h1 span {
  color: #d7bb91;
}

.hero-copy {
  max-width: 640px;
  margin: 0;
  color: rgba(247, 245, 239, .72);
  font-size: clamp(15px, 1.2vw, 18px);
  line-height: 1.75;
  letter-spacing: .02em;
}

.hero-actions {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-top: 30px;
}

.hero-button {
  min-width: 154px;
  min-height: 48px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0 24px;
  border: 1px solid rgba(247, 245, 239, .42);
  border-radius: 2px;
  color: #f7f5ef;
  font-size: 12px;
  font-weight: 700;
  letter-spacing: .12em;
  text-decoration: none;
  transition: transform 180ms ease, background 180ms ease, color 180ms ease, border-color 180ms ease;
}

.hero-button:hover { transform: translateY(-2px); }
.hero-button.primary { color: #080a0c; border-color: #d7bb91; background: #d7bb91; }
.hero-button.primary:hover { background: #ead4b3; border-color: #ead4b3; }
.hero-button.quiet { background: rgba(5, 6, 7, .22); backdrop-filter: blur(12px); }
.hero-button.quiet:hover { background: rgba(247, 245, 239, .1); }

.hero-metrics {
  position: absolute;
  right: clamp(28px, 5vw, 82px);
  bottom: clamp(34px, 6vh, 72px);
  display: grid;
  grid-template-columns: repeat(4, auto);
  gap: 30px;
  margin: 0;
  padding-left: 26px;
  border-left: 1px solid rgba(247, 245, 239, .24);
  animation: hero-rise 780ms 150ms cubic-bezier(.22, .61, .36, 1) both;
}

.hero-metrics div { display: grid; gap: 4px; }
.hero-metrics dt { color: rgba(247, 245, 239, .5); font-size: 10px; letter-spacing: .08em; }
.hero-metrics dd { margin: 0; color: #f7f5ef; font-family: var(--font-num); font-size: 27px; line-height: 1; }

.hero-index {
  position: absolute;
  left: clamp(28px, 6vw, 96px);
  bottom: 26px;
  display: flex;
  align-items: center;
  gap: 10px;
  color: rgba(247, 245, 239, .49);
  font-family: var(--font-num);
  font-size: 10px;
  letter-spacing: .08em;
}
.hero-index i { width: 62px; height: 1px; background: rgba(247, 245, 239, .3); }

.capabilities,
.workflow-panel,
.current-panel { margin-inline: 36px; }

.capabilities { padding: 92px 0 88px; }
.section-intro { max-width: 760px; margin-bottom: 44px; }
.section-intro h2,
.section-heading h2,
.current-heading h2 {
  margin: 9px 0 0;
  color: #f4f2ed;
  font-family: var(--font-display);
  font-size: clamp(32px, 4vw, 56px);
  font-weight: 500;
  line-height: 1.14;
  letter-spacing: -.025em;
}
.section-intro > p:last-child {
  max-width: 650px;
  margin: 18px 0 0;
  color: rgba(244, 242, 237, .57);
  font-size: 15px;
  line-height: 1.8;
}

.capability-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 14px;
}

.capability-card {
  position: relative;
  isolation: isolate;
  min-height: 460px;
  overflow: hidden;
  border: 1px solid rgba(255, 255, 255, .1);
  border-radius: 3px;
  color: #f7f5ef;
  background: #0b0d0f;
  text-decoration: none;
}
.capability-card img {
  position: absolute;
  inset: 0;
  z-index: -2;
  width: 100%;
  height: 100%;
  object-fit: cover;
  filter: grayscale(.22) saturate(.74) brightness(.72) contrast(1.08);
  transition: transform 650ms cubic-bezier(.2, .65, .25, 1), filter 400ms ease;
}
.capability-card:nth-child(2) img { object-position: 53% center; }
.capability-card:nth-child(3) img { object-position: 54% 58%; }
.capability-card:hover img { transform: scale(1.055); filter: grayscale(.08) saturate(.9) brightness(.83) contrast(1.08); }
.capability-shade {
  position: absolute;
  inset: 0;
  z-index: -1;
  background: linear-gradient(180deg, rgba(5, 6, 7, .06) 18%, rgba(5, 6, 7, .36) 55%, rgba(5, 6, 7, .94) 100%);
  transition: opacity 250ms ease;
}
.capability-content {
  position: absolute;
  inset: auto 0 0;
  display: grid;
  gap: 8px;
  padding: 28px 24px 26px;
}
.capability-content small { color: #d7bb91; font-size: 9.5px; font-weight: 700; letter-spacing: .16em; }
.capability-content strong { font-family: var(--font-display); font-size: clamp(22px, 2vw, 30px); font-weight: 500; letter-spacing: -.01em; }
.capability-content > span { color: rgba(247, 245, 239, .64); font-size: 12px; line-height: 1.65; }

.workflow-panel,
.current-panel {
  position: relative;
  overflow: hidden;
  padding: 34px 36px 38px;
  border: 1px solid rgba(255, 255, 255, .1);
  border-radius: 4px;
  background: linear-gradient(145deg, rgba(16, 19, 22, .94), rgba(7, 9, 11, .98));
  box-shadow: none;
}
.workflow-panel { margin-bottom: 14px; }
.section-heading,
.current-heading {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 20px;
  margin-bottom: 16px;
}
.section-heading h2,
.current-heading h2 { font-size: clamp(27px, 2.5vw, 38px); }
.tree-warning { color: #ff9b92; font-size: 12px; }
.tree-canvas { min-height: 0; }
.live-indicator {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  color: rgba(244, 242, 237, .6);
  font-size: 10px;
  font-weight: 700;
  letter-spacing: .12em;
}
.live-indicator i { width: 6px; height: 6px; border-radius: 50%; background: #8ecbff; box-shadow: 0 0 0 4px rgba(142, 203, 255, .11); }

.current-table-wrap { overflow-x: auto; border: 1px solid rgba(255, 255, 255, .1); border-radius: 3px; background: rgba(255, 255, 255, .018); }
.current-table { width: 100%; min-width: 820px; border-collapse: collapse; table-layout: fixed; }
.current-table th,
.current-table td { border-right: 1px solid rgba(255, 255, 255, .08); text-align: left; }
.current-table th:last-child,
.current-table td:last-child { border-right: 0; }
.current-table th {
  height: 58px;
  padding: 10px 18px;
  border-bottom: 1px solid rgba(255, 255, 255, .1);
  color: rgba(244, 242, 237, .58);
  background: rgba(255, 255, 255, .025);
  font-size: clamp(18px, 1.45vw, 24px);
  font-weight: 900;
  line-height: 1.2;
  letter-spacing: .01em;
  white-space: nowrap;
}
.current-table td { padding: 28px 18px 30px; color: #f4f2ed; }
.current-table td strong { font-family: var(--font-num); font-size: clamp(38px, 4.4vw, 68px); font-weight: 500; line-height: 1; letter-spacing: -.035em; }
.current-table td small { margin-left: 6px; color: #d7bb91; font-size: 12px; font-weight: 700; }

@keyframes hero-drift {
  from { transform: scale(1.09); }
  to { transform: scale(1.035); }
}
@keyframes hero-rise {
  from { opacity: 0; transform: translateY(22px); }
  to { opacity: 1; transform: translateY(0); }
}

@media (max-width: 1180px) {
  .hero-metrics { grid-template-columns: repeat(2, auto); gap: 18px 28px; }
  .capability-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .capability-card { min-height: 430px; }
}

@media (max-width: 760px) {
  .workflow-home { margin-inline: -18px; }
  .hero-stage { min-height: 700px; align-items: flex-end; }
  .hero-content { width: auto; margin: 0 22px 176px; }
  .hero-content h1 { font-size: clamp(52px, 16vw, 74px); }
  .hero-copy { font-size: 14px; }
  .hero-actions { align-items: stretch; flex-direction: column; }
  .hero-button { width: 100%; }
  .hero-metrics { left: 22px; right: 22px; bottom: 54px; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; padding: 18px 0 0; border-left: 0; border-top: 1px solid rgba(247, 245, 239, .22); }
  .hero-metrics dt { font-size: 8px; }
  .hero-metrics dd { font-size: 20px; }
  .hero-index { display: none; }
  .capabilities,
  .workflow-panel,
  .current-panel { margin-inline: 18px; }
  .capabilities { padding: 64px 0 58px; }
  .capability-grid { grid-template-columns: 1fr; }
  .capability-card { min-height: 420px; }
  .workflow-panel,
  .current-panel { padding: 24px 18px 26px; }
}

@media (prefers-reduced-motion: reduce) {
  .hero-image,
  .hero-content,
  .hero-metrics { animation: none; }
  .capability-card img { transition: none; }
}
</style>
