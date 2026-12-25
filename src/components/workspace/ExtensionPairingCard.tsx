import CheckCircleRoundedIcon from '@mui/icons-material/CheckCircleRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import ExtensionRoundedIcon from '@mui/icons-material/ExtensionRounded'
import LinkRoundedIcon from '@mui/icons-material/LinkRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import RestartAltRoundedIcon from '@mui/icons-material/RestartAltRounded'
import { Alert, Box, Button, Chip, Stack, Switch, Typography } from '@mui/material'
import { useCallback, useEffect, useRef, useState } from 'react'
import { appConfirm } from '@/components/AppConfirmDialog'
import { HelpTip } from '@/components/HelpTip'
import { SurfaceSection } from '@/components/ProductComponents'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { bridge, serverOrigin } from '@/services/bridge'
import { isDesktopClient, webServerOrigin } from '@/services/clientPlatform'
import { openExternalUrl } from '@/services/updateCheck'
import { copyTextToClipboard } from '@/utils/clipboard'
import type { ExtensionStatus } from '@/types/settings'

interface DetectedExtensionState {
  detected: boolean
  version?: string
  paired?: boolean
  serverUrl?: string
  checkedAt?: number
}

function resolveReachableServerUrl(): string {
  if (typeof window !== 'undefined' && !isDesktopClient()) {
    return webServerOrigin().replace(/\/+$/, '')
  }
  return serverOrigin().replace(/\/+$/, '')
}

function encodePairCode(payload: { serverUrl: string; token: string; javBusBaseUrl?: string; javBusMirrorUrls?: string[] }): string {
  const json = JSON.stringify(payload)
  const bytes = new TextEncoder().encode(json)
  let binary = ''
  for (let i = 0; i < bytes.length; i++) binary += String.fromCharCode(bytes[i])
  const base64 = btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '')
  return `lmm-pair://${base64}`
}

