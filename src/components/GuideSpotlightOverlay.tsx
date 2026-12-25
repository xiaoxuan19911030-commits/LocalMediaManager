import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import MyLocationRoundedIcon from '@mui/icons-material/MyLocationRounded'
import { Box, Button, Chip, IconButton, Paper, Portal, Stack, Typography } from '@mui/material'
import { alpha, keyframes } from '@mui/material/styles'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useLocation, useNavigate } from 'react-router'

export interface GuideRelayStep {
  /** Required pathname prefix to fire this step (e.g. '/actors/' or '/movies/'), or '*' to wait for the target element on any route (e.g. floating player). */
  routePrefix: string
  target: string
  title: string
  tip: string
  /** When true, clicking 「下一步」 immediately advances to this step on the current page. */
  samePage?: boolean
}

interface RelaySession {
  queue: GuideRelayStep[]
  totalSteps: number
  currentStepIndex: number
  expiresAt: number
}

const RELAY_TTL_MS = 120_000
let pendingRelay: RelaySession | null = null

export function startGuideRelay(nextSteps: GuideRelayStep[]) {
  if (!nextSteps.length) {
    pendingRelay = null
    return
  }
  pendingRelay = {
    queue: [...nextSteps],
    totalSteps: nextSteps.length + 1,
    currentStepIndex: 1,
    expiresAt: Date.now() + RELAY_TTL_MS,
  }
}

export function clearGuideRelay() {
  pendingRelay = null
}

function getValidRelay(): RelaySession | null {
  if (!pendingRelay) return null
  if (Date.now() > pendingRelay.expiresAt || pendingRelay.queue.length === 0) {
    pendingRelay = null
    return null
  }
  return pendingRelay
}

interface ActiveGuideState {
  target: string
  title: string
  tip: string
  pathname: string
  id: number
  stepIndex?: number
  totalSteps?: number
  hasNextStep?: boolean
  nextIsSamePage?: boolean
}

interface TargetRect {
  top: number
  left: number
  width: number
  height: number
  borderRadius: string
}

const pulseGlow = keyframes`
  0% {
    box-shadow: 0 0 0 0 var(--guide-pulse-strong), 0 0 0 2px var(--guide-pulse-border);
  }
  55% {
    box-shadow: 0 0 0 11px var(--guide-pulse-fade), 0 0 0 3px var(--guide-pulse-border);
  }
  100% {
    box-shadow: 0 0 0 0 var(--guide-pulse-fade), 0 0 0 2px var(--guide-pulse-border);
  }
`

const BUBBLE_MAX_WIDTH = 360
const VIEWPORT_MARGIN = 12
const AUTO_DISMISS_MS = 10_000

