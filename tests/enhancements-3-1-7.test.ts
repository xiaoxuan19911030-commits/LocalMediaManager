import assert from 'node:assert/strict'
import test from 'node:test'
import { buildExternalPlayerHref } from '../src/services/externalPlayerLinks.ts'
import { buildScraperComposeYaml } from '../src/utils/scraperComposeTemplate.ts'

test('buildScraperComposeYaml generates valid compose template with optional proxy', () => {
  const plain = buildScraperComposeYaml({ amanePort: 18086, metaTubePort: 8080, dataDir: './scraper-data' })
  assert.match(plain, /image:\s+ghcr\.io\/sqzw-x\/amane:latest/)
  assert.match(plain, /image:\s+ghcr\.io\/metatube-community\/metatube-server:1\.4\.0/)
  assert.match(plain, /"18086:8000"/)
  assert.match(plain, /"8080:8080"/)
  assert.match(plain, /\.\/scraper-data\/amane-data:\/data/)
  assert.doesNotMatch(plain, /HTTP_PROXY/)

  const withProxy = buildScraperComposeYaml({
    amanePort: 18087,
    metaTubePort: 8081,
    proxyUrl: 'http://192.168.1.50:7890',
    dataDir: '/vol1/docker/scrapers/',
  })
  assert.match(withProxy, /"18087:8000"/)
  assert.match(withProxy, /"8081:8080"/)
  assert.match(withProxy, /HTTP_PROXY:\s+"http:\/\/192\.168\.1\.50:7890"/)
  assert.match(withProxy, /\/vol1\/docker\/scrapers\/metatube-data:\/config/)
  assert.doesNotMatch(withProxy, /\/scraper\/metatube-data:\/config/)
})

test('buildExternalPlayerHref formats URL schemes cleanly', () => {
  const stream = 'https://nas.test/api/videos/12/stream?ticket=abc%20def'
  assert.equal(buildExternalPlayerHref('native', stream), stream)
  assert.equal(buildExternalPlayerHref('vlc', stream), `vlc://${stream}`)
  assert.equal(buildExternalPlayerHref('nplayer', stream), `nplayer-${stream}`)
  assert.equal(buildExternalPlayerHref('potplayer', stream), `potplayer://${stream}`)
  assert.equal(
    buildExternalPlayerHref('infuse', stream),
    `infuse://x-callback-url/play?url=${encodeURIComponent(stream)}`,
  )
})
