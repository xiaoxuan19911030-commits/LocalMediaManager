import DeleteSweepRoundedIcon from '@mui/icons-material/DeleteSweepRounded'
import { Box } from '@mui/material'
import { useCallback, useState } from 'react'
import { appConfirm } from '@/components/AppConfirmDialog'
import { MovieWall, type MovieWallRenderContext } from '@/components/workspace/MovieWall'
import { MovieWallContextOverlay, useMovieWallBatchControls } from '@/components/workspace/MovieWallBatchControls'
import { bridge } from '@/services/bridge'
import { showToast } from '@/services/toast'

const FAVORITES_DEFAULTS = { favorite: true, fileStatus: 'include-missing' } as const
const HISTORY_DEFAULTS = { watched: true, playedWithinDays: 30, fileStatus: 'include-missing' } as const

export default function CollectionPage({ kind }: { kind: 'favorites' | 'history' }) {
  const favorite = kind === 'favorites'
  const setNotice = useCallback((msg: string) => { if (msg) showToast({ message: msg, severity: 'info' }) }, [])
  const [reloadSignal, setReloadSignal] = useState(0)
  const [clearingHistory, setClearingHistory] = useState(false)

  const controls = useMovieWallBatchControls({
    resetKey: kind,
    onNotice: setNotice,
    enableEditEscape: true,
    onBatchUpdated: () => setReloadSignal((current) => current + 1),
  })

  const clearHistory = async () => {
    if (clearingHistory) return
    const confirmed = await appConfirm({
      title: '清空播放记录',
      message: '将清空最近播放列表与底层播放历史；你的收藏、评分、标签及本地媒体文件均会完整保留。',
      confirmText: '确认清空',
    })
    if (!confirmed) return
    setClearingHistory(true)
    try {
      const result = await bridge.clearPlaybackHistory()
      setNotice(result.message)
      setReloadSignal((current) => current + 1)
    } catch (reason) {
      setNotice((reason as Error).message)
    } finally {
      setClearingHistory(false)
    }
  }

  const buildActions = (context: MovieWallRenderContext) => {
    if (!favorite) {
      return [
        {
          key: 'clear-history',
          label: clearingHistory ? '清理中…' : '清空播放记录',
          icon: <DeleteSweepRoundedIcon/>,
          variant: 'outlined' as const,
          color: 'error' as const,
          disabled: clearingHistory || context.total === 0,
          onClick: () => void clearHistory(),
        },
      ]
    }
    return controls.buildPrimaryActions(context)
  }

  return (
    <Box data-guide-target={favorite ? 'favorites-wall' : undefined}>
      <MovieWall
        key={kind}
        collapsibleToolbar
        title={favorite ? '我的收藏' : '最近播放'}
        description={(total) => favorite ? `共 ${total} 部已收藏影片（评分即收藏）。` : `共 ${total} 部最近 30 天播放过的影片（超出 30 天自动隐藏）。`}
        stateKey={`lmm.movieWall.${kind}`}
        defaults={favorite ? FAVORITES_DEFAULTS : HISTORY_DEFAULTS}
        pageSize={48}
        reloadSignal={reloadSignal}
        showRandom={favorite}
        selectable={favorite && controls.editMode}
        selectedIds={controls.selected}
        onSelect={controls.handleSelectMovie}
        onOpenItem={controls.handleOpenMovie}
        primaryActions={buildActions}
        batchBar={favorite ? controls.renderBatchBar : undefined}
        onContextMenu={controls.openContextMenu}
        emptyTitle={favorite ? '暂无收藏' : '暂无播放历史'}
        emptyDescription={favorite ? '给任意影片评 1–5 星（收藏评分）后，会自动显示在这里。' : '最近 30 天有播放记录的影片会显示在这里。'}
      />
      <MovieWallContextOverlay controls={controls}/>
    </Box>
  )
}
