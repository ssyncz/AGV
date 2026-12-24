const API_BASE = import.meta.env.VITE_API_BASE || '/api/v1'

async function request(path, options = {}) {
  const { headers: extraHeaders, ...rest } = options
  const isFormData = typeof FormData !== 'undefined' && rest.body instanceof FormData
  const headers = { ...(extraHeaders || {}) }
  if (!isFormData) {
    headers['Content-Type'] = 'application/json'
  }
  let response
  try {
    response = await fetch(`${API_BASE}${path}`, { headers, ...rest })
  } catch (err) {
    throw new Error(`无法连接后端服务：${err.message}`)
  }
  const text = await response.text()
  let data = null
  let nonJson = false
  if (text) {
    try {
      data = JSON.parse(text)
    } catch {
      // 后端 500 在 DEBUG 下会返回整页 HTML；只在控制台保留原文，不要把源码塞进提示条。
      nonJson = true
      console.error(`[api] ${path} 返回了非 JSON 内容（HTTP ${response.status}）:`,
        text.slice(0, 2000))
    }
  }
  if (!response.ok) {
    const fallback = response.status >= 500
      ? `服务器内部错误（HTTP ${response.status}），详情见浏览器控制台与后端日志`
      : `请求失败（HTTP ${response.status}）`
    throw new Error(detailOf(data) || fallback)
  }
  if (nonJson) {
    throw new Error('后端返回的不是 JSON，请检查接口地址与后端日志')
  }
  return data
}

function unwrap(data) {
  return Array.isArray(data) ? data : (data?.results || [])
}

async function readAll(path) {
  const endpoint = path.split('?')[0]
  const rows = []
  while (path) {
    const page = await request(path)
    rows.push(...unwrap(page))
    path = page?.next ? endpoint + new URL(page.next, window.location.origin).search : ''
  }
  return rows
}

// DRF 的 detail 有时是字符串，有时是字段校验对象或数组，统一转成可读文本。
function detailOf(data) {
  const detail = data?.detail ?? data?.message
  if (typeof detail === 'string') return detail
  if (Array.isArray(detail)) return detail.map((item) => String(item)).join('；')
  if (detail && typeof detail === 'object') return JSON.stringify(detail)
  return ''
}

function postVision(path, payload) {
  if (typeof FormData !== 'undefined' && payload instanceof FormData) {
    return request(path, { method: 'POST', body: payload })
  }
  return request(path, { method: 'POST', body: JSON.stringify(payload) })
}

