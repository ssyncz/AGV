<script setup>
import { computed } from 'vue'
import InkMetric from './InkMetric.vue'
import InkMark from './InkMark.vue'

const props = defineProps({
  state: { type: String, default: 'normal' },
  modelLabel: { type: String, default: 'LightGBM 三态' },
  ruleCount: { type: Number, default: 0 },
  anomalyRatio: { type: Number, default: null },
  anomalyHigh: { type: Boolean, default: false },
  anomalyMethod: { type: String, default: 'ECOD' },
})

const conclusion = computed(() => ({
  normal: { label: '正常', tone: 'green', icon: 'blade' },
  worn: { label: '磨损', tone: 'gold', icon: 'insert' },
  fault: { label: '故障', tone: 'red', icon: 'bell' },
})[props.state] || { label: props.state, tone: 'indigo', icon: 'compass' })
</script>

<template>
  <section class="decision-flow" aria-label="诊断依据与综合结论">
    <div class="decision-inputs">
      <InkMetric :label="modelLabel" icon="blade" tone="jade"><small>监督分类</small></InkMetric>
      <InkMetric label="规则阈值" icon="bell" :tone="ruleCount ? 'gold' : 'indigo'"><small>命中 {{ ruleCount }} 条</small></InkMetric>
      <InkMetric :label="anomalyMethod + ' 无监督'" icon="compass" tone="violet">
        <small :class="{ 'anomaly-alert': anomalyHigh }">{{ anomalyRatio == null ? '本次未记录越界率' : `越界 ${(anomalyRatio * 100).toFixed(1)}%` }}</small>
      </InkMetric>
    </div>

    <div class="decision-merge" aria-hidden="true">
      <i class="merge-branch merge-top" data-ink-tone="jade"></i>
      <i class="merge-branch merge-middle" :data-ink-tone="ruleCount ? 'gold' : 'indigo'"></i>
      <i class="merge-branch merge-bottom" data-ink-tone="violet"></i>
      <span class="merge-seal"></span>
    </div>

    <div class="decision-result" :data-ink-tone="conclusion.tone">
      <InkMark :icon="conclusion.icon" :tone="conclusion.tone" />
      <span>综合结论</span>
      <strong>{{ conclusion.label }}</strong>
    </div>
  </section>
</template>

<style scoped>
.decision-flow {
  display: grid;
  grid-template-columns: minmax(210px, 1.12fr) minmax(60px, .72fr) minmax(165px, 1fr);
  width: 100%;
  padding: clamp(12px, 1.8vw, 24px);
  background: var(--fill-1);
  border: 1px solid var(--line);
  border-radius: 14px;
}
.decision-inputs { display: grid; gap: 8px; grid-template-rows: repeat(3, minmax(66px, 1fr)); }
.decision-inputs .ink-metric { align-content: center; gap: 5px; }
.decision-inputs small { margin-inline-start: 35px; color: var(--muted); }
.decision-inputs .anomaly-alert { color: var(--warn-fg); }
.decision-merge { position: relative; min-height: 42px; }
.merge-branch {
  position: absolute;
  inset-inline: 0;
  border-color: color-mix(in srgb, var(--ink-accent) 62%, var(--line));
  border-style: solid;
  border-width: 0;
}
.merge-top { inset-block: 15% 50%; border-width: 2px 2px 0 0; border-top-right-radius: 55% 95%; }
.merge-middle { top: 50%; border-top-width: 2px; }
.merge-bottom { inset-block: 50% 15%; border-width: 0 2px 2px 0; border-bottom-right-radius: 55% 95%; }
.merge-seal {
  position: absolute;
  top: 50%;
  right: 0;
  width: 12px;
  aspect-ratio: 1;
  transform: translate(50%, -50%) rotate(45deg);
  border: 2px solid var(--panel);
  background: var(--cyan);
  z-index: 1;
}
.decision-result {
  display: grid;
  align-content: center;
  justify-items: center;
  gap: 8px;
  align-self: stretch;
  min-height: 116px;
  padding: 14px;
  text-align: center;
  border: 1px solid color-mix(in srgb, var(--ink-accent) 48%, var(--line));
  border-radius: 11px;
  background: radial-gradient(ellipse at 50% 34%, color-mix(in srgb, var(--ink-accent) 17%, var(--panel)), var(--panel) 88%);
  color: var(--ink-accent);
}
.decision-result .ink-mark { width: 46px; height: 46px; font-size: 22px; }
.decision-result span { font-size: 13px; }
.decision-result strong { font: 700 clamp(27px, 3vw, 42px) var(--font-ink); }
@media (prefers-reduced-motion: no-preference) {
  .merge-branch { transform-origin: left; animation: merge-in 480ms ease-out both; }
  .merge-middle { animation-delay: 70ms; }
  .merge-bottom { animation-delay: 140ms; }
  .decision-result { animation: conclusion-in 420ms 230ms ease-out both; }
}
@keyframes merge-in { from { transform: scaleX(.1); opacity: .3; } to { transform: scaleX(1); opacity: 1; } }
@keyframes conclusion-in { from { opacity: .45; } to { opacity: 1; } }
@media (max-width: 680px) {
  .decision-flow { grid-template-columns: minmax(0, 1fr); }
  .decision-merge { min-height: 28px; }
  .merge-branch { display: none; }
  .merge-seal { right: 50%; top: 50%; }
}
</style>
