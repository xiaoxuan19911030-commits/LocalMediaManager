import { appConfirm } from '@/components/AppConfirmDialog'
import { bridge } from '@/services/bridge'

export async function confirmExitIfTasksRunning() {
  try {
    const activeTasks = await bridge.tasksPage(1, 0, 'active')
    if (activeTasks.total === 0) return true
    return await appConfirm({
      title: '仍有任务正在运行',
      message: `仍有 ${activeTasks.total} 个任务未完成，退出后会中断当前任务。确定退出吗？`,
      confirmText: '确认退出',
      tone: 'warning',
    })
  } catch {
    return true
  }
}

export async function runAutoBackupIfDue() {
  try {
    const [settings, overview] = await Promise.all([bridge.allSettings(), bridge.dataSafetyOverview()])
    if (!settings.dataBackup?.enabled) return
    const last = overview.lastBackupAt ? new Date(overview.lastBackupAt).getTime() : 0
    const interval = Math.max(1, settings.dataBackup.frequencyDays) * 24 * 60 * 60 * 1000
    if (!last || Date.now() - last >= interval) {
      await bridge.createBackup({ includeConfig: true, includeGeneratedCache: false })
    }
  } catch {
    // 退出备份失败不能阻塞用户关闭应用；失败详情保留在 Bridge 日志中。
  }
}
