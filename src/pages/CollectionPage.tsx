import { Snackbar } from '@mui/material'
import { useEffect, useState } from 'react'
import { MovieWall } from '@/components/workspace/MovieWall'
import { MovieWallContextOverlay, useMovieWallBatchControls } from '@/components/workspace/MovieWallBatchControls'

const FAVORITES_DEFAULTS = { favorite: true, fileStatus: 'include-missing' } as const
const FAVORITES_MISSING_DEFAULTS = { favorite: true, fileStatus: 'missing' } as const
const HISTORY_DEFAULTS = { watched: true, fileStatus: 'include-missing' } as const
const HISTORY_MISSING_DEFAULTS = { watched: true, fileStatus: 'missing' } as const

export default function CollectionPage({ kind }: { kind: 'favorites' | 'history' }) {
  const favorite = kind === 'favorites'
  const [missingOnly, setMissingOnly] = useState(false)
  const [notice, setNotice] = useState('')
  const [reloadSignal, setReloadSignal] = useState(0)
  const wallModeKey = `${kind}:${missingOnly ? 'missing' : 'all'}`
  const controls = useMovieWallBatchControls({ resetKey: wallModeKey, onNotice: setNotice })

  useEffect(() => {
    setMissingOnly(false)
    setReloadSignal(0)
  }, [kind])

  const defaults = favorite
    ? (missingOnly ? FAVORITES_MISSING_DEFAULTS : FAVORITES_DEFAULTS)
    : (missingOnly ? HISTORY_MISSING_DEFAULTS : HISTORY_DEFAULTS)

  return <>
    <MovieWall key={wallModeKey} title={favorite ? '我的收藏' : '最近播放'}
      description={(total) => missingOnly
        ? (favorite ? `仅显示缺失/无文件的已收藏影片，共 ${total} 部（可开启批量编辑全选清理）。` : `仅显示缺失/无文件的播放记录，共 ${total} 部。`)
        : (favorite ? `共 ${total} 部已收藏影片。` : `共 ${total} 部有播放记录的影片。`)}
      stateKey={`lmm.movieWall.${kind}${missingOnly ? '.missing' : ''}`}
      defaults={defaults}
      pageSize={48}
      reloadSignal={reloadSignal}
      selectable={controls.editMode} selectedIds={controls.selected}
      onSelect={controls.handleSelectMovie}
      onOpenItem={controls.handleOpenMovie}
      primaryActions={(context) => [
        {
          key: 'missing-only',
          label: missingOnly ? '仅看缺失文件（已开启）' : '仅看缺失文件',
          variant: missingOnly ? 'contained' : 'outlined',
          color: missingOnly ? 'warning' : 'inherit',
          onClick: () => setMissingOnly((current) => !current),
        },
        ...controls.buildPrimaryActions(context),
      ]}
      onContextMenu={controls.openContextMenu}
      emptyTitle={missingOnly ? '暂无缺失文件的记录' : (favorite ? '暂无收藏' : '暂无播放历史')}
      emptyDescription="数据存在时会显示在这里。"/>
    <MovieWallContextOverlay controls={controls}/>
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </>
}
