import assert from 'node:assert/strict'
import fs from 'node:fs'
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
assert.ok(!bootstrap.includes('response.text()'))
assert.ok(!bootstrap.includes('Authorization:'))
assert.ok(!bootstrap.includes('document.cookie'))
console.log('webview diagnostic static checks: PASS (A-G bootstrap coverage)')

