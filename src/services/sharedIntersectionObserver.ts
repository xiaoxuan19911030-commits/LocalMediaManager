const listeners = new WeakMap<Element, () => void>()
let sharedObserver: IntersectionObserver | null | undefined

function getObserver(): IntersectionObserver | null {
  if (sharedObserver !== undefined) return sharedObserver
  if (typeof IntersectionObserver === 'undefined') {
    sharedObserver = null
    return null
  }
  try {
    sharedObserver = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        if (!entry.isIntersecting) continue
        const callback = listeners.get(entry.target)
        listeners.delete(entry.target)
        sharedObserver?.unobserve(entry.target)
        callback?.()
      }
    }, { rootMargin: '220px' })
  } catch {
    sharedObserver = null
  }
  return sharedObserver
}

export function observeNearViewport(element: Element, onVisible: () => void): () => void {
  const observer = getObserver()
  if (!observer) {
    onVisible()
    return () => undefined
  }
  listeners.set(element, onVisible)
  observer.observe(element)
  return () => {
    if (listeners.get(element) === onVisible) listeners.delete(element)
    observer.unobserve(element)
  }
}
