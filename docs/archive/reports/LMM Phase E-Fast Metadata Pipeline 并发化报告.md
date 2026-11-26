# LMM Phase E-Fast Metadata Pipeline 并发化报告

日期：2026-10-08
结论：**PARTIAL（隔离 Harness 通过；正式默认仍为 1）**

| Active Movies | Runs | Pipeline 吞吐中位数 | ScalingEfficiency | Movie p50 中位数 ms | Movie p95 中位数 ms | Movie p99 中位数 ms | Active max | Errors/Busy/Locked |
|---:|---:|---:|---:|---:|---:|---:|---:|---|
| C1 | 2 | 245.94 | 100.0% | 212.76 | 371.77 | 395.89 | 1 | 0/0/0 |
| C2 | 3 | 420.38 | 170.9% | 261.21 | 363.21 | 662.18 | 2 | 0/0/0 |
| C4 | 3 | 499.74 | 203.2% | 451.39 | 770.52 | 948.71 | 4 | 0/0/0 |
| C8 | 2 | 433.35 | 176.2% | 848.67 | 2386.21 | 3419.43 | 8 | 0/0/0 |
| C16 | 3 | 438.98 | 178.5% | 1844.09 | 3625.20 | 4265.57 | 16 | 0/0/0 |

C1→C2 明显提升，C2→C4 继续提升；C4→C8 不再增长且 Movie p95 明显上升，第一 saturation point 为 C8。C16 未继续提升吞吐，因此不测试 C32/C64。CANDIDATE_ACTIVE_MOVIES=4，仅为隔离 Harness 候选，正式默认仍为 1。

Provider gate=8、Image Download gate=8、Image CPU gate=4。没有出现 Busy/Locked；TaskLog 每轮 4096/4096，Lost=0、Pending=0、Errors=0；BackgroundBuffer 均 drain。CPU 未满载，C8 以后长尾和调度/写入协调成本主导。

前台 Settings/Tasks/MovieWall smoke 没有独立 runner，故为 NOT_OBSERVABLE，不能宣称通过。

验证：Bridge 669/669 PASS；Performance Harness tests 27/27 PASS；Bridge/Harness build 0 warning/0 error；Web build/typecheck PASS。未部署 NAS、未发布。
