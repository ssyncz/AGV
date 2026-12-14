<script setup>
import WuxiaIcon from './WuxiaIcon.vue'

defineProps({
  title: { type: String, required: true },
  image: { type: String, required: true },
  icon: { type: String, required: true },
  metrics: { type: Array, required: true },
})
</script>

<template>
  <section class="ink-summary" :aria-label="title">
    <img class="ink-summary-art" :src="image" alt="" />
    <div class="ink-summary-title"><WuxiaIcon :name="icon" /><h2>{{ title }}</h2></div>
    <dl>
      <div v-for="metric in metrics" :key="metric.label" class="summary-metric status-tile" :class="`badge-${metric.status || 'neutral'}`">
        <dt><span class="summary-metric-icon" aria-hidden="true"><WuxiaIcon :name="metric.icon || 'scroll'" /></span>{{ metric.label }}</dt>
        <dd>{{ metric.value ?? '—' }}</dd>
      </div>
    </dl>
  </section>
</template>

<style scoped>
.ink-summary {
  position: relative;
  isolation: isolate;
  overflow: hidden;
  padding: 14px clamp(14px, 2.4vw, 29px) 15px;
  margin-bottom: 14px;
  border: 1px solid var(--line);
  border-radius: var(--radius);
  background: var(--glass);
}
.ink-summary-art {
  z-index: -1;
  position: absolute;
  inset: 0 0 0 auto;
  width: min(49%, 250px);
  height: 100%;
  object-fit: cover;
  object-position: right center;
  mix-blend-mode: multiply;
  mask-image: linear-gradient(90deg, transparent, #000 39%);
}
.ink-summary-title { display: flex; align-items: center; gap: 8px; color: var(--ink-seal); }
.ink-summary-title h2 { margin: 0; color: var(--text); font: 700 17px var(--font-ink); }
.ink-summary dl { display: flex; flex-wrap: wrap; gap: 9px; margin: 12px 0 0; }
.summary-metric {
  position: relative;
  display: grid;
  align-content: center;
  min-width: 132px;
  padding: 8px 12px 9px 47px;
}
.summary-metric-icon {
  position: absolute;
  top: 50%;
  inset-inline-start: 9px;
  transform: translateY(-50%);
  display: grid;
  place-items: center;
  width: 29px;
  height: 29px;
  border: 1px solid var(--state-line);
  border-radius: 6px;
  background: color-mix(in srgb, var(--tile-fg) 10%, transparent);
  font-size: 13px;
}
.summary-metric dt { font-size: 12px; font-weight: 650; }
.summary-metric dd { margin: 0; font: 750 24px/1.1 var(--font-num); font-variant-numeric: tabular-nums; }
:global(html[data-theme="dark"]) .ink-summary-art { mix-blend-mode: normal; opacity: .65; }
@media (max-width: 680px) {
  .ink-summary-art { opacity: .26; width: 58%; }
  :global(html[data-theme="dark"]) .ink-summary-art { opacity: .26; }
  .ink-summary dl { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 7px; }
  .summary-metric { min-width: 0; padding-inline: 38px 7px; }
  .summary-metric-icon { width: 24px; height: 24px; inset-inline-start: 7px; font-size: 11px; }
}
</style>
