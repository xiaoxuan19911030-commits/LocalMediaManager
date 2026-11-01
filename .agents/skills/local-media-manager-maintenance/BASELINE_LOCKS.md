# 已完成基线保护清单

## 后台结果缓冲与主库单写入口

- 状态：已实现；发布后仍需真机持续观察。
- 保护范围：后台元数据结果必须先进入有界、可恢复的 `BackgroundBuffer.db`，再经 `MainWriter` 以短事务合并主库；前台请求不经过后台缓冲，后台结果不得覆盖用户更新。
- 允许修改条件：仅为已证实的 SQLite 锁竞争、结果丢失或冲突保护问题；不得拆分为每任务独立数据库，不得把网络、图片或文件 IO 放入主库事务。
- 回归要求：缓冲队列有界并支持重启恢复；主库写入串行且服从 P0/P1/P2 优先级；后台 busy 时退避，不形成 `database is locked` 风暴；用户数据、收藏、评分、媒体路径和设置保持不变。
- 关联记录：CHANGE_LOG.md「SQLITE-FOREGROUND-PRIORITY-RELEASE-1.3.1」。

## SQLite 与后台任务的用户前台优先级

- 状态：已实现并通过本地隔离回归；真实 fnOS 导航/保存体验仍须用户安装后单独验收。
- 保护范围：所有用户主动 API（首页、影片墙、收藏、标签、演员、导演、系列、搜索/筛选、媒体库、设置、统计/状态、保存、评分和收藏等）属于 P0，优先级高于自动刮削、元数据同步/补全/修复、截图/图片生成、图片缓存、文件整理、安全删除及其他 P2 维护任务。后台可以延迟、暂停或积压，但不得造成导航、读取或保存明显卡顿。
- 实现边界：前台请求通过统一活跃窗口协调；P2 worker 默认低并发，能串行则串行；领取任务前必须让路；`SQLITE_BUSY/LOCKED` 时必须释放当前事务/连接并进行有上限的退避，不得高频争锁或刷屏。数据库事务不得跨网络、图片处理、文件扫描、长时间计算或无关 await。
- 允许修改条件：仅为经证实的并发/可用性问题；不得删除或重建数据库、清空用户数据、永久禁用后台能力、单纯拉长前端超时或无限延长 SQLite busy timeout。
- 回归要求：后台 worker 并发运行时，连续导航、影片墙、搜索/筛选、媒体库读取/保存、设置保存、评分/收藏等 P0 操作必须持续可用；制造 SQLite 锁时后台应退避而非异常风暴；无锁时性能不得明显退化；检查日志不得持续刷 `database is locked`。本地回归不能代替真实 fnOS 体验验收。
- 关联记录：CHANGE_LOG.md「SQLITE-FOREGROUND-PRIORITY」。

## fnOS 授权媒体目录映射

- **2026-11-01 范围收窄（用户授权）：** 控制器不再执行全项目 bootstrap、短名容器接管或删除 created 容器；root status 的 staged 消费保留，但其失败不改变 status 返回值。授权解析、`/media-roots` 可写挂载与 Server/Gateway 受控重建规则不变。

- 状态：已实现并通过隔离专项回归；真机结果须在用户手动安装后单独验收。
- 保护范围：fnOS 实际授权媒体目录必须映射为 `/media`（ReadOnly=false），以支持用户明确确认的文件操作；扫描、同步、截图及其他后台自动任务不得修改原始影片。未授权允许应用启动但必须明确未授权，不得创建应用自身 media 目录的假回退挂载。
- 允许修改条件：涉及 `TRIM_DATA_ACCESSIBLE_PATHS`、`/media`、fnOS 授权及 Compose media volume 必须明确授权；保留用户数据与其他受保护模块。
- 回归要求：执行 FNOS_RUNBOOK.md 定义的 `fnOS media authorization regression` 六类场景，核验实际 Source、Destination、ReadOnly 与 API；失败或证据缺失禁止发布。
- 关联记录：CHANGE_LOG.md「FNOS-MEDIA-AUTH-FALLBACK」。

