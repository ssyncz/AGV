<script setup>
import { computed, ref } from 'vue'
import WuxiaIcon from './WuxiaIcon.vue'

const props = defineProps({ name: { type: String, default: '' } })

const photos = [
  { type: 'milling', match: /铣|end\s?mill|milling/i, alt: '螺旋刃立铣刀实物', file: 'AlTiNCoatedEndmill_NanoShieldPVD_Thailand.JPG', author: 'Sunyataburus', license: '3.0' },
  { type: 'threading', match: /螺纹|thread/i, alt: '三角形车螺纹刀片实物', file: 'WendeschneidplatteGewinde.jpg', author: 'Florian Schott', license: '4.0' },
  { type: 'boring', match: /镗|boring/i, alt: '装有硬质合金刀片的镗刀实物', file: 'LatheCarbideTippedBoringThreadingBars.jpg', author: 'Glenn McKechnie', license: '2.0' },
  { type: 'turning', match: /车刀|外圆|turning/i, alt: '方柄外圆车刀和硬质合金刀片实物', file: 'LatheCarbideTippedTool.jpg', author: 'Glenn McKechnie', license: '2.0' },
]

const failedImages = ref({})
const photo = computed(() => photos.find(item => item.match.test(props.name)))
const photoUrl = computed(() => photo.value && '/tool-photos/' + photo.value.type + '.jpg')
const visible = computed(() => photo.value && !failedImages.value[photo.value.type])
</script>

<template>
  <figure class="tool-blueprint" :data-tool-type="photo?.type">
    <div v-if="visible" class="photo-object">
      <img :key="photo.type" class="tool-photo" :class="photo.type"
           :src="photoUrl" :alt="photo.alt" decoding="async"
           @error="failedImages[photo.type] = true" />
    </div>
    <WuxiaIcon v-else name="insert" class="photo-fallback" aria-hidden="true" />
    <figcaption v-if="visible" class="photo-credit">
      <a :href="'https://commons.wikimedia.org/wiki/File:' + photo.file" target="_blank" rel="noopener noreferrer"
         :title="photo.author + ' · CC BY-SA ' + photo.license + ' · 裁切展示'"
         :aria-label="'实物参考 · ' + photo.author + ' · CC BY-SA ' + photo.license">实物参考 <span aria-hidden="true">↗</span></a>
    </figcaption>
  </figure>
</template>

<style scoped>
.tool-blueprint {
  position: relative;
  display: grid;
  place-items: center;
  width: 100%;
  aspect-ratio: 1.52;
  margin: 0;
  isolation: isolate;
}
.tool-blueprint::before {
  content: "";
  position: absolute;
  z-index: -1;
  inset: 1% 0 11%;
  background:
    linear-gradient(var(--hairline) 1px, transparent 1px),
    linear-gradient(90deg, var(--hairline) 1px, transparent 1px),
    radial-gradient(ellipse, color-mix(in srgb, var(--glass) 85%, var(--line-strong)), transparent 75%);
  background-size: 14px 14px, 14px 14px, auto;
  mask-image: radial-gradient(ellipse, #000 21%, transparent 72%);
}
.photo-object {
  position: absolute;
  inset: 0 0 15%;
  filter: drop-shadow(1px 5px 5px #17281f48);
}
.tool-photo {
  position: absolute;
  left: 50%;
  top: 50%;
  max-width: none;
  height: auto;
  width: var(--photo-width);
  transform-origin: var(--origin-x) var(--origin-y);
  transform: translate(calc(-1 * var(--origin-x)), calc(-1 * var(--origin-y))) rotate(var(--angle));
}
/* Each outline follows the tool in its source photo, excluding the workbench and other tools. */
.turning {
  --photo-width: 100%;
  --origin-x: 50%;
  --origin-y: 27.5%;
  --angle: 17deg;
  clip-path: polygon(6.8% 42.6%, 7.5% 28%, 8.3% 27.5%, 8.5% 22.7%, 15.3% 13%, 24.9% 13%, 25.2% 13.7%, 93.2% 13.7%, 93.7% 14.6%, 93.6% 36.7%, 93% 37.8%, 25.2% 38%, 24.7% 39.6%, 15.9% 40.7%, 15.6% 42.1%);
}
.boring {
  --photo-width: 96%;
  --origin-x: 50%;
  --origin-y: 56.5%;
  --angle: 18deg;
  clip-path: polygon(3.7% 53%, 3.6% 51.9%, 9.4% 51.6%, 11% 51.2%, 95.2% 51.2%, 96% 52.7%, 96.3% 57.3%, 95.4% 60.3%, 11.1% 60.3%, 8.1% 60.1%, 6.1% 62%, 4.1% 62%, 3.6% 60.6%);
}
.threading {
  --photo-width: 69%;
  --origin-x: 46%;
  --origin-y: 49%;
  --angle: 12deg;
  clip-path: polygon(14.5% 70.3%, 20.6% 65.4%, 21% 60%, 23% 55%, 44.3% 18.6%, 45% 19.1%, 48.5% 12%, 54.1% 7.6%, 55.4% 16.4%, 60% 21.5%, 61.8% 26.2%, 76.7% 74.4%, 77.4% 81%, 76.6% 91.7%, 72.4% 87.8%, 66% 88.7%, 62.4% 90.7%, 27.9% 86%, 16.7% 81.5%);
}
.milling {
  --photo-width: 342%;
  --origin-x: 87%;
  --origin-y: 39%;
  --angle: 51deg;
  clip-path: polygon(84.4% 18.2%, 85.5% 17.6%, 86.4% 18.3%, 87% 22.4%, 87.2% 29.2%, 87.9% 35.3%, 89.7% 59.5%, 89.5% 61.2%, 88.5% 61.9%, 87.5% 61.2%, 87.1% 59%, 85.6% 38.5%, 84.8% 34.1%, 84.2% 26.3%, 84.3% 21.1%);
}
.photo-credit {
  position: absolute;
  right: 0;
  bottom: 0;
  font-size: 11px;
}
.photo-credit a { color: var(--text-soft); text-underline-offset: 2px; }
.photo-fallback { color: var(--muted); width: 36%; height: auto; }
</style>
