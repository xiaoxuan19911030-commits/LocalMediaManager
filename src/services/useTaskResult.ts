import { useEffect, useRef, useState } from 'react'
import { bridge, LMM_DATA_CHANGED_EVENT } from './bridge'
import { serialPoll } from './serialPoll'
import type { TaskItem } from '@/types/media'

const ACTIVE_TASK_STATUSES = new Set([
  'Pending',
  'Preparing',
  'FetchingMetadata',
  'DownloadingImages',
  'WritingMetadata',
  'WritingNfo',
  'Retrying',
  'Running',
  'Paused',
])

// Observe the task we submitted; accepting a job is not a successful repair.
export function useTaskResult(
  onCompleted: (task?: TaskItem) => void,
  onError: (message: string) => void,
  onProgress?: (task: TaskItem | undefined) => void,
) {
  const [taskId, setTaskId] = useState<number>()
  const handlers = useRef({ onCompleted, onError, onProgress })
  handlers.current = { onCompleted, onError, onProgress }
  useEffect(() => {
    if (!taskId) {
      handlers.current.onProgress?.(undefined)
      return
    }
    const controller = new AbortController()
    const deadline = Date.now() + 10 * 60_000
    const check = async () => {
      const task = await bridge.task(taskId, controller.signal)
      if (controller.signal.aborted) return
      if (!task || ACTIVE_TASK_STATUSES.has(task.status)) {
        handlers.current.onProgress?.(task)
        if (Date.now() >= deadline) {
          setTaskId(undefined)
          handlers.current.onProgress?.(undefined)
          handlers.current.onError('任务尚未确认完成，请到任务中心查看实际结果；未报告修复成功。')
        }
        return
      }
      setTaskId(undefined)
      handlers.current.onProgress?.(undefined)
      if (task.status === 'Completed' || task.status === 'CompletedWithWarnings') {
        window.dispatchEvent(new CustomEvent(LMM_DATA_CHANGED_EVENT))
        handlers.current.onCompleted(task)
        if (task.status === 'CompletedWithWarnings' && (task.resultSummary || task.errorMessage)) {
          handlers.current.onError(task.resultSummary || task.errorMessage || '任务已完成（有提示）。')
        }
      } else handlers.current.onError(task.errorMessage || task.resultSummary || `任务状态：${task.status}，请查看任务日志。`)
    }
    const run = async () => {
      try { await check() }
      catch (error) {
        if (!controller.signal.aborted) {
          handlers.current.onProgress?.(undefined)
          handlers.current.onError((error as Error).message)
          setTaskId(undefined)
        }
      }
    }
    void run()
    const stop = serialPoll(run, 1500)
    return () => { controller.abort(); stop() }
  }, [taskId])
  return setTaskId
}
