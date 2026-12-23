<script setup>
import { computed, KeepAlive, onMounted, onUnmounted, ref, watch } from 'vue'
import { RouterLink, RouterView, useRoute } from 'vue-router'
import { api } from './api'
import WuxiaIcon from './components/WuxiaIcon.vue'
import ToolWorkflowNav from './components/ToolWorkflowNav.vue'

const route = useRoute()
const loading = ref(true)
const refreshing = ref(false)
const online = ref(false)
const overview = ref({})
const mapData = ref({ nodes: [], edges: [], agvs: [], active_routes: [] })
const agvs = ref([])
const tasks = ref([])
const dispatches = ref([])
const orderFocusStatus = ref('')
const toast = ref(null)
const sidebarCollapsed = ref(false)
let pollTimer = null
let toastTimer = null
const liveRoutes = new Set(['workbench', 'dispatch', 'tasks', 'twin', 'agvs'])

try {
  sidebarCollapsed.value = window.localStorage.getItem('agv-sidebar-collapsed') === '1'
} catch {
  // Local storage may be unavailable in privacy-restricted browser contexts.
}

// 在整站共用的水墨主题中切换深浅配色。
const theme = ref(document.documentElement.dataset.theme === 'light' ? 'light' : 'dark')
const themeLabel = computed(() => (theme.value === 'dark' ? '夜墨' : '宣纸'))

function applyTheme(next) {
  theme.value = next
  document.documentElement.dataset.theme = next
  const meta = document.querySelector('meta[name="theme-color"]')
  if (meta) meta.setAttribute('content', next === 'light' ? '#f3efe3' : '#212622')
  // 手动切换后去掉 ?theme=，避免刷新时 URL 参数又把主题拉回去
  const url = new URL(window.location.href)
  if (url.searchParams.has('theme')) {
    url.searchParams.delete('theme')
    window.history.replaceState(null, '', `${url.pathname}${url.search}${url.hash}`)
  }
  try { localStorage.setItem('agv-theme', next) } catch { /* 隐私模式下忽略 */ }
}

function toggleTheme() {
  applyTheme(theme.value === 'dark' ? 'light' : 'dark')
}

const navigationSections = [
  {
    label: '主链路',
    showLabel: false,
    items: [
      { id: 'workbench', to: '/workbench', label: '工作台', icon: 'blade', group: '总览', match: (route) => route.path === '/workbench' },
      {
        id: 'forecast',
        to: '/forecast',
        label: '刀具订单预测',
        icon: 'abacus',
        group: '主链路',
        match: (route) => route.path === '/forecast' && !['plan', 'routes', 'schedule'].includes(String(route.query.step || '')),
      },
      {
        id: 'plan',
        to: { path: '/forecast', query: { step: 'plan' } },
        label: '生产计划',
        icon: 'calendar',
        group: '主链路',
        match: (route) => (route.path === '/forecast' && ['plan', 'routes', 'schedule'].includes(String(route.query.step || ''))) || route.path === '/plans',
      },
      { id: 'work-orders', to: '/work-orders', label: '加工工单', icon: 'scroll', group: '主链路', match: (route) => route.path === '/work-orders' },
      {
        id: 'equipment',
        to: '/equipment',
        label: '设备监测',
        icon: 'insert',
        group: '主链路',
        match: (route) => route.path === '/equipment',
      },
      {
        id: 'tools',
        to: '/tool-change',
        label: '换刀建议',
        icon: 'blade',
        group: '主链路',
        match: (route) => route.path === '/tool-change' || route.path === '/tool-archive',
      },
      {
        id: 'tasks',
        to: { path: '/tasks', query: { scope: 'tool' } },
        label: '运输任务',
        icon: 'cart',
        group: '主链路',
        match: (route) => route.path === '/tasks',
      },
      {
        id: 'dispatch',
        to: { path: '/dispatch', query: { scope: 'tool' } },
        label: 'AGV 调度',
        icon: 'dart',
        group: '主链路',
        match: (route) => route.path === '/dispatch',
      },
      { id: 'twin', to: '/twin', label: '三维地图', icon: 'fan', group: '主链路', match: (route) => ['/twin', '/map'].includes(route.path) },
    ],
  },
  {
    label: '其他功能',
    items: [
      { id: 'dashboard', to: '/dashboard', label: '生产总览', icon: 'compass', group: '其他功能', match: (route) => route.path === '/dashboard' },
      { id: 'vision', to: '/vision', label: '视觉质检', icon: 'lens', group: '其他功能', match: (route) => route.path === '/vision' },
      { id: 'agvs', to: '/agvs', label: 'AGV 管理', icon: 'wheel', group: '其他功能', match: (route) => route.path === '/agvs' },
      { id: 'alerts', to: '/alerts', label: '告警中心', icon: 'bell', group: '其他功能', match: (route) => route.path === '/alerts' },
      { id: 'master-data', to: '/master-data', label: '基础数据', icon: 'book', group: '其他功能', match: (route) => route.path === '/master-data' },
    ],
  },
]

