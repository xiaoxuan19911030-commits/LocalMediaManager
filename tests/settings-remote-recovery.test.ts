import test from 'node:test'
import assert from 'node:assert/strict'
import { shouldShowRemoteRecovery } from '../src/services/remoteRecovery.ts'

test('Remote 未认证时保留设置恢复入口', () => {
  assert.equal(shouldShowRemoteRecovery(true, { serverMode: 'Remote' }, 'Remote 设备尚未配对，请先完成配对。'), true)
  assert.equal(shouldShowRemoteRecovery(true, { serverMode: 'Local' }, 'Remote 设备尚未配对，请先完成配对。'), false)
  assert.equal(shouldShowRemoteRecovery(true, { serverMode: 'Remote' }, ''), false)
  assert.equal(shouldShowRemoteRecovery(false, { serverMode: 'Remote' }, '连接失败'), false)
})
