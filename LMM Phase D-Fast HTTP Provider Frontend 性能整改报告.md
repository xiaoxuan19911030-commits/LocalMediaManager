# LMM Phase D-Fast HTTP / Provider / Frontend 性能整改报告

日期：2026-10-08
最终结论：**PARTIAL**

## 1. 验收范围

本次只做验证，未修改生产逻辑；未访问 NAS、正式数据库或公网 Provider，未发布。

## 2. 已执行验证

| 验证 | 结果 |
|---|---|
| Bridge 全量 | 669/669 PASS |
| Performance Harness 现有专项 | 27/27 PASS |
| Web bridge-response | 2/2 PASS |
| Web image ticket | 3/3 PASS |
| Web media directory | 4/4 PASS |
| Web playback source | 8/8 PASS |
| Provider/Cancellation/Tasks/Settings 相关 Bridge 定向测试 | 4/4 PASS |
| Web build/typecheck | PASS |

## 3. 快速验收结果

| 项目 | 整改前 | 整改后 | 变化比例 | 结论 |
|---|---:|---:|---:|---|
| Provider handler/client creation count | 未建立 D-Fast synthetic baseline | 未执行 100 Search + 100 Detail | N/A | NOT_OBSERVABLE |
| Provider connection reuse evidence | 无 D-Fast 计数证据 | 代码存在按代理配置池化 | N/A | PARTIAL |
| Provider Search p50/p95 | 未测 | 未测 | N/A | NOT_RUN |
| Provider Detail p50/p95 | 未测 | 未测 | N/A | NOT_RUN |
| Tasks 60 秒请求次数 | 未测 | 未测 | N/A | NOT_RUN |
| Tasks 60 秒总 bytes | 未测 | 未测 | N/A | NOT_RUN |
| Cancellation completed-after-cancel | 未测 | 未测 | N/A | NOT_RUN |
| Settings time-to-core-settings | 未测 | 未测 | N/A | NOT_RUN |
| Settings whole-page-blocked | 代码级整体 Promise.all | 代码级 optional settled 分支 | N/A | PASS（静态） |
| 导航重复请求 / dedup hits | 未测 | 未测 | N/A | NOT_RUN |

## 4. 代码级验收证据

- Provider 自定义代理使用按 timeout、ProxyMode、ProxyUrl、用户名、密码和 Cookie 组成的池键，复用长生命周期 HttpClient；不同代理配置不会共享同一池项。
- Tasks 页离开时取消轮询请求；轮询间隔为 3 秒，最多请求 200 条并合并到当前列表。
- /api/tasks 的 CancellationToken 已传入 ProductReader 的 SQLite reader。
- Settings 的 health、runtimeStorage、data-safety 请求使用 Promise.allSettled，可选请求失败不会阻塞核心 settings shell。
- libraries 和 allSettings 增加 GET in-flight 合并。

## 5. 为什么不是 PASS

仓库没有 Phase D-Fast-V 专用 runner/fixture，Performance Harness 也没有 --phased-fast 入口。因而本次无法合法产生任务要求的 2 轮 Provider 100+100、1255 tasks 60 秒、Cancellation 导航、Settings 人为延迟和 5 次导航的真实计数。不能用代码推断替代这些测量，也不能填造变化比例。

## 6. 后续边界

Phase D-Fast-V 到此停止，结论保持 PARTIAL。需要新增隔离 synthetic validation harness 后，才能补齐上述 NOT_RUN 并重新判定 PASS/FAIL。未进入 Metadata Pipeline 并发化，未部署 NAS，未发布。
