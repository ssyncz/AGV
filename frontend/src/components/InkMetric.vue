<script setup>
import InkMark from './InkMark.vue'

defineProps({
  label: { type: String, required: true },
  icon: { type: String, required: true },
  tone: { type: String, default: 'jade' },
})
</script>

<template>
  <div class="ink-metric" :data-ink-tone="tone">
    <div class="ink-metric-title"><InkMark :icon="icon" :tone="tone" /><span>{{ label }}</span></div>
    <slot />
  </div>
</template>