function findVisibleTarget(targetId: string): HTMLElement | null {
  const safeId = targetId.replace(/["\\]/g, '')
  if (!safeId) return null
  const nodes = document.querySelectorAll<HTMLElement>(`[data-guide-target="${safeId}"]`)
  for (const el of nodes) {
    const rect = el.getBoundingClientRect()
    if (rect.width > 0 && rect.height > 0) return el
  }
  return null
}

function readTargetRect(el: HTMLElement): TargetRect {
  const rect = el.getBoundingClientRect()
  const computed = window.getComputedStyle(el)
  return {
    top: rect.top,
    left: rect.left,
    width: rect.width,
    height: rect.height,
    borderRadius: computed.borderRadius && computed.borderRadius !== '0px' ? computed.borderRadius : '10px',
  }
}

function matchesRoutePrefix(pathname: string, prefix: string): boolean {
  if (prefix === '*') return true
  if (prefix.endsWith('/')) {
    return pathname.startsWith(prefix) && pathname.length > prefix.length
  }
  return pathname === prefix || pathname.startsWith(`${prefix}/`)
}

export function GuideSpotlightOverlay() {
  const location = useLocation()
  const navigate = useNavigate()
  const [active, setActive] = useState<ActiveGuideState | null>(null)
  const [rect, setRect] = useState<TargetRect | null>(null)
  const [fallbackBanner, setFallbackBanner] = useState(false)
  const [relayWatchTick, setRelayWatchTick] = useState(0)
  const hoveredRef = useRef(false)
  const targetElRef = useRef<HTMLElement | null>(null)
  const seqRef = useRef(0)

  const dismissCurrentOnly = useCallback(() => {
    setActive(null)
    setRect(null)
    setFallbackBanner(false)
    targetElRef.current = null
  }, [])

  const stopGuideCompletely = useCallback(() => {
    clearGuideRelay()
    dismissCurrentOnly()
  }, [dismissCurrentOnly])

  const activateStep = useCallback((
    target: string,
    title: string,
    tip: string,
    pathname: string,
    stepMeta?: { stepIndex: number; totalSteps: number; hasNextStep: boolean; nextIsSamePage?: boolean },
  ) => {
    seqRef.current += 1
    targetElRef.current = null
    setRect(null)
    setFallbackBanner(target === 'banner')
    setActive({
      target,
      title,
      tip,
      pathname,
      id: seqRef.current,
      stepIndex: stepMeta?.stepIndex,
      totalSteps: stepMeta?.totalSteps,
      hasNextStep: stepMeta?.hasNextStep,
      nextIsSamePage: stepMeta?.nextIsSamePage,
    })
  }, [])

  const advanceSamePageOrDismiss = useCallback(() => {
    const relay = getValidRelay()
    if (relay && relay.queue.length > 0 && relay.queue[0].samePage) {
      const next = relay.queue.shift()!
      relay.currentStepIndex += 1
      relay.expiresAt = Date.now() + RELAY_TTL_MS
      const hasMore = relay.queue.length > 0
      const nextIsSamePage = hasMore && Boolean(relay.queue[0].samePage)
      if (!hasMore) clearGuideRelay()
      activateStep(next.target, next.title, next.tip, location.pathname, {
        stepIndex: relay.currentStepIndex,
        totalSteps: relay.totalSteps,
        hasNextStep: hasMore,
        nextIsSamePage,
      })
      setRelayWatchTick((v) => v + 1)
      return
    }
    dismissCurrentOnly()
  }, [activateStep, dismissCurrentOnly, location.pathname])

  // 1. Pick up ?guide=...&guideTitle=...&guideTip=... from URL and immediately strip them so refreshes stay clean.
  useEffect(() => {
    const params = new URLSearchParams(location.search)
    const guideTarget = params.get('guide')?.trim()
    if (!guideTarget) return
    const title = params.get('guideTitle')?.trim() || '功能定位指引'
    const tip = params.get('guideTip')?.trim() || '入口就在高亮标记的位置。'

    params.delete('guide')
    params.delete('guideTitle')
    params.delete('guideTip')
    const nextSearch = params.toString()
    navigate(
      { pathname: location.pathname, search: nextSearch ? `?${nextSearch}` : '', hash: location.hash },
      { replace: true },
    )

    const relay = getValidRelay()
    const stepMeta = relay
      ? {
          stepIndex: relay.currentStepIndex,
          totalSteps: relay.totalSteps,
          hasNextStep: relay.queue.length > 0,
          nextIsSamePage: relay.queue.length > 0 && Boolean(relay.queue[0].samePage),
        }
      : undefined
    activateStep(guideTarget, title, tip, location.pathname, stepMeta)
    setRelayWatchTick((v) => v + 1)
  }, [activateStep, location.hash, location.pathname, location.search, navigate])

  // 2. On route change: advance multi-step relay when landing on the expected next route; otherwise dismiss current step.
  useEffect(() => {
    if (location.pathname === '/guide') {
      clearGuideRelay()
      if (active) dismissCurrentOnly()
      return
    }

    const relay = getValidRelay()
    if (relay && relay.queue.length > 0) {
      const next = relay.queue[0]
      if (next.routePrefix !== '*' && matchesRoutePrefix(location.pathname, next.routePrefix)) {
        relay.queue.shift()
        relay.currentStepIndex += 1
        relay.expiresAt = Date.now() + RELAY_TTL_MS
        const hasMore = relay.queue.length > 0
        const nextIsSamePage = hasMore && Boolean(relay.queue[0].samePage)
        if (!hasMore) clearGuideRelay()
        activateStep(next.target, next.title, next.tip, location.pathname, {
          stepIndex: relay.currentStepIndex,
          totalSteps: relay.totalSteps,
          hasNextStep: hasMore,
          nextIsSamePage,
        })
        setRelayWatchTick((v) => v + 1)
        return
      }
    }

    if (active && location.pathname !== active.pathname) {
      dismissCurrentOnly()
    }
  }, [activateStep, active, dismissCurrentOnly, location.pathname])

  // 3. DOM watcher for wildcard '*' relay steps (e.g. FloatingCinemaPlayer opening on the current page).
  useEffect(() => {
    const relay = getValidRelay()
    if (!relay || relay.queue.length === 0 || relay.queue[0].routePrefix !== '*') return
    const targetId = relay.queue[0].target

    const timer = window.setInterval(() => {
      const currentRelay = getValidRelay()
      if (!currentRelay || currentRelay.queue.length === 0 || currentRelay.queue[0].routePrefix !== '*') {
        window.clearInterval(timer)
        return
      }
      if (findVisibleTarget(targetId)) {
        window.clearInterval(timer)
        const next = currentRelay.queue.shift()!
        currentRelay.currentStepIndex += 1
        currentRelay.expiresAt = Date.now() + RELAY_TTL_MS
        const hasMore = currentRelay.queue.length > 0
        if (!hasMore) clearGuideRelay()
        activateStep(next.target, next.title, next.tip, location.pathname, {
          stepIndex: currentRelay.currentStepIndex,
          totalSteps: currentRelay.totalSteps,
          hasNextStep: hasMore,
        })
      }
    }, 320)

    return () => window.clearInterval(timer)
  }, [activateStep, location.pathname, relayWatchTick])

  // Locate target element (with brief polling for lazy-loaded pages / async data) and keep rect synced.
  useEffect(() => {
    if (!active || active.target === 'banner') return
    let cancelled = false
    let scrolled = false
    let rafId = 0
    let attempts = 0

    const syncRect = () => {
      if (cancelled) return
      const el = targetElRef.current
      if (!el || !el.isConnected) {
        const refound = findVisibleTarget(active.target)
        if (!refound) return
        targetElRef.current = refound
      }
      const current = targetElRef.current
      if (current) setRect(readTargetRect(current))
    }

    const scheduleSync = () => {
      if (rafId) window.cancelAnimationFrame(rafId)
      rafId = window.requestAnimationFrame(syncRect)
    }

    const tryAttach = (): boolean => {
      const el = findVisibleTarget(active.target)
      if (!el) return false
      targetElRef.current = el
      if (!scrolled) {
        scrolled = true
        el.scrollIntoView({ behavior: 'smooth', block: 'center', inline: 'nearest' })
      }
      setRect(readTargetRect(el))
      return true
    }

    let pollTimer: number | undefined
    if (!tryAttach()) {
      pollTimer = window.setInterval(() => {
        attempts += 1
        if (tryAttach()) {
          if (pollTimer !== undefined) {
            window.clearInterval(pollTimer)
            pollTimer = undefined
          }
          window.setTimeout(scheduleSync, 280)
          window.setTimeout(scheduleSync, 600)
        } else if (attempts >= 30) {
          if (pollTimer !== undefined) {
            window.clearInterval(pollTimer)
            pollTimer = undefined
          }
          if (!cancelled) setFallbackBanner(true)
        }
      }, 90)
    } else {
      window.setTimeout(scheduleSync, 280)
      window.setTimeout(scheduleSync, 600)
    }

    window.addEventListener('scroll', scheduleSync, true)
    window.addEventListener('resize', scheduleSync)

    return () => {
      cancelled = true
      if (pollTimer !== undefined) window.clearInterval(pollTimer)
      if (rafId) window.cancelAnimationFrame(rafId)
      window.removeEventListener('scroll', scheduleSync, true)
      window.removeEventListener('resize', scheduleSync)
    }
  }, [active])

  // Esc key, target click pass-through dismiss, and gentle auto-dismiss timer.
  useEffect(() => {
    if (!active) return
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') stopGuideCompletely()
    }
    const onPointerDown = (event: PointerEvent) => {
      const target = event.target
      if (!(target instanceof Node)) return
      const bubble = document.getElementById('lmm-guide-spotlight-bubble')
      if (bubble && bubble.contains(target)) return
      const el = targetElRef.current
      if (el && el.contains(target)) {
        // Let the user's click land on the highlighted button first, then dismiss current bubble (keep relay armed!).
        window.setTimeout(dismissCurrentOnly, 140)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    document.addEventListener('pointerdown', onPointerDown, true)

    let remaining = active.hasNextStep ? 15_000 : AUTO_DISMISS_MS
    const tick = window.setInterval(() => {
      if (hoveredRef.current) return
      remaining -= 500
      if (remaining <= 0) dismissCurrentOnly()
    }, 500)

    return () => {
      window.removeEventListener('keydown', onKeyDown)
      document.removeEventListener('pointerdown', onPointerDown, true)
      window.clearInterval(tick)
    }
  }, [active, dismissCurrentOnly, stopGuideCompletely])

  if (!active) return null

  const stepLabel = active.stepIndex && active.totalSteps
    ? `第 ${active.stepIndex}/${active.totalSteps} 步`
    : undefined
  const showBanner = fallbackBanner || active.target === 'banner'

  if (showBanner) {
    return (
      <Portal>
        <Paper
          id="lmm-guide-spotlight-bubble"
          elevation={8}
          onMouseEnter={() => { hoveredRef.current = true }}
          onMouseLeave={() => { hoveredRef.current = false }}
          sx={(theme) => ({
            position: 'fixed',
            top: 72,
            left: '50%',
            transform: 'translateX(-50%)',
            zIndex: 1901,
            maxWidth: 'min(580px, calc(100vw - 24px))',
            width: 'max-content',
            px: 2,
            py: 1.35,
            borderRadius: 2.5,
            border: '1.5px solid',
            borderColor: theme.palette.primary.main,
            bgcolor: theme.palette.mode === 'dark'
              ? alpha(theme.palette.background.paper, 0.96)
              : '#ffffff',
            boxShadow: `0 12px 32px ${alpha(theme.palette.primary.main, 0.22)}`,
          })}
        >
          <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center' }}>
            <Box
              sx={(theme) => ({
                width: 30,
                height: 30,
                borderRadius: '50%',
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'center',
                flexShrink: 0,
                bgcolor: alpha(theme.palette.primary.main, 0.14),
                color: 'primary.main',
              })}
            >
              <MyLocationRoundedIcon sx={{ fontSize: 17 }}/>
            </Box>
            <Box sx={{ minWidth: 0, flex: 1 }}>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                {stepLabel && (
                  <Chip
                    size="small"
                    color="primary"
                    label={stepLabel}
                    sx={{ height: 19, fontSize: '0.68rem', fontWeight: 800 }}
                  />
                )}
                <Typography variant="subtitle2" sx={{ fontWeight: 800, lineHeight: 1.3 }}>
                  {active.title}
                </Typography>
              </Stack>
              <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.25, lineHeight: 1.5 }}>
                {active.tip}
              </Typography>
            </Box>
            <Stack direction="row" spacing={0.5} sx={{ flexShrink: 0, alignItems: 'center' }}>
              {active.hasNextStep && (
                <Button size="small" variant="text" color="inherit" onClick={stopGuideCompletely} sx={{ borderRadius: 99, px: 1, fontSize: '0.74rem', color: 'text.secondary' }}>
                  结束引导
                </Button>
              )}
              <Button size="small" variant="contained" onClick={advanceSamePageOrDismiss} sx={{ borderRadius: 99, px: 1.5 }}>
                {active.nextIsSamePage ? '下一步' : active.hasNextStep ? '去选择' : '知道了'}
              </Button>
            </Stack>
          </Stack>
        </Paper>
      </Portal>
    )
  }

  if (!rect) return null

  const vw = typeof window !== 'undefined' ? window.innerWidth : 1280
  const vh = typeof window !== 'undefined' ? window.innerHeight : 800
  const bubbleWidth = Math.min(BUBBLE_MAX_WIDTH, vw - VIEWPORT_MARGIN * 2)
  const targetCenterX = rect.left + rect.width / 2
  const bubbleLeft = Math.max(
    VIEWPORT_MARGIN,
    Math.min(vw - bubbleWidth - VIEWPORT_MARGIN, targetCenterX - bubbleWidth / 2),
  )
  const arrowLeft = Math.max(18, Math.min(bubbleWidth - 18, targetCenterX - bubbleLeft))
  const spaceBelow = vh - (rect.top + rect.height)
  const placeAbove = spaceBelow < 165 && rect.top > 165
  const bubbleTop = placeAbove
    ? Math.max(VIEWPORT_MARGIN, rect.top - 14)
    : Math.min(vh - VIEWPORT_MARGIN, rect.top + rect.height + 14)

  const pad = 5

  return (
    <Portal>
      {/* Non-blocking pulse highlight ring */}
      <Box
        aria-hidden
        sx={(theme) => ({
          position: 'fixed',
          top: rect.top - pad,
          left: rect.left - pad,
          width: rect.width + pad * 2,
          height: rect.height + pad * 2,
          borderRadius: rect.borderRadius,
          pointerEvents: 'none',
          zIndex: 1900,
          '--guide-pulse-border': theme.palette.primary.main,
          '--guide-pulse-strong': alpha(theme.palette.primary.main, 0.55),
          '--guide-pulse-fade': alpha(theme.palette.primary.main, 0),
          animation: `${pulseGlow} 1.55s ease-out infinite`,
        })}
      />

      {/* Pointer coachmark bubble */}
      <Paper
        id="lmm-guide-spotlight-bubble"
        elevation={10}
        onMouseEnter={() => { hoveredRef.current = true }}
        onMouseLeave={() => { hoveredRef.current = false }}
        sx={(theme) => ({
          position: 'fixed',
          top: bubbleTop,
          left: bubbleLeft,
          width: bubbleWidth,
          transform: placeAbove ? 'translateY(-100%)' : 'none',
          zIndex: 1901,
          p: 1.5,
          borderRadius: 2.25,
          border: '1.5px solid',
          borderColor: theme.palette.primary.main,
          bgcolor: theme.palette.mode === 'dark'
            ? alpha(theme.palette.background.paper, 0.97)
            : '#ffffff',
          boxShadow: `0 12px 32px ${alpha(theme.palette.primary.main, 0.24)}`,
          '&::before': {
            content: '""',
            position: 'absolute',
            left: arrowLeft - 6,
            [placeAbove ? 'bottom' : 'top']: -7,
            width: 12,
            height: 12,
            transform: 'rotate(45deg)',
            bgcolor: theme.palette.mode === 'dark'
              ? alpha(theme.palette.background.paper, 0.97)
              : '#ffffff',
            borderLeft: placeAbove ? 'none' : `1.5px solid ${theme.palette.primary.main}`,
            borderTop: placeAbove ? 'none' : `1.5px solid ${theme.palette.primary.main}`,
            borderRight: placeAbove ? `1.5px solid ${theme.palette.primary.main}` : 'none',
            borderBottom: placeAbove ? `1.5px solid ${theme.palette.primary.main}` : 'none',
          },
        })}
      >
        <Stack spacing={0.85}>
          <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
            <Stack direction="row" spacing={0.65} sx={{ alignItems: 'center', minWidth: 0 }}>
              <MyLocationRoundedIcon color="primary" sx={{ fontSize: 16, flexShrink: 0 }}/>
              {stepLabel && (
                <Chip
                  size="small"
                  color="primary"
                  label={stepLabel}
                  sx={{ height: 18, fontSize: '0.66rem', fontWeight: 800, flexShrink: 0 }}
                />
              )}
              <Typography variant="subtitle2" sx={{ fontWeight: 800, lineHeight: 1.3 }} noWrap>
                {active.title}
              </Typography>
            </Stack>
            <IconButton size="small" aria-label="关闭功能指引" onClick={stopGuideCompletely} sx={{ p: 0.25 }}>
              <CloseRoundedIcon sx={{ fontSize: 16 }}/>
            </IconButton>
          </Stack>
          <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.55, display: 'block' }}>
            {active.tip}
          </Typography>
          <Stack direction="row" spacing={0.75} sx={{ justifyContent: 'flex-end' }}>
            {active.hasNextStep && (
              <Button size="small" variant="text" color="inherit" onClick={stopGuideCompletely} sx={{ borderRadius: 99, px: 1, minHeight: 26, fontSize: '0.72rem', color: 'text.secondary' }}>
                结束引导
              </Button>
            )}
            <Button size="small" variant="contained" onClick={advanceSamePageOrDismiss} sx={{ borderRadius: 99, px: 1.5, py: 0.2, minHeight: 26, fontSize: '0.74rem' }}>
              {active.nextIsSamePage ? '下一步' : active.hasNextStep ? '继续' : '知道了'}
            </Button>
          </Stack>
        </Stack>
      </Paper>
    </Portal>
  )
}
