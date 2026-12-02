import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'
import test from 'node:test'

const repoRoot = path.resolve(import.meta.dirname, '..')
const read = (rel: string) => fs.readFileSync(path.join(repoRoot, rel), 'utf8')

test('NavIcons provides custom multicolor vector icons without OS emoji glyphs', () => {
  const navIcons = read('src/components/NavIcons.tsx')
  for (const name of [
    'NavHomeIcon',
    'NavMoviesIcon',
    'NavLibrariesIcon',
    'NavActorsIcon',
    'NavTagsIcon',
    'NavFavoritesIcon',
    'NavHistoryIcon',
    'NavTasksIcon',
    'NavSettingsIcon',
    'NavMoreIcon',
  ]) {
    assert.ok(navIcons.includes(`export function ${name}`), `Missing ${name}`)
  }
  assert.doesNotMatch(navIcons, /\p{Extended_Pictographic}/u)
  assert.match(navIcons, /aria-hidden="true"/)
})

test('AppShell, SmartImage, MediaCard, and detail headers apply Scheme 2 polish without breaking fixed pagination or causing jitter', () => {
  const styles = read('src/styles.css')
  const shell = read('src/layouts/AppShell.tsx')
  const smartImage = read('src/components/SmartImage.tsx')
  const workspace = read('src/components/workspace/Workspace.tsx')
  const mediaCard = read('src/components/MediaCard.tsx')
  const movieDetail = read('src/pages/MovieDetailPage.tsx')
  const actorDetail = read('src/pages/ActorDetailPage.tsx')
  const folderDetail = read('src/pages/FolderCollectionPage.tsx')
  const homePage = read('src/pages/HomePage.tsx')

  const pageEnterMatch = styles.match(/@keyframes\s+lmmPageEnter\s*\{[\s\S]*?\n\}/)
  assert.ok(pageEnterMatch, 'Missing @keyframes lmmPageEnter')
  assert.doesNotMatch(pageEnterMatch[0], /transform\s*:/)
  assert.doesNotMatch(styles, /@keyframes\s+lmmShimmer/)
  assert.doesNotMatch(styles, /@keyframes\s+lmmImageReveal/)
  assert.match(styles, /prefers-reduced-motion:\s*reduce/)

  assert.match(shell, /from '@\/components\/NavIcons'/)
  assert.match(shell, /'&::before'/)
  assert.match(shell, /scrollbarGutter:\s*'stable'/)
  assert.match(shell, /key=\{pathname\}[\s\S]*lmmPageEnter/)
  assert.doesNotMatch(shell, /lmmPageEnter[^']*\b(both|forwards)\b/)

  assert.doesNotMatch(smartImage, /lmmShimmer|lmmImageReveal|lmm-shimmer/)
  assert.match(smartImage, /data-lmm-loaded-image/)
  assert.doesNotMatch(workspace, /lmmShimmer|lmm-shimmer/)

  assert.match(mediaCard, /media-vignette/)
  assert.doesNotMatch(mediaCard, /backdropFilter\s*:/)

  assert.match(movieDetail, /blur\(42px\)/)
  assert.match(movieDetail, /overflow:\s*'clip'/)
  assert.doesNotMatch(movieDetail, /backdropFilter:\s*'blur\(16px\)'/)
  assert.match(movieDetail, /requestAnimationFrame\(applyHeight\)/)
  assert.match(movieDetail, /Math\.abs\(prev - nextHero\) <= 1/)
  assert.match(movieDetail, /flexWrap:\s*\{\s*xs:\s*'wrap',\s*md:\s*'nowrap'\s*\}/)
  assert.match(movieDetail, /'& > \*':\s*\{\s*flex:\s*\{\s*md:\s*'1 0 auto'\s*\}/)
  assert.match(movieDetail, /'& > span > \.MuiButton-root':\s*\{\s*flex:\s*'1 1 auto'\s*\}/)
  assert.doesNotMatch(movieDetail, /'& \.MuiButton-root':\s*\{[^}]*width:\s*'100%'/)
  assert.doesNotMatch(movieDetail, /minWidth:\s*118/)
  assert.match(actorDetail, /blur\(42px\)/)
  assert.match(folderDetail, /blur\(40px\)/)

  assert.ok(!homePage.includes('今日焦点推荐'))

  const editorDialog = read('src/components/workspace/MovieMetadataEditorDialog.tsx')
  const wallBatch = read('src/components/workspace/MovieWallBatchControls.tsx')
  const settings = read('src/pages/SettingsPage.tsx')
  assert.match(editorDialog, /uploadMovieImage/)
  assert.match(editorDialog, /setScreenshotAsDisplay/)
  assert.doesNotMatch(editorDialog, /generateMovieImage/)
  assert.doesNotMatch(editorDialog, /自动截屏/)
  assert.doesNotMatch(editorDialog, /alpha\([^)]*action\./)
  assert.match(editorDialog, /saveMovieMetadataEditor/)
  assert.match(editorDialog, /previewMovieMetadataNfo/)
  assert.match(movieDetail, /MovieMetadataEditorDialog/)
  assert.doesNotMatch(movieDetail, /更多播放/)
  assert.match(movieDetail, /<Divider orientation="vertical"[\s\S]*?编辑 \/ NFO[\s\S]*?generateScreenshots/)
  assert.match(movieDetail, /generateMovieImage\(targetId,\s*'Screenshot',\s*true,\s*true\)/)
  assert.match(wallBatch, /openMetadataEditor:\s*true/)
  assert.match(wallBatch, /generateMovieImage\(item\.dataId,\s*type,\s*true,\s*true\)/)
  assert.match(settings, /label="自定义播放器"/)
})
