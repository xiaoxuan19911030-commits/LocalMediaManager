import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { buildCandidateCodeSuggestions } from '../src/components/workspace/candidateSuggestions.ts'

test('candidate suggestions restore missing-A and missing-leading-letter codes', () => {
  assert.equal(buildCandidateCodeSuggestions({ currentCode: 'VEM-172', queryCode: 'VEM-172' })[0]?.code, 'VEMA-172')
  assert.equal(buildCandidateCodeSuggestions({ currentCode: 'STRS-210', queryCode: 'STRS-210' })[0]?.code, 'STARS-210')
  assert.equal(buildCandidateCodeSuggestions({ currentCode: 'CWD-278', queryCode: 'CWD-278' })[0]?.code, 'CAWD-278')
  assert.equal(buildCandidateCodeSuggestions({ currentCode: 'WNZ-959', queryCode: 'WNZ-959' })[0]?.code, 'WANZ-959')
  assert.equal(buildCandidateCodeSuggestions({ currentCode: 'OCS-020', queryCode: 'OCS-020' })[0]?.code, 'FOCS-020')
})

test('candidate suggestions extract other tokens from original filename and deduplicate server suggestions', () => {
  const list = buildCandidateCodeSuggestions({
    currentCode: 'AVAV-77',
    queryCode: 'AVAV-77',
    originalFileName: 'X:\\downloads\\[AVAV-77] CWD-278_HD.mp4',
    serverSuggestions: [
      { code: 'CAWD-278', kind: '文件名+补 A', reason: '防和谐还原' },
      { code: 'CWD-278', kind: '文件名', reason: '从原始文件名提取' },
    ],
  })

  const codes = list.map((item) => item.code)
  assert.ok(codes.includes('CAWD-278'))
  assert.ok(codes.includes('CWD-278'))
  assert.equal(new Set(codes).size, codes.length)
})

test('MetadataCandidateDialog exposes original filename, smart suggestions, Amane direct sync, and cover preview proxy', () => {
  const source = readFileSync('src/components/workspace/MetadataCandidateDialog.tsx', 'utf8')
  assert.match(source, /originalFileName/)
  assert.match(source, /智能猜号/)
  assert.match(source, /Amane/)
  assert.match(source, /将修正/)
  assert.match(source, /fetchCandidateCoverBlob/)
})