- 应用顺序验证：授权状态缓存和生成 Compose 不等于运行容器已生效；必须覆盖容器先创建、回调后写入，以及更换/取消授权的实际 Mount/API。根目录内新增子目录应直接可见，不应重新授权或重建。不得用手工正确 bind 或普通 restart 冒充更新验证；参见 `FNOS-MEDIA-AUTH-APPLY-ORDER`。

- 持久化来源：由 `media_auth_controller.py` 这一唯一真源通过 fnOS 官方 `trim.file.getSharedAccessibleFolders` 读取当前授权，并原子更新 `${TRIM_PKGVAR}/run/fnos-authorized-media-path`。无短期 token 或 socket/API 临时失败时保留并使用最后一次成功的官方授权路径；只有官方 API 成功且明确返回空授权时才清除。不得永久信任一次性环境变量、把临时失败误判为取消授权、产生假挂载，或引入第二套独立 resolver。
- 已批准同步实现的安全边界：普通查询降权，root 仅控制固定 Server 媒体映射与固定 Gateway 刷新；cmd 控制器/模板必须 root 保护，禁止执行应用可写 YAML、改用户 Docker 权限、改其他持久挂载或自动回滚。此条保护用户指定的约束，不表示新实现已获真机验收。

- 运行态应用基线：授权状态变化后，仅生成正确 Compose 不算完成；实际运行容器必须自动 reconcile 到相同状态。仅在 Server 实际 Mount/环境与最终 Compose 不一致时，按固定项目参数强制重建 Server；Server healthy 后，如 Gateway 原本运行，再强制重建并等待 Gateway 恢复。无变化不得重建；不得依赖用户手工 `force-recreate`。不得重建 Remote Edge、删除 Volume 或触碰 `/data`、数据库、媒体、TLS。
- 生命周期闭环基线：package 用户 callback 因无 Docker 权限产生的 staged 状态，必须由升级后确定存在的 root `cmd/main status` 精确消费；普通/非 root status 仍只读，只有 `staged-docker-unavailable` 或 `staged-awaiting-platform-start` 才允许进入现有 privileged reconcile。Docker/Server/平台暂未就绪必须保留 staged 供下一次 root status 重试，不得写永久 failure；实际 Compose、挂载保护、重建、健康检查或镜像安全失败必须写明确 failure。消费成功必须 `synchronized`，禁止依赖未发生的 main start 或让 staged 永久无人消费；后续 status 轮询不得重复重建已同步容器。

## fnOS Web 媒体目录选择分流

- 状态：已恢复，长期保护
- 保护范围：媒体库“选择媒体文件夹”固定打开 LMM 深色 `MediaDirectoryBrowser`，以 `/media` 为根浏览、展开和选择子目录；该流程禁止调用 fnOS 白色系统授权选择器或 fallback。未授权时仅在页面提示“媒体目录未授权，请先到 fnOS 应用设置中授权媒体目录。”；其他错误显示真实错误。
- 允许修改条件：仅为明确的媒体目录选择回归修复，并保持 fnOS 授权路径 → `/media` 的受控可写映射、数据库和媒体数据不变。
- 回归要求：已授权只显示黑色 LMM 选择器；未授权显示提示且不弹白色界面；API 异常显示真实错误且不弹白色界面；子目录可展开、选择并应用；重启、升级、Compose 重建后分流保持不变。
- 关联记录：CHANGE_LOG.md「FNOS-MEDIA-PICKER-ROUTING」。

## fnOS 刮削服务网络与发布结构

- **2026-11-01 用户重新授权变更：** 刮削服务（MetaTube、scraper-proxy、xray-egress）及 Amane 已改为独立部署并移出 LMM 安装包；本条下列包内网络与服务结构不再适用于 LMM FPK，仅作为历史记录。LMM 通过设置项地址调用外部服务，外部服务异常不得影响核心启动。关联：CHANGE_LOG「FNOS-INSTALL-UPGRADE-SOURCE-FIX」。

