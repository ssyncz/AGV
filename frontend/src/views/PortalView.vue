<script setup>
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, ref } from 'vue'
import { RouterLink } from 'vue-router'
import WuxiaIcon from '../components/WuxiaIcon.vue'

const props = defineProps({
  tasks: { type: Array, default: () => [] },
  loading: Boolean,
})

const leg = ref('tool_change')
const taskId = ref(null)
const journeyTitle = ref(null)
const journeyTasks = computed(() => props.tasks.filter((task) => task.biz_type === leg.value))
const task = computed(() => journeyTasks.value.find((item) => item.id === taskId.value)
  || journeyTasks.value.find((item) => ['assigned', 'in_progress', 'pending'].includes(item.status))
  || journeyTasks.value[0])
const returning = computed(() => leg.value === 'tool_return')
const journeyLabel = computed(() => returning.value ? '旧刀回收' : '新刀配送')
function selectLeg(value) {
  leg.value = value
  taskId.value = null
}

function showJourney() {
  const heading = journeyTitle.value
  if (!heading) return
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches
  heading.focus({ preventScroll: true })
  heading.scrollIntoView({ behavior: reducedMotion ? 'instant' : 'smooth', block: 'start' })
}

const modules = [
  { path: '/dashboard', label: '生产总览', icon: 'fan', group: '运营', tint: 'blue', hot: ['总览', '看板', '首页'] },
  { path: '/work-orders', label: '生产工单', icon: 'scroll', group: '运营', tint: 'indigo', hot: ['工单', '排产', '主线'] },
  { path: '/alerts', label: '告警中心', icon: 'bell', group: '运营', tint: 'rose', hot: ['告警', '异常', '处置'] },

  { path: '/dispatch', label: '调度中心', icon: 'dart', group: '生产执行', tint: 'teal', hot: ['调度', 'AGV', '协同'] },
  { path: '/tasks', label: '运输任务', icon: 'cart', group: '生产执行', tint: 'cyan', hot: ['任务', '运输', '路线'] },
  { path: '/map', label: '地图监控', icon: 'compass', group: '生产执行', tint: 'emerald', hot: ['地图', '定位', '路线'] },
  { path: '/plans', label: '生产计划', icon: 'calendar', group: '生产执行', tint: 'amber', hot: ['计划', '排程', '预测'] },

  { path: '/agvs', label: 'AGV 管理', icon: 'wheel', group: '资源与质量', tint: 'sky', hot: ['车辆', '电量', '载重'] },
  { path: '/equipment', label: '设备监测', icon: 'insert', group: '资源与质量', tint: 'violet', hot: ['设备', '振动', '磨损'] },
  { path: '/vision', label: '视觉质检', icon: 'lens', group: '资源与质量', tint: 'fuchsia', hot: ['质检', '缺陷', '图像'] },

  { path: '/forecast', label: '订单预测', icon: 'abacus', group: '计划与系统', tint: 'orange', hot: ['预测', '需求', '模型'] },
  { path: '/master-data', label: '主数据管理', icon: 'book', group: '计划与系统', tint: 'slate', hot: ['编码', '档案', '站点'] },
]

const groups = ['全部', '运营', '生产执行', '资源与质量', '计划与系统']
const activeGroup = ref('全部')
const keyword = ref('')

const filtered = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  return modules.filter((m) => {
    const inGroup = activeGroup.value === '全部' || m.group === activeGroup.value
    const inKey = !k
      || m.label.toLowerCase().includes(k)
      || m.hot.some((h) => h.toLowerCase().includes(k))
    return inGroup && inKey
  })
})

const countByGroup = (g) => (g === '全部' ? modules.length : modules.filter((m) => m.group === g).length)

const promos = [
  { to: '/work-orders', title: '工单主线', tint: 'promo-teal', image: '/ink-work-orders.webp' },
  { to: '/vision', title: '视觉质检', tint: 'promo-violet', image: '/ink-inspection.webp' },
  { to: '/forecast', title: '订单预测', tint: 'promo-amber', icon: 'abacus' },
]
</script>