export function ExtensionPairingCard({ setNotice }: { setNotice: (msg: string) => void }) {
  const [status, setStatus] = useState<ExtensionStatus>()
  const [loading, setLoading] = useState(true)
  const [busy, setBusy] = useState<'pair' | 'copy' | 'toggle' | 'reset' | null>(null)
  const [extState, setExtState] = useState<DetectedExtensionState>({ detected: false })
  const [pairFeedback, setPairFeedback] = useState<{ severity: 'success' | 'info' | 'warning'; text: string } | null>(null)
  const pendingPairResolveRef = useRef<((ok: boolean, message?: string) => void) | null>(null)

  const loadStatus = useCallback(async () => {
    setLoading(true)
    try {
      const next = await bridge.extensionStatus()
      setStatus(next)
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : '读取浏览器插件状态失败')
    } finally {
      setLoading(false)
    }
  }, [setNotice])

  const pingExtension = useCallback(() => {
    if (typeof window === 'undefined') return
    window.postMessage({ source: 'lmm-web', type: 'LMM_EXT_PING' }, window.location.origin)
  }, [])

  useEffect(() => {
    void loadStatus()
  }, [loadStatus])

  useEffect(() => {
    if (typeof window === 'undefined') return
    const onMessage = (event: MessageEvent) => {
      if (event.source !== window && event.origin !== window.location.origin) return
      const data = event.data as Record<string, unknown> | null
      if (!data || data.source !== 'lmm-ext') return

      if (data.type === 'LMM_EXT_PONG') {
        setExtState({
          detected: true,
          version: typeof data.version === 'string' ? data.version : undefined,
          paired: Boolean(data.paired),
          serverUrl: typeof data.serverUrl === 'string' ? data.serverUrl : undefined,
          checkedAt: Date.now(),
        })
      } else if (data.type === 'LMM_EXT_PAIR_ACK') {
        const ok = Boolean(data.ok)
        const message = typeof data.message === 'string' ? data.message : undefined
        setExtState(prev => ({
          ...prev,
          detected: true,
          paired: ok ? true : prev.paired,
          serverUrl: ok ? resolveReachableServerUrl() : prev.serverUrl,
          checkedAt: Date.now(),
        }))
        if (ok) void loadStatus()
        if (pendingPairResolveRef.current) {
          const resolver = pendingPairResolveRef.current
          pendingPairResolveRef.current = null
          resolver(ok, message)
        }
      }
    }

    window.addEventListener('message', onMessage)
    // Probe immediately and once more shortly after mount in case content script injects at document_idle
    pingExtension()
    const timer = window.setTimeout(pingExtension, 450)
    return () => {
      window.removeEventListener('message', onMessage)
      window.clearTimeout(timer)
    }
  }, [pingExtension, loadStatus])

  const handleOneClickPair = async () => {
    if (busy) return
    setBusy('pair')
    setPairFeedback(null)
    try {
      const serverUrl = resolveReachableServerUrl()

      // Windows Desktop client (Local or Remote NAS): mint a 60s single-use
      // handoff ticket and open the system browser so the extension auto-pairs in 1 click.
      if (isDesktopClient()) {
        const handoff = await bridge.createExtensionHandoff()
        setStatus({
          enabled: handoff.enabled,
          hasToken: true,
          tokenMasked: handoff.tokenMasked,
          javBusBaseUrl: handoff.javBusBaseUrl,
          javBusMirrorUrls: handoff.javBusMirrorUrls,
        })
        const pairPageUrl = `${serverUrl}/api/extension/pair-page?handoff=${encodeURIComponent(handoff.handoffId)}`
        await openExternalUrl(pairPageUrl)
        const msg = '已在系统默认浏览器打开 60 秒一次性自动配对页，LMM浏览器插件将自动完成连接（若主力浏览器非默认浏览器，可点右侧「复制一键配对码」手动粘贴）。'
        setPairFeedback({ severity: 'success', text: msg })
        setNotice('已拉起浏览器执行一键连接 LMM浏览器插件')
        return
      }

      const ensured = await bridge.ensureExtensionToken()
      setStatus({
        enabled: ensured.enabled,
        hasToken: true,
        tokenMasked: ensured.tokenMasked,
        javBusBaseUrl: ensured.javBusBaseUrl,
        javBusMirrorUrls: ensured.javBusMirrorUrls,
      })

      const ack = await new Promise<{ ok: boolean; timedOut: boolean; message?: string }>((resolve) => {
        const timeout = window.setTimeout(() => {
          if (pendingPairResolveRef.current) {
            pendingPairResolveRef.current = null
            resolve({ ok: false, timedOut: true, message: '未收到浏览器插件回执' })
          }
        }, 6000)
        pendingPairResolveRef.current = (ok, message) => {
          window.clearTimeout(timeout)
          resolve({ ok, timedOut: false, message })
        }
        window.postMessage({
          source: 'lmm-web',
          type: 'LMM_EXT_PAIR',
          payload: {
            serverUrl,
            token: ensured.token,
            javBusBaseUrl: ensured.javBusBaseUrl,
            javBusMirrorUrls: ensured.javBusMirrorUrls,
          },
        }, window.location.origin)
      })

      if (ack.ok) {
        const msg = ack.message || `已自动配对 LMM浏览器插件，服务地址（${serverUrl}）与专用 Token 已双向同步。`
        setPairFeedback({ severity: 'success', text: msg })
        setNotice(msg)
      } else if (!ack.timedOut) {
        setPairFeedback({
          severity: 'warning',
          text: `连接 LMM浏览器插件失败：${ack.message || '请确认服务地址与登录态正常后重试。'}`,
        })
      } else {
        const pairCode = encodePairCode({
          serverUrl,
          token: ensured.token,
          javBusBaseUrl: ensured.javBusBaseUrl,
          javBusMirrorUrls: ensured.javBusMirrorUrls,
        })
        try { await copyTextToClipboard(pairCode) } catch { /* ignore */ }
        setPairFeedback({
          severity: 'info',
          text: '当前页面未检测到 LMM浏览器插件响应（请确认已在当前浏览器安装并启用插件）。已自动将「一键配对码」复制到剪贴板，打开插件弹窗粘贴即可一步完成连接。',
        })
      }
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : '配对 LMM浏览器插件失败')
    } finally {
      setBusy(null)
    }
  }

  const handleCopyPairCode = async () => {
    if (busy) return
    setBusy('copy')
    try {
      const ensured = await bridge.ensureExtensionToken()
      setStatus({
        enabled: ensured.enabled,
        hasToken: true,
        tokenMasked: ensured.tokenMasked,
        javBusBaseUrl: ensured.javBusBaseUrl,
        javBusMirrorUrls: ensured.javBusMirrorUrls,
      })
      const serverUrl = resolveReachableServerUrl()
      const pairCode = encodePairCode({
        serverUrl,
        token: ensured.token,
        javBusBaseUrl: ensured.javBusBaseUrl,
        javBusMirrorUrls: ensured.javBusMirrorUrls,
      })
      await copyTextToClipboard(pairCode)
      const msg = '已复制浏览器插件配对码（lmm-pair://…），打开插件弹窗粘贴并点击连接即可自动填好地址与 Token。'
      setPairFeedback({ severity: 'success', text: msg })
      setNotice(msg)
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : '复制配对码失败')
    } finally {
      setBusy(null)
    }
  }

  const handleToggleEnabled = async (nextEnabled: boolean) => {
    if (busy) return
    setBusy('toggle')
    try {
      const next = await bridge.setExtensionEnabled(nextEnabled)
      setStatus(next)
      setNotice(nextEnabled ? '已启用浏览器插件接口' : '已暂停浏览器插件接口（现有插件将无法继续查询）')
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : '切换插件接口状态失败')
    } finally {
      setBusy(null)
    }
  }

  const handleResetToken = async () => {
    if (busy) return
    const confirmed = await appConfirm({
      title: '重置浏览器插件专用 Token',
      message: '重置后旧 Token 会立即失效，已配对的浏览器插件需要重新点击「一键连接浏览器插件」或粘贴新配对码。是否继续？',
      confirmText: '确认重置',
    })
    if (!confirmed) return
    setBusy('reset')
    try {
      const reset = await bridge.resetExtensionToken()
      setStatus({
        enabled: reset.enabled,
        hasToken: true,
        tokenMasked: reset.tokenMasked,
        javBusBaseUrl: reset.javBusBaseUrl,
        javBusMirrorUrls: reset.javBusMirrorUrls,
      })
      setExtState(prev => ({ ...prev, paired: false }))
      setPairFeedback({
        severity: 'warning',
        text: '已生成新的专用 Token，请点击「一键连接浏览器插件」或「复制配对码」刷新浏览器插件凭据。',
      })
      setNotice('已重置浏览器插件专用 Token')
    } catch (reason) {
      setNotice(reason instanceof Error ? reason.message : '重置 Token 失败')
    } finally {
      setBusy(null)
    }
  }

  const currentServerUrl = resolveReachableServerUrl()
  const mirrorCount = (status?.javBusMirrorUrls?.length ?? 0) + (status?.javBusBaseUrl ? 1 : 0)

  return (
    <Box data-guide-target="settings-plugins-extension">
      <SurfaceSection
        title="LMM浏览器插件"
        titleExtra={
          <HelpTip
            heading="LMM浏览器插件（Chrome / Edge）"
            title={
              '1. 在浏览器浏览 JavBus（含自定义镜像域名）时，自动标记「已入库」与「已删除」，采用影院暗幕柔和变暗，并支持隐藏开关与详情页一键记入已删除；\n'
              + '2. 插件弹窗支持「一键同步当前站点 Cookie 到 LMM」（支持 JavBus / JavDB / JavLibrary / DMM / FC2）；\n'
              + '3. 最小权限安全设计：插件专用 Token 仅允许查询番号、新增已删除记录与同步站点 Cookie，绝不能删片或改动系统设置。'
            }
          />
        }
        description="逛 JavBus（含自定义镜像）时自动标记已入库 / 已删除状态，支持全新安装自动连接与一键同步 5 站 Cookie。"
        action={
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
            <Button
              size="small"
              variant="outlined"
              startIcon={<RefreshRoundedIcon />}
              onClick={() => { pingExtension(); void loadStatus() }}
              disabled={loading || Boolean(busy)}
            >
              重新检测
            </Button>
            <Switch
              size="small"
              checked={status?.enabled ?? true}
              disabled={loading || busy === 'toggle'}
              onChange={(_, checked) => void handleToggleEnabled(checked)}
              slotProps={{ input: { 'aria-label': '启用浏览器插件接口' } }}
            />
          </Stack>
        }
      >
        <Stack spacing={1.5}>
          <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
            <StatusBadge
              tone={status?.enabled === false ? 'warning' : 'success'}
              label={status?.enabled === false ? '接口已暂停' : '接口已开启'}
            />
            {extState.detected ? (
              <StatusBadge
                tone={extState.paired ? 'success' : 'info'}
                label={extState.paired
                  ? `浏览器插件已连接${extState.version ? ` v${extState.version}` : ''}`
                  : `已检测到浏览器插件${extState.version ? ` v${extState.version}` : ''}（待连接）`}
              />
            ) : (
              <StatusBadge
                tone="neutral"
                label={isDesktopClient() ? '桌面端支持一键唤起浏览器连接' : '当前浏览器未检测到插件'}
              />
            )}
            <Chip
              size="small"
              variant="outlined"
              icon={<ExtensionRoundedIcon />}
              label={`地址：${currentServerUrl}`}
            />
            {status?.hasToken && status.tokenMasked && (
              <Chip size="small" variant="outlined" label={`专用 Token：${status.tokenMasked}`} />
            )}
            {mirrorCount > 0 && (
              <Chip size="small" variant="outlined" label={`可同步 JavBus 域名：${mirrorCount} 个`} />
            )}
          </Stack>

          <Stack
            direction="row"
            spacing={1}
            useFlexGap
            sx={{ flexWrap: 'wrap', alignItems: 'center', justifyContent: { xs: 'flex-start', sm: 'flex-end' } }}
          >
            {status?.hasToken && (
              <Button
                size="small"
                color="warning"
                variant="text"
                startIcon={<RestartAltRoundedIcon />}
                disabled={loading || Boolean(busy)}
                onClick={() => void handleResetToken()}
              >
                重置专用 Token
              </Button>
            )}
            <Button
              size="small"
              variant="outlined"
              startIcon={<ContentCopyRoundedIcon />}
              disabled={loading || status?.enabled === false || Boolean(busy)}
              onClick={() => void handleCopyPairCode()}
            >
              {busy === 'copy' ? '生成中…' : '复制一键配对码'}
            </Button>
            <Button
              size="small"
              variant="contained"
              startIcon={extState.paired ? <CheckCircleRoundedIcon /> : <LinkRoundedIcon />}
              disabled={loading || status?.enabled === false || Boolean(busy)}
              onClick={() => void handleOneClickPair()}
            >
              {busy === 'pair' ? '正在同步配对…' : (extState.paired ? '重新一键同步连接' : '一键连接浏览器插件')}
            </Button>
          </Stack>

          {pairFeedback && (
            <Alert severity={pairFeedback.severity} onClose={() => setPairFeedback(null)}>
              {pairFeedback.text}
            </Alert>
          )}

          <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.5 }}>
            在浏览器中安装或覆盖升级「LMM浏览器插件」后，只要已打开且解锁任意 LMM 网页标签，插件将自动静默完成配对连接；在 Windows 桌面端点击「一键连接浏览器插件」会自动拉起系统默认浏览器并经 60 秒一次性安全票据完成自动配对（主力浏览器非默认浏览器时点「复制一键配对码」粘贴即可）。
          </Typography>
        </Stack>
      </SurfaceSection>
    </Box>
  )
}
