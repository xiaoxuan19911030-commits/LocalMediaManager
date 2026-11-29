export type ExternalWebPlayerKind = 'native' | 'vlc' | 'nplayer' | 'infuse' | 'potplayer'

export function buildExternalPlayerHref(player: ExternalWebPlayerKind, streamUrl: string): string {
  const url = streamUrl.trim()
  switch (player) {
    case 'native':
      return url
    case 'vlc':
      return `vlc://${url}`
    case 'nplayer':
      return `nplayer-${url}`
    case 'infuse':
      return `infuse://x-callback-url/play?url=${encodeURIComponent(url)}`
    case 'potplayer':
      return `potplayer://${url}`
  }
}

export function launchExternalWebPlayer(player: ExternalWebPlayerKind, streamUrl: string): void {
  const href = buildExternalPlayerHref(player, streamUrl)
  if (player === 'native') {
    window.open(href, '_blank', 'noopener,noreferrer')
    return
  }
  const link = document.createElement('a')
  link.href = href
  link.style.display = 'none'
  document.body.appendChild(link)
  link.click()
  window.setTimeout(() => link.remove(), 0)
}
