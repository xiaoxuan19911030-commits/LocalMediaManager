# 任务中心与孤立资源清理修复 — 本地验证报告

日期：2026-10-18（Asia/Shanghai）。源码基础：用户确认的现有 Git 工作树，HEAD ba103a95ec78e75ed9b2da4d66ed56b44d71a726，分支 fix/lmm-1.8.4-sync-backlog，VERSION 保持 1.8.7。

## 状态与边界

本地实现及专项验证完成；未提交 Git、未构建正式安装包、未递增版本、未连接或部署 NAS。原正式源码目录仍为 1.5.8，其既有未提交内容完全保留。所有删除实验仅针对新建隔离测试数据库和明确生成的测试文件。SQLite WAL、业务数据库结构、正式媒体、评分、收藏、性能诊断实现和诊断文件未变更。

## 根因与处理

1. **TASK-HISTORY-CLEANUP-LATEST-SNAPSHOT**：1.8.7 已跳过 DeleteProtections，但漏掉 OrphanResourceScan_KeepLatest 触发器；批量删除最新扫描任务仍会整批回滚。按终态、类型及页面筛选共用一条服务端清理路径，跳过实时执行器、删除恢复、最新扫描快照及文件整理恢复依赖。单项删除也走同一路径；前端类型筛选不再逐项发请求并吞掉异常。采用与页面一致的 MetadataCompletion 状态归一化。
2. **TASK-HISTORY-OPENING-CLEANUP**：旧规则在查询时按 30/120 分钟隐藏删除任务，并未物理清理。删除 DeleteTaskHistory 实现及 SQL 函数注册，撤销相关过时测试，取消仅用于历史过期的空闲轮询。AppShell 首次健康连接后异步调用相同 cleanup API；每次网页文档打开仅执行一次，StrictMode 不重复。打开任务页监听清理完成事件更新数量与分页；失败显示真实错误。关闭网页没有取消/清理操作。多个页面的数据库清理在事务内串行，并检测共享 Server 的现有执行器字典。
3. **ORPHAN-STALE-IDENTITY-AND-DUPLICATE-OWNER**：用户 NAS 日志明确包含文件身份不匹配及另一任务持有保护两类拒绝；没有权限拒绝证据。原预览直接使用长期保存的扫描身份。未受保护资源在确认前重新校验影片/共享引用并取得当前文件身份；确认后仍严格校验身份。重复提交复用排队/执行中的原任务，失败/取消任务自动重试，部分成功项跳过；保留原计划和文件系统收据。重复选择若涉及原任务，会在单次确认前合并原任务剩余范围并显示实际总数量，仍执行原已确认计划。已由任务完成的资源不重新删除，全部已完成时不新建空任务。清理后更新资源快照统计、列表与分页。
4. **TASK-BATCH-CANCEL-ACCEPTANCE**：原接口每项重复读取类型/状态、开连接、写状态和日志，且同步 CancellationTokenSource.Cancel 可等待注册回调；批量时累计开销可拖长请求。改为一个有条件更新事务受理并记录逐项日志，再向现有执行器发送异步取消信号，监听回调错误而不等待结束；终态不覆盖，重复请求无操作。专用 cancel-sync 接口也复用该路径。仍沿用既有安全取消与文件/数据库提交边界。
5. **TASK-UI-COMPACT-CONFIRMATION**：左侧只显示动态应用版本及现有服务连接状态，完整 revision 保留悬停提示。孤立资源弹窗只保留指定标题、动态总数和不可撤销提示、取消/确认清理按钮，移除明细及确认勾选，无二次确认。

## 验证证据

