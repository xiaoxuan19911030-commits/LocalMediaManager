import CropLandscapeRoundedIcon from '@mui/icons-material/CropLandscapeRounded'
import CropPortraitRoundedIcon from '@mui/icons-material/CropPortraitRounded'
import KeyboardArrowDownRoundedIcon from '@mui/icons-material/KeyboardArrowDownRounded'
import KeyboardArrowUpRoundedIcon from '@mui/icons-material/KeyboardArrowUpRounded'
import MoreVertRoundedIcon from '@mui/icons-material/MoreVertRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import ViewListRoundedIcon from '@mui/icons-material/ViewListRounded'
import ViewModuleRoundedIcon from '@mui/icons-material/ViewModuleRounded'
import { Alert, Box, Button, CircularProgress, Collapse, ListItemIcon, ListItemText, Menu, MenuItem, Paper, Stack, ToggleButton, ToggleButtonGroup, Tooltip, Typography } from '@mui/material'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { EmptyState } from '@/components/ProductComponents'
import { getMainScrollContainer } from '@/utils/mainScroll'

export type WorkspaceViewMode = 'grid' | 'list'

export interface WorkspaceAction {
  key: string
  label: string
  icon?: ReactNode
  onClick: () => void
  variant?: 'text' | 'outlined' | 'contained'
  color?: 'inherit' | 'primary' | 'secondary' | 'success' | 'error' | 'info' | 'warning'
  disabled?: boolean
  guideTarget?: string
}

