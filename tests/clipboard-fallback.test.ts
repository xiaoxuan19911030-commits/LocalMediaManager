import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import vm from 'node:vm'
import ts from 'typescript'

function loadCopyFn() {
  const source = readFileSync(new URL('../src/utils/clipboard.ts', import.meta.url), 'utf8')
  const compiled = ts.transpileModule(source.replace(/\bexport\s+/g, ''), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.None },
  }).outputText
  return compiled
}

const compiledClipboard = loadCopyFn()

test('copyTextToClipboard falls back to execCommand when Clipboard API is unavailable on HTTP', async () => {
  const appended: Array<{ value: string; selectCalled: boolean; rangeStart?: number; rangeEnd?: number; parentNode?: unknown }> = []
  let execCommandArg = ''
  let execCopiedValue = ''

  const body = {
    appendChild(node: any) {
      node.parentNode = body
      appended.push(node)
    },
    removeChild(node: any) {
      node.parentNode = null
    },
  }

  const ctx = vm.createContext({
    window: {
      isSecureContext: false,
      getSelection: () => null,
    },
    navigator: {},
    document: {
      body,
      activeElement: null,
      createElement: () => ({
        value: '',
        style: {},
        setAttribute() {},
        focus() {},
        select() {
          this.selectCalled = true
        },
        setSelectionRange(start: number, end: number) {
          this.rangeStart = start
          this.rangeEnd = end
        },
      }),
      execCommand(cmd: string) {
        execCommandArg = cmd
        execCopiedValue = appended.at(-1)?.value ?? ''
        return true
      },
    },
  })

  vm.runInContext(`${compiledClipboard}\nglobalThis.copyTextToClipboard = copyTextToClipboard;`, ctx)
  const ok = await (ctx as any).copyTextToClipboard('amane-token-http-123')

  assert.equal(ok, true)
  assert.equal(execCommandArg, 'copy')
  assert.equal(execCopiedValue, 'amane-token-http-123')
  assert.equal(appended.length, 1)
  assert.equal(appended[0].selectCalled, true)
  assert.equal(appended[0].rangeStart, 0)
  assert.equal(appended[0].rangeEnd, 'amane-token-http-123'.length)
  assert.equal(appended[0].parentNode, null)
})

test('copyTextToClipboard falls back to execCommand if secure Clipboard API rejects', async () => {
  let execCount = 0
  const body = {
    appendChild(node: any) { node.parentNode = body },
    removeChild(node: any) { node.parentNode = null },
  }

  const ctx = vm.createContext({
    window: {
      isSecureContext: true,
      getSelection: () => null,
    },
    navigator: {
      clipboard: {
        writeText: async () => { throw new Error('NotAllowedError') },
      },
    },
    document: {
      body,
      activeElement: null,
      createElement: () => ({
        value: '',
        style: {},
        setAttribute() {},
        focus() {},
        select() {},
        setSelectionRange() {},
      }),
      execCommand: () => { execCount += 1; return true },
    },
  })

  vm.runInContext(`${compiledClipboard}\nglobalThis.copyTextToClipboard = copyTextToClipboard;`, ctx)
  assert.equal(await (ctx as any).copyTextToClipboard('CAWD-890'), true)
  assert.equal(execCount, 1)
  assert.equal(await (ctx as any).copyTextToClipboard(''), false)
})
