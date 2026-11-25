import assert from 'node:assert/strict'
import test from 'node:test'
import {
  renameTemplateDisplay,
  renameTemplateValue,
  toggleRenameToken,
} from '../src/utils/renameTemplate.ts'

test('toggleRenameToken adds unselected token with active separator without duplicating', () => {
  assert.equal(toggleRenameToken('{VID}+{ActorNames}', '{Title}', '+'), '{VID}+{ActorNames}+{Title}')
  assert.equal(toggleRenameToken('{VID}+', '{Title}', '+'), '{VID}+{Title}')
  assert.equal(toggleRenameToken('{VID} - {ActorNames}', '{Title}', ' - '), '{VID} - {ActorNames} - {Title}')
  assert.equal(toggleRenameToken('{VID} - ', '{Title}', ' - '), '{VID} - {Title}')
  assert.equal(toggleRenameToken('{VID} {ActorNames}', '{Title}', ' '), '{VID} {ActorNames} {Title}')
  assert.equal(toggleRenameToken('', '{VID}', '+'), '{VID}')
})

test('renameTemplateDisplay and renameTemplateValue insert implicit adjacent separators in Chinese', () => {
  assert.equal(renameTemplateDisplay('{VID}+{Label}{ActorNames}', '+'), '识别码+标签+演员')
  assert.equal(renameTemplateDisplay('{Code}{Actors}', ' - '), '识别码 - 演员')
  assert.equal(renameTemplateValue('识别码+标签+演员'), '{VID}+{Label}+{ActorNames}')
})

import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

test('MovieWallBatchControls opens RenamePreviewDialog in-place instead of navigating to organizer', () => {
  const source = readFileSync(resolve('src/components/workspace/MovieWallBatchControls.tsx'), 'utf8')
  assert.doesNotMatch(source, /navigate\(\s*['"]\/organizer['"]/)
  assert.match(source, /RenamePreviewDialog/)
  assert.match(source, /organizerDryRun/)
})

test('RenamePreviewDialog groups uncoded first, keeps rules collapsible in Chinese, and supports inline editing', () => {
  const source = readFileSync(resolve('src/components/RenamePreviewDialog.tsx'), 'utf8')
  assert.match(source, /renameTemplateDisplay/)
  assert.match(source, /无番号影片 · 需重点核对/)
  assert.match(source, /有番号影片 · 标准规则/)
  assert.match(source, /全部恢复/)
  assert.match(source, /调整规则/)
})

test('toggleRenameToken removes selected token and cleans separators for + separator', () => {
  assert.equal(toggleRenameToken('{VID}+{Rating}+{Label}+{ActorNames}', '{Label}', '+'), '{VID}+{Rating}+{ActorNames}')
  assert.equal(toggleRenameToken('{VID}+{Label}', '{Label}', '+'), '{VID}')
  assert.equal(toggleRenameToken('{VID}+{Label}', '{VID}', '+'), '{Label}')
  assert.equal(toggleRenameToken('{VID}', '{VID}', '+'), '')
})

test('toggleRenameToken cleans separators for hyphen and space templates', () => {
  assert.equal(toggleRenameToken('{VID} - {Rating} - {ActorNames}', '{Rating}', ' - '), '{VID} - {ActorNames}')
  assert.equal(toggleRenameToken('{VID} {Rating} {ActorNames}', '{Rating}', ' '), '{VID} {ActorNames}')
  assert.equal(toggleRenameToken('{VID}{Rating}{ActorNames}', '{Rating}', '+'), '{VID}{ActorNames}')
})
