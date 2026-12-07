import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import CreateNewFolderRoundedIcon from '@mui/icons-material/CreateNewFolderRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import { Alert, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, LinearProgress, List, ListItemButton, ListItemIcon, ListItemText, Stack, Typography } from '@mui/material'
import { useEffect, useState } from 'react'
import { bridge } from '@/services/bridge'
import { isWebClient } from '@/services/clientPlatform'
import { NAS_MEDIA_ROOT, normalizeNasMediaPath } from '@/services/mediaLibraryDirectory'
import { authorizeAndSelectFnosFolder, FNOS_AUTH_FALLBACK_HINT } from '@/services/pathPicker'
import type { MediaDirectoryItem, MediaDirectoryListing } from '@/types/settings'

interface DirectoryDialogState {
  path: string
  name: string
  directories: MediaDirectoryItem[]
  loading: boolean
  error?: string
}

export interface AuthorizedDirectoryDialogProps {
  open: boolean
  title: string
  initialListing?: MediaDirectoryListing
  fnosManaged?: boolean
  onClose: () => void
  onSelect: (path: string, name: string) => void
}

export function AuthorizedDirectoryDialog({ open, title, initialListing, fnosManaged, onClose, onSelect }: AuthorizedDirectoryDialogProps) {
  const [state, setState] = useState<DirectoryDialogState>()
  const [authorizing, setAuthorizing] = useState(false)
  const [authProgress, setAuthProgress] = useState('')
  const [authError, setAuthError] = useState('')
  const canInAppAuthorize = Boolean(fnosManaged && isWebClient())

  const browse = async (path: string) => {
    setState(current => current ? { ...current, loading: true, error: undefined } : { path, name: '', directories: [], loading: true })
    try {
      const listing = await bridge.mediaDirectories(normalizeNasMediaPath(path))
      setState({ path: listing.path, name: listing.name, directories: listing.directories, loading: false })
    } catch (reason) {
      setState(current => current ? { ...current, loading: false, error: (reason as Error).message } : { path, name: '', directories: [], loading: false, error: (reason as Error).message })
    }
  }

  useEffect(() => {
    if (!open) {
      setState(undefined)
      setAuthorizing(false)
      setAuthProgress('')
      setAuthError('')
      return
    }
    if (initialListing) {
      setState({ path: initialListing.path, name: initialListing.name, directories: initialListing.directories, loading: false })
      return
    }
    void browse(NAS_MEDIA_ROOT)
  }, [open, initialListing])

  const handleAuthorizeNewFolder = async () => {
    if (authorizing) return
    setAuthorizing(true)
    setAuthError('')
    setAuthProgress('正在打开 fnOS 目录授权窗口…')
    try {
      const selected = await authorizeAndSelectFnosFolder({
        title: '授权媒体目录（推荐选择顶层媒体根文件夹）',
        onProgress: setAuthProgress,
      })
      if (!selected) {
        setAuthProgress('')
        return
      }
      setAuthProgress('')
      onSelect(normalizeNasMediaPath(selected.path), selected.displayName)
      onClose()
    } catch (reason) {
      setAuthProgress('')
      setAuthError(reason instanceof Error ? reason.message : String(reason))
    } finally {
      setAuthorizing(false)
    }
  }

  const parent = state && (state.path === NAS_MEDIA_ROOT ? NAS_MEDIA_ROOT : state.path.split('/').slice(0, -1).join('/') || NAS_MEDIA_ROOT)

  return <Dialog open={open} onClose={authorizing ? undefined : onClose} fullWidth maxWidth="sm">
    <DialogTitle>{title}</DialogTitle>
    {state && <DialogContent dividers><Stack spacing={1.5}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          <Button size="small" startIcon={<ArrowBackRoundedIcon/>} disabled={authorizing || state.path === NAS_MEDIA_ROOT || state.loading} onClick={() => void browse(parent!)}>返回</Button>
          <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>{state.name}</Typography>{state.loading && <CircularProgress size={18}/>}
        </Stack>
        {canInAppAuthorize && (
          <Button size="small" variant="outlined" startIcon={<CreateNewFolderRoundedIcon/>} disabled={authorizing} onClick={() => void handleAuthorizeNewFolder()}>
            {authorizing ? '授权挂载中…' : '授权新媒体目录'}
          </Button>
        )}
      </Stack>
      {authorizing && (
        <Stack spacing={0.5}>
          <LinearProgress/>
          <Typography variant="caption" color="primary.main">{authProgress || '正在自动同步挂载到容器…'}</Typography>
        </Stack>
      )}
      {authError && (
        <Alert severity="warning">
          <Typography variant="body2">{authError}</Typography>
          {!authError.includes('应用中心') && (
            <Typography variant="caption" sx={{ display: 'block', mt: 0.5 }}>{FNOS_AUTH_FALLBACK_HINT}</Typography>
          )}
        </Alert>
      )}
      {state.error && <Alert severity="error">{state.error}</Alert>}
      {!state.loading && !state.error && state.directories.length === 0 && <Typography variant="body2" color="text.secondary">此文件夹下没有子目录，但仍可以选择当前文件夹。</Typography>}
      <List disablePadding>{state.directories.map(directory => <ListItemButton key={directory.path} disabled={authorizing} onClick={() => void browse(directory.path)}><ListItemIcon><FolderRoundedIcon color="primary"/></ListItemIcon><ListItemText primary={directory.name}/></ListItemButton>)}</List>
    </Stack></DialogContent>}
    <DialogActions><Button disabled={authorizing} onClick={onClose}>取消</Button><Button variant="contained" disabled={authorizing || !state || state.loading || Boolean(state.error)} onClick={() => { if (state) { onSelect(normalizeNasMediaPath(state.path), state.name); onClose() } }}>选择此文件夹</Button></DialogActions>
  </Dialog>
}
