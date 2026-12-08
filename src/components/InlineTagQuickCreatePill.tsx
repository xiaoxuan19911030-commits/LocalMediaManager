import CheckRoundedIcon from '@mui/icons-material/CheckRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import { Box, Button, IconButton, InputBase, Tooltip, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { bridge } from '@/services/bridge'
import type { NamedItem, TagCategory } from '@/types/media'

export interface InlineTagQuickCreatePillProps {
  groupId: number
  groupName: string
  allGroups: TagCategory[]
  active: boolean
  disabled?: boolean
  onActivate: () => void
  onCancel: () => void
  onGroupsUpdated: (groups: TagCategory[]) => void
  onSelectTag: (tag: NamedItem, existed: boolean) => void
}

export function InlineTagQuickCreatePill({
  groupId,
  groupName,
  allGroups,
  active,
  disabled = false,
  onActivate,
  onCancel,
  onGroupsUpdated,
  onSelectTag,
}: InlineTagQuickCreatePillProps) {
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const containerRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!active) {
      setName('')
      setError('')
      setBusy(false)
    }
  }, [active])

  const submit = async () => {
    if (busy || disabled) return
    const trimmed = name.trim()
    if (!trimmed) {
      onCancel()
      return
    }
    const lower = trimmed.toLowerCase()
    const existing = allGroups
      .flatMap(g => g.tags)
      .find(tag => !tag.isRating && tag.name.trim().toLowerCase() === lower)
    if (existing) {
      onSelectTag({ id: existing.id, name: existing.name }, true)
      onCancel()
      return
    }
    setBusy(true)
    setError('')
    try {
      const created = await bridge.createTag({
        name: trimmed,
        categoryId: groupId > 0 ? groupId : undefined,
      })
      const fresh = await bridge.tagGroups()
      onGroupsUpdated(fresh)
      const matched = fresh
        .flatMap(g => g.tags)
        .find(tag => !tag.isRating && (tag.id === created.id || tag.name.trim().toLowerCase() === lower))
      onSelectTag(matched ? { id: matched.id, name: matched.name } : { id: created.id, name: trimmed }, false)
      onCancel()
    } catch (reason) {
      setError((reason as Error).message || '新建标签失败')
    } finally {
      setBusy(false)
    }
  }

  if (!active) {
    return (
      <Tooltip title={`在「${groupName}」下新建标签`}>
        <Button
          size="small"
          variant="outlined"
          color="inherit"
          disabled={disabled}
          onClick={onActivate}
          aria-label={`在「${groupName}」下新建标签`}
          sx={{
            borderRadius: 999,
            borderStyle: 'dashed',
            minWidth: 36,
            px: 1.1,
            py: .45,
            lineHeight: 1.4,
            fontWeight: 700,
          }}
        >
          +
        </Button>
      </Tooltip>
    )
  }

  return (
    <Box sx={{ display: 'inline-flex', flexDirection: 'column', gap: .4 }}>
      <Box
        ref={containerRef}
        onBlur={(event) => {
          if (busy || name.trim()) return
          const next = event.relatedTarget as Node | null
          if (!next || !containerRef.current?.contains(next)) {
            onCancel()
          }
        }}
        sx={{
          display: 'inline-flex',
          alignItems: 'center',
          gap: .25,
          pl: 1.25,
          pr: .4,
          py: .2,
          borderRadius: 999,
          border: 1,
          borderColor: error ? 'error.main' : 'primary.main',
          bgcolor: 'background.paper',
        }}
      >
        <InputBase
          autoFocus
          size="small"
          value={name}
          disabled={busy || disabled}
          placeholder="新标签名"
          inputProps={{ 'aria-label': `在「${groupName}」下输入新标签名`, maxLength: 60 }}
          onChange={(event) => { setName(event.target.value); if (error) setError('') }}
          onKeyDown={(event) => {
            if (event.key === 'Enter') {
              event.preventDefault()
              void submit()
            } else if (event.key === 'Escape') {
              event.preventDefault()
              event.stopPropagation()
              onCancel()
            }
          }}
          sx={{ width: 112, fontSize: '0.82rem', '& input': { py: .2, px: 0 } }}
        />
        <IconButton
          size="small"
          color="primary"
          aria-label="确认新建标签"
          disabled={busy || disabled || !name.trim()}
          onMouseDown={(event) => event.preventDefault()}
          onClick={() => void submit()}
          sx={{ p: .35 }}
        >
          <CheckRoundedIcon sx={{ fontSize: 16 }}/>
        </IconButton>
        <IconButton
          size="small"
          color="inherit"
          aria-label="取消新建标签"
          disabled={busy}
          onMouseDown={(event) => event.preventDefault()}
          onClick={onCancel}
          sx={{ p: .35 }}
        >
          <CloseRoundedIcon sx={{ fontSize: 16 }}/>
        </IconButton>
      </Box>
      {error && (
        <Typography variant="caption" color="error" sx={{ pl: .75 }}>
          {error}
        </Typography>
      )}
    </Box>
  )
}
