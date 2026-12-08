<script setup>
defineProps({
  title: { type: String, required: true },
  image: { type: String, default: 'landscape' },
  compact: Boolean,
})

const illustrations = {
  landscape: '/dao-jian-wuxia-banner.webp',
  dispatch: '/ink-dispatch.webp',
  alerts: '/ink-alerts.webp',
  orders: '/ink-work-orders.webp',
  inspection: '/ink-inspection.webp',
  forecast: '/ink-forecast.webp',
}
</script>

<template>
  <div class="ink-empty" :class="{ compact }">
    <img :src="illustrations[image]" loading="lazy" alt="" />
    <div class="ink-empty-copy">
      <p>{{ title }}</p>
      <slot />
    </div>
  </div>
</template>

<style scoped>
.ink-empty {
  display: grid;
  justify-items: center;
  align-content: center;
  gap: 7px;
  min-height: 146px;
  padding: 10px 12px 17px;
  text-align: center;
  white-space: normal;
  color: var(--text-soft);
}
.ink-empty img {
  width: min(100%, 190px);
  height: 82px;
  object-fit: cover;
  object-position: right center;
  mix-blend-mode: multiply;
  mask-image: radial-gradient(ellipse closest-side at 58% 50%, #000 65%, transparent 100%);
}
.ink-empty-copy { display: grid; justify-items: center; gap: 8px; }
.ink-empty p { margin: 0; font-size: 13px; }
.ink-empty.compact { min-height: 100px; padding: 6px 10px 12px; }
.ink-empty.compact img { width: min(100%, 117px); height: 49px; }
:global(html[data-theme="dark"]) .ink-empty img { mix-blend-mode: normal; opacity: .67; }
</style>
