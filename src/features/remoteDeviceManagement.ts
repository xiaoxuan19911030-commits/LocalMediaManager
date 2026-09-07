export interface RemotePairingManagementItem {
  pairingId: string
  deviceName: string
  confirmationCode?: string
  status: string
  createdAt: string
  expiresAt: string
}

export interface RemoteDeviceManagementItem {
  deviceId: string
  deviceName: string
  status: string
  createdAt: string
  lastUsedAt?: string
  revokedAt?: string
}

export function visiblePendingPairings(items: RemotePairingManagementItem[], now = new Date()) {
  const nowMilliseconds = now.getTime()
  return items.filter(item => item.status === 'Pending'
    && Boolean(item.confirmationCode)
    && new Date(item.expiresAt).getTime() > nowMilliseconds)
}

export function visibleConnectedDevices(items: RemoteDeviceManagementItem[]) {
  return items.filter(item => item.status === 'Active' && !item.revokedAt)
}
