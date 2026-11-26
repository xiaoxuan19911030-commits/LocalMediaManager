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




## 本轮收尾（2026-10-11）

### 已完成

- **任务中心：** 新增 `/api/tasks/page` 分页与全局状态计数；仅对当前页涉及的 Library/Movie 批量解析名称，避免旧实现先扫描全部任务关联影片。任务日志支持 `beforeId` 游标和取消；Web 轮询改为串行调度，慢请求未结束时不再叠加 3 秒请求，终态任务停止日志轮询。
- **图片验证：** `ImageValidationMemo` 改为服务级 512 条、2 秒短期缓存，只缓存有效结果；文件大小、修改时间、声明 MIME 仍参与 key，文件替换会自然失效，未改变图片 ticket 或缓存认证。
- **网页资源：** 路由页面改为懒加载；fnOS nginx 增加 gzip 与带 hash 静态资源 immutable 缓存，API 与入口行为不变。
- **诊断覆盖：** Performance Session summary 增加 retained/dropped 计数，并生成 `performance-coverage.json`，超过内存摘要上限时明确 coverageComplete=false；滚动原始日志仍保留为导出依据。

### 单独耗时证据

隔离 2,500 文件测试：首次 `59,844 ms`；第二次无变化扫描单独 `666 ms`。第二次新增导入事务 `0`，媒体记录仍为 2,500。

### 回归

- SQLite 诊断专项：9/9 PASS（含 ZIP 导出及两连接竞争）。
- Bridge Debug build：0 warning / 0 error。
- Web TypeScript/build：PASS。fnOS Web build：PASS。
- 完整 Bridge 测试需在本次 ProductReader 重建后复测；此前因旧测试 DLL 与源码不同步出现一次历史状态断言，针对测试已重建并 PASS。

### 未完成与原因

- 现场 `/api/tasks`、TaskLog、Dashboard 的 30 秒 HTTP 500 尚无本地可重复样本，未修改 SQLite busy_timeout、journal_mode、事务边界或扫描并发，不能宣称已消除真机锁争用。
- WAL 与当前模式尚未在本轮得到可比隔离基准；正式 NAS 模式保持不变。
- 图片、影片墙和任务中心的 NAS P50/P95 需要真机采集，前端重复轮询与验证哈希问题已完成源码级修复。

**状态：`PARTIALLY_COMPLETED`**
### 影片墙收尾

查询代次取消逻辑保留；补充清理诊断图片进度计时器，页面卸载或查询代次变化时不再让旧页面的 15 秒测量继续运行。未改变 CoverCrop 并发、图片认证或布局策略。
### 提交

本轮已提交：`5974e89c34e24bfd68435938864808172d42d9d4`。提交只包含本轮源码、维护记录和原有综合性能报告；fnOS 构建输出、历史报告和其他未跟踪文件保留在工作树，未纳入提交。
