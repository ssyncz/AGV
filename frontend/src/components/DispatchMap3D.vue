<script setup>
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import * as THREE from 'three'
import { OrbitControls } from 'three/addons/controls/OrbitControls.js'
import StatusBadge from './StatusBadge.vue'
import { disposeLayer, drawPaths, drawWarehouse, makeVehicle, world } from './dispatchScene'

const props = defineProps({
  nodes: { type: Array, required: true },
  edges: { type: Array, required: true },
  obstacles: { type: Array, required: true },
  agvs: { type: Array, required: true },
  routes: { type: Array, required: true },
  manualPath: { type: Array, default: null },
  playback: { type: Object, default: null },
  focusCode: { type: String, default: '' },
})

const viewport = ref(null)
const error = ref('')
const selected = ref('')
const following = ref(false)
const hoveredNode = ref(null)
const selectedVehicle = computed(() => props.agvs.find(vehicle => vehicle.code === selected.value))
const followingPlayback = computed(() => props.playback?.code === selected.value)
const stationaryNode = computed(() => selectedVehicle.value?.current_node_detail
  || props.nodes.find(node => node.id === selectedVehicle.value?.current_node))
const vehiclePosition = computed(() => followingPlayback.value
  ? props.playback.stage
  : stationaryNode.value?.name || stationaryNode.value?.code || '暂无位置')
const vehiclesAtSelectedNode = computed(() => stationaryNode.value
  ? props.agvs.filter(vehicle => vehicle.current_node === stationaryNode.value.id).length : 0)

const scene = new THREE.Scene()
const camera = new THREE.PerspectiveCamera(43, 1, .05, 400)
const warehouse = new THREE.Group()
const paths = new THREE.Group()
const fleet = new THREE.Group()
const playbackLayer = new THREE.Group()
const models = new Map()
let vehicleClusters = new Map()
const ray = new THREE.Raycaster()
const pointer = new THREE.Vector2()
const groundPlane = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0)
const groundPoint = new THREE.Vector3()
const hemisphere = new THREE.HemisphereLight(0xfffaf0, 0x87969d, 2)
const key = new THREE.DirectionalLight(0xfff3dc, 2)
key.position.set(-4, 10, 6)
scene.add(hemisphere, key, warehouse, paths, fleet, playbackLayer)

let renderer, controls, sizeObserver, themeObserver, frame, pressedAt
let lookup = new Map()
let bounds
let fitted = false
let marker
let markerCode
let isDark
let viewErrorHandler

function repaint() {
  if (!renderer || frame != null || error.value) return
  frame = requestAnimationFrame(() => {
    frame = null
    renderer.render(scene, camera)
  })
}

function changeSize() {
  const width = viewport.value.clientWidth
  const height = viewport.value.clientHeight
  if (!width || !height) return
  camera.aspect = width / height
  camera.updateProjectionMatrix()
  renderer.setSize(width, height, false)
  repaint()
}

function setView(top = false) {
  if (!bounds) return
  following.value = false
  hoveredNode.value = null
  const { center, span } = bounds
  const scale = span * Math.max(1.08, .97 / camera.aspect)
  controls.target.copy(center)
  if (!top) controls.target.add(new THREE.Vector3(span * .023, 0, span * .045))
  camera.position.copy(controls.target).add(top
    ? new THREE.Vector3(0, scale * 1.47, .01)
    : new THREE.Vector3(scale * .48, scale * .94, scale * .83))
  controls.maxDistance = scale * 3.6
  controls.update()
  repaint()
}

function syncWarehouse() {
  isDark = document.documentElement.dataset.theme === 'dark'
  scene.background = new THREE.Color(isDark ? 0x171f25 : 0xeae5d9)
  hemisphere.intensity = isDark ? 1.75 : 2
  lookup = new Map(props.nodes.map(node => [node.id, node]))
  disposeLayer(warehouse)
  bounds = drawWarehouse(warehouse, props.nodes, props.edges, props.obstacles, lookup, isDark)
  if (!fitted && props.nodes.length) {
    fitted = true
    setView()
  } else if (camera.position.lengthSq() === 0) setView()
  syncRoutes()
  syncFleet()
}

