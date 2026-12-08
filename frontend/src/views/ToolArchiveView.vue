<script setup>
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { api } from '../api'
import WuxiaIcon from '../components/WuxiaIcon.vue'

const since = '2026-12-07T'
const demo = {
  tools: [
    { id: 14, code: 'T-014', name: '硬质合金外圆车刀', equipment_code: null, status: 'changed', status_display: '已换下', wear_ratio: 0.864, threshold: 0.78, used_minutes: 216, life_minutes: 250, remaining_minutes: 34, created_at: since + '08:00:00+08:00', alarm_at: since + '13:24:00+08:00' },
    { id: 21, code: 'T-021', name: '内孔镗刀', equipment_code: 'CNC-02', status: 'pending_change', status_display: '待换', wear_ratio: 0.812, threshold: 0.78, used_minutes: 195, life_minutes: 240, remaining_minutes: 45, created_at: since + '08:15:00+08:00', alarm_at: since + '14:03:00+08:00' },
    { id: 33, code: 'T-033', name: '外螺纹车刀', equipment_code: 'CNC-05', status: 'in_use', status_display: '在机', wear_ratio: 0.426, threshold: 0.78, used_minutes: 94, life_minutes: 220, remaining_minutes: 126, created_at: since + '08:30:00+08:00' },
    { id: 47, code: 'T-047', name: '硬质合金外圆车刀', equipment_code: 'CNC-03', status: 'in_use', status_display: '在机', wear_ratio: 0.042, threshold: 0.78, used_minutes: 11, life_minutes: 250, remaining_minutes: 239, created_at: since + '08:00:00+08:00' },
  ],
  changes: [
    { id: 1, old_tool: 14, new_tool: 47, new_tool_code: 'T-047', equipment_code: 'CNC-03', old_wear: 0.864, change_task_no: 'TC-CNC-03-T-047', return_task_no: 'RT-CNC-03-T-014', created_at: since + '13:29:00+08:00', completed_at: since + '13:47:00+08:00' },
  ],
  tasks: [
    { task_no: 'TC-CNC-03-T-047', status_display: '已完成', assigned_agv_detail: { code: 'AGV-02' }, pickup_node_detail: { name: '刀具库' }, dropoff_node_detail: { name: '车床 CNC-03' }, completed_at: since + '13:40:00+08:00' },
    { task_no: 'RT-CNC-03-T-014', status_display: '已完成', assigned_agv_detail: { code: 'AGV-04' }, pickup_node_detail: { name: '车床 CNC-03' }, dropoff_node_detail: { name: '旧刀回收站' }, completed_at: since + '14:02:00+08:00' },
  ],
}

const mode = ref('demo')
const local = ref({ tools: [], changes: [], tasks: [] })
const loading = ref(false)
const error = ref('')
const query = ref('')
const filter = ref('all')
const selectedId = ref(null)
const transportOnly = ref(false)
const data = computed(() => mode.value === 'demo' ? demo : local.value)
const tools = computed(() => {
  const term = query.value.trim().toLowerCase()
  return data.value.tools.filter((tool) =>
    (filter.value === 'all' || tool.status === filter.value) &&
    [tool.code, tool.name, tool.equipment_code].some((value) => value?.toLowerCase().includes(term)),
  )
})
const selected = computed(() => tools.value.find((tool) => tool.id === selectedId.value) || tools.value[0])
const changes = computed(() => data.value.changes.filter((change) =>
  change.old_tool === selected.value?.id || change.new_tool === selected.value?.id,
))
const tasksByNumber = computed(() => new Map(data.value.tasks.map((task) => [task.task_no, task])))
const shipments = computed(() => {
  const jobs = []
  for (const change of changes.value) {
    if (change.old_tool === selected.value?.id && change.return_task_no) {
      jobs.push({ number: change.return_task_no, label: '旧刀回收', task: tasksByNumber.value.get(change.return_task_no) })
    }
    if (change.change_task_no) {
      jobs.push({ number: change.change_task_no, label: '新刀配送', task: tasksByNumber.value.get(change.change_task_no) })
    }
  }
  return jobs
})
const featuredShipment = computed(() => shipments.value.find((job) => job.label === '旧刀回收') || shipments.value[0])
const machine = computed(() => selected.value?.equipment_code || changes.value.find((change) => change.equipment_code)?.equipment_code)

