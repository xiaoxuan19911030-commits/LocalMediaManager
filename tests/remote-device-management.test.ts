import assert from 'node:assert/strict'
import test from 'node:test'
import { visibleConnectedDevices, visiblePendingPairings } from '../src/features/remoteDeviceManagement.ts'

const now = new Date('2026-09-07T12:00:00.000Z')

test('remote device management only displays unexpired pending requests', () => {
  const visible = visiblePendingPairings([
    { pairingId: 'pending', deviceName: 'Pending', confirmationCode: '123456', status: 'Pending', createdAt: '2026-09-07T11:58:00.000Z', expiresAt: '2026-09-07T12:05:00.000Z' },
    { pairingId: 'expired', deviceName: 'Expired', status: 'Expired', createdAt: '2026-09-07T11:40:00.000Z', expiresAt: '2026-09-07T11:50:00.000Z' },
    { pairingId: 'stale-pending', deviceName: 'Stale', confirmationCode: '654321', status: 'Pending', createdAt: '2026-09-07T11:40:00.000Z', expiresAt: '2026-09-07T11:50:00.000Z' },
    { pairingId: 'approved', deviceName: 'Approved', status: 'Approved', createdAt: '2026-09-07T11:58:00.000Z', expiresAt: '2026-09-07T12:05:00.000Z' },
    { pairingId: 'completed', deviceName: 'Completed', status: 'Completed', createdAt: '2026-09-07T11:58:00.000Z', expiresAt: '2026-09-07T12:05:00.000Z' },
    { pairingId: 'rejected', deviceName: 'Rejected', status: 'Rejected', createdAt: '2026-09-07T11:58:00.000Z', expiresAt: '2026-09-07T12:05:00.000Z' },
  ], now)

  assert.deepEqual(visible.map(item => item.pairingId), ['pending'])
})

test('remote device management only displays active non-revoked devices', () => {
  const visible = visibleConnectedDevices([
    { deviceId: 'active', deviceName: 'Active', status: 'Active', createdAt: now.toISOString() },
    { deviceId: 'revoked-status', deviceName: 'Revoked', status: 'Revoked', createdAt: now.toISOString(), revokedAt: now.toISOString() },
    { deviceId: 'revoked-at', deviceName: 'Revoked At', status: 'Active', createdAt: now.toISOString(), revokedAt: now.toISOString() },
  ])

  assert.deepEqual(visible.map(item => item.deviceId), ['active'])
})
