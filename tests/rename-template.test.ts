import assert from 'node:assert/strict'
import test from 'node:test'
import { toggleRenameToken } from '../src/utils/renameTemplate.ts'

test('toggleRenameToken adds unselected token once without duplicating', () => {
  assert.equal(toggleRenameToken('{VID}+{ActorNames}', '{Title}', '+'), '{VID}+{ActorNames}{Title}')
  assert.equal(toggleRenameToken('', '{VID}', '+'), '{VID}')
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
