import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import test from 'node:test'
import {
  CODED_RENAME_TOKENS,
  UNCODED_RENAME_TOKENS,
  extractOrderedRenameTokens,
  moveRenameToken,
  renameTemplateDisplay,
  renameTemplateValue,
  reorderRenameTokens,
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
  assert.equal(renameTemplateDisplay('{VID}+{Label}{ActorNames}', '+'), '识别码+自定义标签+演员')
  assert.equal(renameTemplateDisplay('{Code}{Actors}', ' - '), '识别码 - 演员')
  assert.equal(renameTemplateValue('识别码+自定义标签+演员'), '{VID}+{Label}+{ActorNames}')
  assert.equal(renameTemplateValue('识别码+标签+演员'), '{VID}+{Label}+{ActorNames}')
})

test('coded and uncoded token lists are streamlined and ordering helpers move/reorder tokens', () => {
  assert.deepEqual(
    CODED_RENAME_TOKENS.map((item) => item.token),
    ['{VID}', '{Label}', '{Rating}', '{ActorNames}', '{Title}', '{Year}', '{Director}', '{Series}', '{Category}', '{Publisher}', '{ReleaseDate}'],
  )
  assert.equal(CODED_RENAME_TOKENS.some((item) => ['{Folder}', '{VideoType}', '{Runtime}', '{Country}'].includes(item.token)), false)
  assert.deepEqual(
    UNCODED_RENAME_TOKENS.map((item) => item.token),
    ['{Title}', '{Rating}', '{Label}', '{ActorNames}'],
  )

  assert.deepEqual(extractOrderedRenameTokens('{Title}+{Label}+{Rating}'), ['{Title}', '{Label}', '{Rating}'])
  assert.equal(moveRenameToken('{Title}+{Label}+{Rating}', 2, -1, '+'), '{Title}+{Rating}+{Label}')
  assert.equal(moveRenameToken('{Title}+{Label}+{Rating}', 0, -1, '+'), '{Title}+{Label}+{Rating}')
  assert.equal(reorderRenameTokens('{Title}+{Label}+{Rating}+{ActorNames}', 2, 1, '+'), '{Title}+{Rating}+{Label}+{ActorNames}')
})

test('MovieWallBatchControls opens RenamePreviewDialog in-place and OrganizerPage retires BatchOrganizerView', () => {
  const controlsSource = readFileSync(resolve('src/components/workspace/MovieWallBatchControls.tsx'), 'utf8')
  assert.doesNotMatch(controlsSource, /navigate\(\s*['"]\/organizer['"]/)
  assert.match(controlsSource, /RenamePreviewDialog/)
  assert.match(controlsSource, /organizerDryRun/)

  const organizerSource = readFileSync(resolve('src/pages/OrganizerPage.tsx'), 'utf8')
  assert.doesNotMatch(organizerSource, /BatchOrganizerView/)
  assert.doesNotMatch(organizerSource, /lmmOrganizerRequest/)
})

test('SettingsPage streamlines rename section, merges noise switches, and preserves empty uncoded template', () => {
  const settingsSource = readFileSync(resolve('src/pages/SettingsPage.tsx'), 'utf8')
  assert.match(settingsSource, /value\.uncodedTemplate \?\?/)
  assert.match(settingsSource, /自动清理片名杂质/)
  assert.doesNotMatch(settingsSource, /去除标题两边空格/)
  assert.doesNotMatch(settingsSource, /确认重命名后同步干净标题/)
  assert.doesNotMatch(settingsSource, /重命名时自动关联自定义演员/)
  assert.doesNotMatch(settingsSource, /清理站点水印与画质尾巴/)
  assert.doesNotMatch(settingsSource, /去除无意义标点与装饰符号/)
})

test('RenamePreviewDialog groups into shortVideo, shortened, and coded buckets, supports top bucket filters, per-item checkboxes, recovery badges, and inline editing', () => {
  const source = readFileSync(resolve('src/components/RenamePreviewDialog.tsx'), 'utf8')
  assert.match(source, /renameTemplateDisplay/)
  assert.match(source, /短视频编号 · 自动编号/)
  assert.match(source, /标题缩写 · 无番号精简/)
  assert.match(source, /标准番号 · 标准规则/)
  assert.match(source, /短视频 \(/)
  assert.match(source, /标题缩写 \(/)
  assert.match(source, /标准番号 \(/)
  assert.match(source, /仅看异常 \(/)
  assert.match(source, /excludedMediaFileIds/)
  assert.match(source, /恢复原名/)
  assert.match(source, /全部恢复/)
  assert.match(source, /调整规则/)

  const controlsSource = readFileSync(resolve('src/components/workspace/MovieWallBatchControls.tsx'), 'utf8')
  assert.match(controlsSource, /全选当前筛选/)
  assert.match(controlsSource, /filteredMovieIds/)
  assert.match(controlsSource, /folderMovieIds/)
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
