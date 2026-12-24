<script setup>
import InkMetric from '../components/InkMetric.vue'
import StatusBadge from '../components/StatusBadge.vue'
import InkEmptyState from '../components/InkEmptyState.vue'
import { computed, onMounted, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { api } from '../api'

const emit = defineEmits(['notify'])
const route = useRoute()
const router = useRouter()

const MODES = [
  { key: 'crack', label: '表面裂纹检测', groups: ['crack', 'free'] },
  { key: 'defect', label: '缺陷检测（定位 + 分类）', groups: ['neu', 'crack', 'free', 'workpiece'], requires: 'detector' },
]
const DATASET_LABELS = {
  crack: 'MT_Crack 有裂纹', free: 'MT_Free 无缺陷',
  neu: 'NEU 六类缺陷', workpiece: '合成工件',
}
const SHAPE_LABELS = {
  circle: '圆形', triangle: '三角形', square: '正方形',
  rectangle: '矩形', hexagon: '六边形', unknown: '未识别',
}

const subTab = ref('detect')
const mode = ref('crack')
const sampleGroup = ref('crack')
const sampleName = ref('')

const samples = ref(null)
const datasetSummary = ref({})
const overview = ref({})
const algoStatus = ref(null)
const records = ref([])
const recordFilter = ref('')
const recordStatusFilter = ref('')
const workOrders = ref([])
const selectedWorkOrderId = ref('')

const showParams = ref(false)
const running = ref(false)
const loadingRecords = ref(false)
const error = ref('')
const result = ref(null)
const resultPage = computed(() => route.query.step === 'result')

const crackAlgorithm = ref('deepcrack')
const deepcrackParams = ref({ algorithm: 'deepcrack', threshold: 0.84, min_area: 8, min_coverage: 0.0002, max_side: 512 })
const frangiParams = ref({
  algorithm: 'frangi',
  // mt 157 张实测（agv_fix/视觉阈值评估报告.md）：
  //   0.54/0.55 → F1 0.8235、正常图误报 13%
  //   0.354/0.355 → F1 0.6257、正常图误报 66%（回归，已回退）
  score_threshold: 0.54,
  vessel_threshold: 0.55,
  min_aspect: 2.5,
  mask_threshold_ratio: 0.575,
  mask_close_kernel: 3,
  mask_skeleton: false,
  mask_dilation: 3,
})
const workpieceParams = ref({ min_area: 300, approx_epsilon: 0.02, morph_kernel: 5 })
// 缺陷检测（YOLOv8n）：一次给出外接框 + 类别 + 置信度
const detectorParams = ref({ conf: 0.25, iou: 0.45, tiled: false, tile_conf: 0.4 })

const currentMode = computed(() => MODES.find((item) => item.key === mode.value) || MODES[0])
const detectorAvailable = computed(() => Boolean(algoStatus.value?.detector?.available))
const detectorModel = computed(() => algoStatus.value?.detector?.model || 'YOLOv8n')
const defectAvailable = computed(() => Boolean(algoStatus.value?.defect?.available))
const defectAccuracy = computed(() => algoStatus.value?.defect?.test_accuracy)
const defectAccuracyText = computed(() =>
  defectAccuracy.value ? `${(defectAccuracy.value * 100).toFixed(1)}%` : '未训练')
const deepcrackAvailable = computed(() => Boolean(
  algoStatus.value?.deepcrack?.torch && algoStatus.value?.deepcrack?.weights_found,
))
const deepcrackWeights = computed(() => result.value?.weights?.split(/[\\/]/).at(-1))
const modeAvailable = (item) => !item.requires || Boolean(algoStatus.value?.[item.requires]?.available)
const currentModeReady = computed(() => {
  if (!modeAvailable(currentMode.value)) return false
  if (mode.value === 'crack' && crackAlgorithm.value === 'deepcrack') return deepcrackAvailable.value
  return true
})
const groups = computed(() => currentMode.value.groups)
const activeSamples = computed(() => samples.value?.[sampleGroup.value] || [])
const activeParams = computed(() => {
  if (mode.value === 'defect') return detectorParams.value
  if (mode.value === 'crack') {
    return crackAlgorithm.value === 'deepcrack' ? deepcrackParams.value : frangiParams.value
  }
  return workpieceParams.value
})
const canRun = computed(() => currentModeReady.value && activeSamples.value.includes(sampleName.value))
const datasetCounts = computed(() => {
  const summary = datasetSummary.value || {}
  return `${summary.crack || 0} / ${summary.free || 0} / ${summary.workpiece || 0} / ${summary.neu || 0}`
})
const previewUrl = computed(() => {
  if (!activeSamples.value.includes(sampleName.value)) return ''
  return api.visionSampleImageUrl(sampleGroup.value, sampleName.value)
})
const resultInputUrl = computed(() => result.value?.input_image_url || previewUrl.value)
const missedLabeledCrack = computed(() =>
  result.value?.sampleGroup === 'crack' && result.value.result === 'normal')
const objects = computed(() => result.value?.objects || [])

const resultSignature = computed(() => {
  const r = result.value
  if (!r) return 'none'
  return `${r.task_type}-${r.record_id ?? ''}-${r.elapsed_ms ?? ''}-${r.count ?? ''}`
})

const bboxObjects = computed(() => {
  const r = result.value
  if (!r || !Array.isArray(r.objects) || !r.width || !r.height) return []
  return r.objects.filter((item) => Array.isArray(item.bbox) && item.bbox.length === 4)
})

function bboxStyle(item, index) {
  const r = result.value
  const [x, y, w, h] = item.bbox
  return {
    left: `${(x / r.width) * 100}%`,
    top: `${(y / r.height) * 100}%`,
    width: `${(w / r.width) * 100}%`,
    height: `${(h / r.height) * 100}%`,
    '--delay': `${index * 120}ms`,
  }
}

const linkableWorkOrders = computed(() => workOrders.value.filter((item) => !['completed', 'cancelled'].includes(item.status)))
const filteredRecords = computed(() => records.value.filter((record) =>
  !recordStatusFilter.value || record.quality_result === recordStatusFilter.value))

watch(mode, () => {
  sampleGroup.value = groups.value.find((group) => samples.value?.[group]?.length) || groups.value[0]
  resetForm()
})
watch(sampleGroup, resetForm)

function notify(message, type = 'success') {
  emit('notify', { message, type })
}

function formatTime(value) {
  if (!value) return '--'
  return String(value).replace('T', ' ').slice(0, 19)
}

function resetForm() {
  sampleName.value = activeSamples.value[0] || ''
  result.value = null
  error.value = ''
}

async function loadSamples() {
  try {
    const data = await api.visionSamples()
    samples.value = data.samples || {}
    datasetSummary.value = data.summary || {}
    if (!activeSamples.value.length) {
      const first = groups.value.find((group) => (samples.value[group] || []).length)
      if (first) sampleGroup.value = first
    }
    if (!activeSamples.value.includes(sampleName.value)) sampleName.value = activeSamples.value[0] || ''
  } catch (err) {
    notify(`数据集样例加载失败：${err.message}`, 'error')
  }
}

async function loadOverview() {
  try {
    overview.value = await api.visionOverview()
  } catch (err) {
    notify(`视觉统计加载失败：${err.message}`, 'error')
  }
}

async function loadAlgoStatus() {
  try {
    algoStatus.value = await api.visionAlgoStatus()
  } catch {
    // 状态接口不可用时按“都未就绪”处理，避免误启用需要权重的任务。
    algoStatus.value = null
  }
}

async function loadRecords() {
  loadingRecords.value = true
  try {
    records.value = await api.visionRecords(recordFilter.value ? `?task_type=${recordFilter.value}` : '')
  } catch (err) {
    notify(`检测记录加载失败：${err.message}`, 'error')
  } finally {
    loadingRecords.value = false
  }
}

async function loadWorkOrders() {
  try {
    workOrders.value = await api.workOrders()
    const requestedWorkOrder = String(route.query.work_order || '')
    if (requestedWorkOrder && workOrders.value.some((item) => String(item.id) === requestedWorkOrder)) {
      selectedWorkOrderId.value = requestedWorkOrder
    }
  } catch {
    workOrders.value = []
  }
}

async function runDetect() {
  if (running.value || !canRun.value) return
  running.value = true
  error.value = ''
  try {
    const payload = {
      sample: `${sampleGroup.value}/${sampleName.value}`,
      params: { ...activeParams.value },
      work_order_id: selectedWorkOrderId.value || null,
    }
    if (mode.value === 'defect') {
      result.value = await api.visionDetectDefect(payload)
    } else {
      result.value = mode.value === 'crack'
        ? { ...await api.visionCrack(payload), sampleGroup: sampleGroup.value }
        : await api.visionDetect(payload)
    }
    notify(result.value.work_order_no
      ? `检测完成并已关联 ${result.value.work_order_no}`
      : `检测完成，用时 ${result.value.elapsed_ms} ms`)
    await loadOverview()
    await loadWorkOrders()
    await loadRecords()
    await router.replace({ path: '/vision', query: { step: 'result' } })
  } catch (err) {
    error.value = err.message
    notify(err.message, 'error')
  } finally {
    running.value = false
  }
}

async function removeRecord(record) {
  if (!window.confirm(`确认删除记录 #${record.id}？对应图片文件也会一并删除。`)) return
  try {
    await api.deleteVisionRecord(record.id)
    notify(`记录 #${record.id} 已删除`)
    await loadRecords()
    await loadOverview()
  } catch (err) {
    notify(err.message, 'error')
  }
}

function openRecords() {
  subTab.value = 'records'
  router.push({ path: '/vision' })
  loadRecords()
}

function openDetection() {
  subTab.value = 'detect'
  router.push({ path: '/vision' })
}

onMounted(() => {
  loadSamples()
  loadOverview()
  loadAlgoStatus()
  loadWorkOrders()
})

</script>

<template>
  <section class="panel">
    <div class="panel-head">
      <div>
        <div class="panel-title">视觉检测</div>
      </div>
      <div class="toolbar-right">
        <button v-if="subTab === 'detect' && resultPage" class="btn btn-sm" @click="openDetection">← 返回检测配置</button>
        <button v-else-if="subTab === 'records'" class="btn btn-sm" @click="openDetection">← 返回在线检测</button>
        <button v-else class="btn btn-sm btn-primary" @click="openDetection">在线检测</button>
        <button class="btn btn-sm" :class="{ 'btn-primary': subTab === 'records' }" @click="openRecords">检测记录</button>
      </div>
    </div>

    <div class="panel-body">
      <div v-if="!resultPage" class="grid stats-grid">
        <InkMetric class="mini-stat panel" label="累计检测" icon="book" tone="indigo"><strong>{{ overview.total || 0 }}</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="裂纹检出率" icon="blade" tone="jade"><strong>{{ overview.crack_hit_rate || 0 }}%</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="平均耗时" icon="calendar" tone="indigo"><strong>{{ overview.average_elapsed_ms || 0 }} ms</strong></InkMetric>
        <InkMetric class="mini-stat panel" label="内置数据集" icon="book" tone="indigo"><strong class="vision-mini-value">{{ datasetCounts }}</strong></InkMetric>
      </div>

      <div
        v-if="subTab === 'detect'"
        class="grid vision-grid mt-16"
        :class="{ 'vision-config-stage': !resultPage, 'vision-result-stage': resultPage }"
      >
        <section v-if="!resultPage" class="panel">
          <div class="panel-head"><div><div class="panel-title">检测配置</div></div></div>
          <div class="panel-body">
            <div class="form-grid">
              <div class="field">
                <label>检测任务</label>
                <select v-model="mode" class="select" :disabled="running">
                  <option v-for="item in MODES" :key="item.key" :value="item.key"
                          :disabled="!modeAvailable(item)">
                    {{ item.label }}{{ modeAvailable(item) ? '' : '（权重未就绪）' }}
                  </option>
                </select>
              </div>
              <div class="field vision-dataset-field">
                <div id="vision-dataset-label" class="vision-field-label">图片数据集</div>
                <div v-if="mode === 'crack'" class="vision-dataset-buttons" role="group" aria-labelledby="vision-dataset-label">
                  <button v-for="group in groups" :key="group" type="button" class="btn"
                          :class="{ 'btn-primary': sampleGroup === group }"
                          :aria-pressed="sampleGroup === group" :disabled="running || !samples?.[group]?.length"
                          @click="sampleGroup = group">
                    {{ DATASET_LABELS[group] }}（{{ samples?.[group]?.length || 0 }}）
                  </button>
                </div>
                <select v-else v-model="sampleGroup" class="select" aria-labelledby="vision-dataset-label" :disabled="running">
                  <option v-for="group in groups" :key="group" :value="group" :disabled="!samples?.[group]?.length">
                    {{ DATASET_LABELS[group] }}（{{ samples?.[group]?.length || 0 }}）
                  </option>
                </select>
              </div>
              <div class="field">
                <label for="vision-sample">样例图片</label>
                <div class="vision-sample-picker">
                  <select id="vision-sample" v-model="sampleName" class="select" :disabled="running || !activeSamples.length">
                    <option v-if="!activeSamples.length" value="">{{ samples ? '暂无样例' : '正在加载样例…' }}</option>
                    <option v-for="name in activeSamples" :key="name" :value="name">{{ name }}</option>
                  </select>
                  <img v-if="previewUrl" :src="previewUrl" class="vision-thumb" alt="所选样例预览" />
                </div>
              </div>
              <div class="field vision-dataset-field">
                <label>关联生产工单（可选）</label>
                <select v-model="selectedWorkOrderId" class="select" :disabled="running">
                  <option value="">不关联工单，仅保存检测记录</option>
                  <option v-for="order in linkableWorkOrders" :key="order.id" :value="order.id">{{ order.order_no }} · {{ order.title }} · {{ order.status_display }}</option>
                </select>
              </div>
              <div v-if="mode === 'crack'" class="field">
                <label for="vision-crack-algorithm">裂纹算法</label>
                <select id="vision-crack-algorithm" v-model="crackAlgorithm" class="select" :disabled="running">
                  <option value="deepcrack">DeepCrack 监督分割</option>
                  <option value="frangi">Frangi 传统方法</option>
                </select>
              </div>

            </div>

            <div class="disclosure mt-12" :class="{ open: showParams }">
              <button type="button" class="disclosure-head" @click="showParams = !showParams">
              <span>
                参数设置
              </span>
              <span class="caret">{{ showParams ? '收起' : '展开' }}</span>
            </button>
            <div v-if="showParams" class="disclosure-body">
              <div class="form-grid single">
              <template v-if="mode === 'crack' && crackAlgorithm === 'deepcrack'">
                <div class="field">
                  <label>分割阈值 threshold</label>
                  <input v-model.number="deepcrackParams.threshold" class="input" type="number" step="0.05" min="0.05" max="0.95" />
                </div>
                <div class="field">
                  <label>最小裂纹面积 min_area</label>
                  <input v-model.number="deepcrackParams.min_area" class="input" type="number" step="1" min="0" max="200" />
                </div>
                <div class="field">
                  <label>判定覆盖率 min_coverage</label>
                  <input v-model.number="deepcrackParams.min_coverage" class="input" type="number" step="0.0002" min="0" max="0.01" />
                </div>
                <div class="field">
                  <label>推理长边上限 max_side</label>
                  <input v-model.number="deepcrackParams.max_side" class="input" type="number" step="64" min="128" max="2048" />
                </div>
              </template>
              <template v-if="mode === 'crack' && crackAlgorithm === 'frangi'">
                <div class="field">
                  <label>判定阈值 score_threshold</label>
                  <input v-model.number="frangiParams.score_threshold" class="input" type="number" step="0.02" min="0.05" max="1.5" />
                </div>
                <div class="field">
                  <label>黑脊响应阈值 vessel_threshold</label>
                  <input v-model.number="frangiParams.vessel_threshold" class="input" type="number" step="0.05" min="0.05" max="0.95" />
                </div>
                <div class="field">
                  <label>细长比下限 min_aspect</label>
                  <input v-model.number="frangiParams.min_aspect" class="input" type="number" step="0.1" min="1.2" max="8" />
                </div>
                <div class="field">
                  <label>掩码相对阈值 mask_threshold_ratio</label>
                  <input v-model.number="frangiParams.mask_threshold_ratio" class="input" type="number" step="0.025" min="0" max="1" />
                </div>
                <div class="field">
                  <label>掩码闭运算核 mask_close_kernel</label>
                  <input v-model.number="frangiParams.mask_close_kernel" class="input" type="number" step="2" min="1" max="15" />
                </div>
                <div class="field">
                  <label>中心线骨架化 mask_skeleton</label>
                  <select v-model="frangiParams.mask_skeleton" class="input">
                    <option :value="false">关闭（标定最优）</option>
                    <option :value="true">开启 Zhang-Suen</option>
                  </select>
                </div>
                <div class="field">
                  <label>掩码膨胀像素 mask_dilation</label>
                  <input v-model.number="frangiParams.mask_dilation" class="input" type="number" step="1" min="0" max="8" />
                </div>
              </template>
              <template v-if="mode === 'defect'">
                <div class="field">
                  <label>置信度阈值 conf</label>
                  <input v-model.number="detectorParams.conf" class="input" type="number" step="0.05" min="0.05" max="0.95" />
                </div>
                <div class="field">
                  <label>重叠抑制 IoU</label>
                  <input v-model.number="detectorParams.iou" class="input" type="number" step="0.05" min="0.1" max="0.9" />
                </div>
                <label class="check-inline">
                  <input v-model="detectorParams.tiled" type="checkbox" />
                  大图分块检测
                </label>
                <div v-if="detectorParams.tiled" class="field">
                  <label>分块置信度下限</label>
                  <input v-model.number="detectorParams.tile_conf" class="input" type="number" step="0.05" min="0.05" max="0.95" />
                </div>
              </template>
              <template v-if="mode === 'workpiece'">
                <div class="field">
                  <label>最小面积 min_area</label>
                  <input v-model.number="workpieceParams.min_area" class="input" type="number" step="50" min="20" max="5000" />
                </div>
                <div class="field">
                  <label>多边形逼近精度 approx_epsilon</label>
                  <input v-model.number="workpieceParams.approx_epsilon" class="input" type="number" step="0.005" min="0.005" max="0.1" />
                </div>
                <div class="field">
                  <label>形态学核尺寸 morph_kernel</label>
                  <input v-model.number="workpieceParams.morph_kernel" class="input" type="number" step="2" min="1" max="15" />
                </div>
              </template>
              </div>
            </div>

            </div>

            <div v-if="mode === 'defect' && !detectorAvailable" class="notice mt-12">
              缺陷检测权重未就绪（runs/neu_yolo_runs/train/weights/best.pt）。
              请先训练 YOLOv8n 检测器，或改选裂纹检测。
            </div>
            <div v-if="mode === 'crack' && crackAlgorithm === 'deepcrack' && !deepcrackAvailable"
                 class="notice mt-12">
              {{ algoStatus?.deepcrack?.torch ? '未找到 DeepCrack 权重。' : 'DeepCrack 运行环境未就绪。' }}
              可选择 Frangi 继续检测。
            </div>

            <div class="toolbar-row mt-16">
              <button class="btn btn-primary" :disabled="running || !canRun" @click="runDetect">
                {{ running ? '正在检测...' : '开始检测' }}
              </button>
              <button class="btn" :disabled="running" @click="resetForm">重置</button>
            </div>
            <div v-if="error" class="notice mt-12">{{ error }}</div>
            <div v-if="samples && !activeSamples.length" class="notice mt-12">
              当前数据集暂无样例。
            </div>
          </div>
        </section>

        <section v-if="resultPage && result" class="panel">
          <div class="panel-head">
            <div><div class="panel-title">检测结果</div></div>
            <span v-if="result" class="tag">{{ result.task_type === 'crack' ? '裂纹检测' : result.task_type === 'defect' ? '缺陷检测' : '工件识别' }}</span>
          </div>
          <div class="panel-body">
            <div v-if="result.task_type === 'crack'" class="notice vision-verdict"
                 :class="result.result === 'crack' || missedLabeledCrack ? 'error' : 'success'">
              <strong v-if="missedLabeledCrack">样例标注有裂纹，本次模型漏检</strong>
              <strong v-else>{{ result.result === 'crack' ? '检出裂纹' : '模型未检出裂纹' }}</strong>
              <span v-if="result.fallback">（DeepCrack 不可用，已回退到 Frangi 传统方法）</span>
              <span v-else-if="result.frangi_confirmed">（覆盖率接近门槛，经 Frangi 复核）</span>
              <span v-else-if="result.result === 'crack' && !result.localized">（已触发裂纹判定，建议人工复核位置）</span>
            </div>
            <div class="vision-compare">
              <figure class="vision-figure">
                <figcaption class="cell-sub">输入图像<template v-if="bboxObjects.length">（检出 {{ bboxObjects.length }} 处）</template></figcaption>
                <div v-if="resultInputUrl" class="vision-overlay">
                  <img class="vision-preview" :src="resultInputUrl" alt="输入图像" />
                  <TransitionGroup name="bbox" tag="div" class="bbox-layer">
                    <div
                      v-for="(item, index) in bboxObjects"
                      :key="`${resultSignature}-${index}`"
                      class="bbox"
                      :style="bboxStyle(item, index)"
                    >
                      <span class="bbox-tag">{{ item.label }} {{ Math.round((item.confidence || 0) * 100) }}%</span>
                    </div>
                  </TransitionGroup>
                </div>
                <div v-else class="vision-placeholder">未选择图片</div>
              </figure>
              <figure class="vision-figure">
                <figcaption class="cell-sub">
                  {{ result.task_type === 'crack' && result.algorithm === 'deepcrack' && result.localized ? '裂纹定位（红色半透明区域）' : '结果图像' }}
                </figcaption>
                <img
                  v-if="result && result.image_url"
                  :key="resultSignature"
                  class="vision-preview"
                  :class="{ 'mask-reveal': result.task_type === 'crack' }"
                  :src="result.image_url"
                  alt="检测结果"
                />
                <div v-else-if="result" class="vision-placeholder">该任务无标注结果图</div>
                <div v-else class="vision-placeholder">尚未检测</div>
              </figure>
            </div>

            <template v-if="result && result.task_type === 'crack'">
              <div class="grid metric-grid mt-16">
                <InkMetric class="optimization-metric" label="算法" :icon="result.algorithm === 'deepcrack' ? 'dart' : 'lens'" :tone="result.algorithm === 'deepcrack' ? 'violet' : 'indigo'">
                  <strong>{{ result.algorithm === 'deepcrack' ? 'DeepCrack' : 'Frangi' }}</strong>
                  <small v-if="deepcrackWeights">{{ deepcrackWeights }}</small>
                </InkMetric>
                <InkMetric class="optimization-metric" label="裂纹区域数" icon="blade" tone="jade"><strong>{{ result.count }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="置信分" icon="lens" tone="violet"><strong>{{ result.score }}</strong></InkMetric>
                <InkMetric v-if="result.algorithm === 'deepcrack'" class="optimization-metric" label="高置信裂纹像素占比" icon="compass" tone="jade">
                  <strong>{{ Number.isFinite(result.coverage) ? `${(result.coverage * 100).toFixed(3)}%` : '--' }}</strong>
                </InkMetric>
                <InkMetric v-if="result.algorithm === 'deepcrack'" class="optimization-metric" label="最大概率" icon="dart" tone="gold"><strong>{{ result.max_prob ?? '--' }}</strong></InkMetric>
                <InkMetric v-else class="optimization-metric" label="最大脊响应" icon="compass" tone="gold"><strong>{{ result.max_response ?? '--' }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="原图尺寸" icon="lens" tone="violet"><strong>{{ result.width }}×{{ result.height }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="耗时" icon="calendar" tone="indigo"><strong>{{ result.elapsed_ms }} ms</strong></InkMetric>
              </div>
            </template>

            <template v-else-if="result && result.task_type === 'defect'">
              <div class="notice mt-16" :class="result.count ? 'error' : 'success'">
                <strong v-if="result.count">
                  {{ result.tile_count ? '待复核：' : '' }}检出 {{ result.count }} 处缺陷（主类 {{ result.objects[0].label }}）
                </strong>
                <strong v-else>未检出缺陷，待确认</strong>
                <span v-if="result.count">（最高置信度 {{ (result.objects[0].confidence * 100).toFixed(1) }}%）</span>
              </div>
              <div class="grid metric-grid mt-16">
                <InkMetric class="optimization-metric" label="缺陷目标数" icon="bell" :tone="result.count ? 'gold' : 'green'"><strong>{{ result.count }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="缺陷类别数" icon="book" tone="jade"><strong>{{ Object.keys(result.class_counts || {}).length }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="模型" icon="dart" tone="violet"><strong>{{ result.model || 'YOLOv8n' }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="原图尺寸" icon="lens" tone="violet"><strong>{{ result.width }}×{{ result.height }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="耗时" icon="calendar" tone="indigo"><strong>{{ result.elapsed_ms }} ms</strong></InkMetric>
                <InkMetric v-if="result.tile_count" class="optimization-metric" label="额外分块" icon="lens" tone="indigo"><strong>{{ result.tile_count }}</strong></InkMetric>
              </div>
              <div class="legend-list mt-16">
                <span v-for="(value, key) in result.class_counts || {}" :key="key" class="tag">
                  {{ (result.class_labels || {})[key] || key }} × {{ value }}
                </span>
                <span v-if="!result.count" class="cell-sub">未检出缺陷</span>
              </div>
              <div class="table-wrap mt-16">
                <table>
                  <thead><tr><th>#</th><th>类别</th><th>置信度</th><th>外接框 (x,y,w,h)</th><th>面积</th></tr></thead>
                  <tbody>
                    <tr v-for="item in result.objects || []" :key="item.index">
                      <td class="mono">{{ item.index }}</td>
                      <td><span class="cell-main">{{ item.label }}</span><span class="cell-sub mono">{{ item.class }}</span></td>
                      <td>{{ (item.confidence * 100).toFixed(1) }}%</td>
                      <td class="mono">{{ (item.bbox || []).join(', ') }}</td>
                      <td>{{ Math.round(item.area || 0) }}</td>
                    </tr>
                    <tr v-if="!(result.objects || []).length"><td colspan="5"><InkEmptyState image="inspection" title="未检出缺陷" compact /></td></tr>
                  </tbody>
                </table>
              </div>
            </template>

            <template v-else-if="result">
              <div class="grid metric-grid mt-16">
                <InkMetric class="optimization-metric" label="识别工件数" icon="blade" tone="jade"><strong>{{ result.count }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="类别数" icon="book" tone="indigo"><strong>{{ Object.keys(result.class_counts || {}).length }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="原图尺寸" icon="lens" tone="violet"><strong>{{ result.width }}×{{ result.height }}</strong></InkMetric>
                <InkMetric class="optimization-metric" label="耗时" icon="calendar" tone="indigo"><strong>{{ result.elapsed_ms }} ms</strong></InkMetric>
              </div>
              <div class="legend-list mt-16">
                <span v-for="(value, key) in result.class_counts || {}" :key="key" class="tag">
                  {{ SHAPE_LABELS[key] || key }} × {{ value }}
                </span>
                <span v-if="!Object.keys(result.class_counts || {}).length" class="cell-sub">未识别到工件</span>
              </div>
              <div class="table-wrap mt-16">
                <table>
                  <thead><tr><th>#</th><th>类别</th><th>置信分</th><th>外接框 (x,y,w,h)</th><th>面积</th><th>顶点数</th></tr></thead>
                  <tbody>
                    <tr v-for="(item, index) in objects" :key="index">
                      <td>{{ index + 1 }}</td>
                      <td><span class="cell-main">{{ SHAPE_LABELS[item.label] || item.label }}</span><span class="cell-sub mono">{{ item.label }}</span></td>
                      <td>{{ item.score }}</td>
                      <td class="mono">{{ item.box.join(', ') }}</td>
                      <td>{{ item.area }}</td>
                      <td>{{ item.vertices }}</td>
                    </tr>
                    <tr v-if="!objects.length"><td colspan="6"><InkEmptyState image="inspection" title="未识别到工件" compact /></td></tr>
                  </tbody>
                </table>
              </div>
            </template>
          </div>
        </section>
      </div>
      <div v-if="subTab === 'detect' && resultPage && !result" class="empty mt-16">暂无检测结果，请返回检测配置重新执行。</div>

      <div v-else class="mt-16">
        <div class="section-toolbar toolbar-row">
          <div class="toolbar-right">
            <select v-model="recordFilter" class="select" @change="loadRecords">
              <option value="">全部类型</option>
              <option value="crack">裂纹检测</option>
              <option value="defect">缺陷分类</option>
              <option value="workpiece">工件识别</option>
            </select>
            <select v-model="recordStatusFilter" class="select">
              <option value="">全部质检状态</option>
              <option value="pass">合格</option>
              <option value="fail">不合格</option>
              <option value="not_assessed">未评估</option>
            </select>
            <button class="btn btn-sm" :disabled="loadingRecords" @click="loadRecords">
              {{ loadingRecords ? '加载中...' : '刷新记录' }}
            </button>
          </div>
          <span class="muted small">共 {{ filteredRecords.length }} 条记录</span>
        </div>
        <div class="table-wrap mt-16">
          <table>
            <thead>
              <tr><th>ID</th><th>工单</th><th>类型</th><th>来源</th><th>输入</th><th>判定</th><th>质检</th><th>数量</th><th>耗时</th><th>结果图</th><th>时间</th><th>操作</th></tr>
            </thead>
            <tbody>
              <tr v-for="record in filteredRecords" :key="record.id">
                <td class="mono">{{ record.id }}</td>
                <td><RouterLink v-if="record.work_order" class="link-btn" :to="{ path: '/work-orders', query: { work_order: record.work_order } }">{{ record.work_order_no }}</RouterLink><span v-else class="muted">--</span></td>
                <td>{{ record.task_type_display }}</td>
                <td>{{ record.source_display }}</td>
                <td><span class="cell-main mono small">{{ record.input_name || '--' }}</span></td>
                <td>{{ record.verdict }}</td>
                <td><StatusBadge :status="record.quality_result" :label="record.quality_result_display" /></td>
                <td>{{ record.object_count }}</td>
                <td>{{ record.elapsed_ms }} ms</td>
                <td>
                  <a
                    v-if="record.result_image_url"
                    class="vision-thumb-link"
                    :href="record.result_image_url"
                    target="_blank"
                    rel="noopener"
                    title="打开结果原图"
                  >
                    <img class="vision-thumb" :src="record.result_image_url" alt="结果缩略图" />
                  </a>
                  <span v-else class="muted small">--</span>
                </td>
                <td class="small">{{ formatTime(record.created_at) }}</td>
                <td>
                  <div class="table-actions">
                    <a v-if="record.result_image_url" class="btn btn-sm" :href="record.result_image_url" target="_blank" rel="noopener">查看原图</a>
                    <button class="btn btn-sm btn-danger" @click="removeRecord(record)">删除</button>
                  </div>
                </td>
              </tr>
              <tr v-if="!filteredRecords.length"><td colspan="12"><InkEmptyState image="inspection" :title="loadingRecords ? '正在读取检测记录…' : records.length ? '暂无符合筛选条件的检测记录' : '暂无检测记录'" /></td></tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.vision-grid { grid-template-columns: minmax(0, 1fr); align-items: start; }
.vision-config-stage .form-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); }
.vision-config-stage .form-grid .field.full { grid-column: 1 / -1; }
.vision-dataset-field { grid-column: span 2; }
.vision-field-label { color: var(--text-soft); font-weight: 600; }
.vision-dataset-buttons { display: flex; gap: 8px; flex-wrap: wrap; }
.vision-sample-picker { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: 8px; align-items: center; }
.vision-sample-picker .vision-thumb { object-fit: contain; background: var(--track-bg-deep); }
.vision-verdict { margin-bottom: 12px; }
.vision-compare { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
.vision-figure { margin: 0; display: flex; flex-direction: column; gap: 6px; }
.vision-preview {
  width: 100%; height: 240px; object-fit: contain; border-radius: 10px;
  border: 1px solid var(--line-strong); background: var(--track-bg-deep);
}
.vision-placeholder {
  height: 240px; display: flex; align-items: center; justify-content: center;
  border: 1px dashed var(--line-strong); border-radius: 10px;
  color: var(--muted); font-size: 13px;
}
.vision-thumb {
  width: 66px; height: 44px; object-fit: cover; border-radius: 6px;
  border: 1px solid var(--line-strong);
}
.vision-thumb-link { display: inline-flex; border-radius: 7px; transition: transform 150ms ease, box-shadow 150ms ease; }
.vision-thumb-link:hover { transform: translateY(-1px); box-shadow: 0 5px 14px rgba(20, 45, 54, 0.16); }
.legend-list { display: flex; flex-wrap: wrap; gap: 8px; }
.mini-stat span { white-space: nowrap; }
.vision-mini-value { font-size: 19px; white-space: nowrap; }
.btn { white-space: nowrap; }

/* ---- 缺陷识别 top-3 概率条 ---- */
.defect-bar-row { display: grid; grid-template-columns: 96px minmax(0, 1fr) 56px; gap: 10px; align-items: center; font-size: 13px; margin-bottom: 8px; }
.defect-bar-label { color: var(--text-soft); }
@media (max-width: 980px) {
  .vision-config-stage .form-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .vision-dataset-field { grid-column: 1 / -1; }
}
@media (max-width: 620px) {
  .vision-config-stage .form-grid { grid-template-columns: 1fr; }
}

/* ---- ⑪ 检测框逐个弹出 ---- */
.vision-overlay {
  position: relative;
  display: inline-block;
  width: 100%;
}
.bbox-layer {
  position: absolute;
  inset: 0;
  pointer-events: none;
}
.bbox {
  position: absolute;
  border: 2px solid var(--red);
  border-radius: 4px;
  box-shadow: 0 0 0 1px color-mix(in srgb, var(--red) 35%, transparent),
              0 0 12px color-mix(in srgb, var(--red) 30%, transparent);
  transform-origin: center;
  animation-delay: var(--delay, 0ms);
}
.bbox-tag {
  position: absolute;
  top: -1.45em;
  left: -2px;
  padding: 1px 5px;
  border-radius: 3px 3px 3px 0;
  background: var(--red);
  color: #fff;
  font-size: 11px;
  line-height: 1.35;
  white-space: nowrap;
}
.bbox-enter-active {
  animation: bbox-pop 320ms cubic-bezier(0.34, 1.56, 0.64, 1) both;
  animation-delay: var(--delay, 0ms);
}
.bbox-leave-active {
  transition: opacity 120ms ease;
}
.bbox-leave-to {
  opacity: 0;
}
@keyframes bbox-pop {
  0%   { opacity: 0; transform: scale(0.55); }
  100% { opacity: 1; transform: scale(1); }
}

/* ---- ⑫ 裂纹掩膜扩散 ---- */
.mask-reveal {
  animation: mask-spread 620ms ease-out both;
  will-change: clip-path;
}
@keyframes mask-spread {
  from { clip-path: circle(0% at 50% 50%); }
  to   { clip-path: circle(150% at 50% 50%); }
}

@media (prefers-reduced-motion: reduce) {
  .bbox-enter-active,
  .mask-reveal { animation: none; }
}
</style>
