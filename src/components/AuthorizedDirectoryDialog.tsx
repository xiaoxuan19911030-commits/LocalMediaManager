import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import { Alert, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, List, ListItemButton, ListItemIcon, ListItemText, Stack, Typography } from '@mui/material'
import { useEffect, useState } from 'react'
import { bridge } from '@/services/bridge'
import { NAS_MEDIA_ROOT, normalizeNasMediaPath } from '@/services/mediaLibraryDirectory'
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
  onClose: () => void
  onSelect: (path: string, name: string) => void
}

export function AuthorizedDirectoryDialog({ open, title, initialListing, onClose, onSelect }: AuthorizedDirectoryDialogProps) {
  const [state, setState] = useState<DirectoryDialogState>()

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
      return
    }
    if (initialListing) {
      setState({ path: initialListing.path, name: initialListing.name, directories: initialListing.directories, loading: false })
      return
    }
    void browse(NAS_MEDIA_ROOT)
  }, [open, initialListing])

  const parent = state && (state.path === NAS_MEDIA_ROOT ? NAS_MEDIA_ROOT : state.path.split('/').slice(0, -1).join('/') || NAS_MEDIA_ROOT)

  return <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
    <DialogTitle>{title}</DialogTitle>
    {state && <DialogContent dividers><Stack spacing={1.5}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
        <Button size="small" startIcon={<ArrowBackRoundedIcon/>} disabled={state.path === NAS_MEDIA_ROOT || state.loading} onClick={() => void browse(parent!)}>返回</Button>
        <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>{state.name}</Typography>{state.loading && <CircularProgress size={18}/>}
      </Stack>
      {state.error && <Alert severity="error">{state.error}</Alert>}
      {!state.loading && !state.error && state.directories.length === 0 && <Typography variant="body2" color="text.secondary">此文件夹下没有子目录，但仍可以选择当前文件夹。</Typography>}
      <List disablePadding>{state.directories.map(directory => <ListItemButton key={directory.path} onClick={() => void browse(directory.path)}><ListItemIcon><FolderRoundedIcon color="primary"/></ListItemIcon><ListItemText primary={directory.name}/></ListItemButton>)}</List>
    </Stack></DialogContent>}
    <DialogActions><Button onClick={onClose}>取消</Button><Button variant="contained" disabled={!state || state.loading || Boolean(state.error)} onClick={() => { if (state) { onSelect(normalizeNasMediaPath(state.path), state.name); onClose() } }}>选择此文件夹</Button></DialogActions>
  </Dialog>
}
