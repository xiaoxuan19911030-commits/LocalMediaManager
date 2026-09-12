import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

test('fnOS Compose contains protocol-compatible scraper services on the restricted network', () => {
  const compose = readFileSync(resolve(root, 'fnos/app/docker/docker-compose.yaml'), 'utf8')
  const template = readFileSync(resolve(root, 'fnos/app/docker/docker-compose.media-template.yaml'), 'utf8')
  const native = readFileSync(resolve(root, 'fnos/cmd/media-auth.compose.yaml'), 'utf8')
  for (const text of [compose, template, native]) {
    assert.match(text, /metatube:[^\r\n]*\r?\n\s+image:\s+ghcr\.io\/metatube-community\/metatube-server:latest/)
    assert.match(text, /scraper-proxy:[^\r\n]*\r?\n\s+image:\s+ubuntu\/squid:latest/)
    assert.match(text, /target: \/config|\/config\/metatube\.db/)
    assert.match(text, /scraper-proxy-net/)
  }
  const normalize = (text: string) => text.replace(/\r/g, '').replace(/\n\s*# LMM_MEDIA_VOLUME\n/, '\n').trim()
  assert.equal(normalize(compose), normalize(template))
  assert.equal(normalize(template), normalize(native))
  assert.match(readFileSync(resolve(root, 'fnos/app/docker/scraper-proxy/squid.conf'), 'utf8'), /http_port 17890/)
})
