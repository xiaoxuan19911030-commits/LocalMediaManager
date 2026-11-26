export interface RenamePreviewTaskTracker {
  track: (taskId: number | undefined) => void
  supersede: (previousTaskId: number | undefined, nextTaskId: number | undefined) => void
  markExecuted: (taskId: number | undefined) => void
  discardPending: () => void
  resetSession: () => void
}

export function createRenamePreviewTaskTracker(discardTask: (taskId: number) => void): RenamePreviewTaskTracker {
  const pending = new Set<number>()
  const discarded = new Set<number>()
  let executedTaskId: number | null = null

  const safeDiscard = (taskId: number | undefined) => {
    if (!taskId || taskId <= 0 || taskId === executedTaskId || discarded.has(taskId)) return
    pending.delete(taskId)
    discarded.add(taskId)
    discardTask(taskId)
  }

  const track = (taskId: number | undefined) => {
    if (!taskId || taskId <= 0 || taskId === executedTaskId) return
    for (const existing of Array.from(pending)) {
      if (existing !== taskId) safeDiscard(existing)
    }
    discarded.delete(taskId)
    pending.add(taskId)
  }

  const supersede = (previousTaskId: number | undefined, nextTaskId: number | undefined) => {
    track(nextTaskId)
    if (previousTaskId && previousTaskId !== nextTaskId) {
      safeDiscard(previousTaskId)
    }
  }

  const discardPending = () => {
    const ids = Array.from(pending)
    pending.clear()
    for (const id of ids) safeDiscard(id)
  }

  const markExecuted = (taskId: number | undefined) => {
    executedTaskId = taskId && taskId > 0 ? taskId : null
    if (executedTaskId) pending.delete(executedTaskId)
    discardPending()
  }

  const resetSession = () => {
    discardPending()
    executedTaskId = null
    discarded.clear()
  }

  return {
    track,
    supersede,
    markExecuted,
    discardPending,
    resetSession,
  }
}
