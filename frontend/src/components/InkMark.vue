<script setup>
import WuxiaIcon from './WuxiaIcon.vue'

defineProps({
  icon: { type: String, required: true },
  tone: { type: String, default: 'jade' },
})
</script>

<template>
  <span class="ink-mark" :data-ink-tone="tone" aria-hidden="true"><WuxiaIcon :name="icon" /></span>
</template>
