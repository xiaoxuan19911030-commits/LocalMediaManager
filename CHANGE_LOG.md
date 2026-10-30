## 2026-10-25 - SMART-REPAIR-COUNTS-AND-MANUAL-IMAGE-PATH-AUDIT

- 只读查询当前 NAS `/api/smart-organization?limit=1`：资料不完整 1288、图片异常 1207、失败任务 5；用户截图的 1382/1220 是另一时点。图片问题列表的前 500 项均为缺少 Poster，首项也缺 Fanart；查询未创建任务或改写媒体。
- 现有修复计数基于影片尚缺实际资料/图片文件，不基于修复任务次数。`ImageRepairAssets.MissingRepairImagesAsync` 要求 Poster 与 Fanart 都有有效文件；仅补齐一个类型时同一影片仍计入异常。`SmartOrganizationReader.AddMetadataAsync` 要求番号、标题、日期、片商、演员、标签、Poster、Fanart、NFO 等完整条件，部分完成不会使该影片退出资料不完整。
- 候选源码的定向补全与图片修复会查询可用 Provider 并尝试替代图片地址；但现场已确认来源健康/路径问题和 HTTP 下载失败仍可能阻止落盘，不能把“任务结束”算作“修复成功”。已有人工 CSV 导入仅支持文字，明确拒绝 PosterUrl/FanartUrl；图片需使用详情上传。当前通用图片下载器允许绝对 URL 与重定向，尚无适用于不可信人工 URL 的地址范围校验，因此没有直接开放 CSV 图片 URL 下载。
- 本轮遵照用户“先不要构建”：未构建、安装、部署或批量执行修复。后续应以逐项来源/HTTP 错误与字段落盘结果验收，再决定是否新增受限的人工图片导入；保留原始影片、已有图片及用户数据。

## 2026-10-24 - REMOTE-BRIDGE-AUTHFIX-NAS-DEPLOY-20261024

- **部署**：已在 NAS Docker 项目 `localmediamanager` 中按原 Compose 流程停止并重新启动项目，仅将 `localmediamanager-server` 镜像从 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:2.0.0` 切换为导入的 `localmediamanager-server:2.0.0-authfix-20261024`。Remote Edge 仍为 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:2.0.0`。
- **候选物证据**：候选包 SHA256 `33D967CE755BE2E1DAB74CC4E33700438A7D3434D14BFBC69D57467B43801C03`；候选 DLL SHA256 `2696B3C59DA2B9C2C39D8561292A7A3F5714D29A5D5230D4478A1B60DDA48D83`；NAS 导入镜像标签 `2.0.0-authfix-20261024`，大小 655.56 MB；构建镜像 digest `sha256:1af020a9fd9c640aeb9e47dd115c4fd894a2f6486dbb26c0a7a09a3889449f9d`。
- **数据保护**：`/data`、`/models:ro`、`/cache`、`/run`、TLS `/certs:ro` 挂载及原数据库、媒体目录保持原配置；未删除、移动、重命名或覆盖原始影片文件。
- **服务验收**：NAS `/health` 返回 HTTP 200、version 2.0.0、database available/write enabled；Compose 恢复 7 个容器运行，Server 健康后 Remote Edge 启动。部署后匿名 `/health` 20 次 P50 6.43 ms/P95 7.56 ms；未认证 image-ticket 401 P50 6.75 ms/P95 20.37 ms（用于确认错误路径无数据库等待）。
- **LastUsedAt**：服务代码保留 30 秒原子限频；触碰改为后台 best-effort，异常被吞并且使用 `CancellationToken.None`，认证成功路径不再等待 SQLite 写入；服务退出时不创建无界重试/后台队列。
- **桌面端**：现有 Windows 客户端显示 `服务 2.0.0 已连接`，诊断面板连续显示 `/health` 4–9 ms。当前桌面缓存中的 access/refresh token 已过期，刷新接口返回 400，因此本轮没有伪造“已认证 Ticket P50/P95”；部署后认证图片的端到端对照需先在客户端重新配对/刷新设备后补测。未执行设备撤销，避免撤销当前唯一活动设备。
- **回滚**：未发现健康检查或容器启动回退；原 2.0.0 镜像仍保留在 NAS 本地镜像列表，可按原 Compose 将 Server 镜像恢复为 2.0.0。

## 2026-10-24 NAS/Windows 全面优化候选交付

