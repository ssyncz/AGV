import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { api } from './api'

export function useLinkedTask(tasks) {
  const route = useRoute()
  const linkedTaskId = computed(() => String(route.query.task || ''))
  const fetched = ref(null)
  const taskLoading = ref(false)
  const taskError = ref('')
  let request = 0

  async function reloadLinkedTask() {
    const id = linkedTaskId.value
    const pending = ++request
    taskLoading.value = /^\d+$/.test(id)
    taskError.value = id && !taskLoading.value ? '任务编号无效' : ''
    if (!taskLoading.value) return
    try {
      const result = await api.task(id)
      if (pending === request) fetched.value = result
    } catch (error) {
      if (pending === request) taskError.value = error.message
    } finally {
      if (pending === request) taskLoading.value = false
    }
  }

  watch(linkedTaskId, () => {
    fetched.value = null
    reloadLinkedTask()
  }, { immediate: true })

  const linkedTask = computed(() => tasks().find(item => String(item.id) === linkedTaskId.value)
    || fetched.value)
  return { linkedTaskId, linkedTask, taskLoading, taskError, reloadLinkedTask }
}
