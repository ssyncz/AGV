<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue'

const ready = ref(false)
const errorMessage = ref('')
const reloadKey = ref(0)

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
  <section class="panel accent twin-page">
    <div class="panel-head">
      <div>
        <div class="panel-title">Unity 三维数字孪生</div>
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
          title="AGV Unity 三维数字孪生"
          allow="fullscreen; autoplay"
          allowfullscreen
        ></iframe>
        <div v-if="errorMessage" class="twin-error">
          <strong>三维场景加载失败</strong>
          <span>{{ errorMessage }}</span>
          <button class="btn btn-sm" type="button" @click="reloadScene">重试</button>
        </div>
      </div>
      <p class="twin-hint">
        操作：在画面底部 TRANSPORT PLAYBACK 选择工单并点击 Play / Pause / Restart / Speed，播放时工单内多台 AGV 会同时沿各自规划道路行驶，每台车送完货后继续执行自己的下一顺位任务，全部完成后按道路最短路返回待命点。拖动空白区域旋转视角，滚轮缩放。数据与「地图监控」共享同一套 Django 调度数据。
      </p>
    </div>
  </section>
</template>

<style scoped>
.twin-page { display: flex; flex-direction: column; }
.twin-page .panel-title { white-space: nowrap; }
.twin-toolbar { flex-wrap: wrap; justify-content: flex-end; }
.twin-tag-ready { color: var(--green); border-color: color-mix(in srgb, var(--green) 45%, var(--line)); }
.twin-body { padding-top: 12px; }
.twin-stage {
  position: relative;
  height: calc(100vh - 305px);
  min-height: 520px;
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
.twin-hint { margin: 10px 2px 0; color: var(--muted); font-size: 12px; line-height: 1.6; }
</style>