- 批量同步、筛选同步、库同步及批量截图改为单事务创建任务；TaskLog 使用有界 detached enqueue，前台不再逐条等待日志提交。保持现有 Channels 容量、去重、取消和 SQLite schema。
- Remote 认证刷新增加 10 秒超时、最多 3 次退避重试，仅在明确无效/撤销凭据时清理本地凭据；网络/5xx 暂态错误保留凭据。
- ProductReader 兼容缺少 PartIndex 的旧库；ImageAssetWorkflow 兼容缺少 ImageType 的旧 Images 表，生产迁移路径不变。
- 验证：Bridge Release build 0 errors（3 个既有 TagCatalog nullable warnings）；TaskLogBatchWriter 16/16；MetadataSyncWorkflow 70/70；前端 TypeScript、Vite build 通过；针对 ProductReader/ImageAsset/NFO/Actor 锁恢复 34/34。
- 全量 Bridge 857 项：854 通过、3 失败，失败为现有迁移基线断言（schema 期望 23/迁移 28-30 与当前 31/32 不一致）及 G_LastMediaFileDeletion 既有行为，未因本轮改动新增失败。
- 真实 NAS：`https://192.168.3.17:47931` health 30 次 P50 6.64ms、P95 7.63ms，最高 147.22ms；新版 Windows 2.0.0 实际启动并确认服务 2.0.0 已连接，但本机 Remote refresh token 已失效，Dashboard/任务清理返回 401，故本轮未伪造 authenticated Ticket/海报 A/B 数据，也未撤销或覆盖用户数据。
- 候选包：Windows NSIS、fnOS FPK、Remote Bridge candidate zip，均只生成未自动部署；原始影片、收藏、评分及 NAS 数据库未删除/移动/重命名/覆盖。
- 追加现场健康复测：同一 Windows 主机直连 NAS `/health` 30 次 P50 5.71ms、P95 8.11ms、min 4.28ms、max 156.30ms；与此前 30 次 P50 6.64ms、P95 7.63ms 同量级，未观察到 Bridge 基础连接退化。

## 2026-10-24 候选版本号提升

- 因 fnOS 已安装 2.0.0，候选交付版本统一提升为 2.0.1，更新 VERSION、Tauri、fnOS manifest、Compose image tags；数据库与协议保持向后兼容。
- 生成 2.0.1 Windows NSIS、fnOS FPK 及 Docker image tar 候选包；仅生成未部署。
- 用户确认不需要 Remote 设备配对，原因是仅局域网自用；本轮不再推进配对或设备授权。此前创建的一次性请求已在 12:40 UTC 过期，未批准、未生成新设备凭据、未撤销现有设备。
- 2.0.1 候选：Windows NSIS SHA256 5D40C5B7DE072F0F7AC3A07D28B66B01317D5DEA6B516E89F0B2CED8592D6329；fnOS FPK SHA256 4F75C0CC6DBAB943331563FAB8AD879B4DD303A10CBF33921956717B445DEAC6；Docker image tar SHA256 075D40CDB9064B33278DAFFD72295558D5C3ED872433D4C07D43FA24EF0F4C79；Bridge zip SHA256 4ECE3C5AF2D498AAA3AD477CD551C118F9994C7DDD80DFCFE7CC005368E11A02。

## 2026-10-24 局域网访问控制替代设备配对

- Remote Edge 在代理前校验客户端为 RFC1918/本机/本地 IPv6 地址，清除客户端提供的内部标记，并给 Bridge 注入 `X-LMM-LAN-ACCESS`。fnOS Compose 仅将 47931 绑定 NAS 局域网地址，保留 HTTPS。
- Bridge 仅在显式 `LMM_REMOTE_LAN_MODE=1` 且收到 Edge 标记时跳过设备令牌查库。旧配对、刷新、设备管理接口在该模式统一返回 410；原有本机 `X-LMM-Session` 规则保留。
- Windows 客户端取消设备配对、Bearer 与刷新重试，启动时清理旧 DPAPI 设备令牌；设置页测试健康检查及实际受保护 API。
- 验证：前端 TypeScript/Vite 构建通过，Bridge 安全边界测试 30/30、Remote Edge 现有测试 7/7，Windows NSIS 2.0.1 重新构建成功。
- NAS 仍运行先前 2.0.0 服务，未执行正式部署；因此真实 NAS 图片 Ticket、海报、后台并发的改后指标尚不能填写。新 Server 镜像构建遭遇本机 Docker Desktop 500，必须在引擎恢复并重新生成镜像 tar 后才能将 FPK 视为可安装候选。早先 2.0.1 image tar 不含本次局域网改动，不可用于本次更新。
## 2026-10-29 - FNOS-RELEASE-2.1.3-PREPARATION

