<script setup>
import WuxiaIcon from './WuxiaIcon.vue'

defineProps({
  label: String,
  value: [String, Number],
  icon: { type: String, default: '●' },
  accent: { type: String, default: 'cyan' },
  status: { type: String, default: '' },
  stateIcon: { type: String, default: '' },
})
</script>

<template>
  <div class="panel stat-card" :class="status ? ['status-tile', `badge-${status}`] : `accent-${accent}`">
    <div class="stat-label">
      <span class="stat-mark" aria-hidden="true"><WuxiaIcon v-if="stateIcon" :name="stateIcon" /><template v-else>{{ icon }}</template></span>
      {{ label }}
    </div>
    <div class="stat-value">{{ value }}</div>
  </div>
</template>
