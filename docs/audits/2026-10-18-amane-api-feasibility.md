# Amane 接入阶段一：公开接口适配与本地隔离实测

日期：2026-10-18。LMM 基线 `935e0ac` / `development/current` / 1.8.8，开始时工作区干净。

**本阶段没有替换正式 MDC-NG 卡片或注册 Amane Provider。** 用户后续明确：NAS SSH 无法认证时先完成本地适配、测试与代码验证，NAS 隔离验收标记阻塞。正式模块切换、字段保存、演员与图片导入属于后续阶段，不能将本报告当作全部需求完成。

## 当前 LMM 与接口差异

| 环节 | 现有实现 | Amane 0.22.0 / 接入结论 |
|---|---|---|
| 设置界面 | `src/pages/SettingsPage.tsx` 的 PluginsSection、MdcPathMappingsSection | 复用现有卡片位置；本阶段未改界面，不能仅改名称 |
| 配置 | `MetadataProviderSettingsService.cs` 读 `AppSettings` 的 `metadata.mdcNg.*`；`SettingsSaveCoordinator.cs` 统一事务保存 | 后续新增独立 Amane 配置，默认禁用、地址空白；旧 MDC 配置保留，不能迁移地址为 Amane |
| 原调用链 | `MetadataProviders.cs` 的 MdcNgProvider：路径映射、提交 manual-jobs、查找 tasks_full | 不是兼容协议；新客户端仅调用 Amane 公共 API，不复制 GPL 引擎 |
| 顺序与缓存 | `ProviderEngine.cs` 的 Catalog/Manager；MDC-NG、MetaTube、JavBus；字段优先级及 10 分钟进程缓存 | 后续注册独立来源、调整原外部来源位置；强制刷新必须穿透 Manager，避免本地缓存吞掉刷新意图 |
| 诊断过滤 | `ProviderDiagnosticsService.cs` 检测服务并针对 MDC 检查路径/媒体在线 | Amane 按番号提交不套用 MDC 路径限制；健康检查免认证，必须另查受保护契约 |
| 保存和任务 | `MetadataSyncWorkflow.cs`、`MetadataCompletionWorkflow.cs`、MetadataWriteService、现有任务查重及短事务 | 继续经原合并/预下载/写入流程，网络轮询不得置于 SQLite 写事务内 |
| 用户数据保护 | 原流程有补缺、图片 Ownership/IsLocked、BaseUpdatedAt 过期结果保护；显式 overwrite 存在覆盖语义 | Amane 不能自行调用 overwrite 或直接写 Movies/关联表；锁定、手工字段与演员保护仍须集成验证 |
| 图片 | 原图片下载与 MediaStorage 流程 | Amane 可返回受 Bearer 保护的相对 `/api/resources/{hash}`，须按服务同源下载，禁止把 Token 拼入 URL 或传给第三方图源 |

## 核实的上游与部署

- 官方项目：https://github.com/sqzw-x/amane ，GPL-3.0。只在独立参考目录读取源代码，没有复制其引擎进入 LMM。
- 参考 main revision `995dbeb185d952109b69d83759e347a86dacd89d`。
- 实测官方镜像 `ghcr.io/sqzw-x/amane@sha256:be072a60d979d656f68555e3034cf4c1a75571e5ab1aeeba8dfc25feb4c6b7f3`，版本 0.22.0，OCI revision `fd627d318839011c58e59b738d6822f505792390`。已取得该 revision；tasks 提交模型、路由、metadata 模型和 scrape handler 与参考 main 无差异。
- Docker 要求 Python 3.14 运行环境、内部端口 8000、独立持久化 `/data`；按番号提交无需媒体共享目录。
- 本机容器 `lmm-amane-probe-20261018`，只绑定 `127.0.0.1:18086`；两个独立命名卷 `lmm-amane-probe-20261018-data`、`lmm-amane-probe-20261018-media`，没有生产宿主目录绑定。
- 专用实例关闭 LLM 翻译、超分、自动演员任务；worker 并发 2，只下载 poster/thumb。外网单请求 timeout=5 秒、max_retries=0，结果只代表本机该配置；不能代替 NAS 代理网络的结果。
- 用户选择 LMM 专用实例。来源路由、field_priority、field_blacklist、LLM、SR 属于服务全局配置，单部任务没有覆盖参数。后续简单设置须明确作用于专用服务，不能给共享服务创建伪造的独立开关。

## 真实公开 API 契约