- 用户授权制作下一版本候选包，范围仅包含已核验的 fnOS 镜像拉取顺序修复、文件夹媒体库层级展示及非 Standard 媒体库排除元数据同步。
- 版本从 2.1.2 递增至 2.1.3；正式 Compose 继续使用 `pull_policy: never`，由 root lifecycle 控制器复用本地镜像并按需取得缺失层，避免应用中心在生命周期控制器前统一预拉取七个镜像。
- 本轮只生成并隔离验证 FPK 与完整七镜像 tar，不上传、不部署 NAS，不操作进行中的 2.1.2 更新，不修改数据库、媒体、图片、评分、收藏或标签。
- 待验证：构建产物、镜像版本与完整 Git revision、FPK 及镜像 tar 的发布门禁和 SHA-256；真实 fnOS 安装验收由用户手动安装后进行。


## 2026-10-29 - FNOS-RELEASE-2.1.3-PREPARATION

- 用户授权制作下一版本候选包，范围仅包含已核验的 fnOS 镜像拉取顺序修复、文件夹媒体库层级展示及非 Standard 媒体库排除元数据同步。
- 版本从 2.1.2 递增至 2.1.3；正式 Compose 继续使用 `pull_policy: never`，由 root lifecycle 控制器复用本地镜像并按需取得缺失层，避免应用中心在生命周期控制器前统一预拉取七个镜像。
- 本轮只生成并隔离验证 FPK 与完整七镜像 tar，不上传、不部署 NAS，不操作进行中的 2.1.2 更新，不修改数据库、媒体、图片、评分、收藏或标签。
- 待验证：构建产物、镜像版本与完整 Git revision、FPK 及镜像 tar 的发布门禁和 SHA-256；真实 fnOS 安装验收由用户手动安装后进行。
## 2026-10-30 - FNOS-LIFECYCLE-PREFLIGHT-REPAIR

