import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Chip, Paper, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useState } from 'react'
import { SurfaceSection } from '@/components/ProductComponents'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { LMM_DATA_CHANGED_EVENT, bridge } from '@/services/bridge'
import type { DiagnosticsOverview } from '@/types/settings'

export function DiagnosticsCardWall({
  onConfigure,
}: {
  onConfigure?: (serviceKey: string) => void
}) {
  const [overview, setOverview] = useState<DiagnosticsOverview>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  const loadSnapshot = useCallback(() => {
    bridge.diagnosticsOverview(false)
      .then((value) => { setOverview(value); setError('') })
      .catch((reason: Error) => setError(reason.message))
  }, [])

  const runProbe = useCallback(() => {
    setBusy(true)
    setError('')
    bridge.diagnosticsOverview(true)
      .then(setOverview)
      .catch((reason: Error) => setError(reason.message))
      .finally(() => setBusy(false))
  }, [])

  useEffect(() => {
    loadSnapshot()
  }, [loadSnapshot])

  useEffect(() => {
    const onSettingsUpdated = () => loadSnapshot()
    const onDataChanged = (event: Event) => {
      const path = (event as CustomEvent<{ path?: string }>).detail?.path ?? ''
      if (path.startsWith('/api/plugins/ffmpeg/settings') || path.startsWith('/api/settings/all')) {
        loadSnapshot()
      }
    }
    window.addEventListener('lmm:settings-updated', onSettingsUpdated)
    window.addEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    return () => {
      window.removeEventListener('lmm:settings-updated', onSettingsUpdated)
      window.removeEventListener(LMM_DATA_CHANGED_EVENT, onDataChanged)
    }
  }, [loadSnapshot])

  return (
    <SurfaceSection
      title="来源与工具诊断总览"
      description="一屏查看影片来源、演员资料源与本地 FFmpeg 是否可用，以及不可用时会影响哪些功能。"
      action={
        <Button
          size="small"
          variant="outlined"
          startIcon={<RefreshRoundedIcon/>}
          disabled={busy}
          onClick={runProbe}
          sx={{ whiteSpace: 'nowrap', flexShrink: 0 }}
        >
          {busy ? '检测中…' : '一键检测全部'}
        </Button>
      }
    >
      <Stack spacing={1.5}>
        {error && <Alert severity="warning">{error}</Alert>}
        <Box
          sx={{
            display: 'grid',
            gridTemplateColumns: { xs: 'minmax(0, 1fr)', sm: 'repeat(auto-fill, minmax(min(100%, 260px), 1fr))' },
            gap: 1.25,
            minWidth: 0,
          }}
        >
          {(overview?.items ?? []).map((item) => (
            <Paper
              key={item.key}
              variant="outlined"
              sx={{
                p: 1.5,
                borderRadius: 2,
                minWidth: 0,
                display: 'flex',
                flexDirection: 'column',
                gap: 0.75,
                justifyContent: 'space-between',
              }}
            >
              <Stack spacing={0.75}>
                <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
                  <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', minWidth: 0 }}>
                    <Typography sx={{ fontWeight: 850 }} noWrap>{item.name}</Typography>
                    <Chip size="small" variant="outlined" label={item.category}/>
                  </Stack>
                  <StatusBadge tone={item.tone} label={busy && item.enabled ? '检测中' : item.statusLabel}/>
                </Stack>
                <Typography variant="caption" color="text.secondary">
                  影响范围：{item.impactScope}
                </Typography>
                <Typography
                  variant="caption"
                  color={item.reachable || !item.enabled ? 'text.secondary' : 'warning.main'}
                  sx={{ fontWeight: item.reachable || !item.enabled ? 400 : 700 }}
                >
                  {item.recommendation}
                </Typography>
              </Stack>
              <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', pt: 0.5 }}>
                <Typography variant="caption" color="text.secondary">
                  {item.elapsedMilliseconds > 0 ? `耗时 ${item.elapsedMilliseconds}ms` : (item.enabled ? '已启用' : '已关闭')}
                </Typography>
                {onConfigure && (item.key === 'Amane' || item.key === 'MetaTube' || item.key === 'JavBus' || item.key === 'FFmpeg') && (
                  <Button size="small" variant="text" onClick={() => onConfigure(item.key)} sx={{ minWidth: 0, px: 0.75 }}>
                    设置
                  </Button>
                )}
              </Stack>
            </Paper>
          ))}
        </Box>
      </Stack>
    </SurfaceSection>
  )
}