const sidebarSections = computed(() => navigationSections
  .filter((section) => section.showInSidebar !== false)
  .map((section) => section.label === '主链路'
    ? { ...section, items: section.items.filter((item) => item.id === 'workbench') }
    : section))
const flatNavigation = navigationSections.flatMap((section) => section.items)
const navigationMemory = ref({})
try {
  const stored = JSON.parse(window.sessionStorage.getItem('agv-navigation-memory') || '{}')
  navigationMemory.value = stored && typeof stored === 'object' ? stored : {}
} catch {
  navigationMemory.value = {}
}
function navigationTarget(item) {
  return navigationMemory.value[item.id] || item.to
}
const currentNavItem = computed(() => flatNavigation.find((item) => item.match(route)))
const isNavActive = (item) => item.match(route)
const workflowNavRoutes = new Set(['forecast', 'work-orders', 'equipment', 'tool-change', 'tool-archive', 'tasks', 'dispatch', 'twin', 'vision'])
const showWorkflowNav = computed(() => workflowNavRoutes.has(String(route.name || '')))

const currentTitle = computed(() => {
  if (route.path === '/vision' && route.query.step === 'result') return '检测结果'
  if (route.path === '/equipment' && route.query.step === 'result') return '诊断结果'
  if (route.path === '/forecast' && route.query.step === 'routes') return '刀具运输路线配置'
  if (route.path === '/forecast' && route.query.step === 'result') return '刀具订单预测结果'
  if (route.path === '/forecast' && route.query.step === 'plan') return '刀具生产计划'
  if (route.path === '/forecast' && route.query.step === 'schedule') return '刀具生产计划排程'
  if (route.path === '/work-orders' && route.query.view === 'create') return '新建生产工单'
  if (route.path === '/work-orders' && route.query.work_order) return '工单详情'
  return route.meta.title || '运营平台'
})
const immersiveRoute = computed(() => route.meta.immersive === true)
const currentSectionTab = computed(() => currentNavItem.value?.tabs?.find((tab) =>
  tab.path === route.path && (tab.tab == null || String(route.query.tab || '') === tab.tab),
))
const currentGroup = computed(() => currentNavItem.value?.group || '业务中心')

watch(
  [() => route.fullPath, currentNavItem],
  ([fullPath, item]) => {
    if (!item) return
    navigationMemory.value = { ...navigationMemory.value, [item.id]: fullPath }
    try {
      window.sessionStorage.setItem('agv-navigation-memory', JSON.stringify(navigationMemory.value))
    } catch {
      // The current in-memory navigation position still works when storage is unavailable.
    }
  },
  { immediate: true },
)


function toggleSidebar() {
  sidebarCollapsed.value = !sidebarCollapsed.value
}

const sharedProps = computed(() => {
  if (route.name === 'workbench') return { tasks: tasks.value, loading: loading.value }
  if (route.name === 'dispatch') return { tasks: tasks.value, agvs: agvs.value, nodes: mapData.value.nodes || [], online: online.value }
  if (route.name === 'tasks') return { tasks: tasks.value, nodes: mapData.value.nodes || [] }
  if (route.name === 'agvs') return { agvs: agvs.value }
  return {}
})

function showToast(message, type = 'success') {
  toast.value = { message, type }
  clearTimeout(toastTimer)
  toastTimer = setTimeout(() => { toast.value = null }, 4200)
}

async function loadAll(silent = false) {
  if (!silent) refreshing.value = true
  try {
    const [summary, fleet, taskList, dispatchList, graph] = await Promise.all([
      api.overview(), api.agvs(), api.tasks(), api.dispatches(), api.map(),
    ])
    overview.value = summary
    agvs.value = fleet
    tasks.value = taskList
    dispatches.value = dispatchList
    mapData.value = graph
    online.value = true
  } catch (error) {
    online.value = false
    if (!silent) showToast(`无法连接后端：${error.message}`, 'error')
  } finally {
    loading.value = false
    refreshing.value = false
  }
}