<template>
  <div class="portal">
    <section class="ink-banner" aria-labelledby="ink-title">
      <img class="ink-art" src="/dao-jian-wuxia-banner.webp" alt="" fetchpriority="high" />
      <div class="ink-content">
        <div class="ink-title-row">
          <h2 id="ink-title">刀剑如梦</h2>
          <span class="ink-seal" aria-hidden="true"><i></i></span>
        </div>
        <p>车床刀具运维与 AGV 调度</p>
        <button type="button" class="ink-entry" @click="showJourney">
          查看刀具运输 <span aria-hidden="true">↓</span>
        </button>
        <RouterLink class="ink-entry ink-entry-secondary" to="/presentation">
          异常闭环演示
        </RouterLink>
      </div>
    </section>

    <section class="journey" aria-labelledby="journey-title">
      <header class="journey-head">
        <h2 id="journey-title" ref="journeyTitle" tabindex="-1">刀具运输</h2>
        <div class="journey-tabs" role="group" aria-label="运输类型">
          <button type="button" :aria-pressed="!returning" @click="selectLeg('tool_change')">新刀配送</button>
          <button type="button" :aria-pressed="returning" @click="selectLeg('tool_return')">旧刀回收</button>
        </div>
      </header>

      <div v-if="task" class="journey-task" :class="{ returning }">
        <div class="journey-task-heading">
          <div class="journey-task-top">
            <strong class="journey-cargo">{{ task.cargo_name }}</strong>
            <span class="journey-status">{{ task.status_display }}</span>
          </div>
          <div>
            <label v-if="journeyTasks.length > 1" class="task-picker">
              <span>运输任务</span>
              <select :value="task.id" @change="taskId = Number($event.target.value)">
                <option v-for="item in journeyTasks" :key="item.id" :value="item.id">{{ item.task_no }}</option>
              </select>
            </label>
            <p v-else class="journey-id">{{ task.task_no }}</p>
          </div>
        </div>
        <dl class="journey-stops">
          <div><dt>起点 · {{ returning ? '换刀工位' : '刀具库' }}</dt><dd>{{ task.pickup_node_detail?.name || '暂无站点' }}</dd></div>
          <div><dt>终点 · {{ returning ? '旧刀回收点' : '换刀工位' }}</dt><dd>{{ task.dropoff_node_detail?.name || '暂无站点' }}</dd></div>
          <div><dt>执行车辆</dt><dd>{{ task.assigned_agv_detail?.code || '待分配' }}</dd></div>
        </dl>
      </div>
      <p v-else class="journey-note">{{ loading ? '正在查询运输任务…' : `暂无${journeyLabel}任务。` }}</p>
      <div class="journey-actions">
        <RouterLink to="/tasks">查看运输任务 <span aria-hidden="true">↗</span></RouterLink>
        <RouterLink to="/tool-archive">刀具档案 <span aria-hidden="true">↗</span></RouterLink>
      </div>
    </section>

    <div class="portal-tools">
      <h2>功能入口</h2>
      <input v-model="keyword" type="search" aria-label="搜索功能" placeholder="搜索功能，例如 工单、缺陷、预测" />
    </div>
    <div class="body">
      <aside class="rail">
        <div class="rail-title">功能分类</div>
        <button v-for="g in groups" :key="g"
                class="rail-item" :class="{ active: activeGroup === g }"
                @click="activeGroup = g">
          <span>{{ g }}</span><em>{{ countByGroup(g) }}</em>
        </button>
      </aside>

      <section class="grid-area" aria-label="功能模块">
        <div v-if="filtered.length" class="cards">
          <RouterLink v-for="m in filtered" :key="m.path" :to="m.path" class="card" :class="`tint-${m.tint}`">
            <span class="stripe"></span>
            <div class="card-top">
              <span class="card-icon"><WuxiaIcon :name="m.icon" /></span>
              <span class="card-group">{{ m.group }}</span>
            </div>
            <div class="card-title">{{ m.label }}</div>
            <div class="card-foot">
              <span class="card-hint">进入 →</span>
              <span class="card-tag">{{ m.hot[0] }}</span>
            </div>
          </RouterLink>
        </div>
        <InkEmptyState v-else title="没有匹配的模块">
          <button class="btn btn-sm" @click="keyword = ''; activeGroup = '全部'">重置筛选</button>
        </InkEmptyState>
      </section>

      <aside class="side">
        <RouterLink v-for="p in promos" :key="p.to" :to="p.to" class="promo" :class="[p.tint, { 'promo-illustrated': p.image }]">
          <img v-if="p.image" class="promo-art" :src="p.image" alt="" loading="lazy" />
          <span class="promo-title">{{ p.title }}</span>
          <span v-if="p.icon" class="promo-icon"><WuxiaIcon :name="p.icon" /></span>
        </RouterLink>

        <section class="side-card">
          <div class="side-title">快捷操作</div>
          <RouterLink class="quick" :to="{ path: '/work-orders', query: { view: 'create' } }"><WuxiaIcon name="scroll" /> 新建生产工单</RouterLink>
          <RouterLink class="quick" to="/dispatch"><WuxiaIcon name="dart" /> 发起一次调度</RouterLink>
          <RouterLink class="quick" to="/vision"><WuxiaIcon name="lens" /> 上传缺陷图片</RouterLink>
        </section>
      </aside>
    </div>
  </div>
