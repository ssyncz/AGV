<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { api } from '../api'
import StatusBadge from './StatusBadge.vue'

const props = defineProps({ step: { type: Object, required: true } })
const emit = defineEmits(['changed', 'close'])
const state = ref(null)
const busy = ref('')
const error = ref('')
const drawing = ref(null)
const revision = ref('')
const draft = ref([])
const measured = ref({})
const selected = ref(null)
const requestId = ref(null)
const plan = computed(() => state.value?.plan)
const reviewing = computed(() => plan.value?.status === 'draft')
const latest = computed(() => plan.value?.attempts?.[0])
const recents = computed(() => new Map((latest.value?.results || []).map(row => [row.id, row])))
const preview = computed(() => api.firstArticlePreview(props.step.id, plan.value?.version))
const selectedCandidate = computed(() => plan.value?.candidates.find(item => item.id === selected.value))
const tableRows = computed(() => reviewing.value ? draft.value : plan.value?.dimensions || [])
const formatValue = (value) => value === '' || value == null ? '—' : String(Number(value))

function apply(next) {
  const versionChanged = next.plan?.version !== plan.value?.version
  state.value = next
  if (!versionChanged) return
  selected.value = null
  measured.value = {}
  requestId.value = null
  draft.value = (next.plan?.candidates || []).filter(row => row.dimension).map(row => ({
    key: `source-${row.id}`, candidate_id: row.id, ...row.dimension,
  }))
}

async function run(action, callback, update = false) {
  if (busy.value) return
  busy.value = action
  error.value = ''
  try {
    apply(await callback())
    if (update) emit('changed')
  } catch (cause) {
    error.value = cause.message
  } finally {
    busy.value = ''
  }
}

const load = () => run('load', () => api.firstArticle(props.step.id))
onMounted(load)
watch(() => props.step.status, load)
watch(measured, () => { requestId.value = null }, { deep: true })

function upload(demo = false) {
  const body = new FormData()
  if (demo) body.append('demo', 'true')
  else if (drawing.value) body.append('drawing', drawing.value)
  else return
  if (revision.value.trim()) body.append('revision', revision.value.trim())
  run('upload', () => api.uploadFirstArticle(props.step.id, body), true)
}

let manualKey = 0
function addDimension(candidate = null) {
  if (candidate && draft.value.some(row => row.candidate_id === candidate.id)) return
  draft.value.push({
    key: candidate ? `source-${candidate.id}` : `manual-${++manualKey}`,
    candidate_id: candidate?.id ?? null,
    label: candidate?.text || '',
    nominal: '', lower: '', upper: '',
  })
}

function confirm() {
  const payload = {
    version: plan.value.version,
    dimensions: draft.value.map(({ key, ...row }) => row),
  }
  run('confirm', () => api.firstArticleAction(props.step.id, 'confirm', payload), true)
}

async function readCsv(event) {
  const file = event.target.files[0]
  event.target.value = ''
  if (!file) return
  error.value = ''
  try {
    if (file.size > 32 * 1024) throw new Error('实测 CSV 大小上限为 32 KB。')
    const [header, ...lines] = (await file.text()).replace(/^\uFEFF/, '').trim().split(/\r?\n/)
    if (header?.trim() !== 'id,measured') throw new Error('CSV 表头应为 id,measured。')
    const values = {}
    const ids = new Set(plan.value.dimensions.map(row => row.id))
    for (const line of lines.filter(line => line.trim())) {
      const match = /^\s*(\d+)\s*,\s*(-?\d+(?:\.\d{1,6})?)\s*$/.exec(line)
      if (!match || !ids.has(Number(match[1])) || Object.hasOwn(values, Number(match[1]))) {
        throw new Error('CSV 存在无效或重复行。每行应为检验项编号和实测值。')
      }
      values[Number(match[1])] = match[2]
    }
    if (Object.keys(values).length !== ids.size) throw new Error('CSV 应包含全部已确认的检验项。')
    measured.value = values
  } catch (cause) {
    error.value = cause.message
  }
}

function submit() {
  requestId.value ||= crypto.randomUUID()
  const payload = {
    version: plan.value.version,
    request_id: requestId.value,
    measurements: plan.value.dimensions.map(row => ({ id: row.id, measured: measured.value[row.id] })),
  }
  run('measure', async () => {
    const result = await api.firstArticleAction(props.step.id, 'measure', payload)
    requestId.value = null
    return result
  }, true)
}

function boxStyle(box) {
  const [x1, y1, x2, y2] = box
  return { left: `${x1 * 100}%`, top: `${y1 * 100}%`, width: `${(x2 - x1) * 100}%`, height: `${(y2 - y1) * 100}%` }
}