function syncRoutes() {
  disposeLayer(paths)
  drawPaths(paths, props.routes, props.manualPath, lookup)
  repaint()
}

function syncFleet() {
  const codes = new Set()
  vehicleClusters = new Map()
  for (const vehicle of props.agvs) {
    const node = lookup.get(vehicle.current_node)
    if (!node) continue
    if (!vehicleClusters.has(node.id)) vehicleClusters.set(node.id, [])
    vehicleClusters.get(node.id).push(vehicle.code)
  }
  for (const vehicle of props.agvs) {
    const node = lookup.get(vehicle.current_node)
    if (!node) continue
    const { code, status } = vehicle
    const count = vehicleClusters.get(node.id).length
    const caption = count > 1 ? `${code} · ${count} 辆` : code
    codes.add(code)
    let model = models.get(code)
    if (!model || model.userData.status !== status || model.userData.caption !== caption) {
      if (model) {
        fleet.remove(model)
        disposeLayer(model)
      }
      model = makeVehicle(code, status, caption)
      model.userData.status = status
      model.userData.code = code
      model.userData.caption = caption
      models.set(code, model)
      fleet.add(model)
    }
    model.position.copy(world(node.x, node.y))
  }
  for (const [code, model] of models) {
    if (codes.has(code)) continue
    fleet.remove(model)
    disposeLayer(model)
    models.delete(code)
  }
  if (selected.value && selected.value !== props.focusCode && !props.agvs.some(vehicle => vehicle.code === selected.value)) {
    selected.value = ''
    following.value = false
  }
  syncPlayback()
}

function syncPlayback() {
  const current = props.playback
  if (current && (!marker || markerCode !== current.code)) {
    disposeLayer(playbackLayer)
    markerCode = current.code
    marker = makeVehicle(current.code || 'AGV', 'busy')
    marker.userData.code = current.code
    playbackLayer.add(marker)
  }
  if (marker) marker.visible = Boolean(current)
  if (current) {
    marker.position.copy(world(current.x, current.y))
    marker.rotation.y = current.heading
    marker.userData.body.color.set(current.color)
    marker.userData.footprint.visible = true
    marker.userData.cargo.visible = current.loaded
  }
  for (const [code, model] of models) {
    model.visible = false
    model.userData.footprint.visible = selected.value === code
  }
  for (const codes of vehicleClusters.values()) {
    const representative = selected.value !== current?.code && codes.includes(selected.value)
      ? selected.value : codes.find(code => code !== current?.code)
    const model = models.get(representative)
    if (model) model.visible = !current || model.position.distanceToSquared(marker.position) >= 1.21
  }
  followPosition()
  repaint()
}

function focusModel(model) {
  if (!model?.visible) return
  const offset = model.position.clone().sub(controls.target)
  camera.position.add(offset)
  controls.target.add(offset)
  controls.update()
}

function followPosition() {
  if (!following.value) return
  focusModel(followingPlayback.value ? marker : models.get(selected.value))
}

function selectVehicle(code) {
  if (selected.value !== code) following.value = false
  selected.value = code
  if (renderer) syncPlayback()
}

function toggleFollow() {
  following.value = !following.value
  if (following.value) {
    const model = followingPlayback.value ? marker : models.get(selected.value)
    focusModel(model)
    if (model) {
      const desiredDistance = Math.min(4.4, camera.position.distanceTo(controls.target))
      camera.position.sub(controls.target).setLength(desiredDistance).add(controls.target)
      controls.update()
    }
  }
  repaint()
}

function aimAtPointer(event) {
  const rect = viewport.value.getBoundingClientRect()
  pointer.set((event.clientX - rect.x) / rect.width * 2 - 1, -((event.clientY - rect.y) / rect.height) * 2 + 1)
  ray.setFromCamera(pointer, camera)
}

function showNode(event) {
  if (!renderer || error.value || event.buttons || event.pointerType !== 'mouse') {
    hoveredNode.value = null
    return
  }
  aimAtPointer(event)
  const point = ray.ray.intersectPlane(groundPlane, groundPoint)
  hoveredNode.value = point ? props.nodes.find(node => node.is_active !== false
    && Math.hypot(point.x - node.x, point.z + node.y) < .2) : null
}