function handleNotify(payload) {
  showToast(payload.message, payload.type || 'success')
}

function configurePolling() {
  clearInterval(pollTimer)
  pollTimer = null
  if (!liveRoutes.has(route.name)) return
  pollTimer = setInterval(() => loadAll(true), 8000)
}

onMounted(() => {
  loadAll()
  configurePolling()
})

watch(() => route.name, (name, previous) => {
  configurePolling()
  if (previous) loadAll(true)
})

watch(sidebarCollapsed, (collapsed) => {
  try {
    window.localStorage.setItem('agv-sidebar-collapsed', collapsed ? '1' : '0')
  } catch {
    // Keep the current session state even if persistence is unavailable.
  }
})

onUnmounted(() => {
  clearInterval(pollTimer)
  clearTimeout(toastTimer)
})
</script>

<template>
  <div class="app-frame" :class="{ 'immersive-mode': immersiveRoute }">
    <div class="titlebar">
      <div class="titlebar-title">{{ currentTitle }} — 刀剑如梦</div>
      <div class="titlebar-side">
        <button
          class="theme-toggle"
          type="button"
          :title="`当前：${themeLabel}（点击切换）`"
          :aria-label="`切换主题，当前 ${themeLabel}`"
          @click="toggleTheme"
        >
          <svg v-if="theme === 'dark'" viewBox="0 0 24 24" aria-hidden="true">
            <path d="M21 12.8A8.6 8.6 0 1 1 11.1 3a6.9 6.9 0 0 0 9.9 9.8z" />
          </svg>
          <svg v-else viewBox="0 0 24 24" aria-hidden="true">
            <circle cx="12" cy="12" r="4.2" />
            <path d="M12 2.8v2.1M12 19.1v2.1M4.5 4.5l1.5 1.5M18 18l1.5 1.5M2.8 12h2.1M19.1 12h2.1M4.5 19.5 6 18M18 6l1.5-1.5" />
          </svg>
        </button>
        <span class="sync-chip" :class="{ offline: !online }">{{ online ? '运营服务已连接' : '后端未连接' }}</span>
      </div>
    </div>

    <div class="app-shell" :class="{ 'sidebar-collapsed': sidebarCollapsed }">
      <aside class="sidebar">
        <div class="sidebar-drift" aria-hidden="true">
          <i v-for="leaf in 4" :key="leaf"></i>
        </div>
        <div class="brand">
          <img class="brand-logo" src="/dao-jian-logo.png" alt="" />
          <div class="brand-copy">
            <div class="brand-title">刀剑如梦</div>
            <div class="brand-subtitle">刀具运维 · AGV 调度</div>
          </div>
          <button
            class="sidebar-toggle"
            type="button"
            :title="sidebarCollapsed ? '展开侧边栏' : '收起侧边栏'"
            :aria-label="sidebarCollapsed ? '展开侧边栏' : '收起侧边栏'"
            :aria-expanded="!sidebarCollapsed"
            @click="toggleSidebar"
          >
            <span aria-hidden="true">{{ sidebarCollapsed ? '›' : '‹' }}</span>
          </button>
        </div>
        <nav class="sidebar-nav" aria-label="业务流程导航">
          <template v-for="section in sidebarSections" :key="section.label">
            <div v-if="section.showLabel !== false" class="nav-section-label">{{ section.label }}</div>
            <RouterLink
              v-for="item in section.items"
              :key="item.id"
              :to="navigationTarget(item)"
              class="nav-item"
              active-class="nav-route-active"
              exact-active-class="nav-route-exact"
              :class="{ active: isNavActive(item), 'home-nav': item.id === 'workbench' }"
              :title="item.label"
              :aria-label="item.label"
            >
              <span class="nav-icon"><WuxiaIcon :name="item.icon" /></span><span class="nav-text">{{ item.label }}</span>
            </RouterLink>
          </template>
        </nav>
        <div class="sidebar-foot">
          <strong>
            <span class="connection-dot" :class="{ error: !online }"></span>
            <span class="sidebar-status-text">{{ online ? '运营服务在线' : '后端连接异常' }}</span>
          </strong>
        </div>
      </aside>

      <main class="main-area">
        <div class="main-head">
          <header class="topbar">
            <div class="page-head">
              <div v-if="currentGroup !== currentTitle" class="page-eyebrow">{{ currentGroup }}</div>
              <div class="page-title-row">
                <h1 class="page-title">{{ currentTitle }}</h1>
              </div>
            </div>
            <div class="top-actions">
              <span class="muted small" :class="{ offline: !online && !refreshing }">
                {{ refreshing ? '正在同步...' : online ? '数据已同步' : '数据同步失败' }}
              </span>
              <button class="btn" :disabled="refreshing" @click="loadAll()">刷新共享数据</button>
            </div>
          </header>

        </div>

        <ToolWorkflowNav v-if="showWorkflowNav" />

        <RouterView v-slot="{ Component }">
          <KeepAlive>
            <component
              :is="Component"
              v-if="Component"
              :key="route.name"
              v-bind="sharedProps"
              @refresh="loadAll(true)"
              @notify="handleNotify"
            />
          </KeepAlive>
        </RouterView>
      </main>
    </div>

    <div v-if="loading" class="loading-shade"><div class="spinner"></div></div>
    <div v-if="toast" class="toast" :class="toast.type">{{ toast.message }}</div>
  </div>