function candidateStatus(id) {
  const row = plan.value.dimensions.find(item => item.candidate_id === id)
  return recents.value.get(row?.id)?.status || 'pending'
}
</script>

<template>
  <section class="article-panel panel mt-16" aria-label="首件检验">
    <div class="panel-head">
      <div class="panel-title">首件检验 · {{ step.name }}</div>
      <div class="article-controls">
        <StatusBadge v-if="plan" :status="['draft', 'ready'].includes(plan.status) ? 'pending' : plan.status" :label="plan.status_display" />
        <button type="button" class="btn btn-sm" @click="emit('close')">收起</button>
      </div>
    </div>
    <div class="article-content">
      <p v-if="error" class="notice error" role="alert">{{ error }} <button type="button" class="btn btn-sm" @click="load">刷新状态</button></p>
      <p v-if="busy === 'load' && !state" role="status">正在读取首件检验…</p>
      <form v-if="state?.editable && (!plan || reviewing)" class="article-controls article-upload" @submit.prevent="upload()">
        <label>工程图 <input type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" @change="drawing = $event.target.files[0]"></label>
        <label>图纸版次 <input v-model="revision" class="input" maxlength="40" placeholder="例如 A"></label>
        <button class="btn btn-primary" :disabled="!drawing || !!busy">{{ busy === 'upload' ? '正在识别…' : '上传并识别' }}</button>
        <button type="button" class="btn" :disabled="!!busy" @click="upload(true)">使用演示图</button>
        <span class="cell-sub">单页 PDF、PNG 或 JPEG · 最大 12 MB</span>
      </form>
      <p v-else-if="state && !plan" class="cell-sub">这道工序没有首件检验记录。</p>
      <div v-if="plan" class="article-grid">
        <div class="article-source">
          <div class="article-controls">
            <strong>{{ plan.drawing_name }}</strong>
            <span v-if="plan.revision" class="tag">版次 {{ plan.revision }}</span>
            <span class="tag">{{ plan.recognition_mode === 'pdf_text' ? 'PDF 文本层' : '扫描图 OCR' }}</span>
          </div>
          <div class="article-preview">
            <img :src="preview" alt="工程图预览">
            <button v-for="item in plan.candidates" :key="item.id" type="button"
                    class="article-mark" :class="`mark-${candidateStatus(item.id)}`" :style="boxStyle(item.box)"
                    :aria-label="`图纸标注 ${item.text}`" :aria-pressed="selected === item.id" @click="selected = item.id" />
          </div>
          <div v-if="selectedCandidate" class="article-controls">
            <span>{{ selectedCandidate.text }}</span>
            <span v-if="!selectedCandidate.dimension && selectedCandidate.score !== null" class="cell-sub">尺寸区域评分 {{ Math.round(selectedCandidate.score * 100) }}%</span>
            <button v-if="reviewing && state.editable && !draft.some(row => row.candidate_id === selected)"
                    type="button" class="btn btn-sm" @click="addDimension(selectedCandidate)">加入检验表</button>
          </div>
        </div>
        <form v-if="reviewing" class="article-sheet" @submit.prevent="confirm">
          <div class="subpanel-title">核对检验尺寸</div>
          <p class="cell-sub">请按图纸核对公称值和上下限，单位为 mm。</p>
          <div v-if="draft.length" class="table-wrap">
            <table>
              <thead><tr><th>尺寸名称</th><th>公称值</th><th>下限</th><th>上限</th><th>操作</th></tr></thead>
              <tbody><tr v-for="(row, index) in draft" :key="row.key" @focusin="selected = row.candidate_id">
                <td><input v-model="row.label" class="input" :aria-label="`第 ${index + 1} 项名称`" required maxlength="100" :disabled="!state.editable || !!busy"></td>
                <td v-for="(title, field) in { nominal: '公称值', lower: '下限', upper: '上限' }" :key="field">
                  <input v-model="row[field]" class="input article-number" type="number" step="any" :aria-label="`第 ${index + 1} 项${title}`" required :disabled="!state.editable || !!busy">
                </td>
                <td><button type="button" class="btn btn-sm" :aria-label="`移除第 ${index + 1} 项`" :disabled="!state.editable || !!busy" @click="draft.splice(index, 1)">移除</button></td>
              </tr></tbody>
            </table>
          </div>
          <p v-else class="cell-sub">请选择图上的候选标注，或手工录入尺寸。</p>
          <div v-if="state.editable" class="article-controls">
            <button type="button" class="btn" :disabled="!!busy || draft.length >= 60" @click="addDimension()">添加尺寸</button>
            <button class="btn btn-primary" :disabled="!!busy || !draft.length">确认检验表</button>
          </div>
        </form>
        <form v-else class="article-sheet" @submit.prevent="submit">
          <div class="subpanel-title">首件实测记录</div>
          <p v-if="!state.measurable && plan.status !== 'pass'" class="cell-sub">加工开始后可以录入量具读数。</p>
          <div class="table-wrap">
            <table>
              <thead><tr><th>检验项</th><th>允许范围 mm</th><th>实测 mm</th><th>上次判定</th></tr></thead>
              <tbody><tr v-for="row in tableRows" :key="row.id" :class="{ 'article-selected': row.candidate_id && selected === row.candidate_id }">
                <td><button v-if="row.candidate_id" type="button" class="btn btn-sm" @click="selected = row.candidate_id">{{ row.id }} · {{ row.label }}</button><span v-else>{{ row.id }} · {{ row.label }}</span></td>
                <td>{{ formatValue(row.lower) }} ～ {{ formatValue(row.upper) }}</td>
                <td>
                  <input v-if="state.measurable && plan.status !== 'pass'" v-model="measured[row.id]" type="number" step="any"
                         class="input article-number" :aria-label="`第 ${row.id} 项实测值`" required :disabled="!!busy" @focus="selected = row.candidate_id">
                  <span v-else>{{ formatValue(recents.get(row.id)?.measured) }}</span>
                </td>
                <td v-if="recents.has(row.id)">
                  <StatusBadge :status="recents.get(row.id).status" />
                  <div class="cell-sub">实测 {{ formatValue(recents.get(row.id).measured) }}<span v-if="recents.get(row.id).status === 'fail'"> · {{ Number(recents.get(row.id).deviation) > 0 ? '超上限' : '低于下限' }} {{ Math.abs(Number(recents.get(row.id).deviation)) }} mm</span></div>
                </td>
                <td v-else><StatusBadge status="pending" label="待测" /></td>
              </tr></tbody>
            </table>
          </div>
          <div v-if="state.measurable && plan.status !== 'pass'" class="article-controls article-upload">
            <label>导入实测 CSV <input type="file" accept=".csv,text/csv" :disabled="!!busy" @change="readCsv"></label>
            <button class="btn btn-primary" :disabled="!!busy">{{ plan.status === 'fail' ? '提交复测' : '提交实测判定' }}</button>
            <span class="cell-sub">CSV 列为 id,measured</span>
          </div>
          <details v-if="plan.attempts.length">
            <summary>测量记录（最近 {{ plan.attempts.length }} 次）</summary>
            <div v-for="attempt in plan.attempts" :key="attempt.id" class="article-controls article-attempt">
              <StatusBadge :status="attempt.passed ? 'pass' : 'fail'" />
              <span>{{ new Date(attempt.created_at).toLocaleString('zh-CN') }}</span>
              <span class="cell-sub">{{ attempt.results.map(row => `#${row.id} ${formatValue(row.measured)} mm`).join(' · ') }}</span>
            </div>
          </details>
        </form>
      </div>
    </div>
  </section>
