import assert from 'node:assert/strict'
import test from 'node:test'
import { clientCapabilities } from '../src/services/clientPlatform.ts'

test('Desktop Local mode allows local directories, reveal, and external player', () => {
  const caps = clientCapabilities({ isDesktop: true, serverMode: 'Local' })
  assert.equal(caps.isDesktop, true)
  assert.equal(caps.isWeb, false)
  assert.equal(caps.isRemoteServer, false)
  assert.equal(caps.canOpenLocalFolder, true)
  assert.equal(caps.canRevealLocalFile, true)
  assert.equal(caps.canBrowseServerLocalDirectory, true)
  assert.equal(caps.canOpenServerLocalDirectory, true)
  assert.equal(caps.canUseExternalPlayer, true)
  assert.equal(caps.canManageLocalDockerScrapers, true)
  assert.equal(caps.canInstallLocalFfmpeg, true)
})

test('Desktop Remote mode disables server-local directory actions while keeping Windows external player', () => {
  const caps = clientCapabilities({ isDesktop: true, serverMode: 'Remote' })
  assert.equal(caps.isDesktop, true)
  assert.equal(caps.isWeb, false)
  assert.equal(caps.isRemoteServer, true)
  assert.equal(caps.canOpenLocalFolder, false)
  assert.equal(caps.canRevealLocalFile, false)
  assert.equal(caps.canBrowseServerLocalDirectory, false)
  assert.equal(caps.canOpenServerLocalDirectory, false)
  assert.equal(caps.canUseExternalPlayer, true)
  assert.equal(caps.canConfigureWindowsPathMappings, true)
  assert.equal(caps.canManageLocalDockerScrapers, false)
})

test('Web mode disables desktop-only capabilities', () => {
  const caps = clientCapabilities({ isDesktop: false, serverMode: 'Remote' })
  assert.equal(caps.isDesktop, false)
  assert.equal(caps.isWeb, true)
  assert.equal(caps.isRemoteServer, false)
  assert.equal(caps.canSelectLocalFolder, false)
  assert.equal(caps.canSelectLocalFile, false)
  assert.equal(caps.canOpenLocalFolder, false)
  assert.equal(caps.canRevealLocalFile, false)
  assert.equal(caps.canUseExternalPlayer, false)
  assert.equal(caps.canManageLocalDockerScrapers, false)
})