</template>

<style scoped>
.app-frame.immersive-mode {
  height: 100vh;
  margin: 0;
  border: 0;
  border-radius: 0;
  background: #f3efe3;
}

.app-frame.immersive-mode .titlebar,
.app-frame.immersive-mode .sidebar,
.app-frame.immersive-mode .main-head {
  display: none;
}

.app-frame.immersive-mode .app-shell,
.app-frame.immersive-mode .main-area {
  width: 100%;
  height: 100%;
  padding: 0;
  overflow: hidden;
}

.main-head {
  position: sticky;
  top: 0;
  z-index: 20;
  margin: 0 0 12px;
  background: var(--topbar-bg);
}

.main-head .topbar {
  position: relative;
  isolation: isolate;
  z-index: auto;
  margin-bottom: 0;
  min-height: 76px;
  padding: 8px 0 7px;
  align-items: center;
}

.top-actions .offline::before { background: var(--red); box-shadow: 0 0 0 3px var(--tint-red); }

.main-head .topbar::before {
  content: "";
  position: absolute;
  z-index: -1;
  inset: 0 0 1px auto;
  width: min(48%, 390px);
  opacity: var(--ink-wash);
  background: url("/dao-jian-wuxia-banner.webp") 46% 82% / 900px auto no-repeat;
  mix-blend-mode: multiply;
  mask-image: linear-gradient(90deg, transparent, #000 65%);
  pointer-events: none;
}

:global(html[data-theme="dark"]) .main-head .topbar::before {
  filter: invert(1) grayscale(1);
  mix-blend-mode: screen;
}

.section-tabs {
  width: fit-content;
  max-width: 100%;
  display: flex;
  align-items: center;
  gap: 3px;
  margin: 0 0 10px;
  padding: 3px;
  overflow-x: auto;
  border: 1px solid var(--line);
  border-radius: 11px;
  background: var(--glass);
  scrollbar-width: none;
}

.section-tabs::-webkit-scrollbar {
  display: none;
}

.section-tab {
  min-height: 31px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 6px 12px;
  border: 1px solid transparent;
  border-radius: 8px;
  color: var(--muted);
  font-family: var(--font-kai);
  font-size: 13px;
  font-weight: 650;
  letter-spacing: 0.035em;
  white-space: nowrap;
  text-decoration: none;
  transition: color 150ms ease, border-color 150ms ease, background 150ms ease, box-shadow 150ms ease;
}

.section-tab:hover {
  color: var(--text);
  background: var(--nav-hover-bg);
}

.section-tab.active {
  color: var(--nav-active-fg);
  border-color: var(--line);
  background: var(--nav-active-bg);
  box-shadow: var(--nav-active-shadow);
}

.sidebar-nav {
  gap: 2px;
  padding-top: 1px;
}

.sidebar .brand-title,
.sidebar .brand-subtitle,
.sidebar .sidebar-nav .nav-item,
.sidebar .sidebar-foot strong,
.sidebar .sidebar-foot span {
  color: #000;
}

.sidebar .brand-title {
  font-size: 20px;
}

.sidebar .brand-subtitle {
  font-size: 13px;
}

.nav-section-label {
  margin: 12px 8px 5px;
  padding-top: 12px;
  border-top: 1px solid var(--line-strong);
  color: var(--text-soft);
  font-size: 16px;
  font-weight: 800;
  letter-spacing: .03em;
}

.nav-section-label:first-child { margin-top: 1px; padding-top: 0; border-top: none; }

.sidebar-nav .nav-item {
  min-height: 48px;
  padding: 10px 12px;
  font-size: 18px;
  font-weight: 700;
  letter-spacing: .01em;
}

.sidebar-nav .nav-item.home-nav {
  min-height: 54px;
  margin-bottom: 4px;
  padding: 8px 10px;
  font-size: 22px;
  font-weight: 900;
  letter-spacing: .02em;
}

.sidebar-nav .nav-item.home-nav .nav-icon {
  width: 34px;
  height: 34px;
  font-size: 19px;
}

.sidebar-nav .nav-icon {
  width: 28px;
  height: 28px;
  display: grid;
  place-items: center;
  border: 1px solid var(--line);
  border-radius: 8px;
  background: var(--fill-1);
  font-size: 16px;
}

.sidebar-nav .nav-item.active .nav-icon,
.sidebar-nav .nav-item.router-link-active .nav-icon {
  border-color: var(--nav-active-line);
  background: var(--nav-active-bg);
}

.sidebar-nav .nav-item.active,
.sidebar-nav .nav-item.router-link-active {
  color: #000;
  font-weight: 700;
}

.sidebar-nav .nav-item.home-nav.active {
  font-weight: 900;
}

.sidebar-nav .nav-item:hover {
  color: #000;
}

.sidebar .sidebar-foot strong {
  font-size: 14px;
  font-weight: 700;
}

.sidebar .sidebar-status-text {
  font-size: 14px;
}

.sidebar-toggle {
  width: 30px;
  height: 30px;
  display: grid;
  place-items: center;
  flex: 0 0 auto;
  margin-left: auto;
  padding: 0;
  border: 1px solid var(--line);
  border-radius: 9px;
  color: #000;
  background: var(--btn-bg);
  box-shadow: var(--btn-shadow);
  font-size: 20px;
  line-height: 1;
  cursor: pointer;
  transition: color 150ms ease, border-color 150ms ease, background 150ms ease, transform 150ms ease;
}

.sidebar-toggle:hover {
  color: #000;
  border-color: var(--nav-active-line);
  background: var(--nav-hover-bg);
}

.sidebar-toggle:active {
  transform: scale(0.95);
}

.sidebar {
  flex-basis: 272px;
  width: 272px;
  transition: flex-basis 180ms ease, width 180ms ease, padding 180ms ease;
}

@media (min-width: 821px) {
  .app-shell.sidebar-collapsed .sidebar {
    flex-basis: 78px;
    width: 78px;
    padding-inline: 10px;
  }

  .app-shell.sidebar-collapsed .brand {
    flex-direction: column;
    gap: 10px;
    padding-inline: 0;
  }

  .app-shell.sidebar-collapsed .brand-copy,
  .app-shell.sidebar-collapsed .nav-text,
  .app-shell.sidebar-collapsed .nav-section-label,
  .app-shell.sidebar-collapsed .sidebar-status-text {
    display: none;
  }

  .app-shell.sidebar-collapsed .sidebar-nav { gap: 5px; }

  .app-shell.sidebar-collapsed .sidebar-toggle {
    margin-left: 0;
  }

  .app-shell.sidebar-collapsed .sidebar-nav .nav-item {
    justify-content: center;
    padding-inline: 0;
  }

  .app-shell.sidebar-collapsed .sidebar-nav .nav-icon {
    width: 32px;
    height: 32px;
  }

  .app-shell.sidebar-collapsed .nav-item.active::before,
  .app-shell.sidebar-collapsed .nav-item.router-link-active::before {
    left: -10px;
  }

  .app-shell.sidebar-collapsed .sidebar-foot {
    display: grid;
    place-items: center;
    padding: 8px 4px;
    border-color: transparent;
    background: transparent;
  }

  .app-shell.sidebar-collapsed .sidebar-foot strong {
    justify-content: center;
    margin: 0;
  }
}

@media (max-width: 820px) {
  .sidebar-toggle {
    display: none;
  }
}

@media (max-width: 720px) {
  .main-head {
    margin-bottom: 10px;
  }

  .main-head .topbar {
    min-height: 64px;
    padding: 8px 0;
  }

  .section-tabs {
    width: 100%;
    margin-top: 0;
  }

  .section-tab {
    flex: 1 0 auto;
  }
}
</style>
