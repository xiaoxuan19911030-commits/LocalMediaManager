/**
 * Reusable 540ms shrink-to-button landing cue:
 * Plays micro-bounce on the target icon button, dual theme-accent pulse rings,
 * and a soft floating pill ("平时点这里即可调整") that auto-fades cleanly.
 * Respects prefers-reduced-motion.
 */

export const SHRINK_ANIMATION_MS = 540

const LANDING_STYLE_ID = 'lmm-shrink-landing-cue-style'

export function prefersReducedMotion(): boolean {
  if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return false
  return window.matchMedia('(prefers-reduced-motion: reduce)').matches
}

function ensureLandingCueStyles() {
  if (typeof document === 'undefined' || document.getElementById(LANDING_STYLE_ID)) return
  const style = document.createElement('style')
  style.id = LANDING_STYLE_ID
  style.textContent = `
    @keyframes lmmTargetLandingPop {
      0% { transform: scale(1); }
      35% { transform: scale(1.24); }
      68% { transform: scale(0.94); }
      100% { transform: scale(1); }
    }
    @keyframes lmmTargetPulseRing {
      0% { transform: scale(0.92); opacity: 0.9; }
      100% { transform: scale(2.15); opacity: 0; }
    }
    .lmm-landing-target-pop {
      animation: lmmTargetLandingPop 520ms cubic-bezier(0.22, 1.4, 0.36, 1);
    }
  `
  document.head.appendChild(style)
}

export function computeShrinkDelta(sourceEl: HTMLElement | null, targetEl: HTMLElement | null): { dx: number; dy: number } | null {
  if (!sourceEl || !targetEl) return null
  const sRect = sourceEl.getBoundingClientRect()
  const tRect = targetEl.getBoundingClientRect()
  if (sRect.width <= 0 || sRect.height <= 0 || tRect.width <= 0 || tRect.height <= 0) return null
  return {
    dx: (tRect.left + tRect.width / 2) - (sRect.left + sRect.width / 2),
    dy: (tRect.top + tRect.height / 2) - (sRect.top + sRect.height / 2),
  }
}

export function triggerTargetLandingCue(
  targetEl: HTMLElement | null | undefined,
  accentColor: string,
  tipText = '平时点这里即可调整',
): void {
  if (typeof document === 'undefined' || !targetEl || !targetEl.isConnected) return
  const reduced = prefersReducedMotion()
  const rect = targetEl.getBoundingClientRect()
  if (rect.width <= 0 || rect.height <= 0) return

  ensureLandingCueStyles()

  // Remove any stale cue attached to avoid stacking
  document.querySelectorAll('[data-lmm-landing-cue="1"]').forEach(node => node.remove())

  if (!reduced) {
    // Micro-bounce on target button itself
    targetEl.classList.remove('lmm-landing-target-pop')
    void targetEl.offsetWidth
    targetEl.classList.add('lmm-landing-target-pop')
    window.setTimeout(() => {
      targetEl.classList.remove('lmm-landing-target-pop')
    }, 580)
  }

  const overlay = document.createElement('div')
  overlay.setAttribute('data-lmm-landing-cue', '1')
  overlay.style.cssText = [
    'position:fixed',
    `left:${rect.left.toFixed(1)}px`,
    `top:${rect.top.toFixed(1)}px`,
    `width:${rect.width.toFixed(1)}px`,
    `height:${rect.height.toFixed(1)}px`,
    'pointer-events:none',
    'z-index:2000',
  ].join(';')

  if (!reduced) {
    const makeRing = (delayMs: number) => {
      const ring = document.createElement('span')
      ring.style.cssText = [
        'position:absolute',
        'inset:-2px',
        'border-radius:12px',
        `border:2px solid ${accentColor}`,
        'opacity:0',
        'pointer-events:none',
        `animation:lmmTargetPulseRing 950ms cubic-bezier(0.16, 1, 0.3, 1) ${delayMs}ms forwards`,
      ].join(';')
      return ring
    }
    overlay.appendChild(makeRing(0))
    overlay.appendChild(makeRing(240))
  } else {
    const staticRing = document.createElement('span')
    staticRing.style.cssText = [
      'position:absolute',
      'inset:-2px',
      'border-radius:12px',
      `border:2px solid ${accentColor}`,
      'pointer-events:none',
    ].join(';')
    overlay.appendChild(staticRing)
  }

  if (tipText) {
    const tip = document.createElement('span')
    tip.textContent = tipText
    const placeLeft = rect.left > 190
    tip.style.cssText = [
      'position:absolute',
      placeLeft ? `right:${Math.round(rect.width + 10)}px` : `left:${Math.round(rect.width + 10)}px`,
      'top:50%',
      `transform:translateY(-50%) translateX(${reduced ? '0' : (placeLeft ? '6px' : '-6px')})`,
      'white-space:nowrap',
      'padding:4px 10px',
      'border-radius:999px',
      `background:${accentColor}`,
      'color:#ffffff',
      'font-size:11.5px',
      'font-weight:700',
      'line-height:1.35',
      'box-shadow:0 6px 18px rgba(0,0,0,0.22)',
      `opacity:${reduced ? '1' : '0'}`,
      reduced ? '' : 'transition:opacity 220ms ease, transform 220ms ease',
      'pointer-events:none',
    ].filter(Boolean).join(';')
    overlay.appendChild(tip)

    if (!reduced) {
      window.requestAnimationFrame(() => {
        tip.style.opacity = '1'
        tip.style.transform = 'translateY(-50%) translateX(0)'
      })
    }
    window.setTimeout(() => {
      tip.style.opacity = '0'
      if (!reduced) {
        tip.style.transform = `translateY(-50%) translateX(${placeLeft ? '4px' : '-4px'})`
      }
    }, 1900)
  }

  document.body.appendChild(overlay)
  const cleanup = () => {
    window.removeEventListener('hashchange', cleanup)
    overlay.remove()
  }
  window.addEventListener('hashchange', cleanup, { once: true })
  window.setTimeout(cleanup, 2300)
}