- 状态：源码集成与 fnOS 隔离链路已验收；正式 Compose 部署仍待后续用户授权
- 保护范围：Server 使用内部 DNS `metatube:8080`；JavBus/外部图片使用标准 HTTP forward-proxy `scraper-proxy:17890`。MetaTube/Xray 仅加入 `scraper-proxy-net`；scraper-proxy 同时加入该网络与 Server 已有的项目 default 私网，以兼容原地升级保留旧 Server 网络集合的运行态。共享私网不改变按请求启用代理的语义；不得写死容器 IP，不得改变 `/media` 挂载或主数据目录。
- 允许修改条件：仅为已证实的刮削服务缺失、协议不匹配或网络连通性问题，并须重新核对镜像来源、端口和持久目录。
- 回归要求：Compose 同时定义两个 service；Server 可解析并连接两者；MetaTube/JavBus 设置检测通过；容器重建后 DNS 仍有效；MetaTube 数据位于 `${TRIM_PKGVAR}` 应用私有目录；FPK 不嵌入镜像。
- 诊断与性能边界：MetaTube Docker 诊断必须使用 `LMM_DOCKER_PROVIDER_METATUBE_URL` 的同一 URL 完成 DNS/TCP/HTTP，并以经镜像验证的根服务信息端点判断容器可达；明确的 HTTP 404 不得覆盖已经成功的 DNS/TCP/HTTP 服务响应而误报容器离线，5xx/timeout/连接失败仍必须失败。`127.0.0.1:5800`/`9207` 仅属于 MDC-NG 历史兼容配置。影片墙 crop 请求须有界聚合、MovieId 去重和并发 ticket 合并。
- 外网出口边界：MetaTube 外部 Provider 与 Server 的 JavBus/外部图片流量必须共用 `scraper-proxy` 的固定 `xray-egress:18080` parent；Squid 必须 fail-closed、禁止 DIRECT，缺配置或无效配置不得回退 NAS 本地公网。内部服务名必须由 `NO_PROXY` 保持 Docker 直连。
- 上游协议边界：当前正式入口为 Squid-compatible HTTP/HTTPS parent；经用户明确批准，VLESS+REALITY Japan-Tokyo 仅可通过 Compose 管理的 Docker bridge 上的 `xray-egress`（Xray-core 26.9.9）转换为本地 HTTP parent。Xray 节点配置只从 `${TRIM_PKGVAR}/scraper/egress/node.yaml` 读取，禁止进入源码、Git、FPK、镜像和日志；Xray、Squid、MetaTube 均不得开放宿主机端口。其他 SOCKS5、VLESS、Trojan 或 Clash 订阅适配器不得自行添加。
- 关联记录：CHANGE_LOG.md「SCRAPER-SERVICES-COMPOSE-PERFORMANCE」「FNOS-SCRAPER-UPSTREAM-ENFORCEMENT」。

## Remote Edge TLS 持久凭据保护

- 状态：用户明确要求，长期保护。
- 保护范围：TLS 持久目录、Edge 证书和私钥及对应 CA 备份；卸载、重装、升级或运行层重建不得将其作为临时数据删除。
- 允许修改条件：用户明确授权证书恢复或轮换；优先恢复原凭据，私钥不进入源码、Git、FPK、镜像或日志。
- 回归要求：证书/私钥匹配、SAN 与访问地址一致、有效期和客户端 CA 信任正确；本机验证不代替 NAS 启动验收。
- 关联记录：CHANGE_LOG.md「REMOTE-EDGE-TLS-MISSING」。

本文件用于保护用户已经确认正常或已经验收的功能。登记在此处的功能默认冻结：未经用户明确授权，不得修改其行为、数据流程、页面结构、交互、样式或相关依赖。发现疑似问题时先记录证据并请求授权，不得顺手修复或重构。

## 使用规则