- Bridge Release 最终专项：**58/58 PASS**。覆盖任务清理、3000 条混合终态、双清理请求、各筛选、等待/运行/暂停保留、恢复与快照保留、98 项幂等取消、阻塞取消回调快速返回及停止前保护、孤立资源引用保护、重试、部分重复与并发重复确认、扫描后身份更新和完成后重复请求。
- Web TypeScript + production build：**PASS**。未修改 Tauri，未执行安装版/UI 人工验收。
- 当前候选 Linux Server 实际 HTTP：三个真实文件的删除/共享引用拒绝/解除引用后原任务自动重试、重复确认保持同一 taskId、统计刷新通过；98 项取消约 **0.135 秒**；3000 条终态清理约 **0.121 秒**，保留运行任务与影片记录。
- 现有 Linux 文件执行器及 1.8.7 基线完整 API：在新建 Linux 原生测试卷中实际删除 **200/200** 文件，失败 0。首次测试 120 秒观察期限内未完成，后续独立只读检查确认后台最终 Completed；这是后台任务耗时，不是 HTTP 提交超时。此项证明原文件执行器在该隔离环境可用，不能替代最终候选或 NAS 验收。
- Linux 直接权限专项：**3/3 PASS**，包含 mode-zero 的有效访问、setgid、拒绝组可写隔离目录和幂等重试。
- 曾在 Windows bind 测试目录复现 200 项 errno=22；新增原生调用步骤信息定位到 rename-staging，原生 Linux 卷成功，未为测试挂载降级安全重命名。该本地现象与用户 NAS 的身份冲突日志不同，不能混为根因。
- git diff --check：PASS。临时测试容器及 sidecar 已停止/移除；新建 Linux 测试卷保留测试证据，未删除正式 Docker Volume。

## 仍未解决与部署门禁

NAS 已有任务的文件身份冲突仍需结合原任务计划、对应文件当前身份与隔离收据作只读核实，才能区分真实文件改变、挂载身份变化或旧恢复状态。当前代码没有绕过身份校验、替换旧票据、清空保护记录或冒险删除；自动重试这些既有冲突仍可能失败。用户给出的日志足以确认拒绝点，不能单独证明可以丢弃恢复依据。

本地代码可进入打包准备；**尚不能宣称本次 NAS 故障全部解决或直接部署验收通过**。正式发布还需明确授权、按既有流程生成新版本产物并通过对应门禁；正式 NAS 历史恢复与界面体验待验。本轮没有触碰 NAS。

Confidence：85%（本地实现与专项回归）；历史 NAS 身份冲突恢复、安装版与实际浏览器打开/关闭行为尚未真机验证。

## 修改文件

- backend/LocalMediaManager.Bridge.Tests/DeleteTaskHistoryTests.cs
- backend/LocalMediaManager.Bridge.Tests/MetadataSyncWorkflowTests.cs
- backend/LocalMediaManager.Bridge.Tests/OrphanResourceWorkflowTests.cs
- backend/LocalMediaManager.Bridge/ActorProfileProviders.cs
- backend/LocalMediaManager.Bridge/DeleteTaskHistory.cs
- backend/LocalMediaManager.Bridge/FileOrganizerWorkflow.cs
- backend/LocalMediaManager.Bridge/GeneratedCoverWorkflow.cs
- backend/LocalMediaManager.Bridge/ImageCacheTaskService.cs
- backend/LocalMediaManager.Bridge/ImageWorkflowService.cs
- backend/LocalMediaManager.Bridge/LibraryWorkflowService.cs
- backend/LocalMediaManager.Bridge/MetadataCompletionWorkflow.cs
- backend/LocalMediaManager.Bridge/MetadataRepairWorkflow.cs
- backend/LocalMediaManager.Bridge/MetadataSyncWorkflow.cs
- backend/LocalMediaManager.Bridge/OrphanResourceCleanup.cs
- backend/LocalMediaManager.Bridge/OrphanResourceWorkflow.cs
- backend/LocalMediaManager.Bridge/ProductReader.cs
- backend/LocalMediaManager.Bridge/Program.cs
- backend/LocalMediaManager.Bridge/SafeDeleteWorkflow.cs
- backend/LocalMediaManager.Bridge/SafeLocalDelete.cs
- src/layouts/AppShell.tsx
- src/pages/OrphanResourcesPage.tsx
- src/pages/TasksPage.tsx
- src/services/bridge.ts
- src/types/media.ts
- backend/LocalMediaManager.Bridge.Tests/TaskHistoryCleanupTests.cs
- .agents/skills/local-media-manager-maintenance/CHANGE_LOG.md（本轮追溯）
- docs/audits/2026-10-18-task-center-orphan-cleanup.md（本报告）
