<script setup>
import { computed } from 'vue'
import { RouterLink, useRoute } from 'vue-router'

defineProps({
  embedded: { type: Boolean, default: false },
})

const route = useRoute()

const mainSteps = [
  { key: 'forecast', to: '/forecast', label: '进入预测', position: 'node-forecast' },
  { key: 'plan', to: { path: '/forecast', query: { step: 'plan' } }, label: '进入计划', position: 'node-plan' },
  { key: 'transport', to: { path: '/tasks', query: { scope: 'tool' } }, label: '运输任务', position: 'node-transport' },
  { key: 'dispatch', to: { path: '/dispatch', query: { scope: 'tool' } }, label: 'AGV调度', position: 'node-dispatch' },
  { key: 'twin', to: '/twin', label: '三维地图', position: 'node-twin' },
  { key: 'quality', to: '/vision', label: '产品质检', position: 'node-quality' },
]

const branchSteps = [
  { key: 'inspect', to: '/equipment', label: '机床检查', position: 'node-inspect' },
  { key: 'advice', to: '/tool-change', label: '换刀建议', position: 'node-advice' },
]

const activeKey = computed(() => {
  if (route.path === '/forecast') {
    return ['plan', 'routes', 'schedule'].includes(String(route.query.step || '')) ? 'plan' : 'forecast'
  }
  if (route.path === '/work-orders' || route.path === '/plans') return 'plan'
  if (route.path === '/equipment') return 'inspect'
  if (route.path === '/tool-change' || route.path === '/tool-archive') return 'advice'
  if (route.path === '/tasks') return 'transport'
  if (route.path === '/dispatch') return 'dispatch'
  if (route.path === '/twin' || route.path === '/map') return 'twin'
  if (route.path === '/vision') return 'quality'
  return ''
})
</script>

<template>
  <nav class="tool-flow" :class="{ embedded }" aria-label="全链路逻辑树">
    <div class="tool-flow-track">
      <svg class="flow-wires" viewBox="0 0 1000 220" preserveAspectRatio="none" aria-hidden="true">
        <path class="flow-line" d="M154 52 H168 M314 52 H328 M474 52 H488 M634 52 H648 M794 52 H808"></path>
        <path class="flow-head" d="M182 52 L168 45 L168 59 Z M342 52 L328 45 L328 59 Z M502 52 L488 45 L488 59 Z M662 52 L648 45 L648 59 Z M822 52 L808 45 L808 59 Z"></path>

        <path class="flow-line" d="M154 170 H168 M314 170 H408 V92"></path>
        <path class="flow-head" d="M182 170 L168 163 L168 177 Z M408 80 L401 94 L415 94 Z"></path>
      </svg>

      <RouterLink
        v-for="step in mainSteps"
        :key="step.key"
        :to="step.to"
        class="flow-node"
        :class="[step.position, { active: activeKey === step.key }]"
        :aria-current="activeKey === step.key ? 'step' : undefined"
      >
        <span class="flow-node-label">{{ step.label }}</span>
      </RouterLink>

      <RouterLink
        v-for="step in branchSteps"
        :key="step.key"
        :to="step.to"
        class="flow-node"
        :class="[step.position, { active: activeKey === step.key }]"
        :aria-current="activeKey === step.key ? 'step' : undefined"
      >
        <span class="flow-node-label">{{ step.label }}</span>
      </RouterLink>
    </div>
  </nav>
</template>

<style scoped>
.tool-flow {
  width: 100%;
  margin-bottom: 14px;
  padding: 6px 0 10px;
  overflow-x: auto;
  scrollbar-width: thin;
}

.tool-flow-track {
  position: relative;
  width: 100%;
  max-width: 1180px;
  min-width: 980px;
  height: 220px;
  margin: 0 auto;
  container-type: inline-size;
}

.tool-flow.embedded {
  margin: 0;
  padding: 0;
  overflow-x: auto;
  overflow-y: hidden;
}

.tool-flow.embedded .tool-flow-track {
  max-width: 1480px;
  min-width: 980px;
}

.flow-wires {
  position: absolute;
  inset: 0;
  z-index: 0;
  width: 100%;
  height: 100%;
  color: #f26b21;
  overflow: visible;
  filter: drop-shadow(0 1px 1px rgba(0, 0, 0, .24));
  pointer-events: none;
}

.flow-line {
  fill: none;
  stroke: currentColor;
  stroke-width: 4.8;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.flow-head {
  fill: currentColor;
  stroke: none;
}

.flow-node {
  position: absolute;
  z-index: 1;
  width: 13.2%;
  height: 56px;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 0 10px;
  box-sizing: border-box;
  border: 1px solid var(--line-strong);
  border-radius: 14px;
  color: var(--text);
  background: linear-gradient(145deg, var(--fill-1), var(--panel));
  box-shadow: 0 6px 14px rgba(37, 54, 48, .10);
  text-align: center;
  text-decoration: none;
  transform: translateX(-50%);
  transition: border-color 160ms ease, background 160ms ease, color 160ms ease, transform 160ms ease, box-shadow 160ms ease;
}

.flow-node:hover {
  z-index: 2;
  border-color: var(--green);
  background: var(--nav-hover-bg);
  box-shadow: 0 9px 18px color-mix(in srgb, var(--green) 18%, transparent);
  transform: translateX(-50%) translateY(-2px);
}

.flow-node.active {
  z-index: 3;
  border: 3px solid var(--green);
  background: var(--nav-active-bg);
  box-shadow:
    0 0 0 4px color-mix(in srgb, var(--green) 18%, transparent),
    0 12px 24px color-mix(in srgb, var(--green) 20%, transparent);
  transform: translateX(-50%) translateY(-2px) scale(1.07);
}

.flow-node-label {
  font-size: clamp(15px, 1.55cqw, 19px);
  font-weight: 850;
  letter-spacing: .01em;
  line-height: 1.15;
  white-space: nowrap;
}

.flow-node.active .flow-node-label {
  color: color-mix(in srgb, var(--green) 82%, var(--text));
  font-weight: 950;
}

.node-forecast { left: 8.8%; top: 24px; }
.node-plan { left: 24.8%; top: 24px; }
.node-transport { left: 40.8%; top: 24px; }
.node-dispatch { left: 56.8%; top: 24px; }
.node-twin { left: 72.8%; top: 24px; }
.node-quality { left: 88.8%; top: 24px; }
.node-inspect { left: 8.8%; top: 142px; }
.node-advice { left: 24.8%; top: 142px; }

@media (max-width: 900px) {
  .tool-flow { padding-inline: 4px; }
  .tool-flow-track { margin-left: 0; margin-right: 0; }
}
</style>
