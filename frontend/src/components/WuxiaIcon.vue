<script setup>
import { computed } from 'vue'

const props = defineProps({ name: { type: String, required: true } })

// The icons are arranged vertically in public/wuxia-icons.png.
const spriteOrder = ['blade', 'fan', 'scroll', 'bell', 'dart', 'cart', 'compass', 'calendar', 'wheel', 'insert', 'lens', 'abacus', 'book']
const position = computed(() => {
  const index = Math.max(0, spriteOrder.indexOf(props.name))
  return `${100 * index / (spriteOrder.length - 1)}%`
})
</script>

<template>
  <span class="wuxia-icon" :style="{ '--icon-position': position }" aria-hidden="true"></span>
</template>

<style scoped>
.wuxia-icon {
  display: inline-block;
  flex: 0 0 auto;
  width: 1.4em;
  height: 1.4em;
  background: currentColor;
  mask: url("/wuxia-icons.png") 0 var(--icon-position) / 100% auto no-repeat;
}
</style>