</template>

<style scoped>
.portal { display: grid; gap: 18px; }

.ink-banner {
  isolation: isolate;
  position: relative;
  display: flex;
  align-items: center;
  min-height: clamp(240px, 22vw, 308px);
  overflow: hidden;
  padding: 30px clamp(25px, 5vw, 70px);
  border: 1px solid #cecbbd;
  border-radius: 16px;
  color: #172d26;
  background: #f2efe4;
  box-shadow: 0 9px 24px #293c2815;
}
.ink-art, .ink-banner::after { position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none; }
.ink-art { z-index: -2; object-fit: cover; object-position: center 29%; }
.ink-banner::after {
  content: "";
  z-index: -1;
  background: linear-gradient(90deg, #f4f0e5e8, #f4f0e55c 42%, transparent 66%);
}
.ink-title-row { display: flex; align-items: end; gap: 11px; }
.ink-title-row h2 {
  margin: 0;
  color: #132e25;
  font-family: var(--font-brush);
  font-size: clamp(52px, 6.65vw, 99px);
  font-weight: 700;
  line-height: .98;
  letter-spacing: .045em;
  white-space: nowrap;
}
.ink-seal {
  flex: 0 0 auto; display: grid; place-items: center; width: 25px; height: 25px; margin-bottom: 5px;
  border: 1px solid #993c31; border-radius: 3px; color: #993c31;
}
.ink-seal i { width: 10px; height: 10px; border: 1.5px solid currentColor; transform: rotate(45deg); }
.ink-content p {
  margin: 14px 0 0;
  color: #334c40;
  font-size: clamp(12px, 1.15vw, 16px);
  font-weight: 600;
  letter-spacing: .07em;
}
.ink-entry {
  display: inline-flex; align-items: center; gap: 13px; margin-top: 23px; padding: 9px 14px;
  border: 1px solid #1c4939; border-radius: 6px; background: #285342; color: #fff9e9;
  font-size: 13px; font-weight: 650;
}
.ink-entry:hover { background: #193d30; }
.ink-entry:focus-visible { outline: 2px solid #244d40; outline-offset: 3px; }
.ink-entry-secondary { margin-left: 8px; text-decoration: none; background: rgba(255, 250, 238, 0.76); color: #285342; }
.ink-entry-secondary:hover { background: #fffaf0; color: #1f4436; }

.journey {
  padding: 18px 23px;
  border: 1px solid var(--line);
  background: var(--glass);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow);
}
.journey-head { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 12px; padding-bottom: 14px; }
.journey-head h2, .portal-tools h2 {
  margin: 0;
  color: var(--text);
  font: 700 clamp(19px, 2.2vw, 25px)/1.2 var(--font-kai);
  letter-spacing: .04em;
}
.journey-head h2 { scroll-margin-top: 110px; }
.journey-tabs { display: flex; gap: 3px; padding: 3px; border: 1px solid var(--line); border-radius: var(--radius-sm); background: var(--fill-1); }
.journey-tabs button {
  padding: 6px 12px; color: var(--text); border: 0; border-radius: 3px;
  background: transparent; font-size: 13px; white-space: nowrap;
}
.journey-tabs button[aria-pressed="true"] { color: var(--ink-on-primary); background: var(--ink-primary); }
.journey-task {
  --task-mark: var(--cyan);
  display: grid; grid-template-columns: minmax(185px, .85fr) minmax(0, 1.5fr); gap: 16px;
  padding: 14px;
  border: 1px solid var(--line);
  border-left: 3px solid var(--task-mark);
  border-radius: var(--radius-sm);
  background: var(--fill-1);
}
.journey-task.returning { --task-mark: var(--ink-seal); }
.journey-task-heading, .task-picker { display: grid; gap: 5px; min-width: 0; }
.journey-task-top { display: flex; align-items: center; flex-wrap: wrap; gap: 5px 8px; }
.journey-cargo { font-size: 14px; overflow-wrap: anywhere; }
.journey-status {
  padding: 2px 6px; border: 1px solid var(--line); border-radius: 4px;
  color: var(--task-mark); font-size: 11px; font-weight: 650;
}
.journey-id, .task-picker { margin: 0; color: var(--muted); font-size: 12px; overflow-wrap: anywhere; }
.journey-id { font-family: var(--font-mono); }
.task-picker select {
  min-width: 0; width: 100%; padding: 4px 7px; border: 1px solid var(--field-border); border-radius: 4px;
  background: var(--field-bg); color: var(--text); font-family: var(--font-mono);
}
.journey-stops { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); align-items: center; gap: 12px; margin: 0; }
.journey-stops div { border-left: 1px solid var(--line); padding-left: 12px; }
.journey-stops dt { color: var(--muted); font-size: 12px; }
.journey-stops dd { margin: 3px 0 0; font-size: 13px; font-weight: 650; overflow-wrap: anywhere; }
.journey-note { margin: 0 0 10px; color: var(--muted); font-size: 13px; }
.journey-actions { display: flex; flex-wrap: wrap; gap: 7px 20px; padding-top: 11px; font-size: 13px; }
.journey-actions a { color: var(--link-fg); text-underline-offset: 3px; }
.portal-tools { display: flex; align-items: center; justify-content: space-between; gap: 14px; margin-top: 2px; }
.portal-tools input {
  width: min(335px, 65%); padding: 8px 10px; border-radius: var(--radius-sm); border: 1px solid var(--field-border);
  background: var(--field-bg); color: var(--text); font-size: 13px;
}
@media (max-width: 950px) {
  .journey-task { grid-template-columns: minmax(0, 1fr); }
  .journey-stops div { padding-left: 8px; }
}
@media (max-width: 560px) {
  .ink-banner { min-height: 228px; align-items: end; padding: 18px 13px; }
  .ink-art { object-position: 65% 42%; }
  .ink-banner::after { background: linear-gradient(90deg, #f4f0e5f5, #f4f0e5d4 38%, #f4f0e514 73%); }
  .ink-title-row { gap: 7px; }
  .ink-title-row h2 { font-size: clamp(37px, 11vw, 58px); }
  .ink-seal { width: 17px; height: 17px; margin-bottom: 2px; }
  .ink-seal i { width: 7px; height: 7px; }
  .ink-content p { margin-top: 10px; letter-spacing: .02em; }
  .ink-entry { margin-top: 15px; padding: 7px 9px; }
  .journey { padding: 11px; }
  .journey-stops { gap: 6px; }
  .journey-stops div:first-child { border-left: 0; padding-left: 0; }
  .journey-head h2 { scroll-margin-top: 85px; }
}

/* ================= 三栏 ================= */
.body { display: grid; grid-template-columns: 168px minmax(0, 1fr) 252px; gap: 18px; align-items: start; }

.rail {
  display: grid; gap: 3px; padding: 11px;
  background: var(--glass); border: 1px solid var(--line); border-radius: var(--radius);
  box-shadow: var(--shadow);
  position: sticky; top: 12px;
}
.rail-title { color: var(--faint); font-size: 10px; letter-spacing: .12em; padding: 4px 8px 7px; }
.rail-item {
  display: flex; align-items: center; justify-content: space-between; gap: 8px;
  padding: 8px 10px; border: 1px solid transparent; border-radius: 9px; background: transparent;
  color: var(--text-soft); font-size: 12px; text-align: left; cursor: pointer; transition: all 140ms ease;
}
.rail-item em { color: var(--faint); font-size: 10.5px; font-style: normal; font-variant-numeric: tabular-nums; }
.rail-item:hover { background: var(--nav-hover-bg); color: var(--text); }
.rail-item.active { background: var(--nav-active-bg); border-color: var(--nav-active-line); color: var(--nav-active-fg); font-weight: 650; box-shadow: var(--nav-active-shadow); }
.rail-item.active em { color: var(--nav-active-icon); }

/* ================= 卡片 ================= */
.cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(228px, 1fr)); gap: 14px; }
.card {
  position: relative; display: grid; gap: 6px; padding: 16px 16px 14px 18px;
  background: var(--glass); border: 1px solid var(--line); border-radius: 16px;
  text-decoration: none; overflow: hidden;
  box-shadow: var(--shadow);
  transition: transform 160ms ease, box-shadow 160ms ease, border-color 160ms ease, background 160ms ease;
}
.card::after {
  content: ""; position: absolute; right: -40px; bottom: -60px; width: 160px; height: 160px; border-radius: 50%;
  background: radial-gradient(circle, var(--tint) 0%, transparent 68%); opacity: .16; pointer-events: none;
  transition: opacity 160ms ease;
}
.card:hover { transform: translateY(-2px); border-color: color-mix(in srgb, var(--tint) 46%, var(--line)); box-shadow: var(--shadow-md); background: var(--card-bg); }
.card:hover::after { opacity: .28; }
.stripe { position: absolute; left: 0; top: 14px; bottom: 14px; width: 3px; border-radius: 0 3px 3px 0; background: var(--tint); opacity: .58; }
.card-top { display: flex; align-items: center; justify-content: space-between; }
.card-icon {
  display: grid; place-items: center; width: 36px; height: 36px; border-radius: 8px; font-size: 16px;
  background: var(--fill-1);
  border: 1px solid var(--line);
  color: var(--tint);
}
.card-group { color: var(--muted); font-size: 10px; padding: 3px 8px; border-radius: 999px; background: var(--fill-2); border: 1px solid var(--line); }
.card-title { margin-top: 6px; color: var(--text); font-size: 14.5px; font-weight: 650; }
.card-foot { display: flex; align-items: center; justify-content: space-between; margin-top: 14px; padding-top: 8px; border-top: 1px dashed var(--line); }
.card-hint { color: color-mix(in srgb, var(--tint) 70%, var(--text)); font-size: 11.5px; font-weight: 700; }
.card-tag { color: var(--faint); font-size: 10.5px; }

.tint-blue, .tint-sky { --tint: var(--blue); }
.tint-indigo, .tint-violet, .tint-fuchsia { --tint: var(--purple); }
.tint-rose { --tint: var(--red); }
.tint-teal, .tint-cyan, .tint-emerald { --tint: var(--cyan); }
.tint-amber, .tint-orange { --tint: var(--amber); }
.tint-slate { --tint: var(--muted); }

/* ================= 右栏彩色推荐 ================= */
.side { display: grid; gap: 12px; }
.promo {
  position: relative; display: flex; align-items: center; justify-content: space-between; gap: 10px;
  min-height: 82px; padding: 14px 16px; border-radius: 16px; text-decoration: none; overflow: hidden;
  border: 1px solid var(--line);
  box-shadow: var(--shadow);
  transition: transform 150ms ease, box-shadow 150ms ease, filter 150ms ease;
}
.promo:hover { transform: translateY(-2px); box-shadow: var(--shadow-md); border-color: var(--line-strong); }
.promo-title { position: relative; z-index: 1; color: var(--text); font: 700 16px var(--font-kai); letter-spacing: .035em; }
.promo-illustrated { min-height: 105px; }
.promo-art {
  position: absolute; inset: 0 0 0 auto; width: 72%; height: 100%;
  object-fit: cover; object-position: right center;
  mask-image: linear-gradient(90deg, transparent, #000 37%);
  mix-blend-mode: multiply;
  pointer-events: none;
}
:global(html[data-theme="dark"]) .promo-art { mix-blend-mode: normal; opacity: .68; }
.promo-icon {
  position: relative; z-index: 1; display: grid; place-items: center; width: 38px; height: 38px;
  border-radius: 11px; font-size: 17px; background: var(--glass); color: var(--cyan);
  border: 1px solid var(--line);
}
.promo-teal { background: var(--tint-green); }
.promo-violet { background: var(--tint-purple); }
.promo-amber { background: var(--tint-amber); }

.side-card { padding: 14px 16px; background: var(--glass); border: 1px solid var(--line); border-radius: 16px; display: grid; gap: 7px; box-shadow: var(--shadow); }
.side-title { color: var(--text); font-size: 12px; font-weight: 650; }
.quick { display: flex; align-items: center; gap: 6px; color: var(--link-fg); font-size: 11.5px; text-decoration: none; padding: 8px 10px; border-radius: 7px; background: var(--fill-2); border: 1px solid transparent; transition: all 140ms ease; }
.quick:hover { background: var(--accent-tint-weak); border-color: var(--accent-line); color: var(--text); }

/* ================= 响应式 ================= */
@media (max-width: 1280px) {
  .body { grid-template-columns: 150px minmax(0, 1fr); }
  .side { grid-column: 1 / -1; grid-template-columns: repeat(3, minmax(0, 1fr)); }
  .side-card { grid-column: 1 / -1; }
}
@media (max-width: 960px) {
  .body { grid-template-columns: 1fr; }
  .rail { position: static; }
  .rail-item { justify-content: flex-start; gap: 10px; }
}
@media (max-width: 560px) {
  .side { grid-template-columns: minmax(0, 1fr); }
}
</style>
