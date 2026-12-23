<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue'

const ready = ref(false)
const errorMessage = ref('')
const reloadKey = ref(Date.now())

const twinBase = `${import.meta.env.BASE_URL}unity-twin/index.html`
const frameSrc = computed(() => `${twinBase}?v=${reloadKey.value}`)

function onMessage(event) {
  if (event.origin !== window.location.origin) return
  const data = event.data
  if (!data || typeof data !== 'object') return
  if (data.type === 'agv-twin-ready') {
    ready.value = true
    errorMessage.value = ''
  } else if (data.type === 'agv-twin-error') {
    ready.value = false
    errorMessage.value = String(data.message || '未知错误')
  }
}

function reloadScene() {
  ready.value = false
  errorMessage.value = ''
  reloadKey.value += 1
}

function toggleFullscreen() {
  const stage = document.querySelector('.twin-stage')
  if (!stage) return
  if (document.fullscreenElement) {
    document.exitFullscreen?.()
  } else {
    stage.requestFullscreen?.()
  }
}

onMounted(() => window.addEventListener('message', onMessage))
onUnmounted(() => window.removeEventListener('message', onMessage))
</script>

<template>
  <div class="workflow-page">
<section class="panel accent twin-page">
    <div class="panel-head">
      <div>
        <div class="panel-title">三维地图</div>
      </div>
      <div class="toolbar-right twin-toolbar">
        <span class="tag" :class="{ 'twin-tag-ready': ready }">{{ ready ? '三维场景已就绪' : '三维场景加载中…' }}</span>
        <button class="btn btn-sm" type="button" @click="reloadScene">重新加载</button>
        <button class="btn btn-sm" type="button" @click="toggleFullscreen">全屏</button>
        <a class="btn btn-sm" :href="twinBase" target="_blank" rel="noopener">新窗口打开</a>
      </div>
    </div>
      <div class="panel-body twin-body">
        <div class="twin-stage">
        <iframe
          :key="reloadKey"
          :src="frameSrc"
          class="twin-frame"
          title="AGV Unity 三维地图"
          allow="fullscreen; autoplay"
          allowfullscreen
        ></iframe>
        <div v-if="errorMessage" class="twin-error">
          <strong>三维场景加载失败</strong>
          <span>{{ errorMessage }}</span>
          <button class="btn btn-sm" type="button" @click="reloadScene">重试</button>
        </div>
      </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
.workflow-page { display: grid; gap: 14px; }
.workflow-page > .tool-flow { margin-bottom: 0; }
.twin-page { display: flex; flex-direction: column; }
.twin-page .panel-title { white-space: nowrap; }
.twin-toolbar { flex-wrap: wrap; justify-content: flex-end; }
.twin-tag-ready { color: var(--green); border-color: color-mix(in srgb, var(--green) 45%, var(--line)); }
.twin-body { padding-top: 12px; }
.twin-stage {
  position: relative;
  height: calc(133.333dvh - 573.333px);
  min-height: 480px;
  border-radius: 12px;
  overflow: hidden;
  border: 1px solid var(--line);
  background: #09111a;
}
.twin-stage:fullscreen { height: 100vh; min-height: 100vh; border-radius: 0; border: none; }
.twin-frame { display: block; width: 100%; height: 100%; border: 0; background: #09111a; }
.twin-error {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 12px;
  padding: 24px;
  text-align: center;
  font-size: 14px;
  color: #ffb0a8;
  background: rgba(9, 17, 26, 0.94);
}
</style>
