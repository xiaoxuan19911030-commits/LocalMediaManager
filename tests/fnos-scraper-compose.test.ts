import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

function serviceBlock(text: string, service: string): string {
  const match = text.match(new RegExp(`^  ${service}:\\r?\\n[\\s\\S]*?(?=^  [A-Za-z0-9_-]+:\\r?$|^networks:\\r?$)`, 'm'))
  assert.ok(match, `missing service block: ${service}`)
  return match[0]
}

test('fnOS Compose contains protocol-compatible scraper services on the restricted network', () => {
  const compose = readFileSync(resolve(root, 'fnos/app/docker/docker-compose.yaml'), 'utf8')
  const template = readFileSync(resolve(root, 'fnos/app/docker/docker-compose.media-template.yaml'), 'utf8')
  const native = readFileSync(resolve(root, 'fnos/cmd/media-auth.compose.yaml'), 'utf8')
  for (const text of [compose, template, native]) {
    const xray = serviceBlock(text, 'xray-egress')
    const metatube = serviceBlock(text, 'metatube')
    const proxy = serviceBlock(text, 'scraper-proxy')
    const server = serviceBlock(text, 'localmediamanager-server')
    assert.match(xray, /image:\s+docker\.io\/teddysun\/xray:26\.9\.9@sha256:0b861082/)
    assert.match(xray, /LMM_XRAY_EGRESS_NODE:\s+Japan-Tokyo/)
    assert.match(xray, /scraper\/egress:\/etc\/lmm-xray-egress:ro/)
    assert.match(xray, /expose:\s*\r?\n\s+- "18080"/)
    assert.doesNotMatch(xray, /\bports:|\bprivileged:|\bnetwork_mode:/)
    assert.doesNotMatch(proxy, /\bports:|\bprivileged:|\bnetwork_mode:/)
    assert.doesNotMatch(metatube, /\bports:|\bprivileged:|\bnetwork_mode:/)
    assert.match(text, /metatube:[^\r\n]*\r?\n\s+image:\s+ghcr\.io\/metatube-community\/metatube-server:latest/)
    assert.match(text, /scraper-proxy:[^\r\n]*\r?\n\s+image:\s+ubuntu\/squid:latest/)
    assert.match(text, /target: \/config|\/config\/metatube\.db/)
    assert.match(text, /scraper-proxy-net/)
    assert.match(text, /networks:\s*\r?\n\s+scraper-proxy-net:\s*\r?\n\s+driver:\s+bridge/)
    assert.doesNotMatch(text, /scraper-proxy-net:\s*\r?\n\s+external:\s+true/)
    assert.match(text, /HTTP_PROXY:\s+http:\/\/scraper-proxy:17890/)
    assert.match(text, /HTTPS_PROXY:\s+http:\/\/scraper-proxy:17890/)
    assert.match(text, /ALL_PROXY:\s+http:\/\/scraper-proxy:17890/)
    assert.match(text, /NO_PROXY:\s+[^\r\n]*metatube[^\r\n]*scraper-proxy[^\r\n]*localmediamanager-server/)
    assert.match(text, /NO_PROXY:\s+[^\r\n]*localmediamanager-gateway-proxy[^\r\n]*localmediamanager-remote-edge/)
    assert.match(text, /LMM_EXTERNAL_IMAGE_PROXY:\s+http:\/\/scraper-proxy:17890/)
    assert.match(text, /LMM_JAVBUS_PROXY_URL:\s+http:\/\/scraper-proxy:17890/)
    assert.match(text, /entrypoint:\s+\["\/bin\/sh", "\/opt\/lmm-scraper-proxy\/entrypoint\.sh"\]/)
    assert.match(text, /scraper-proxy\/upstream\.conf:\/etc\/lmm-scraper-proxy\/upstream\.conf:ro/)
    assert.match(proxy, /networks:\s*\r?\n\s+default:\s*\r?\n\s+aliases:\s*\r?\n\s+- scraper-proxy\s*\r?\n\s+scraper-proxy-net:\s*\r?\n\s+aliases:\s*\r?\n\s+- scraper-proxy/)
    assert.match(text, /xray-egress:[^\r\n]*\r?\n\s+condition:\s+service_healthy/)
    assert.doesNotMatch(server, /\bdepends_on:/)
    assert.doesNotMatch(server, /\b(?:HTTP|HTTPS|ALL)_PROXY:/)
    assert.match(server, /LMM_DATABASE_PATH:\s+\/data\/data\/LocalMediaManager\.db/)
    assert.match(server, /LMM_LIBRARY_ROOTS:\s+\"\"/)
    assert.match(server, /\$\{TRIM_PKGVAR:-\/var\/packages\/localmediamanager\}\/data:\/data/)
    const noProxy = text.match(/^\s+NO_PROXY:\s*(.+)$/m)?.[1] ?? ''
    assert.doesNotMatch(noProxy, /javbus|dmm|mgstage|duga|faleno|sod/i)
  }
  const normalize = (text: string) => text.replace(/\r/g, '').replace(/\n\s*# LMM_MEDIA_VOLUME\n/, '\n').trim()
  assert.equal(normalize(compose), normalize(template))
  assert.equal(normalize(template), normalize(native))
  const squid = readFileSync(resolve(root, 'fnos/app/docker/scraper-proxy/squid.conf'), 'utf8')
  const entrypoint = readFileSync(resolve(root, 'fnos/app/docker/scraper-proxy/entrypoint.sh'), 'utf8')
  const upstream = readFileSync(resolve(root, 'fnos/app/docker/scraper-proxy/upstream.conf'), 'utf8')
  const attributes = readFileSync(resolve(root, '.gitattributes'), 'utf8')
  const egressEntrypoint = readFileSync(resolve(root, 'fnos/app/docker/xray-egress/entrypoint.sh'), 'utf8')
  assert.match(squid, /http_port 17890/)
  assert.match(entrypoint, /upstream-config-missing/)
  assert.match(entrypoint, /expected=cache_peer-parent-default-only/)
  assert.match(entrypoint, /never_direct allow all/)
  assert.match(entrypoint, /configuration-parse-failed/)
  assert.match(entrypoint, /parent=xray-egress:18080 direct=disabled/)
  assert.match(upstream, /^cache_peer xray-egress parent 18080 0 no-query default\s*$/)
  assert.match(attributes, /^fnos\/app\/docker\/scraper-proxy\/upstream\.conf text eol=lf$/m)
  assert.match(egressEntrypoint, /private-node-config-missing/)
  assert.match(egressEntrypoint, /selected-node-protocol-unsupported/)
  assert.match(egressEntrypoint, /name != target/)
  assert.match(egressEntrypoint, /xray -test -config/)
  assert.match(egressEntrypoint, /"port": 18080/)
  const safeLog = egressEntrypoint.split(/\r?\n/).find(line => line.includes('LMM-XRAY-EGRESS-CONFIG')) ?? ''
  assert.match(safeLog, /server=\$SERVER port=\$SERVER_PORT sni=\$SERVER_NAME fingerprint=\$FINGERPRINT/)
  assert.match(safeLog, /uuid_configured=1 public_key_configured=1 short_id_configured=1/)
  assert.doesNotMatch(safeLog, /\$UUID|\$PUBLIC_KEY|\$SHORT_ID/)
  assert.doesNotMatch(egressEntrypoint, /166\.88\.95\.204|www\.bing\.com|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i)

  for (const releaseTool of ['build-fnos-image-tar.ps1', 'fnos-release-preflight.ps1']) {
    const tool = readFileSync(resolve(root, 'tools', releaseTool), 'utf8')
    assert.match(tool, /docker compose[^\r\n]*config --format json/)
    assert.match(tool, /ConvertFrom-Json -AsHashtable/)
  }
})