export function WorkspacePage({
  title,
  description,
  stats,
  headerSearch,
  primaryActions,
  secondaryActions,
  moreActions,
  filters,
  activeFilterCount = 0,
  onClearFilters,
  loading,
  error,
  empty,
  layoutMeasurement,
  listToolbar = false,
  stickyToolbar = false,
  collapsibleToolbar = false,
  toolbarExtra,
  toolbarHighlighted = false,
  headerMaxWidth = false,
  headerAlign = 'center',
  pageBackground = 'default',
  children,
}: {
  title: string
  description?: string
  stats?: ReactNode
  headerSearch?: ReactNode
  primaryActions?: WorkspaceAction[]
  secondaryActions?: WorkspaceAction[]
  moreActions?: WorkspaceAction[]
  filters?: ReactNode
  activeFilterCount?: number
  onClearFilters?: () => void
  loading?: boolean
  error?: string
  empty?: { title: string; description: string }
  layoutMeasurement?: ReactNode
  listToolbar?: boolean
  stickyToolbar?: boolean
  collapsibleToolbar?: boolean
  toolbarExtra?: ReactNode
  toolbarHighlighted?: boolean
  headerMaxWidth?: number | false
  headerAlign?: 'left' | 'center'
  pageBackground?: 'default' | 'paper'
  children?: ReactNode
}) {
  const hasActions = (primaryActions?.length ?? 0) > 0 || (secondaryActions?.length ?? 0) > 0 || (moreActions?.length ?? 0) > 0
  const [toolbarCollapsed, setToolbarCollapsed] = useState(() => {
    try { return window.localStorage.getItem('lmm:list-toolbar-collapsed') === '1' }
    catch { return false }
  })
  const toggleToolbarCollapsed = () => {
    setToolbarCollapsed(prev => {
      const next = !prev
      try { window.localStorage.setItem('lmm:list-toolbar-collapsed', next ? '1' : '0') } catch { /* ignore */ }
      return next
    })
  }
  const effectiveToolbarCollapsed = listToolbar && collapsibleToolbar && toolbarCollapsed && !toolbarHighlighted
  const stickySentinelRef = useRef<HTMLDivElement | null>(null)
  const [toolbarStuck, setToolbarStuck] = useState(false)
  useEffect(() => {
    if (!listToolbar || !stickyToolbar) {
      setToolbarStuck(false)
      return
    }
    const sentinel = stickySentinelRef.current
    if (!sentinel || typeof IntersectionObserver === 'undefined') return
    const root = getMainScrollContainer()
    const observer = new IntersectionObserver(
      ([entry]) => {
        const rootTop = root?.getBoundingClientRect().top ?? 0
        setToolbarStuck(!entry.isIntersecting && entry.boundingClientRect.top <= rootTop + 1)
      },
      { root, threshold: 0 },
    )
    observer.observe(sentinel)
    return () => observer.disconnect()
  }, [listToolbar, stickyToolbar])
  return <Box sx={pageBackground === 'paper' ? { bgcolor: 'background.paper', minHeight: '100vh' } : undefined}>
    {listToolbar && stickyToolbar && <div ref={stickySentinelRef} aria-hidden="true" style={{ height: 1, marginBottom: -1, pointerEvents: 'none' }}/>}
    {listToolbar ? <Box sx={{
      position: stickyToolbar ? 'sticky' : 'relative',
      top: stickyToolbar ? 0 : undefined,
      zIndex: stickyToolbar ? 10 : undefined,
      mb: collapsibleToolbar ? (effectiveToolbarCollapsed ? 1 : 1.75) : 1.25,
    }}>
      <Collapse in={!effectiveToolbarCollapsed} unmountOnExit={false}>
        <Paper variant="outlined" data-list-toolbar sx={{ p: 1.25, minHeight: 70, boxSizing: 'border-box', borderRadius: stickyToolbar && toolbarStuck ? '0 0 18px 18px' : 2.5, ...(stickyToolbar && toolbarStuck ? { borderTopColor: 'transparent' } : {}), transition: 'border-radius .15s ease, box-shadow .15s ease, border-color .15s ease', width: '100%', ...(toolbarHighlighted ? { borderColor: 'primary.main' } : {}), ...(stickyToolbar ? { boxShadow: (theme) => theme.palette.mode === 'dark' ? (toolbarStuck ? '0 8px 24px rgba(0,0,0,.45)' : '0 6px 20px rgba(0,0,0,.35)') : (toolbarStuck ? '0 6px 20px rgba(15,23,42,.1)' : '0 4px 16px rgba(15,23,42,.06)') } : {}), bgcolor: (theme) => theme.palette.mode === 'dark' ? (toolbarStuck ? 'rgba(19,24,35,.95)' : 'rgba(19,24,35,.88)') : (toolbarStuck ? 'rgba(255,255,255,.97)' : 'rgba(255,255,255,.92)'), backdropFilter: 'blur(14px)', WebkitBackdropFilter: 'blur(14px)' }}>
          <Box sx={{ display: 'flex', alignItems: 'center', gap: .75, flexWrap: 'wrap' }}>
            <Box sx={{ flex: '0 0 auto', minWidth: 100, maxWidth: '100%' }}>
              <Typography variant="h6" sx={{ fontWeight: 900, lineHeight: 1.3 }}>{title}</Typography>
              {description && <Typography variant="caption" color="text.secondary" sx={{ display: 'block', whiteSpace: { xs: 'normal', md: 'nowrap' } }}>{description}</Typography>}
              {stats}
            </Box>
            {headerSearch && <Box sx={{ flex: { xs: '1 1 100%', md: toolbarExtra ? '1 1 180px' : '1 1 240px' }, minWidth: { xs: 0, md: toolbarExtra ? 150 : 200 }, maxWidth: { xs: '100%', md: toolbarExtra ? 260 : 380 }, '& .MuiFormControl-root': { width: '100%', minWidth: 0 }, '& .MuiInputBase-root': { height: 36 } }}>{headerSearch}</Box>}
            {filters && <Box sx={{ flex: '0 1 auto', width: { xs: '100%', md: 'auto' }, minWidth: 0, '& .MuiButtonBase-root': { whiteSpace: 'nowrap' } }}>{filters}</Box>}
            {onClearFilters && activeFilterCount > 0 && <Button size="small" color="inherit" onClick={onClearFilters} sx={{ flexShrink: 0, minWidth: 40, height: 36 }}>清空</Button>}
            {(toolbarExtra || hasActions) && <Box sx={{ ml: { xs: 0, md: 'auto' }, width: { xs: '100%', md: 'auto' }, display: 'flex', alignItems: 'center', gap: 0.75, flexWrap: 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
              {toolbarExtra}
              {hasActions && <WorkspaceToolbar compact primaryActions={primaryActions} secondaryActions={secondaryActions} moreActions={moreActions}/>}
            </Box>}
          </Box>
        </Paper>
      </Collapse>
      {collapsibleToolbar && !toolbarHighlighted && (
        <Box sx={{ display: 'flex', justifyContent: 'center', position: effectiveToolbarCollapsed ? 'static' : 'absolute', left: 0, right: 0, bottom: effectiveToolbarCollapsed ? undefined : -13, zIndex: 3, pointerEvents: 'none' }}>
          <Tooltip title={effectiveToolbarCollapsed ? '展开筛选栏' : '收起筛选栏'}>
            <Box
              component="button"
              type="button"
              aria-label={effectiveToolbarCollapsed ? '展开筛选栏' : '收起筛选栏'}
              onClick={toggleToolbarCollapsed}
              sx={theme => ({
                pointerEvents: 'auto',
                display: 'inline-flex',
                alignItems: 'center',
                justifyContent: 'center',
                gap: 0.4,
                height: effectiveToolbarCollapsed ? 22 : 16,
                minWidth: effectiveToolbarCollapsed ? 68 : 54,
                px: effectiveToolbarCollapsed ? 1.25 : 0.75,
                border: `1px solid ${theme.palette.divider}`,
                borderTop: effectiveToolbarCollapsed ? `1px solid ${theme.palette.divider}` : 'none',
                borderRadius: effectiveToolbarCollapsed ? 999 : '0 0 10px 10px',
                bgcolor: theme.palette.mode === 'dark' ? 'rgba(19,24,35,.92)' : 'rgba(255,255,255,.95)',
                color: 'text.secondary',
                cursor: 'pointer',
                outline: 'none',
                transition: theme.transitions.create(['color', 'background-color', 'border-color'], { duration: theme.transitions.duration.shortest }),
                '&:hover': { color: 'primary.main', borderColor: 'primary.main', bgcolor: 'background.paper' },
              })}
            >
              {effectiveToolbarCollapsed ? (
                <>
                  <KeyboardArrowDownRoundedIcon sx={{ fontSize: 16 }}/>
                  {activeFilterCount > 0 && <Typography variant="caption" sx={{ fontSize: '0.68rem', fontWeight: 700, color: 'primary.main', lineHeight: 1 }}>筛选 ({activeFilterCount})</Typography>}
                </>
              ) : (
                <KeyboardArrowUpRoundedIcon sx={{ fontSize: 15 }}/>
              )}
            </Box>
          </Tooltip>
        </Box>
      )}
    </Box> : <Paper variant="outlined" sx={{ p: { xs: 1, md: 1.5 }, minHeight: { xs: 'auto', md: 70 }, boxSizing: 'border-box', borderRadius: 2.5, mb: { xs: 1, md: 1.25 }, bgcolor: (theme) => theme.palette.mode === 'dark' ? 'rgba(19,24,35,.82)' : 'rgba(255,255,255,.88)', backdropFilter: 'blur(14px)', WebkitBackdropFilter: 'blur(14px)', width: '100%', ...(headerMaxWidth === false ? { maxWidth: 'none' } : { maxWidth: headerMaxWidth, ...(headerAlign === 'left' ? { ml: 0, mr: 'auto' } : { mx: 'auto' }) }) }}>
      <Stack direction={{ xs: headerSearch ? 'column' : 'row', lg: 'row' }} spacing={{ xs: 0.75, md: 1.25 }} useFlexGap sx={{ flexWrap: headerSearch ? undefined : { xs: 'wrap', lg: 'nowrap' }, alignItems: { xs: headerSearch ? 'stretch' : 'center', lg: 'center' }, justifyContent: 'space-between', '& .MuiButton-root': { minHeight: { xs: 30, md: 36 }, whiteSpace: 'nowrap' } }}>
        <Box sx={{ minWidth: 0, flex: '1 1 auto' }}>
          <Typography variant="h6" sx={{ fontWeight: { xs: 800, md: 900 } }}>{title}</Typography>
          {description && <Typography variant="body2" color="text.secondary" sx={{ mt: .15, maxWidth: 840 }}>{description}</Typography>}
        </Box>
        {headerSearch && <Box sx={{ width: 'min(600px, 100%)', maxWidth: '100%', minWidth: 0, flex: '0 1 600px' }}>{headerSearch}</Box>}
        <WorkspaceToolbar compact={!headerSearch} primaryActions={primaryActions} secondaryActions={secondaryActions} moreActions={moreActions}/>
      </Stack>
      {stats && <Box sx={{ mt: { xs: 0.75, md: 1 } }}>{stats}</Box>}
    </Paper>}
    {!listToolbar && filters && <Box sx={{ width: '100%' }}><FilterBar activeCount={activeFilterCount} onClear={onClearFilters}>{filters}</FilterBar></Box>}
    {error && <Alert severity="error" sx={{ mb: 2 }}>{error}</Alert>}
    {layoutMeasurement}
    {loading ? <WorkspaceLoading/> : empty ? <EmptyState title={empty.title} description={empty.description}/> : children}
  </Box>
}

export function WorkspaceToolbar({ primaryActions, secondaryActions, moreActions, compact = false }: { primaryActions?: WorkspaceAction[]; secondaryActions?: WorkspaceAction[]; moreActions?: WorkspaceAction[]; compact?: boolean }) {
  const [moreAnchor, setMoreAnchor] = useState<HTMLElement | null>(null)
  const buttonSx = { height: { xs: 32, md: 36 }, whiteSpace: 'nowrap', ...(compact && { minWidth: 0, px: .9, flexShrink: 0, '& .MuiButton-startIcon': { mr: .5, ml: 0 }, '& .MuiSvgIcon-root': { fontSize: 18 } }) }
  const render = (action: WorkspaceAction) => <Button key={action.key} size="small" variant={action.variant ?? 'outlined'} color={action.color ?? 'primary'} startIcon={action.icon} onClick={action.onClick} disabled={action.disabled} data-guide-target={action.guideTarget} sx={buttonSx}>{action.label}</Button>
  return <Stack direction="row" spacing={compact ? .75 : 1} useFlexGap sx={{ flexShrink: 0, flexWrap: compact ? { xs: 'wrap', md: 'nowrap' } : 'wrap', justifyContent: { xs: 'flex-start', md: 'flex-end' } }}>
    {primaryActions?.map(render)}
    {moreActions && moreActions.length > 0 && (
      <>
        <Button size="small" variant="outlined" color="primary" startIcon={<MoreVertRoundedIcon/>} onClick={(event) => setMoreAnchor(event.currentTarget)} sx={buttonSx}>更多</Button>
        <Menu anchorEl={moreAnchor} open={Boolean(moreAnchor)} onClose={() => setMoreAnchor(null)}>
          {moreActions.map((action) => (
            <MenuItem key={action.key} disabled={action.disabled} onClick={() => { setMoreAnchor(null); action.onClick() }}>
              {action.icon && <ListItemIcon sx={{ minWidth: 32, color: action.color && action.color !== 'inherit' ? `${action.color}.main` : undefined }}>{action.icon}</ListItemIcon>}
              <ListItemText primary={action.label} sx={action.color && action.color !== 'inherit' ? { color: `${action.color}.main` } : undefined}/>
            </MenuItem>
          ))}
        </Menu>
      </>
    )}
    {secondaryActions?.map(render)}
  </Stack>
}

function FilterBar({ children, activeCount = 0, onClear }: { children: ReactNode; activeCount?: number; onClear?: () => void }) {
  return <Paper variant="outlined" sx={{ p: { xs: 0.85, md: 1.5 }, borderRadius: { xs: 2, md: 2.75 }, mb: { xs: 1, md: 2 }, bgcolor: (theme) => theme.palette.mode === 'dark' ? 'rgba(19,24,35,.78)' : 'rgba(255,255,255,.86)', backdropFilter: 'blur(12px)', WebkitBackdropFilter: 'blur(12px)' }}>
    <Stack direction={{ xs: 'column', lg: 'row' }} spacing={{ xs: 0.75, md: 1.25 }} sx={{ alignItems: { xs: 'stretch', lg: 'center' } }}>
      <Box sx={{ flex: 1, minWidth: 0, '& .MuiTextField-root': { minWidth: { xs: 0, md: 126 } }, '& .MuiInputBase-root': { minHeight: { xs: 34, md: 40 } }, '& .MuiButton-root': { minHeight: { xs: 34, md: 40 } } }}>{children}</Box>
      {onClear && activeCount > 0 && <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'flex-end' }}>
        <Button size="small" color="inherit" onClick={onClear}>清空</Button>
      </Stack>}
    </Stack>
  </Paper>
}