- 核对 fnOS 生命周期后，将镜像门禁接入 `upgrade_init`/`install_init`，并让回调只消费门禁结果再进入 Compose reconcile；Compose 保持 `pull_policy: never`，不会在门禁前自行拉取。
- 镜像控制器按 Compose 精确标签和 `linux/amd64` 校验，复用本地镜像；缺失镜像只允许显式离线 tar 或显式注册表维护动作，失败写入原因并阻止升级，不删除镜像、网络、数据库、媒体或持久化卷。
- fnOS 真机证据：初始化脚本失败事件分别为 `1793297537` 与 `1793298373`；首个候选的 `IMAGE_PREPARE` 已完成（110ms/177ms），均未进入 `CONTAINER_RECONCILE`。失败根因是 root 初始化生成的标记位于 root 所有目录，包用户回调删除标记失败；第二次受控尝试同时暴露出外部预检 attestation 超过 20 分钟后被安全拒绝。
- 源码补丁允许包用户回调在标记不可删除时安全消费一次性结果，由下一次 root 初始化覆盖标记；不会放宽镜像精确标签、架构或时间校验。通过 Docker 内置 Python 重跑定向生命周期测试 8/8、镜像控制器测试 6/6，并完成 Python 编译检查。
- 本地构建候选 FPK r2 `artifacts/fnos-release-2.1.6-external-preflight-r2/localmediamanager-2.1.6.fpk` SHA-256 `3051CC7626822441017747C06410F147F6EE09BA91259E28C33DD6E47B8BF87F`；随后重新打包修复标记消费权限问题，r3 `artifacts/fnos-release-2.1.6-external-preflight-r3/localmediamanager-2.1.6.fpk` SHA-256 `57AC1141F88B3AA865D7258824EEA07966990847E54DB6058D32FC467643BEE8`，构建门禁通过，未部署 NAS。
- NAS 保持原应用登记 2.1.1，未形成运行中的 LMM Compose 容器；精确 2.1.6 七镜像已在本地，Compose 项目登记为 `created`。升级前数据库备份位于 `/vol1/@appdata/localmediamanager/data/data/backups/pre-lifecycle-fix-20261030/`，DB/WAL/SHM 均已核验存在。
- 最终受控验收：r3 FPK 已上传到 `/vol1/1000/1/localmediamanager-2.1.6.fpk`；CLI 的错误入口返回 10236“应用已存在”（99433–99438），随后改用 App Center 网页手动 FPK 流程进入了正确的 `update/task`。唯一一次正式升级于事件 99439 失败，fnOS 显示“执行脚本出错且原因未知”；`lifecycle-timing.json` 记录 `IMAGE_PREPARE=141ms`、总耗时 `214ms`、未进入 `CONTAINER_RECONCILE`。现场 `state.json` 为 `local-complete/external=true`，七个精确镜像标签齐全且时间窗有效；镜像标签未被清理，应用保持 2.1.1/stopped，Compose 为 `created`，没有运行中的 LMM 容器。
- 根因修复追加：`upgrade_init`/`install_init` 在镜像门禁成功后，若 fnOS root-owned 运行目录拒绝写入本地 marker，改为记录 fallback 并继续返回成功；回调继续校验新鲜的外部 `state.json`，因此不会把“镜像已准备好、可安全回调消费”误报成初始化失败，也不会放宽标签、架构或 20 分钟时效校验。NAS 未再次重试升级。
- 本地修复包 r4 已重新构建并通过 FPK 权限、内容和 Web revision 门禁：`artifacts/fnos-release-2.1.6-external-preflight-r4/localmediamanager-2.1.6.fpk`，SHA-256 `B59292243301D6EF8E5471BDE8AFDA7819DD6517503154947A476FFD179C5E8A`；未上传 NAS。
- r4 受控验收已执行且不再重试：fnOS 日志事件 `99440`（时间 `1793300580`）仍为“执行更新初始化脚本失败”，应用保持 2.1.1/stopped，Compose 保持 `created`，没有 LMM 运行容器，镜像标签和数据库备份未被清理。
- 新根因：`upgrade_init` 位于 fnOS 的“替换应用文件”之前，`TRIM_APPDEST` 此时仍指向旧 target；镜像控制器因此可能解析旧 Compose 的 `latest/2.0.9` 标签并安全拒绝，造成前置镜像准备与升级初始化失败同时出现。r5 修复让 init 优先解析当前 FPK 的 `cmd/../app/docker/docker-compose.yaml`，并通过 `LMM_COMPOSE_FILE` 传给镜像控制器；文件替换完成后的 callback 仍校验切换后的 target。这样前置检查针对新包，且不会提前修改旧 Compose 项目。
- 本地验证：生命周期门禁 `10/10`、镜像控制器 `6/6`；回归覆盖“旧 target + 新 FPK Compose”以及控制器实际收到新 Compose 路径。r5 FPK 内容、原生权限、Compose、七镜像和 Web revision 门禁均通过，产物 `artifacts/fnos-release-2.1.6-external-preflight-r5/localmediamanager-2.1.6.fpk`，SHA-256 `42C9717350C9D55FD1D36ED86A561DEDDB873D27952AEC26E65B4D378AE5AB03`。完整 release-preflight 最后被既有 native media regression 的 `server-bootstrap-failed` 单项阻断，与本次生命周期改动无关；r5 未上传 NAS，未再次正式升级。
- 在不触发 App Center 的前提下，已将 r5 上传到 `/vol1/1000/1/localmediamanager-2.1.6.fpk`；NAS 文件大小 `444637` 字节与本地产物一致。正式升级仍未执行。
- r5 远程 FPK dry-run 通过并确认 `2.1.1 → 2.1.6` 可升级、卷 1 可用；随后 CLI 的 `install-fpk` 正式入口被 fnOS 正确拒绝为“应用已存在”（事件 `99441`），因为该命令固定调用 install/task，不能代替手动 FPK 的 update/task。没有执行生命周期脚本、没有替换包文件，也没有改变 Compose、镜像或数据；因此未把这次拒绝计入新的升级盲试。


## 2026-10-30 — FNOS-RELEASE-GATE-STALE-SERVER-TEST

- **证据：** 2.1.7 release preflight 的 fnOS media authorization regression 为 49 项中 1 项失败，失败项是 `test_stopped_or_disabled_never_starts_server`，实际控制器已按已确认的 stale release Server 恢复逻辑执行项目 bootstrap。
- **处理：** 将旧测试拆分为“非当前 Release 镜像的 stopped Server 不启动”和“当前 Release 镜像的 stale Server 可恢复”，新增断言确保 `/data` 挂载保持不变、最终状态为 `synchronized`；没有放宽数据挂载保护。
- **验证：** fnOS media authorization regression 50/50 PASS；shell 行尾检查 PASS。2.1.7 产物需以新的完整 revision 重新构建。

## 2026-10-30 — FNOS-STATUS-NONROOT-UI-2.1.8

- **证据：** 2.1.7 安装后 Server、Remote Edge 和其余 Compose 容器持续 healthy，但 fnOS App Center 在启用后把应用状态变为 `start` 并隐藏入口；普通包用户执行 `cmd/main status` 时无法访问 Docker，旧逻辑将容器查询失败当作退出。
- **处理：** 非 root `status` 改为读取同一生命周期 `enabled/stopped` 标记并保持只读；root `status` 继续执行 Docker 核验和 staged 消费。这样包用户轮询不会误报退出，root 仍负责真实容器状态。
- **验证：** 目标逻辑已静态核对；2.1.8 需完成 Linux 容器专项回归、FPK/tar 门禁及 fnOS 真机复验。
