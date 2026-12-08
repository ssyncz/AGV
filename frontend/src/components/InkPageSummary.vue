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
      <div v-for="metric in metrics" :key="metric.label">
        <dt>{{ metric.label }}</dt>
        <dd :class="{ warning: metric.warning && metric.value > 0 }">{{ metric.value ?? '—' }}</dd>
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
.ink-summary dl { display: flex; flex-wrap: wrap; gap: 10px 34px; margin: 9px 0 0; }
.ink-summary dt { color: var(--muted); font-size: 12px; }
.ink-summary dd { margin: 2px 0 0; color: var(--text); font: 700 24px var(--font-num); }
.ink-summary dd.warning { color: var(--danger-fg); }
:global(html[data-theme="dark"]) .ink-summary-art { mix-blend-mode: normal; opacity: .65; }
@media (max-width: 680px) {
  .ink-summary-art { opacity: .26; width: 58%; }
  :global(html[data-theme="dark"]) .ink-summary-art { opacity: .26; }
  .ink-summary dl { gap: 8px 23px; }
}
</style>