| 操作 | 接口与行为 |
|---|---|
| 健康/版本 | `GET /api/health` → status/version；免认证 |
| 身份与契约 | `GET /openapi.json` 的 info.title=`Amane API`；`GET /api/tasks/schema` 验证 ScrapeSubmission，并核实认证 |
| 认证 | `Authorization: Bearer <token>`；未配置 token 时 Amane 自动生成 `/data/token`；不能以免认证 health 通过代替可用 |
| 单部提交 | `POST /api/tasks`，`{"type":"scrape","number":"FC2-PPV-2802445","use_cache":["metadata","trans"]}`，HTTP 202 返回准确 id；不传 media_id，不触发媒体整理 |
| 强制刷新 | `use_cache: []`，不是“禁用翻译”；这只控制缓存 |
| 轮询 | `GET /api/tasks/{id}`，queued/running/done/failed；没有独立 cancelled/no_result 状态 |
| 取结果 | done 的 result.type=scrape、result.metadata_id；`GET /api/metadata/{metadata_id}` 返回 metadata、actor_ids 等详情，不能按模糊搜索拿第一条 |
| 无结果 | failed + outcomes；纯 no_usable_metadata 与网络、认证、HTTP 错误要区分；不能把所有 failed 都当无结果 |
| 取消 | `POST /api/tasks/batch`，`{"action":"cancel","task_ids":[id]}`；取消记为 failed，仍需查询最终状态 |
| 重启 | 源码显示 Amane 启动将遗留 running 标为 failed；本轮未做进程崩溃/重启实测，不自动重提任务 |
| 演员 | 元数据详情带 actor_ids；`GET /api/actors/{id}` 读取档案。自动演员刮削可能产生后继任务，因此专用验证实例关闭 auto_scrape |
| 设置 | `GET/PATCH /api/config`，为服务全局配置。读取结果可能包含敏感配置，不能把原始响应写诊断 |

## 本阶段代码

`AmaneApiClient.cs` 实现认证契约检测、单部番号提交、明确缓存控制、按任务 ID 轮询、读取对应元数据、准确 ID 取消及超时保留原 ID。没有自动重试 POST、新增调度器或缓存。

- 标准化现有 FC2 分隔形式，不做标题相似匹配；拒绝无数字/自由文本输入。
- 验证任务 type/id/payload.number、结果 metadata_id、元数据 id/number；进一步核对 raw 来源快照 number。因为 Amane upsert 的 metadata.number 可能只是输入回显，不能把该字段单独当作匹配证据。
- 保留 field_sources、raw、任务 outcomes 和包含 actor_ids 的详情；不以最后返回结果覆盖整条资料。
- done 但只有编号、没有可用字段时返回 no_result。来源失败与纯无结果分开；超时返回 timed_out 和原 TaskId。
- CancelAsync 表示提交了指定 ID 的取消请求，不表示任务已经终止；调用方必须查询实际结果。取消本地等待本身不会终止远端任务。
- 当前客户端尚未接入 DI、ProviderManager、Settings 或任何用户入口，因此不会因启用现有旧配置而调用 Amane。

## 25 个真实番号与 1 个无效协议对照

数据来源：只读读取用户此前导出的 `lmm-sync-tasks-readonly-20261017-222900.json`，抽取失败/无结果优先；另通过 SQLite URI `mode=ro` + query_only 从现有 Windows LMM 库读取两个 IsScraped 对照。没有写入原数据库，未读取完整媒体文件。

真实样本历史状态：Failed 19、NoResult 1、Blocked 2、Pending 1、PreviouslyScraped 2。无已完成任务可从该任务导出抽取，两个已刮削对照来自 2026-09-07 的 Windows 库，不冒充 NAS 当前已成功任务。

| 类型（按样本番号分组） | 数量 | 返回可用资料 |
|---|---:|---:|
| 普通有码/字母数字型候选 | 10 | 3 |
| FC2 | 8 | 2 |
| 素人 | 4 | 3 |
| 日期型无码候选 | 3 | 0 |
| 合计 | 25 | 8（32%） |

| 指标 | 原有刮削同条件重测 | 本机 Amane |
|---|---|---:|
| 返回可用资料 | 未取得，不能计算提升比例 | 8/25 |
| 标题非空 | 原任务导出没有字段快照 | 8/25 |
| 演员字段非空 | 未取得 | 3/25（不等于演员资料完整） |
| Poster 主候选可读取且具备图片文件头 | 未取得 | 7/25 |
| 封面主候选可读取且具备图片文件头 | 未取得 | 6/25 |
| 两种主候选均可读取 | 未取得 | 6/25 |
| 错误匹配 | 缺少独立人工/文件证据 | 自动编号/来源编号不一致 0；内容级误配尚未验收 |
| 平均端到端时间（含图片检查） | 未取得 | 6.67 秒 |

