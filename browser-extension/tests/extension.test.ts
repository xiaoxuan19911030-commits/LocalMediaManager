import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'
import test from 'node:test'
import { fileURLToPath } from 'node:url'
import { extractCodeFromHref, extractCodeFromText, isStrictUncensoredCode, normalizeCode } from '../src/shared/codeExtractor.ts'
import { detectCookieSiteFromUrl, formatCookieHeader, isJavBusDomain, mergeJavBusMirrors } from '../src/shared/siteConfig.ts'
import { decodePairCode, isApiOnlyServerUrl, normalizeConfig, normalizeServerUrl } from '../src/shared/storage.ts'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const extRoot = path.resolve(__dirname, '..')

test('codeExtractor normalizes standard, FC2, Heyzo, and preserves uncensored dash/underscore isolation', () => {
  assert.equal(normalizeCode('ssis-123'), 'SSIS-123')
  assert.equal(normalizeCode('3dsvr-0123'), '3DSVR-0123')
  assert.equal(normalizeCode('T28-621'), 'T28-621')
  assert.equal(normalizeCode('XXX-AV-22014'), 'XXX-AV-22014')
  assert.equal(normalizeCode('SANDBOX-DEL-001'), 'SANDBOX-DEL-001')
  assert.equal(normalizeCode('  ABP 042  '), 'ABP-042')
  assert.equal(normalizeCode('fc2-ppv-3456789'), 'FC2-PPV-3456789')
  assert.equal(normalizeCode('FC2 1234567'), 'FC2-PPV-1234567')
  assert.equal(normalizeCode('heyzo 1234'), 'HEYZO-1234')
  assert.equal(normalizeCode('052721-001'), '052721-001')
  assert.equal(normalizeCode('052721_001'), '052721_001')
  assert.notEqual(normalizeCode('052721-001'), normalizeCode('052721_001'))
  assert.equal(isStrictUncensoredCode('052721-001'), true)
  assert.equal(isStrictUncensoredCode('052721_001'), true)
  assert.equal(isStrictUncensoredCode('SSIS-123'), false)

  assert.equal(extractCodeFromHref('https://www.javbus.com/SSIS-888'), 'SSIS-888')
  assert.equal(extractCodeFromHref('/en/IPX-901'), 'IPX-901')
  assert.equal(extractCodeFromHref('/genre/abc'), '')
  assert.equal(extractCodeFromHref('/star/2pm'), '')
  assert.equal(extractCodeFromHref('/page/2'), '')
  assert.equal(extractCodeFromText('精彩作品 MIDV-666 中文字幕'), 'MIDV-666')
})

test('siteConfig matches built-in & custom JavBus mirrors and detects all 5 Cookie sites', () => {
  assert.equal(isJavBusDomain('www.javbus.com'), true)
  assert.equal(isJavBusDomain('www.buscdn.cfd'), true)
  assert.equal(isJavBusDomain('my-custom-mirror.example.org', ['https://my-custom-mirror.example.org/']), true)
  assert.equal(isJavBusDomain('example.com'), false)

  const merged = mergeJavBusMirrors(['www.javbus.com'], 'https://www.javsee.cfd/', ['https://mirror1.test/', 'www.javbus.com'])
  assert.deepEqual(merged, ['www.javbus.com', 'www.javsee.cfd', 'mirror1.test'])

  assert.equal(detectCookieSiteFromUrl('https://www.javbus.com/SSIS-123')?.siteKey, 'javbus')
  assert.equal(detectCookieSiteFromUrl('https://my-mirror.local/SSIS-123', ['my-mirror.local'])?.siteKey, 'javbus')
  assert.equal(detectCookieSiteFromUrl('https://javdb521.com/v/abc')?.siteKey, 'javdb')
  assert.equal(detectCookieSiteFromUrl('https://www.javlibrary.com/cn/')?.siteKey, 'javlibrary')
  assert.equal(detectCookieSiteFromUrl('https://www.dmm.co.jp/digital/videoa/')?.siteKey, 'dmm')
  assert.equal(detectCookieSiteFromUrl('https://adult.contents.fc2.com/article/1234567/')?.siteKey, 'fc2')
  assert.equal(detectCookieSiteFromUrl('https://github.com/'), null)

  assert.equal(
    formatCookieHeader([
      { name: 'PHPSESSID', value: 'old' },
      { name: 'existmag', value: 'mag' },
      { name: 'PHPSESSID', value: 'new' },
    ]),
    'PHPSESSID=new; existmag=mag',
  )
})

test('storage decodes lmm-pair:// URL-safe base64 pairing code and normalizes defaults', () => {
  const payload = {
    serverUrl: 'http://192.0.2.10:8089/',
    token: 'lmm_ext_testtoken12345',
    javBusBaseUrl: 'https://www.javbus.com',
    javBusMirrorUrls: ['https://www.seejav.cfd'],
  }
  const b64 = Buffer.from(JSON.stringify(payload), 'utf8').toString('base64url')
  const decoded = decodePairCode(`lmm-pair://${b64}`)
  assert.ok(decoded)
  assert.equal(decoded.serverUrl, payload.serverUrl)
  assert.equal(decoded.token, payload.token)
  assert.deepEqual(decoded.javBusMirrorUrls, ['https://www.seejav.cfd'])

  assert.equal(decodePairCode('not-a-pair-code'), null)
  assert.equal(normalizeServerUrl('http://127.0.0.1:47831///'), 'http://127.0.0.1:47831')
  assert.equal(normalizeServerUrl('http://192.0.2.10:5666/app/localmediamanager/'), 'http://192.0.2.10:5666/app/localmediamanager')
  assert.equal(normalizeServerUrl('ftp://invalid'), '')

  assert.equal(isApiOnlyServerUrl('http://127.0.0.1:47831'), true)
  assert.equal(isApiOnlyServerUrl('https://192.0.2.10:47843'), true)
  assert.equal(isApiOnlyServerUrl('http://192.0.2.10:5666/app/localmediamanager'), false)
  assert.equal(isApiOnlyServerUrl('http://192.0.2.10:47832'), false)
  assert.equal(isApiOnlyServerUrl('http://192.0.2.10:8089'), false)

  const cfg = normalizeConfig({ serverUrl: 'http://127.0.0.1:47831/' })
  assert.equal(cfg.cardVisualMode, 'scrim')
  assert.equal(normalizeConfig({ cardVisualMode: 'brightness' as unknown as 'scrim' }).cardVisualMode, 'scrim')
  assert.equal(normalizeConfig({ cardVisualMode: 'badge-only' as unknown as 'scrim' }).cardVisualMode, 'scrim')
  assert.equal(cfg.hideOwned, false)
  assert.equal(cfg.hideDeleted, false)
  assert.equal(cfg.showEditionBadges, false)
  assert.equal(cfg.showFloatingBar, false)
})

test('extension UI and source strictly avoid forbidden wording ("避雷" / "封面党")', () => {
  const files: string[] = []
  const walk = (dir: string) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name)
      if (entry.isDirectory()) walk(full)
      else if (/\.(ts|js|html|css|json|md)$/.test(entry.name)) files.push(full)
    }
  }
  walk(path.join(extRoot, 'src'))
  files.push(path.join(extRoot, 'manifest.json'), path.join(extRoot, 'README.md'))

  for (const file of files) {
    const content = fs.readFileSync(file, 'utf8')
    assert.equal(content.includes('避雷'), false, `Forbidden word "避雷" found in ${file}`)
    assert.equal(content.includes('封面党'), false, `Forbidden word "封面党" found in ${file}`)
  }
})
