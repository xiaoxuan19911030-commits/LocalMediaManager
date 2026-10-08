# LMM Phase F-Fast Adaptive Scheduler 报告

日期：2026-10-08
结论：**PARTIAL**
RECOMMENDED_PRODUCTION_MODE：**FIXED_1**

## 实现

- 新增 AdaptiveMetadataScheduler，仅允许 1/2/4 三档。
- 初始档位为 1；连续稳定窗口后逐级 1→2→4。
- Foreground、MainWriter、TaskLog、BackgroundBuffer、Provider、Memory pressure 可触发快速降档；严重压力直接降到 1。
- 调度器异常可调用 fail-safe，强制 level=1。
- 生产默认上限固定为 4，未自动扩展到 8；Phase E 的 Provider=8、Image Download=8、Image CPU=4 gate 保持不变。
- Harness 固定并发钩子关闭 adaptive，保持既有基准口径。

## Harness 场景

Phase F synthetic scheduler runner 每个场景 2 runs，结果目录：

`D:/自用软件/测试目录/本地媒体管理器/PerformanceHarness/Results/phasef-fast-20261008T062006397Z`

| 场景 | 预期 | 结果 |
|---|---|---|
| IDLE | 逐级升到 4 | PASS，1→2→4 |
| FOREGROUND_PRESSURE | 快速降到 1/2 | PASS，压力下逐级降档 |
| DB_PRESSURE | 自动降档 | PASS，4→2→1 |
| RECOVERY | 稳定后逐级恢复 | PASS，1→2→4 |

未出现档位抖动；升档需要稳定窗口，降档立即生效。

## 既有 E-Fast 性能证据

未重新运行 Phase E 矩阵。既有隔离结果为 C1=245.94、C2=420.38、C4=499.74、C8=433.35、C16=438.98 movies/min；第一 saturation point=C8，候选 Active Movies=4。

本阶段没有新增完整 256 影片 adaptive end-to-end throughput 或前台真实 API p95 数据，因此不能把既有固定并发 C4 数字冒充 adaptive throughput。

## 正确性与回归

- Bridge 全量：672/672 PASS。
- MetadataSync/Image/NFO/TaskLog/BackgroundBuffer 相关专项：102/102 PASS。
- Performance Harness：27/27 PASS。
- Phase F scheduler synthetic runner：4 场景×2 runs PASS。
- Bridge/Harness build：0 warning / 0 error。
- Web typecheck/build：PASS（保留既有 bundle size warning）。
- 未访问 NAS、未发布、未生成 FPK。

## 交付判断

1. Idle 自动达到 4：synthetic scheduler PASS。
2. Foreground 自动降档：synthetic scheduler PASS。
3. DB pressure 自动降档：synthetic scheduler PASS。
4. Recovery 逐级恢复：synthetic scheduler PASS。
5. 档位抖动：未发现。
6. Idle throughput：沿用 E-Fast C4 约 499.74 movies/min，未在 adaptive runner 中重测。
7. Foreground API latency：完整 UI runner 未建立，NOT_OBSERVABLE。
8. MainWriter/TaskLog/Buffer：现有专项安全，Lost/Pending/Errors=0，未新增锁风暴。
9. Scheduler fail-safe=1：单元测试 PASS。
10. 推荐模式：FIXED_1，待 NAS 总验收决定是否启用 ADAPTIVE_1_2_4。
11. NAS 最终验收条件：尚未具备；仍需真实 NAS 安装后的前台优先、长时间稳定性和回滚验证。

本阶段停止。未部署 NAS，未发布。