export const api = {
  overview: () => request('/overview/'),
  map: () => request('/map/'),
  nodes: () => request('/nodes/').then(unwrap),
  edges: () => request('/edges/').then(unwrap),
  agvs: () => request('/agvs/').then(unwrap),
  tasks: () => request('/tasks/').then(unwrap),
  task: (id) => request(`/tasks/${encodeURIComponent(id)}/`),
  dispatches: () => request('/dispatches/').then(unwrap),
  scheduleRuns: () => request('/schedule-runs/').then(unwrap),
  productionPlans: (query = '') => request(`/production-plans/${query}`).then(unwrap),
  generateProductionPlan: (payload) =>
    request('/production-plans/generate/', { method: 'POST', body: JSON.stringify(payload) }),
  scheduleProductionPlan: (id, payload = {}) =>
    request(`/production-plans/${id}/schedule/`, { method: 'POST', body: JSON.stringify(payload) }),
  cancelProductionPlan: (id) =>
    request(`/production-plans/${id}/cancel/`, { method: 'POST', body: '{}' }),
  createTask: (payload) => request('/tasks/', { method: 'POST', body: JSON.stringify(payload) }),
  updateTask: (id, payload) => request(`/tasks/${id}/`, { method: 'PATCH', body: JSON.stringify(payload) }),
  updateAgv: (id, payload) => request(`/agvs/${id}/`, { method: 'PATCH', body: JSON.stringify(payload) }),
  singleDispatch: (payload) => request('/schedules/single/', { method: 'POST', body: JSON.stringify(payload) }),
  batchDispatch: (payload) => request('/schedules/batch/', { method: 'POST', body: JSON.stringify(payload) }),
  planPath: (payload) => request('/path-planning/', { method: 'POST', body: JSON.stringify(payload) }),
  taskAction: (id, action) => request(`/tasks/${id}/${action}/`, { method: 'POST', body: '{}' }),

  // --- 客户订单（一单一运输任务）---
  listOrders: (params = {}) => {
    const query = new URLSearchParams()
    Object.entries(params).forEach(([key, value]) => {
      if (value !== '' && value !== null && value !== undefined) query.set(key, value)
    })
    const suffix = query.toString() ? `?${query.toString()}` : ''
    return request(`/orders/${suffix}`)
  },
  createOrder: (payload) =>
    request('/orders/', { method: 'POST', body: JSON.stringify(payload) }),
  getOrder: (id) => request(`/orders/${id}/`),
  updateOrder: (id, payload) =>
    request(`/orders/${id}/`, { method: 'PATCH', body: JSON.stringify(payload) }),
  cancelOrder: (id) =>
    request(`/orders/${id}/cancel/`, { method: 'POST', body: '{}' }),
  lookupOrder: (payload) =>
    request('/orders/lookup/', { method: 'POST', body: JSON.stringify(payload) }),

  // --- 统一运营核心：工单、告警、主数据与驾驶舱 ---
  commandCenter: () => request('/operations/command-center/'),
  masterData: () => request('/operations/master-data/'),
  workOrders: (query = '') => request(`/operations/work-orders/${query}`).then(unwrap),
  workOrder: (id) => request(`/operations/work-orders/${id}/`),
  workOrderTimeline: (id) => request(`/operations/work-orders/${id}/timeline/`),
  createWorkOrder: (payload) =>
    request('/operations/work-orders/', { method: 'POST', body: JSON.stringify(payload) }),
  updateWorkOrder: (id, payload) =>
    request(`/operations/work-orders/${id}/`, { method: 'PATCH', body: JSON.stringify(payload) }),
  workOrderAction: (id, action, payload = {}) =>
    request(`/operations/work-orders/${id}/${action}/`, {
      method: 'POST', body: JSON.stringify(payload),
    }),
  addWorkOrderTask: (id, payload) =>
    request(`/operations/work-orders/${id}/transport-tasks/`, {
      method: 'POST', body: JSON.stringify(payload),
    }),
  operationSteps: (query = '') =>
    request(`/operations/operation-steps/${query}`).then(unwrap),
  operationStepAction: (id, action, payload = {}) =>
    request(`/operations/operation-steps/${id}/${action}/`, {
      method: 'POST', body: JSON.stringify(payload),
    }),
  firstArticle: (id) => request(`/operations/operation-steps/${id}/first-article/`),
  firstArticlePreview: (id, version) =>
    `${API_BASE}/operations/operation-steps/${id}/first-article/preview/?v=${version}`,
  uploadFirstArticle: (id, payload) =>
    request(`/operations/operation-steps/${id}/first-article/`, { method: 'POST', body: payload }),
  firstArticleAction: (id, action, payload) =>
    request(`/operations/operation-steps/${id}/first-article/${action}/`, {
      method: 'POST', body: JSON.stringify(payload),
    }),
  workCalendars: (query = '') =>
    request(`/operations/work-calendars/${query}`).then(unwrap),
  createWorkCalendar: (payload) =>
    request('/operations/work-calendars/', { method: 'POST', body: JSON.stringify(payload) }),
  ingestExecutionEvent: (payload) =>
    request('/operations/execution-events/ingest/', {
      method: 'POST', body: JSON.stringify(payload),
    }),
  alerts: (query = '') => request(`/operations/alerts/${query}`).then(unwrap),
  alertAction: (id, action) =>
    request(`/operations/alerts/${id}/${action}/`, { method: 'POST', body: '{}' }),
  createSite: (payload) =>
    request('/operations/sites/', { method: 'POST', body: JSON.stringify(payload) }),
  createProduct: (payload) =>
    request('/operations/products/', { method: 'POST', body: JSON.stringify(payload) }),
  createEquipment: (payload) =>
    request('/operations/equipment/', { method: 'POST', body: JSON.stringify(payload) }),
  updateEquipment: (id, payload) =>
    request(`/operations/equipment/${id}/`, { method: 'PATCH', body: JSON.stringify(payload) }),

  // --- 视觉检测（ManufacturingVision，任务 4/5）---
  visionOverview: () => request('/vision/overview/'),
  visionAlgoStatus: () => request('/vision/algo/status/'),
  visionSamples: () => request('/vision/samples/'),
  visionCrack: (payload) => postVision('/vision/crack/', payload),
  visionDefect: (payload) => postVision('/vision/algo/defect/', payload),
  visionDetectDefect: (payload) => postVision('/vision/detect/defect/', payload),
  visionDetect: (payload) => postVision('/vision/detect/', payload),
  visionRecords: (query = '') => request(`/vision/records/${query}`).then(unwrap),
  visionRecord: (id) => request(`/vision/records/${id}/`),
  deleteVisionRecord: (id) => request(`/vision/records/${id}/`, { method: 'DELETE' }),
  visionSampleImageUrl: (group, name) =>
    `${API_BASE}/vision/samples/${encodeURIComponent(group)}/${encodeURIComponent(name)}/`,

  // --- 设备状态监测（任务 6）---
  equipmentOverview: () => request('/equipment/overview/'),
  equipmentSample: (scenario = 'worn') =>
    request(`/equipment/sample/?scenario=${encodeURIComponent(scenario)}`),
  equipmentModel: () => request('/equipment/model/'),
  equipmentDatasetCompare: () => request('/equipment/algo/dataset-compare/'),
  equipmentDiagnose: (payload) => postVision('/equipment/diagnose/', payload),
  equipmentRecords: (query = '') => request(`/equipment/records/${query}`).then(unwrap),
  equipmentRecord: (id) => request(`/equipment/records/${id}/`),
  deleteEquipmentRecord: (id) =>
    request(`/equipment/records/${id}/`, { method: 'DELETE' }),
  // 刀具与换刀闭环
  equipmentTools: () => request('/equipment/tools/').then(unwrap),
  toolChangeHistory: () => readAll('/equipment/tool-changes/'),
  toolArchive: async () => {
    const [tools, changes, tasks] = await Promise.all([
      readAll('/equipment/tools/'),
      readAll('/equipment/tool-changes/'),
      readAll('/tasks/'),
    ])
    return {
      tools,
      changes,
      tasks: tasks.filter((task) => ['tool_change', 'tool_return'].includes(task.biz_type)),
    }
  },
  toolAdvice: (id, nextTaskMinutes = 90) =>
    request(`/equipment/tools/${id}/advice/`, {
      method: 'POST',
      body: JSON.stringify({ next_task_minutes: nextTaskMinutes }),
    }),
  toolDispatch: (id, workOrderId = null) =>
    request(`/equipment/tools/${id}/dispatch/`, {
      method: 'POST',
      body: JSON.stringify({ actor: 'manufacturing-ui', work_order_id: workOrderId }),
    }),
  toolChanges: () => request('/equipment/tool-changes/').then(unwrap),
  toolReturn: (recordId) =>
    request(`/equipment/tool-changes/${recordId}/return/`, {
      method: 'POST',
      body: JSON.stringify({ actor: 'manufacturing-ui' }),
    }),
  toolChange: (id) =>
    request(`/equipment/tools/${id}/change/`, {
      method: 'POST',
      body: JSON.stringify({ actor: 'manufacturing-ui' }),
    }),

  // --- 订单需求预测（任务 7）---
  forecastOverview: () => request('/forecast/overview/'),
  forecastSample: (days = 240) => request(`/forecast/sample/?days=${days}`),
  forecastPredict: (payload) => postVision('/forecast/predict/', payload),
  forecastRuns: (query = '') => request(`/forecast/runs/${query}`).then(unwrap),
  forecastRun: (id) => request(`/forecast/runs/${id}/`),
  deleteForecastRun: (id) => request(`/forecast/runs/${id}/`, { method: 'DELETE' }),
}