function WorkspaceLoading() {
  return <Box sx={{ minHeight: 320, display: 'grid', placeItems: 'center' }}><CircularProgress/></Box>
}

export function refreshAction(onClick: () => void, label = '刷新'): WorkspaceAction {
  return { key: 'refresh', label, icon: <RefreshRoundedIcon/>, onClick }
}

export function ViewModeToggle({ value, onChange, secondMode = 'list' }: { value: WorkspaceViewMode; onChange: (value: WorkspaceViewMode) => void; secondMode?: 'list' | 'landscape' | 'portrait' }) {
  const gridLabel = secondMode === 'list' ? '卡片视图' : '默认卡片（按设置）'
  const secondLabel = secondMode === 'landscape' ? '横屏大卡视图' : secondMode === 'portrait' ? '竖版卡片视图' : '列表视图'
  return <ToggleButtonGroup exclusive size="small" value={value} onChange={(_, next) => next && onChange(next)} aria-label="视图模式">
    <ToggleButton value="grid" aria-label={gridLabel} title={gridLabel}><ViewModuleRoundedIcon fontSize="small"/></ToggleButton>
    <ToggleButton value="list" aria-label={secondLabel} title={secondLabel}>
      {secondMode === 'landscape'
        ? <CropLandscapeRoundedIcon fontSize="small"/>
        : secondMode === 'portrait'
          ? <CropPortraitRoundedIcon fontSize="small"/>
          : <ViewListRoundedIcon fontSize="small"/>}
    </ToggleButton>
  </ToggleButtonGroup>
}