const dateFormat = new Intl.DateTimeFormat('zh-CN', { month: '2-digit', day: '2-digit' })
const timeFormat = new Intl.DateTimeFormat('zh-CN', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const percent = (ratio) => (Number(ratio) * 100).toFixed(1)
const marker = (ratio) => Math.max(0, Math.min(100, Number(ratio) * 100))
const overThreshold = (tool) => tool.wear_ratio >= tool.threshold
const statusLabel = (tool) => tool.status === 'in_use' && !tool.equipment_code ? '待装夹' : tool.status_display
const statusTone = (tool) => tool.status === 'pending_change' ? 'warning' : tool.status === 'in_use' ? 'green' : 'blue'

const events = computed(() => {
  const tool = selected.value
  if (!tool) return []
  const entries = [{ key: 'created', at: tool.created_at, label: '刀具建档', detail: tool.code, tone: 'muted' }]
  if (tool.alarm_at) {
    entries.push({ key: 'alarm', at: tool.alarm_at, label: '磨损预警', detail: `换刀阈值 ${percent(tool.threshold)}%`, tone: 'warning' })
  }
  for (const change of changes.value) {
    const removed = change.old_tool === tool.id
    if (change.completed_at) {
      entries.push({
        key: `change-${change.id}`, at: change.completed_at, label: removed ? '旧刀下机' : '新刀装机',
        detail: removed
          ? [change.equipment_code, `下机磨损 ${percent(change.old_wear)}%`, change.new_tool_code && `换上 ${change.new_tool_code}`].filter(Boolean).join(' · ')
          : change.equipment_code,
        tone: 'blue',
      })
    } else {
      entries.push({ key: `change-${change.id}`, at: change.created_at, label: '已发起换刀', detail: change.equipment_code, tone: 'warning' })
    }
  }
  for (const job of shipments.value) {
    const task = job.task
    const at = task?.completed_at || task?.started_at || task?.created_at
    if (at) {
      entries.push({
        key: job.number, at, label: `${job.label} · ${task.status_display}`,
        detail: [task.assigned_agv_detail?.code, job.number].filter(Boolean).join(' · '),
        tone: 'blue', transport: true,
      })
    }
  }
  return entries
    .filter((entry) => entry.at && (!transportOnly.value || entry.transport))
    .sort((a, b) => Date.parse(b.at) - Date.parse(a.at))
})

async function loadLocal() {
  if (loading.value) return
  loading.value = true
  error.value = ''
  try {
    local.value = await api.toolArchive()
  } catch {
    error.value = '读取本地刀具档案失败，请重试。'
  } finally {
    loading.value = false
  }
}

function switchMode(next) {
  if (mode.value === next) return
  mode.value = next
  selectedId.value = null
  query.value = ''
  filter.value = 'all'
  transportOnly.value = false
  if (next === 'local') loadLocal()
}
</script>

<template>
  <section class="archive" aria-label="刀具档案">
    <div class="archive-content">
      <div class="archive-toolbar">
        <div class="segments" role="group" aria-label="档案数据来源">
          <button type="button" :aria-pressed="mode === 'demo'" @click="switchMode('demo')">演示档案</button>
          <button type="button" :aria-pressed="mode === 'local'" @click="switchMode('local')">本地档案</button>
        </div>
        <button v-if="mode === 'local'" type="button" class="btn btn-sm" :disabled="loading" @click="loadLocal">
          {{ loading ? '读取中…' : '刷新数据' }}
        </button>
      </div>

      <div v-if="mode === 'local' && error" role="alert" class="notice">{{ error }}</div>
      <div class="archive-layout">
        <aside class="archive-card inventory" aria-labelledby="inventory-title">
          <div class="panel-heading">
            <h2 id="inventory-title">刀具清单</h2><span class="count">{{ tools.length }}</span>
          </div>
          <div class="inventory-controls">
            <input v-model="query" type="search" aria-label="搜索刀具" placeholder="搜索编号、名称或机床" />
            <select v-model="filter" aria-label="筛选刀具状态">
              <option value="all">全部状态</option>
              <option value="in_use">在机或待装夹</option>
              <option value="pending_change">待换</option>
              <option value="changed">已换下</option>
              <option value="retired">已报废</option>
            </select>
          </div>
          <nav class="inventory-list" aria-label="刀具清单">
            <button v-for="tool in tools" :key="tool.id" type="button" class="tool-item" :aria-current="selected?.id === tool.id ? 'true' : undefined" @click="selectedId = tool.id">
              <span class="tool-icon"><WuxiaIcon name="insert" /></span>
              <span class="tool-item-copy"><strong>{{ tool.code }}</strong><small>{{ tool.name || '未命名刀具' }}</small></span>
              <span class="tool-item-meta"><span class="status" :class="statusTone(tool)">{{ statusLabel(tool) }}</span><small>{{ percent(tool.wear_ratio) }}%</small></span>
            </button>
            <InkEmptyState v-if="!tools.length" image="inspection" :title="loading ? '正在读取刀具…' : error || '没有符合条件的刀具'" compact />
          </nav>
        </aside>

        <div v-if="selected" class="archive-detail" aria-live="polite">
          <section class="archive-card summary" aria-labelledby="selected-title">
            <div class="tool-blueprint" aria-hidden="true"><div class="insert-body"><i></i></div></div>
            <div class="summary-copy">
              <h2 id="selected-title">{{ selected.code }} <span class="status" :class="statusTone(selected)">{{ statusLabel(selected) }}</span></h2>
              <p>{{ selected.name || '未命名刀具' }}</p>
              <dl class="readings">
                <div><dt>{{ selected.equipment_code ? '当前机床' : '记录机床' }}</dt><dd>{{ machine || '暂无' }}</dd></div>
                <div><dt>累计切削</dt><dd>{{ Math.round(selected.used_minutes) }}<small> / {{ Math.round(selected.life_minutes) }} min</small></dd></div>
                <div><dt>剩余寿命</dt><dd>{{ Math.round(selected.remaining_minutes) }} <small>min</small></dd></div>
              </dl>
            </div>
            <div class="wear">
              <div class="wear-heading">
                <h3>磨损率 <strong :class="{ 'wear-warning': overThreshold(selected) }">{{ percent(selected.wear_ratio) }}%</strong></h3>
                <span>换刀阈值 {{ percent(selected.threshold) }}%</span>
              </div>
              <div class="wear-scale" aria-hidden="true">
                <div class="wear-fill" :class="{ 'wear-fill-warning': overThreshold(selected) }" :style="{ width: marker(selected.wear_ratio) + '%' }"></div>
                <i :style="{ left: marker(selected.threshold) + '%' }"></i>
              </div>
              <div class="scale-labels" aria-hidden="true"><span>0%</span><span>25</span><span>50</span><span>75</span><span>100%</span></div>
            </div>
          </section>

          <div class="history-layout">
            <section class="archive-card history" aria-labelledby="history-title">
              <div class="panel-heading">
                <h2 id="history-title">履历时间线</h2>
                <div class="segments" role="group" aria-label="履历类型">
                  <button type="button" :aria-pressed="!transportOnly" @click="transportOnly = false">全部</button>
                  <button type="button" :aria-pressed="transportOnly" @click="transportOnly = true">仅运输</button>
                </div>
              </div>
              <ol v-if="events.length" class="timeline" :key="selected.id">
                <li v-for="event in events" :key="event.key">
                  <time :datetime="event.at"><small>{{ dateFormat.format(new Date(event.at)) }}</small>{{ timeFormat.format(new Date(event.at)) }}</time>
                  <i :class="event.tone" aria-hidden="true"></i>
                  <div><strong>{{ event.label }}</strong><p v-if="event.detail">{{ event.detail }}</p></div>
                </li>
              </ol>
              <InkEmptyState v-else :image="transportOnly ? 'dispatch' : 'orders'" :title="transportOnly ? '暂无运输记录' : '暂无履历记录'" compact />
            </section>

            <section class="archive-card transport" aria-labelledby="transport-title">
              <div class="panel-heading"><h2 id="transport-title">AGV 运输</h2></div>
              <div v-if="featuredShipment" class="transport-body">
                <div class="transport-heading">
                  <div><span>{{ featuredShipment.label }}</span><strong>{{ featuredShipment.task?.assigned_agv_detail?.code || '待分配' }}</strong></div>
                  <span v-if="featuredShipment.task" class="status" :class="featuredShipment.task.completed_at ? 'green' : 'blue'">{{ featuredShipment.task.status_display }}</span>
                </div>
                <dl v-if="featuredShipment.task" class="transport-route">
                  <div><dt>起点</dt><dd>{{ featuredShipment.task.pickup_node_detail?.name || '暂无' }}</dd></div>
                  <div><dt>终点</dt><dd>{{ featuredShipment.task.dropoff_node_detail?.name || '暂无' }}</dd></div>
                </dl>
                <InkEmptyState v-else image="dispatch" title="暂无该任务的运输明细" compact />
                <p class="shipment-number">{{ featuredShipment.number }}</p>
                <RouterLink v-if="mode === 'local'" class="back-link" to="/tasks">查看运输任务 ↗</RouterLink>
              </div>
              <InkEmptyState v-else image="dispatch" title="这把刀具暂无运输任务" compact />
            </section>
          </div>
        </div>
        <InkEmptyState v-else class="archive-card" image="inspection" :title="loading ? '正在读取档案…' : '选择一把刀具查看档案'" />
      </div>
    </div>
  </section>
</template>

<style scoped>
.archive h2, .archive h3, .archive p, .archive dl, .archive dd { margin: 0; }
.archive button, .archive input, .archive select { border-radius: var(--radius-sm); }
.archive-toolbar, .segments { display: flex; align-items: center; }
.archive-toolbar { justify-content: space-between; flex-wrap: wrap; gap: 9px; margin-bottom: 12px; }
.tool-icon { display: grid; place-items: center; width: 34px; height: 34px; border: 1px solid var(--line); border-radius: var(--radius-sm); background: var(--fill-1); color: var(--cyan); }
.segments { gap: 2px; padding: 3px; border: 1px solid var(--line); border-radius: 8px; background: var(--field-bg); }
.segments button { white-space: nowrap; padding: 5px 10px; border: 0; background: transparent; color: var(--muted); font-size: 12px; }
.segments button[aria-pressed="true"] { background: var(--ink-primary); color: var(--ink-on-primary); }
.back-link { color: var(--cyan); text-decoration: none; white-space: nowrap; font-size: 13px; }
.back-link:hover { text-decoration: underline; }
.archive-layout { display: grid; grid-template-columns: minmax(245px, 295px) minmax(0, 1fr); gap: 18px; align-items: start; }
.archive-card { background: var(--panel); border: 1px solid var(--line); border-radius: 12px; min-width: 0; }
.panel-heading { min-height: 57px; display: flex; align-items: center; gap: 12px; justify-content: space-between; padding: 12px 19px; border-bottom: 1px solid var(--line); }
.panel-heading h2 { font: 700 16px var(--font-ink); }
.count { color: var(--muted); font-family: Consolas, monospace; }
.inventory-controls { display: grid; gap: 8px; padding: 14px; }
.inventory-controls input, .inventory-controls select { min-width: 0; border: 1px solid var(--line); background: var(--field-bg); padding: 8px 10px; color: var(--text); }
.inventory-controls input::placeholder { color: var(--muted); }
.inventory-list { display: grid; gap: 6px; padding: 0 10px 12px; }
.tool-item { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; align-items: center; gap: 9px; width: 100%; border: 1px solid transparent; background: transparent; color: var(--text); text-align: left; padding: 10px 8px; }
.tool-item:hover { background: var(--nav-hover-bg); }
.tool-item[aria-current="true"] { background: var(--nav-active-bg); border-color: var(--nav-active-line); box-shadow: inset 3px 0 var(--ink-seal); }
.tool-item-copy, .tool-item-meta { display: grid; gap: 4px; }
.tool-item-meta { justify-items: end; }
.tool-item strong, .tool-item-meta small { font-family: Consolas, "Segoe UI", monospace; letter-spacing: .035em; }
.tool-item small { color: var(--muted); font-size: 12px; }
.tool-item-copy small { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.status { display: inline-flex; align-items: center; width: max-content; padding: 3px 7px; border-radius: 5px; color: var(--cyan); background: var(--accent-tint-weak); font-size: 11px; line-height: 1.35; white-space: nowrap; font-weight: 600; letter-spacing: 0; }
.status.warning { color: var(--amber); background: var(--tint-amber); }
.status.green { color: var(--green); background: var(--tint-green); }
.archive-detail { display: grid; gap: 17px; min-width: 0; }
.summary { isolation: isolate; position: relative; overflow: hidden; padding: 25px 25px 18px; background: linear-gradient(113deg, var(--glass), var(--ink-toned)); }
.summary-copy { position: relative; }
.summary h2 { display: flex; align-items: center; flex-wrap: wrap; gap: 12px; font: 700 clamp(34px, 5vw, 56px)/1 Consolas, monospace; letter-spacing: -.05em; }
.summary p { margin-top: 6px; color: var(--text-soft); font-size: 16px; }
.readings { display: flex; flex-wrap: wrap; gap: 10px 32px; padding-top: 24px; }
.readings dt { color: var(--muted); font-size: 12px; }
.readings dd { margin-top: 2px; font: 600 20px/1.4 Consolas, "Segoe UI", monospace; }
.readings dd small { color: var(--muted); font-size: 12px; }
.tool-blueprint {
  display: grid; place-items: center; position: absolute; z-index: -1; right: 7%; top: 6px; width: 210px; height: 170px;
  background-image: linear-gradient(var(--hairline) 1px, transparent 1px), linear-gradient(90deg, var(--hairline) 1px, transparent 1px);
  background-size: 14px 14px;
  mask-image: radial-gradient(ellipse, black 55%, transparent 78%);
}
.tool-blueprint::before { content: ""; position: absolute; width: 142px; height: 142px; border: 1px dashed var(--line-strong); border-radius: 50%; }
.insert-body {
  display: grid; place-items: center; width: 107px; height: 122px; transform: rotate(22deg);
  clip-path: polygon(48% 0, 55% 3%, 98% 47%, 100% 54%, 57% 98%, 49% 100%, 3% 55%, 0 49%, 45% 3%);
  background: linear-gradient(145deg, #e1ddcb 4%, #99a18e 23%, #51675b 46%, #8fa28c 53%, #24392f 100%);
}
.insert-body::before { content: ""; position: absolute; inset: 6px 7px; z-index: -1; background: linear-gradient(150deg, #839787, #30463a 55%, #627566); clip-path: inherit; }
.insert-body i { width: 30px; height: 30px; border: 4px solid #b7bfad; border-radius: 50%; background: #22332a; box-shadow: 0 0 0 3px #536d5b, inset 0 3px 6px #0008; }
.wear { position: relative; margin-top: 21px; padding-top: 11px; border-top: 1px solid var(--line); }
.wear-heading { display: flex; align-items: baseline; justify-content: space-between; gap: 6px; margin-bottom: 10px; }
.wear-heading h3, .wear-heading span { color: var(--muted); font-size: 12px; font-weight: 500; }
.wear-heading strong { margin-left: 8px; color: var(--cyan); font: 700 22px Consolas, monospace; }
.wear-heading .wear-warning { color: var(--amber); }
.wear-scale { position: relative; height: 11px; border-radius: 3px; background: var(--track-bg); }
.wear-fill { height: 100%; border-radius: 3px; background: var(--cyan); }
.wear-fill-warning { background: linear-gradient(90deg, var(--cyan), var(--amber)); }
.wear-scale i { position: absolute; top: -4px; height: 19px; width: 2px; background: var(--amber); }
.scale-labels { display: flex; justify-content: space-between; margin-top: 6px; color: var(--muted); font: 11px Consolas, monospace; }
.history-layout { display: grid; grid-template-columns: minmax(0, 1fr) minmax(240px, .68fr); gap: 17px; align-items: start; }
.timeline { list-style: none; padding: 0 19px 8px; margin: 0; }
.timeline li { display: grid; grid-template-columns: 55px 12px minmax(0, 1fr); gap: 12px; position: relative; padding: 12px 0; }
.timeline li + li { border-top: 1px solid var(--hairline); }
.timeline time { display: grid; align-content: start; color: var(--text-soft); font: 13px/1.3 Consolas, monospace; }
.timeline small { color: var(--muted); font-size: 10px; }
.timeline i { position: relative; width: 9px; height: 9px; margin-top: 6px; border-radius: 50%; background: var(--muted); }
.timeline i.blue { background: var(--cyan); }
.timeline i.warning { background: var(--amber); }
.timeline li:not(:last-child) i::after { content: ""; position: absolute; top: 12px; left: 4px; height: 37px; border-left: 1px solid var(--line-strong); }
.timeline strong { font-weight: 600; }
.timeline p { color: var(--muted); font-size: 12px; overflow-wrap: anywhere; }
.transport-body { padding: 15px 19px 18px; }
.transport-heading { display: flex; align-items: start; justify-content: space-between; gap: 8px; }
.transport-heading div { display: grid; gap: 3px; }
.transport-heading div span, .transport-route dt { color: var(--muted); font-size: 12px; }
.transport-heading strong { color: var(--cyan); font: 700 26px Consolas, monospace; }
.transport-route { display: grid; gap: 14px; margin-top: 16px !important; border-left: 1px solid var(--line-strong); padding-left: 13px; }
.transport-route div { position: relative; }
.transport-route div::before { content: ""; position: absolute; top: 7px; left: -17px; border: 1px solid var(--cyan); background: var(--panel); width: 7px; height: 7px; border-radius: 50%; }
.transport-route dd { color: var(--text); font-weight: 600; }
.shipment-number { margin: 14px 0 7px !important; color: var(--muted); font: 12px Consolas, monospace; overflow-wrap: anywhere; }
.notice { margin-bottom: 13px; padding: 16px 19px; border: 1px solid var(--tint-amber-line); border-radius: 8px; color: var(--amber); }
@media (max-width: 1020px) {
  .history-layout { grid-template-columns: minmax(0, 1fr); }
  .tool-blueprint { right: 1%; opacity: .58; }
}
@media (max-width: 680px) {
  .archive-layout { grid-template-columns: minmax(0, 1fr); }
  .inventory-controls { grid-template-columns: minmax(0, 1fr) minmax(105px, auto); }
  .inventory-list { max-height: 180px; overflow: auto; }
  .summary { padding: 19px 15px 14px; }
  .summary h2 { font-size: 39px; }
  .tool-blueprint { opacity: .26; }
  .readings { gap: 10px 19px; }
}
</style>