7 个历史失败/无结果候选此次返回了可用资料；这不能等同于“原有刮削成功率从 0 提升到 32%”。部分历史失败仅代表缺图片，原有标题/演员可能已经存在。只有拿到相同环境、相同输入、相同字段快照的原来源重测后才能给出严谨前后对比。

25 个真实样本最终为 done 8、no_result 8、failed 9。6 个 FC2 未取得结果，涉及 FC2PPVDB HTTP 526、freejavbt 网络超时及其他来源无资料；3 个日期型样本涉及网络失败和无资料。8 个纯无结果候选没有来源返回可用元数据。无效协议对照早期直接提交到隔离服务后失败、未自动重试；最终客户端额外在提交前拒绝该无数字输入。

返回可用来源：airav 2 次、javbus 3 次、mgstage 3 次、dmm 1 次、official 1 次（同片可多来源）。本轮不能证明 JavDB、JavLibrary、R18.dev 等当前可成功；没有将它们全部强制请求。R18.dev 需单独数据库配置，不是开箱可用 HTTP 抓取源。

## 缓存与任务实测

- 实际复用 IPX-991 后，DMM/JavBus/official 的 outcomes=cache_hit。
- 强制刷新 use_cache=[] 后上述站点 outcomes=ok，没有 cache_hit。
- 暂停隔离 worker 后重复提交同番号得到不同任务 ID（29、30）：Amane 单次提交不会自动按影片去重，只有 actor_scrape 具有现成互斥键。后续必须复用 LMM 原活动任务查重并持久保存远端 ID；网络不确定时不自动重发 POST。
- 精确取消两个排队测试 ID，affected=2，后续两项均 failed/已由用户取消；恢复 worker。没有取消其他任务。
- 对 8 个成功结果再次只读取任务和详情，使用最终来源编号校验通过；没有重刮全部样本。
- 上游 raw 快照复用没有发现 TTL 或逐站原始抓取时间字段；updated_at 是聚合记录更新时间，不能冒充每站原始获取时间。最小方案是明确显示任务检查时间、cache_hit 和来源，提供强制刷新；精确逐站时间/TTL 若为硬性验收项，需要上游 API 补足，不在 LMM 再建缓存系统。

## NAS 状态与后续边界

- 浏览器只读确认现有项目 `lmm-delete-nas-isolated-20261016`（停止），配置位置 `/vol1/1000/1/lmm-delete-isolated-20261016/docker-compose.yml`；正式 `localmediamanager` 仍运行。没有启动、停止或修改它们。
- 对用户提供的 `xuan1991@192.168.3.17:22` 只做一次 BatchMode、严格已知主机检查，返回 Permission denied(publickey,password)。未尝试密码，未改权限。
- 浏览器曾打开未提交的新项目草稿，用户要求复用现有环境后全部取消；没有创建文件夹、项目或容器。最终页面仍只有原有两个项目。
- NAS 独立 Amane 部署、同出口对比和 fnOS 验收阻塞。用户明确允许继续本地代码验证，本阶段不把该阻碍转嫁为操作正式项目。

后续最小实现：在现有统一 Settings 增加默认禁用的独立 Amane 配置；卡片原位替换；旧 MDC 配置与代码保留但不自动参与新来源；注册 Amane IMetadataProvider；映射到 ProviderMetadata，保留字段来源、演员身份和图片认证；调用原补缺/锁定/保存流程。复用既有任务记录远端 ID、处理取消与超时，禁止双重调度和全库自动重刮。NAS 验证及原来源同条件对比完成前不发布替换包。

## 验证与恢复

本地自动化：Amane 契约、旧 MDC 刮削与 ProviderEngine 专项；Web 类型检查/构建通过。最终测试数量见 CHANGE_LOG 本条。没有新增依赖、schema、版本修改、提交、安装包或正式部署；未启动安装版人工验收。

原始样本、结果、缓存/取消证据和开发探针保存在忽略目录 `artifacts/amane-feasibility-20261018`，不进入 Git。独立 Docker 命名卷保留，容器测试结束后停止，便于后续恢复验证。产品行为尚未切换，恢复当前阶段只需移除未注册客户端及其测试，不涉及数据库恢复。

Confidence：接口契约与本地结果 90%；全需求尚未验收，不具备正式 NAS 部署条件。
