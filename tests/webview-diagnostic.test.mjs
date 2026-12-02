import assert from 'node:assert/strict'
import fs from 'node:fs'
import vm from 'node:vm'

const bootstrap=fs.readFileSync('public/webview-bootstrap.js','utf8')
const index=fs.readFileSync('index.html','utf8')
const main=fs.readFileSync('src/main.tsx','utf8')
const service=fs.readFileSync('src/services/webviewDiagnostic.ts','utf8')
for(const stage of ['BOOTSTRAP_START','DOCUMENT_READY','MAIN_SCRIPT_REQUEST','MAIN_SCRIPT_LOADED','MAIN_SCRIPT_ERROR','CSS_LOADED','CSS_ERROR','REACT_BOOT_START','REACT_ROOT_FOUND','REACT_MOUNT_ATTEMPT','REACT_MOUNT_SUCCESS','REACT_MOUNT_FAILED','FIRST_RENDER','STARTUP_API_REQUEST','STARTUP_API_RESPONSE','UNHANDLED_ERROR','UNHANDLED_REJECTION']) assert.ok((bootstrap+main+service).includes(stage),stage)
assert.ok(index.includes('webview-bootstrap.js'))
assert.ok(bootstrap.includes('LMM_WEBVIEW_BOOT_DIAGNOSTIC'))
assert.ok(bootstrap.includes('sessionStorage'))
assert.ok(bootstrap.includes('contentType'))
assert.ok(bootstrap.includes('response.status'))
assert.ok(bootstrap.includes('OPTIONAL_HOST_BRIDGE_TIMEOUT'))
assert.ok(bootstrap.includes('isOptionalHostBridgeTimeout'))
assert.ok(bootstrap.includes('MEDIA_RESOURCE_ERROR'))
assert.ok(!bootstrap.includes('response.text()'))
assert.ok(!bootstrap.includes('Authorization:'))
assert.ok(!bootstrap.includes('document.cookie'))

// Verify desktop Tauri CSP does not hash/nonce inline style tags and break MUI/Emotion,
// and build:web clears stale assets from dist/.
for (const confPath of ['src-tauri/tauri.conf.json', 'src-tauri/tauri.docker-test.conf.json']) {
  const conf = JSON.parse(fs.readFileSync(confPath, 'utf8'))
  const disabled = conf?.app?.security?.dangerousDisableAssetCspModification
  assert.ok(Array.isArray(disabled) && disabled.includes('style-src'), `${confPath} must disable asset CSP modification for style-src`)
  const csp = String(conf?.app?.security?.csp || '')
  assert.match(csp, /media-src[^;]*'self'/, `${confPath} CSP must allow 'self' in media-src`)
  assert.match(csp, /media-src[^;]*blob:/, `${confPath} CSP must allow blob: in media-src`)
  assert.match(csp, /media-src[^;]*http/, `${confPath} CSP must allow http in media-src`)
  if (confPath === 'src-tauri/tauri.conf.json') {
    assert.match(csp, /media-src[^;]*https:/, `${confPath} CSP must allow https: in media-src`)
    const nsis = conf?.bundle?.windows?.nsis
    assert.ok(Array.isArray(nsis?.languages) && nsis.languages.includes('SimpChinese'), 'NSIS must enable SimpChinese UI')
    assert.equal(nsis?.displayLanguageSelector, false, 'NSIS must disable language selector for direct SimpChinese')
  }
}
const pkg = JSON.parse(fs.readFileSync('package.json', 'utf8'))
assert.match(pkg.scripts['build:web'], /--emptyOutDir/, 'build:web must include --emptyOutDir')

