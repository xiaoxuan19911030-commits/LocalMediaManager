import assert from 'node:assert/strict'
import test from 'node:test'
import { classifyNoticeSeverity } from '../src/services/noticeSeverity.ts'

test('classifyNoticeSeverity distinguishes timeouts, warnings, errors, and successes', () => {
  assert.equal(classifyNoticeSeverity('fnOS 目录服务连接超时，页面仍可正常使用，请稍后重试。'), 'warning')
  assert.equal(classifyNoticeSeverity('请从 fnOS 桌面打开本应用后授权 NAS 媒体目录'), 'warning')
  assert.equal(classifyNoticeSeverity('站点 Cookie 不可用'), 'warning')
  assert.equal(classifyNoticeSeverity('保存失败：网络异常'), 'error')
  assert.equal(classifyNoticeSeverity('已授权并同步挂载目录：movies'), 'success')
  assert.equal(classifyNoticeSeverity('设置已保存'), 'success')
  assert.equal(classifyNoticeSeverity('触发执行完成', 'info'), 'info')
  assert.equal(classifyNoticeSeverity('', 'info'), 'info')
})