function onPointerUp(event) {
  if (!renderer || error.value || !pressedAt || event.button !== 0
    || Math.hypot(event.clientX - pressedAt.x, event.clientY - pressedAt.y) > 5) return
  aimAtPointer(event)
  const vehicles = [...fleet.children, ...playbackLayer.children].filter(model => model.visible)
  const hit = ray.intersectObjects(vehicles).find(item => item.object.visible
    && (item.object.isMesh || item.object.isSprite))
  if (!hit) return
  const code = hit.object.parent.userData.code
  const nodeId = props.agvs.find(vehicle => vehicle.code === code)?.current_node
  const peers = vehicleClusters.get(nodeId)
  if (peers?.length > 1 && selected.value === code && code !== props.playback?.code) {
    const available = peers.filter(peer => peer !== props.playback?.code)
    selectVehicle(available[(available.indexOf(code) + 1) % available.length])
  } else {
    selectVehicle(code)
  }
}

function keyboardOrbit(event) {
  const directions = { ArrowLeft: [-.16, 0], ArrowRight: [.16, 0], ArrowUp: [0, -.13], ArrowDown: [0, .13] }
  const direction = directions[event.key]
  if (error.value || !direction) return
  event.preventDefault()
  const offset = camera.position.clone().sub(controls.target)
  const polar = new THREE.Spherical().setFromVector3(offset)
  polar.theta += direction[0]
  polar.phi = THREE.MathUtils.clamp(polar.phi + direction[1], .015, controls.maxPolarAngle)
  camera.position.setFromSpherical(polar).add(controls.target)
  controls.update()
  repaint()
}

onMounted(() => {
  try {
    renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'low-power' })
  } catch {
    error.value = '当前浏览器无法创建 3D 画布。请在支持 WebGL 2 的浏览器中打开。'
    return
  }
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 1.65))
  viewport.value.append(renderer.domElement)
  controls = new OrbitControls(camera, renderer.domElement)
  controls.maxPolarAngle = Math.PI * .47
  controls.minDistance = 1.65
  controls.addEventListener('change', repaint)
  sizeObserver = new ResizeObserver(changeSize)
  sizeObserver.observe(viewport.value)
  themeObserver = new MutationObserver(() => {
    if (isDark !== (document.documentElement.dataset.theme === 'dark')) syncWarehouse()
  })
  themeObserver.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] })
  viewErrorHandler = (event) => {
    event.preventDefault()
    error.value = '3D 渲染已中断，刷新页面可重新打开地图。'
  }
  renderer.domElement.addEventListener('webglcontextlost', viewErrorHandler)
  changeSize()
  syncWarehouse()
})

watch(() => [props.nodes, props.edges, props.obstacles], () => { if (renderer) syncWarehouse() })
watch(() => [props.routes, props.manualPath], () => { if (renderer) syncRoutes() })
watch(() => props.agvs, () => { if (renderer) syncFleet() })
watch(() => props.playback, () => { if (renderer) syncPlayback() })
watch(() => props.focusCode, code => selectVehicle(code), { immediate: true })

onBeforeUnmount(() => {
  if (frame != null) cancelAnimationFrame(frame)
  sizeObserver?.disconnect()
  themeObserver?.disconnect()
  controls?.dispose()
  for (const layer of [warehouse, paths, fleet, playbackLayer]) disposeLayer(layer)
  if (renderer) {
    renderer.domElement.removeEventListener('webglcontextlost', viewErrorHandler)
    renderer.dispose()
    renderer.domElement.remove()
  }
})
</script>

