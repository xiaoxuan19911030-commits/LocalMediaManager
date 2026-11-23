import { Snackbar } from '@mui/material'
import { useEffect, useState } from 'react'
import { MovieWall } from '@/components/workspace/MovieWall'
import { MovieWallContextOverlay, useMovieWallBatchControls } from '@/components/workspace/MovieWallBatchControls'

const FAVORITES_DEFAULTS = { favorite: true, fileStatus: 'include-missing' } as const
const HISTORY_DEFAULTS = { watched: true, fileStatus: 'include-missing' } as const

export default function CollectionPage({ kind }: { kind: 'favorites' | 'history' }) {
  const favorite = kind === 'favorites'
  const [notice, setNotice] = useState('')
  const [reloadSignal, setReloadSignal] = useState(0)
  const controls = useMovieWallBatchControls({ resetKey: kind, onNotice: setNotice })

  useEffect(() => {
    setReloadSignal(0)
  }, [kind])

  return <>
    <MovieWall key={kind} title={favorite ? '我的收藏' : '最近播放'}
      description={(total) => favorite ? `共 ${total} 部已收藏影片。` : `共 ${total} 部有播放记录的影片。`}
      stateKey={`lmm.movieWall.${kind}`}
      defaults={favorite ? FAVORITES_DEFAULTS : HISTORY_DEFAULTS}
      pageSize={48}
      reloadSignal={reloadSignal}
      selectable={controls.editMode} selectedIds={controls.selected}
      onSelect={controls.handleSelectMovie}
      onOpenItem={controls.handleOpenMovie}
      primaryActions={(context) => controls.buildPrimaryActions(context)}
      onContextMenu={controls.openContextMenu}
      emptyTitle={favorite ? '暂无收藏' : '暂无播放历史'}
      emptyDescription="数据存在时会显示在这里。"/>
    <MovieWallContextOverlay controls={controls}/>
    <Snackbar open={Boolean(notice)} autoHideDuration={3500} onClose={() => setNotice('')} message={notice}/>
  </>
}
