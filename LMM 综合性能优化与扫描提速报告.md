# LMM 综合性能优化与扫描提速报告

## 结论

**PARTIALLY_COMPLETED**

本轮基于 1.6.8（HEAD `121be0422697e35d0267e2fdc19fa479c5e62708`）完成了已能由源码和隔离测试证实的扫描写入优化。未升级版本、未构建 FPK/images tar、未连接或部署 NAS。

## 实际修改

### 1. 未变化文件快速跳过

文件：`backend/LocalMediaManager.Bridge/LibraryWorkflowService.cs`

扫描会先读取同一标准化路径的现有记录。仅当以下条件全部满足时直接跳过：

- 只有一条媒体记录；
- 记录已归属当前媒体库；
- `FileHash`、`FileSize` 与当前文件一致；
- `ExistsState=Present`。

新增、修改、缺失恢复、跨库孤儿记录、重命名/重挂载和多记录路径仍走原有事务与身份匹配流程。没有修改媒体身份、评分、收藏、元数据或图片语义。

### 2. 扫描期番号查询缓存

扫描开始时对 Movies 的非空 Code 做一次标准化索引；扫描中新建 Movie 只有在事务提交成功后才加入索引。循环内不再重复读取 Movies 全表，多个匹配仍保持原有“不自动选择”规则。

### 3. 进度写入合并

`Tasks.Progress` / `CompletedItems` 改为每 16 项或最后一项写入一次。完成、失败、取消仍写入最终状态；取消时保留已完成数量和对应进度。未改变扫描并发、事务边界或 busy timeout。

以 2,642 项为例，中途进度写入上限约从 2,642 次降至约 166 次，最终状态更新仍保留。

### 4. 后处理只在状态变化时写入

`RefreshMissingStatesAsync` 同时读取当前 `ExistsState`，只有 Present/Missing 发生变化才执行 UPDATE。文件存在性检查和缺失计数逻辑保留。

## 隔离验证

- 新增未变化文件回归：PASS。第二次全量扫描保留既有 `LastSeenAt`、`UpdatedAt` 与 `Present` 状态。
- 2,500 文件重复扫描：PASS。首次导入事务 2,500 次；第二次未变化扫描新增导入事务 0 次；媒体记录数保持 2,500。
- 该隔离测试两轮合计约 1 分 53 秒，未达到 5–15 秒努力目标。该目标不能用隐藏检查、伪造数据或跳过必要流程换取；本地耗时也不能直接推断 NAS 性能。
- 未变化扫描不再创建逐文件导入事务，但目录枚举、文件过滤、文件存在性检查和任务/文件夹收尾仍然存在。

## 回归结果

- Bridge 全量：**687/687 PASS**。
- LibraryWorkflowService 定向：**22/22 PASS**。
- Bridge Release build：**0 warning / 0 error**。
- Web TypeScript：PASS（由两次 Web build 执行）。
- Web build：PASS。
- fnOS Web build：PASS。
- Web 回归：image resources 3/3、playback source 8/8、media directory 4/4、bridge response 2/2，合计 **17/17 PASS**。
- 目标源码、测试和维护记录的 `git diff --check`：PASS。
- 构建生成的既有 fnOS Web 输出仍是工作树 dirty；未清理或提交无关历史报告、生成文件。

## 未在本轮修改的项目

### SQLite 锁诊断

现有诊断已保留事务、Busy/Retry/Failed/Cancelled 事件和 10,000 条容量上限；达到上限时会输出 `SQLiteDiagnosticsDropped reason=capacity_limit maxEvents=10000`。本轮没有改动诊断采集器、数据库参数、事务策略或导出格式。

现场报告中的 `SQLiteBusyAttempt` 持锁者/等待者配对不完整、长扫描后事件覆盖不足，尚未通过本地现有测试完全定位；不能把本轮写入减少等同于已完成锁持有者证明。

### TaskCenter、Dashboard、图片缓存与日常浏览

本轮没有修改这些业务模块。扫描期间减少 Tasks/MediaFiles 写入预计会降低竞争，但现场 HTTP 500、各接口 P50/P95 和图片/影片墙性能没有新的本地可比基线，不能宣称已修复。

### 后处理、番号和取消安全

状态变化、缺失恢复、番号多匹配、扫描取消和异常持久化均由 Bridge 全量及扫描专项回归覆盖；没有放宽异常、取消或数据保护规则。

## 数据保护与发布边界

未修改：

- Schema/Migration、WAL、synchronous、busy_timeout；
- 事务合并策略、扫描并发、Metadata Pipeline；
- 媒体、图片、数据库、收藏、评分、标签、用户设置；
- NAS 环境和正式发布产物。

## 下一步

要进入正式性能发布，至少还需要：

1. 在隔离诊断数据中补齐长扫描的 SQLiteTxn/BusyAttempt 关联覆盖，或明确可验证的截断统计；
2. 取得 TaskCenter/Dashboard 500 的可复现本地证据并确认是否由扫描写入竞争触发；
3. 对 2,500+ 未变化扫描建立可重复的耗时基线，解释本地 5–15 秒目标未达成的阶段耗时；
4. 再决定是否需要新的最小代码修改和版本发布。



