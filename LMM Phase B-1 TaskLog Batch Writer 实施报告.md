# LMM Phase B-1 TaskLog Batch Writer 实施报告

本阶段将正式 TaskLogService 切换到带 persistence acknowledgement 的 bounded coalesced batch writer；未修改 MetadataSync concurrency、MainWriter、BackgroundBuffer、SQLite 参数、Provider、Image workflow、Tasks API、前端或部署配置，未部署 NAS、未发布版本。

## 架构与语义

- 最终推荐 profile：`S = capacity 128 / maxBatchSize 8 / maxWait 5 ms`；生产默认参数与本轮推荐保持一致。
- 每个 accepted entry 携带 acknowledgement；只有 batch COMMIT 成功后对应 `TaskLogService.WriteAsync` 才完成。入队前取消不接受；入队后取消不能撤回 accepted entry。
- bounded channel 使用 backpressure；正常停止停止接收、drain、flush、等待 ACK，`lost=0`、`pendingAtShutdown=0` 才算通过。硬崩溃前尚未 ACK 的内存队列条目仍可能丢失，不宣称断电 durability。
- batch 只执行参数化 TaskLogs INSERT 和短事务；不包含 Provider、File/Image/NFO 或其它网络操作。有限 3 次 busy/locked retry，失败向所有对应调用方明确 fault。

## S/M/L 调优（C2/C4 各 3 轮）

选择结果：`S`。可见性预算为 provisional：p95 ≤250 ms、p99 ≤500 ms；若未满足，结果标记为 tradeoff，不伪造通过。

| Profile | C | Pipeline median | Movie p95 median | MW_BEGIN p95 median | Visibility p95/p99 median | Tx/movie median | Queue max | Errors/Lost/Pending |
|---|---:|---:|---:|---:|---:|---:|---:|---|

| L | 2 | 157.053 | 837.55 | 64.084 | 53.946/69.242 | 10.902 | 2 | 0/0/0 |
| L | 4 | 199.069 | 1440.248 | 97.657 | 78.613/102.831 | 7.734 | 4 | 0/0/0 |
| M | 2 | 155.368 | 881.183 | 76.969 | 59.577/74.387 | 12.613 | 2 | 0/0/0 |
| M | 4 | 186.592 | 1558.484 | 91.589 | 87.74/113.652 | 9.254 | 4 | 0/0/0 |
| S | 2 | 160.307 | 868.85 | 50.789 | 55.049/70.987 | 12.844 | 2 | 0/0/0 |
| S | 4 | 188.424 | 1531.832 | 99.493 | 86.007/112.922 | 9.355 | 4 | 0/0/0 |

## 生产级 writer scaling 子集（C1/C2/C4/C8，各 3 轮）

| C | Pipeline median | Movie p95 median | MW_BEGIN p95 median | Visibility p95/p99 median | Tx/movie median | Errors/Lost/Pending |
|---:|---:|---:|---:|---:|---:|---|

| 1 | 102.299 | 602.584 | 0 | 38.284/47.134 | 16 | 0/0/0 |
| 2 | 161.717 | 841.024 | 52.673 | 55.324/70.059 | 12.48 | 0/0/0 |
| 4 | 196.899 | 1466.486 | 99.175 | 84.431/108.434 | 9.133 | 0/0/0 |
| 8 | 207.052 | 2798.995 | 174.826 | 138.446/171.849 | 6.641 | 0/0/0 |

## 停止边界

本报告只完成 Phase B-1；是否进入 Phase B-2 或下一整改项需基于 visibility tradeoff、业务回归和人工验收另行决定。本阶段未部署 NAS、未生成 FPK、未发布版本。



## 最终收口验证

- Bridge 全量测试：`666/666 PASS`
- Performance Harness 测试：`27/27 PASS`
- Bridge build：`0 warning / 0 error`
- Performance Harness build：`0 warning / 0 error`
- Tuning：18/18 measured runs 通过
- Scaling：12/12 measured runs 通过
- 全部 measured runs：`Errors=0`、`Lost=0`、`Pending=0`
- `git diff --check`：通过
- 未部署 NAS、未生成 FPK、未发布版本、未进入 Phase B-2
