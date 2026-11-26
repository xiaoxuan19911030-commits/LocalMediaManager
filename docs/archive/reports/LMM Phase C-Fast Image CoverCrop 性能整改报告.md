# LMM Phase C-Fast Image CoverCrop 性能整改报告

## 范围

本阶段只处理 YuNet unavailable negative cache、CoverCrop in-flight dedup 与 bounded parallelism、Thumbnail cache record batch writer、同 operation validation/hash memo。未处理 Provider HttpClient、Tasks polling、Settings、MovieWall virtualize、HTTP cancellation、Metadata concurrency、MainWriter、BackgroundBuffer、TaskLog、SQLite 参数或前端重新设计。

## 1. YuNet 重复失败减少多少

隔离 Harness 对缺失模型连续请求 100 次：缺失模型加载尝试从每次重复触发降为 1 次；fallback 100/100；errors 0。模型文件出现后会重新探测，服务重启会重新探测。通过 AiModelSessionManager 的文件存在性与 length/last-write fingerprint 实现，不永久写死 unavailable。

## 2. CoverCrop 重复 Resolve 减少多少

| IDs | 请求数 | 修改前实际 Resolve | 修改后实际 Resolve | dedup hits |
|---:|---:|---:|---:|---:|
| 33 | 66 | 66 | 33 | 33 |
| 100 | 200 | 200 | 100 | 100 |

实际 Resolve 减少 50%。服务端使用 movie 级 in-flight flight；SetAsync 会移除旧 flight，避免复用过期结果。

## 3. CoverCrop 33/100 IDs 前后耗时

基线使用同一隔离 fixture、逐次清除已保存 crop 状态以强制重复 Resolve；优化使用同一批重复请求并共享 in-flight。

| IDs | 基线 wall-clock | 优化 C1 中位数 | 优化 C2 中位数 | 优化 C4 中位数 | 优化 C8 中位数 |
|---:|---:|---:|---:|---:|---:|
| 33 | 280.23 ms / 66 req | 76.16 ms | 69.93 ms | 70.09 ms | 67.09 ms |
| 100 | 776.88 ms / 200 req | 279.00 ms | 268.18 ms | 272.01 ms | 277.98 ms |

CoverCrop 33 IDs 总 wall-clock 约降低 72.8%；100 IDs 约降低 64.1%。C2/C4/C8 没有稳定超过 C1，且 100 IDs 下 SQLite 争用使结果变差，因此生产默认选 C1（bounded parallelism=1），仍保留 1/2/4/8 的上限测试能力。

## 4. Cache writer transaction 减少多少

100 条缩略图 cache record：修改前基准约 100 次单条事务，修改后 32 次短批量事务，事务数减少约 68%。queueDepth=0、pending=0、lost=0、errors=0；单 reader、bounded queue、shutdown drain 保留。

## 5. validation/hash 重复读取减少多少

| Profile | validation count | hash count | wall-clock |
|---|---:|---:|---:|
| cold | 100 | 100 | 42.34 ms |
| warm | 100 | 100 | 27.39 ms |
| repeated baseline | 200 | 200 | 39.85 ms |
| repeated memo | 100 | 100 | 28.36 ms |

repeated 场景 validation 与 hash 均减少 50%；wall-clock 降低约 28.8%。memo key 包含完整路径、文件 length、last-write ticks 和 declared content type，不跨版本或跨文件状态复用，也未改变 cache key、图片正确性校验和源图失效规则。

## 6. Image cold/warm/repeated 前后结果

cold 约 42 ms；warm 约 27 ms；repeated baseline 约 40 ms；repeated memo 约 28 ms；所有图片 correctness PASS。

## 7. CPU/Memory 是否恶化

focused Harness 记录了每个关键点的进程 CPU 时间和 working set；没有发现错误或失控增长。该矩阵不是 NAS 长稳资源基线，不能替代真实 NAS 资源结论。

## 8. 正确性是否保持

YuNet fallback、CoverCrop 33/100 IDs C1/C2/C4/C8 每点 2 轮、Image validation/hash、Thumbnail cache writer 全部 PASS。Bridge 全量 669/669 PASS；Performance Harness 27/27 PASS；Bridge/Harness build 均 0 warning / 0 error；git diff --check 通过。

## 9. 下一堵墙是什么

当前下一堵墙是 CoverCrop 100 IDs 在并发大于 1 时的 SQLite/数据库访问放大；证据不支持继续提高默认并发，因此默认保持 C1。未进入 HTTP 或 Frontend 整改。

## 产物

Benchmark 结果目录：D:\自用软件\测试目录\本地媒体管理器\PerformanceHarness\Results\phasec-fast-20261008T025804242Z-e145f75f76f74a3c86b561909d737971

包含 phase-c-fast-matrix.csv、metrics.json、summary.md。本阶段未发布、未部署 NAS、未生成 FPK，完成后停止。
