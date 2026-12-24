import { createRouter, createWebHashHistory } from 'vue-router'
import AgvView from './views/AgvView.vue'
import AlertCenterView from './views/AlertCenterView.vue'
import CommandCenterView from './views/CommandCenterView.vue'
import ToolWorkflowHomeView from './views/ToolWorkflowHomeView.vue'
import DispatchView from './views/DispatchView.vue'
import EquipmentView from './views/EquipmentView.vue'
import ForecastView from './views/ForecastView.vue'
import MasterDataView from './views/MasterDataView.vue'
import PresentationView from './views/PresentationView.vue'
import TaskView from './views/TaskView.vue'
import ToolChangeView from './views/ToolChangeView.vue'
import TwinView from './views/TwinView.vue'
import VisionView from './views/VisionView.vue'
import WorkOrderView from './views/WorkOrderView.vue'

const routes = [
  { path: '/', redirect: '/workbench' },
  { path: '/workbench', name: 'workbench', component: ToolWorkflowHomeView, meta: { title: '工作台' } },
  { path: '/dashboard', name: 'dashboard', component: CommandCenterView, meta: { title: '生产总览' } },
  { path: '/work-orders', name: 'work-orders', component: WorkOrderView, meta: { title: '生产工单' } },
  { path: '/alerts', name: 'alerts', component: AlertCenterView, meta: { title: '告警中心' } },
  { path: '/dispatch', name: 'dispatch', component: DispatchView, meta: { title: 'AGV 调度' } },
  { path: '/tasks', name: 'tasks', component: TaskView, meta: { title: '运输任务' } },
  { path: '/twin', name: 'twin', component: TwinView, meta: { title: '三维地图' } },
  { path: '/map', name: 'map', redirect: (to) => ({ path: '/twin', query: to.query }) },
  {
    path: '/presentation',
    name: 'presentation',
    component: PresentationView,
    meta: { title: '异常闭环演示', immersive: true },
  },
  { path: '/plans', name: 'plans', redirect: (to) => ({ path: '/forecast', query: { ...to.query, step: 'plan' } }) },
  { path: '/agvs', name: 'agvs', component: AgvView, meta: { title: 'AGV 管理' } },
  {
    path: '/equipment',
    name: 'equipment',
    component: EquipmentView,
    meta: { title: '设备监测' },
    beforeEnter: (to) => {
      if (String(to.query.tab || '') !== 'tools') return true
      const query = { ...to.query }
      delete query.tab
      return { path: '/tool-change', query }
    },
  },
  { path: '/tool-change', name: 'tool-change', component: ToolChangeView, meta: { title: '换刀建议' } },
  {
    path: '/tool-archive',
    name: 'tool-archive',
    component: () => import('./views/ToolArchiveView.vue'),
    meta: { title: '刃迹 · 刀具档案' },
  },
  { path: '/vision', name: 'vision', component: VisionView, meta: { title: '质量检测' } },
  { path: '/forecast', name: 'forecast', component: ForecastView, meta: { title: '刀具订单预测' } },
  { path: '/master-data', name: 'master-data', component: MasterDataView, meta: { title: '主数据管理' } },
]

const router = createRouter({
  history: createWebHashHistory(),
  routes,
  scrollBehavior: () => ({ top: 0 }),
})

router.afterEach((to) => {
  let title = to.meta.title || '运营平台'
  if (to.path === '/vision' && to.query.step === 'result') title = '检测结果'
  if (to.path === '/equipment' && to.query.step === 'result') title = '诊断结果'
  if (to.path === '/forecast' && to.query.step === 'routes') title = '刀具运输路线配置'
  if (to.path === '/forecast' && to.query.step === 'result') title = '刀具订单预测结果'
  if (to.path === '/forecast' && to.query.step === 'plan') title = '刀具生产计划'
  if (to.path === '/forecast' && to.query.step === 'schedule') title = '刀具生产计划排程'
  if (to.path === '/work-orders' && to.query.view === 'create') title = '新建生产工单'
  if (to.path === '/work-orders' && to.query.work_order) title = '工单详情'
  document.title = `${title} · AURORA 三电智造`
})

export default router