</template>

<style scoped>
.article-content { padding: 16px; }
.article-panel { scroll-margin-top: 125px; }
.article-controls { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; }
.article-upload label { display: grid; gap: 4px; font-size: 12px; }
.article-upload input[type='file'] { max-width: 100%; color: var(--text-soft); }
.article-grid { display: grid; grid-template-columns: minmax(0, 1fr) minmax(485px, 1fr); gap: 16px; margin-top: 16px; }
.article-sheet, .article-source { display: grid; min-width: 0; align-content: start; gap: 10px; }
.article-sheet p { margin: 0; }
.article-preview { position: relative; align-self: start; border: 1px solid var(--line); overflow: hidden; border-radius: 8px; }
.article-preview img { display: block; width: 100%; height: auto; }
.article-mark { position: absolute; min-width: 0; padding: 0; border: 1px solid #9a650e; background: #e4a13022; border-radius: 2px; cursor: pointer; }
.article-mark.mark-pass { border-color: #176143; background: #27936333; }
.article-mark.mark-fail { border-color: #ae2a28; background: #e4343444; }
.article-mark[aria-pressed='true'] { outline: 2px solid #245ca8; outline-offset: 2px; z-index: 1; }
.article-number { width: 6.8em; }
.article-selected { background: var(--tint-blue); }
.article-attempt { padding: 7px 0; border-bottom: 1px solid var(--line); }
@media (max-width: 1080px) { .article-grid { grid-template-columns: minmax(0, 1fr); } }
</style>