- 只有用户明确确认完成或验收后，才能新增基线条目。
- 修改前必须检查本文件；任务范围未明确包含已锁定区域时，视为禁止修改。
- 新需求若确实需要触碰已锁定区域，必须说明原因、影响和回退方式，重新取得用户明确授权。
- 修改后必须验证新功能和基线条目中的原有行为；验证失败时停止部署并报告。
- 本文件只记录长期保护边界，不记录临时版本号、Commit、测试输出或某次运行结果。

## 基线条目模板

```markdown
## <功能或模块>

- 状态：已完成 / 已验收 / 暂时冻结
- 保护范围：<不可随意改变的行为、数据和交互>
- 允许修改条件：<必须满足的业务原因和用户授权>
- 回归要求：<修改后必须验证的原有功能>
- 关联记录：<CHANGE_LOG.md 中的问题或更新标识>
```

## 通用保护边界

以下内容只要被用户确认完成，就自动适用本文件的保护规则：

- 用户数据及其保存、迁移和恢复流程；
- 已验收的页面、导航、详情、播放和返回流程；
- 已验收的影片墙、设置、任务和搜索交互；
- 已验收的 Desktop、Web、Bridge、Docker、fnOS 和发布部署流程。

## Remote 未认证恢复入口

- 状态：已完成，长期保护
- 保护范围：Remote 未认证、凭据丢失或服务暂时不可达时，Windows 设置页必须仍显示运行模式、Remote 地址、切换 Local 和重新配对入口；不得用认证失败遮蔽恢复操作。
- 允许修改条件：仅为明确的可恢复性问题，并保持现有 Device Auth、DPAPI、Access/Refresh 和 Remote Edge 协议不变。
- 回归要求：缺失凭据时设置页可打开、可切 Local、可修改地址、可重新配对；配对成功后凭据恢复且 Remote 立即可用。
- 关联记录：CHANGE_LOG.md「Remote 未认证阻断 Windows 设置恢复入口」

## fnOS 手动镜像导入与 FPK 升级流程

- **2026-11-01 用户重新授权变更：** 合并镜像 tar 改为精确包含三个核心镜像（Server、nginx Gateway、Remote Edge）；Compose 使用 `pull_policy: never`；生命周期中不存在 Registry 拉取或离线加载。下文“七个 tag”“pull_policy: missing”为历史表述。

- 状态：用户确认，长期保护
- 保护范围：fnOS 正式发布同时交付完整合并镜像 tar 与 FPK；tar 精确覆盖当前 Compose 所需全部唯一镜像（目前七个 tag），Server/Remote Edge 使用同一 Release 的完整 Git revision。Codex 只负责构建、校验和交付产物，不自动操作 fnOS 上传。用户先手动导入镜像 tar，再手动上传 FPK 原地升级；FPK 不内置镜像，lifecycle 不执行 `docker load`，GHCR 不是离线安装前置条件。
- Registry/离线标签基线：Compose 固定可加载镜像 tag 并使用 `pull_policy: missing`；禁止浮动 `latest`。当前 MetaTube=`ghcr.io/metatube-community/metatube-server:1.4.0`、Squid=`ubuntu/squid:6.6-24.04_beta`、Xray=`teddysun/xray:26.9.9`。
- 允许修改条件：仅在用户明确要求变更 fnOS 正式发布方式，并重新确认镜像分发、数据保护和失败边界后。
- 回归要求：全部 Compose 镜像 tag 与合并 tar 精确一致；Server/Remote Edge tag 与完整 revision 一致；合并 tar/FPK SHA-256、Image ID 和门禁结果可核验；安装流程不修改 `/data`、`/media`、数据库或用户数据。
- 关联记录：CHANGE_LOG.md「fnOS 正式发布改为手动导入合并镜像 tar」
- Registry 分层拉取目前仅为候选路径：在用户另行授权且通过目标 fnOS 的认证、全部镜像拉取、离线 tar 回退、失败保留旧容器/数据卷和原地升级回归前，正式交付仍要求完整镜像 tar＋FPK，并由用户先手动导入镜像 tar。