// Behavioral checks for webview-bootstrap.js
function runBootstrapScenario() {
  const listeners = new Map()
  const storage = new Map()
  const panelChildren = {
    '#lmm-diag-body': { textContent: '' },
    '#lmm-diag-copy-status': { textContent: '' },
    '#lmm-diag-export': { onclick: null },
    '#lmm-diag-copy': { onclick: null },
    '#lmm-diag-close': { onclick: null },
  }
  const panel = {
    id: '',
    style: { display: 'none', cssText: '' },
    dataset: {},
    innerHTML: '',
    querySelector: (sel) => panelChildren[sel] || null,
  }
  const rootEl = { children: { length: 0 }, textContent: '' }
  const sentinelEl = {
    style: { display: 'block', visibility: 'visible' },
    hidden: false,
    isConnected: true,
    setAttribute: () => {},
  }
  const document = {
    readyState: 'complete',
    body: { contains: () => false, appendChild: () => {} },
    querySelector: (sel) => (sel.includes('lmm-version') ? { content: '3.0.6' } : sel.includes('lmm-revision') ? { content: 'rev' } : null),
    createElement: () => panel,
    getElementById: (id) => (id === 'root' ? rootEl : id === 'lmm-stage0-sentinel' ? sentinelEl : null),
    addEventListener: () => {},
  }
  const windowObj = {
    location: { href: 'https://192.168.10.21:5667/app/localmediamanager/' },
    innerWidth: 1280,
    innerHeight: 800,
    fetch: async () => ({ status: 200, ok: true, headers: { get: () => 'application/json' } }),
    addEventListener: (type, fn) => {
      if (!listeners.has(type)) listeners.set(type, [])
      listeners.get(type).push(fn)
    },
  }
  const context = vm.createContext({
    window: windowObj,
    document,
    navigator: { userAgent: 'node-test' },
    location: windowObj.location,
    innerWidth: 1280,
    innerHeight: 800,
    sessionStorage: {
      getItem: (k) => (storage.has(k) ? storage.get(k) : null),
      setItem: (k, v) => storage.set(k, String(v)),
    },
    performance: { now: () => 10 },
    URL,
    Blob: class {},
    PerformanceObserver: class { observe() {} disconnect() {} },
    MutationObserver: class { observe() {} disconnect() {} },
    setTimeout: () => 1,
    clearTimeout: () => {},
  })
  vm.runInContext(bootstrap, context)
  return { windowObj, listeners, panel, storage }
}

{
  // 1) Video error is non-fatal and redacts ticket query param
  const { windowObj, listeners, panel } = runBootstrapScenario()
  for (const fn of listeners.get('error') || []) {
    fn({ target: { tagName: 'VIDEO', src: 'https://192.168.10.21:5667/app/localmediamanager/api/videos/1/stream?ticket=secret123&foo=bar' } })
  }
  assert.notEqual(panel.style.display, 'block', 'VIDEO error must not open stage1 diagnostic panel')
  const stages = windowObj.__LMM_WEBVIEW_DIAGNOSTIC__.state
  const parsedStages = stages.stages
  assert.ok(parsedStages.some((s) => s.stage === 'MEDIA_RESOURCE_ERROR'), 'VIDEO error must emit MEDIA_RESOURCE_ERROR')
  const errMsg = stages.errors.at(-1)?.message || ''
  assert.ok(!errMsg.includes('secret123'), 'ticket value must be redacted from diagnostic error message')
  assert.ok(errMsg.includes('ticket=[REDACTED]'), 'ticket parameter must be marked redacted')
}

{
  // 2) Pre-render script error DOES open fatal panel
  const { listeners, panel } = runBootstrapScenario()
  for (const fn of listeners.get('error') || []) {
    fn({ target: { tagName: 'SCRIPT', src: '/assets/index.js' } })
  }
  assert.equal(panel.style.display, 'block', 'Pre-render SCRIPT error must open stage1 diagnostic panel')
}

{
  // 3) Post-FIRST_RENDER / hide() runtime error or rejection must NOT reopen stage1 panel
  const { windowObj, listeners, panel } = runBootstrapScenario()
  windowObj.__LMM_WEBVIEW_DIAGNOSTIC__.hide()
  assert.notEqual(panel.style.display, 'block')
  for (const fn of listeners.get('error') || []) {
    fn({ target: { tagName: 'STYLE' }, message: '' })
  }
  for (const fn of listeners.get('unhandledrejection') || []) {
    fn({ reason: new Error('late rejection') })
  }
  assert.notEqual(panel.style.display, 'block', 'Post-settle runtime error/rejection must not open stage1 diagnostic panel')
}

console.log('webview diagnostic checks: PASS (A-G bootstrap coverage, CSP config, non-fatal media, post-settle suppression)')