<template>
  <section class="dispatch-scene" aria-label="仓库三维地图">
    <div class="scene-controls">
      <div class="scene-views">
        <button type="button" class="btn btn-sm" :disabled="!!error" @click="setView()">总览视角</button>
        <button type="button" class="btn btn-sm" :disabled="!!error" @click="setView(true)">俯视</button>
      </div>
      <div class="scene-vehicles">
        <select :value="selected" class="select select-sm" aria-label="选择车辆" @change="selectVehicle($event.target.value)">
          <option value="">选择车辆</option>
          <option v-for="vehicle in agvs" :key="vehicle.id" :value="vehicle.code">{{ vehicle.code }} · {{ vehicle.name }}</option>
        </select>
        <button type="button" class="btn btn-sm" :class="{ 'btn-primary': following }"
                :aria-pressed="following" :disabled="!!error || !selected || (!stationaryNode && !followingPlayback)"
                @click="toggleFollow">{{ following ? '取消跟随' : '跟随车辆' }}</button>
      </div>
    </div>
    <div class="scene-view">
      <div ref="viewport" class="scene-viewport" tabindex="0" role="region" aria-label="可旋转的三维仓库场景"
           aria-describedby="dispatch-scene-help" @keydown="keyboardOrbit"
           @pointerdown="pressedAt = { x: $event.clientX, y: $event.clientY }" @pointerup="onPointerUp"
           @pointermove="showNode" @pointerleave="hoveredNode = null" />
      <p v-if="error" class="scene-message notice error" role="alert">{{ error }}</p>
      <p v-else-if="!nodes.length" class="scene-message notice info" role="status">暂无仓库地图数据</p>
      <div v-else class="scene-mode">
        <span class="scene-indicator" :class="{ 'scene-indicator-replay': playback }"></span>
        {{ playback ? '计划路线回放' : '车辆当前节点' }}
      </div>
      <div v-if="selectedVehicle" class="scene-detail">
        <strong>{{ selectedVehicle.code }}</strong>
        <StatusBadge v-if="!followingPlayback" :status="selectedVehicle.status" :label="selectedVehicle.status_display" />
        <span>{{ vehiclePosition }}</span>
        <span>电量 {{ Math.round(selectedVehicle.battery_percent) }}%</span>
        <span v-if="!followingPlayback && vehiclesAtSelectedNode > 1">同站 {{ vehiclesAtSelectedNode }} 辆</span>
      </div>
      <div v-if="hoveredNode" class="scene-node">{{ hoveredNode.code }} · {{ hoveredNode.name }}</div>
    </div>
    <p id="dispatch-scene-help" class="scene-help">拖动旋转 · 滚轮缩放 · 点击同站标记切换车辆</p>
  </section>
</template>

<style scoped>
.dispatch-scene { min-width: 0; }
.scene-controls, .scene-views, .scene-vehicles { display: flex; align-items: center; flex-wrap: wrap; gap: 7px; }
.scene-controls { justify-content: space-between; margin-bottom: 9px; }
.scene-vehicles .select { min-height: 34px; width: auto; max-width: 195px; }
.scene-view { position: relative; border: 1px solid var(--line); border-radius: 12px; overflow: hidden; background: var(--fill-2); }
.scene-viewport { width: 100%; height: clamp(370px, 52vh, 700px); cursor: grab; touch-action: none; }
.scene-viewport:active { cursor: grabbing; }
.scene-viewport:focus-visible { outline: 2px solid var(--link-fg); outline-offset: -3px; }
.scene-viewport :deep(canvas) { display: block; width: 100%; height: 100%; }
.scene-mode, .scene-detail, .scene-node { position: absolute; pointer-events: none; display: flex; align-items: center; flex-wrap: wrap; gap: 6px 12px; max-width: calc(100% - 24px); padding: 7px 10px; border-radius: 7px; background: var(--glass); color: var(--text); border: 1px solid var(--line); font-size: 12px; }
.scene-mode { top: 12px; left: 12px; }
.scene-detail { bottom: 12px; left: 12px; }
.scene-node { bottom: 12px; right: 12px; }
.scene-indicator { width: 7px; height: 7px; border-radius: 50%; background: var(--green); }
.scene-indicator-replay { background: var(--blue); border-radius: 2px; }
.scene-message { position: absolute; top: 50%; left: 50%; transform: translate(-50%, -50%); width: max-content; max-width: calc(100% - 24px); }
.scene-help { margin: 8px 0 0; color: var(--muted); font-size: 11px; }
@media (max-width: 650px) {
  .scene-viewport { height: clamp(335px, 60vh, 510px); }
  .scene-vehicles .select { max-width: 160px; }
}
</style>
