import { useEffect, useRef, useState } from 'react'
import { bridge, LMM_DATA_CHANGED_EVENT } from './bridge'
import { serialPoll } from './serialPoll'

// Observe the task we submitted; accepting a job is not a successful repair.
export function useTaskResult(onCompleted: () => void, onError: (message: string) => void) {
  const [taskId, setTaskId] = useState<number>()
  const handlers = useRef({ onCompleted, onError })
  handlers.current = { onCompleted, onError }
  useEffect(() => {
    if (!taskId) return
    const controller = new AbortController()
    const deadline = Date.now() + 10 * 60_000
    const check = async () => {
      const tasks = await bridge.tasks(500, controller.signal)
      if (controller.signal.aborted) return
      const task = tasks.find(item => item.id === taskId)
      if (!task || ['Pending', 'Running', 'Paused'].includes(task.status)) {
        if (Date.now() >= deadline) {
          setTaskId(undefined)
          handlers.current.onError('任务尚未确认完成，请到任务中心查看实际结果；未报告修复成功。')
        }
        return
      }
      setTaskId(undefined)
      if (task.status === 'Completed') {
        window.dispatchEvent(new CustomEvent(LMM_DATA_CHANGED_EVENT))
        handlers.current.onCompleted()
      } else handlers.current.onError(task.errorMessage || task.resultSummary || `任务状态：${task.status}，请查看任务日志。`)
    }
    const run = async () => {
      try { await check() }
      catch (error) {
        if (!controller.signal.aborted) {
          handlers.current.onError((error as Error).message)
          setTaskId(undefined)
        }
      }
    }
    void run()
    const stop = serialPoll(run, 3000)
    return () => { controller.abort(); stop() }
  }, [taskId])
  return setTaskId
}
