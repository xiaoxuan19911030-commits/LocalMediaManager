## 2026-11-02 - NAS 独立刮削服务现场核验

- **现场证据：** fnOS Docker 只读检查确认 `metatube-official` 发布 `5801 -> 8080`，`amane-official` 发布 `5800 -> 8000`；两者健康接口分别返回 MetaTube `v1.4.0-c0e053f` 和 Amane `0.24.1`。`nas-public-xray` 运行于 `nas-public-proxy-net`，健康检查通过但没有宿主端口；MetaTube/Amane 通过同一共享网络使用 `nas-public-xray:17890/17891`。
- **现有配置：** LMM 原设置为 MetaTube `127.0.0.1:8080`、Amane `amane:8000`，均不适合当前独立部署。已在 fnOS LMM 设置中保存 MetaTube `192.168.3.17:5801` 和 Amane `192.168.3.17:5800`，保留原 Amane Token；未启用 Amane、未修改 Xray 凭据或独立 Compose。
- **阻塞根因：** LMM Server 仅连接 `localmediamanager_default`（`172.19.0.0/16`），独立服务连接 `nas-public-proxy-net`（`172.24.0.0/16`）；LMM 现场检测仍返回 MetaTube 不可用。需要明确授权后才能连接现有外部网络或为独立 Xray 增加宿主端口，当前未执行任何网络结构变更。
- **未完成：** LMM 内实际 MetaTube 搜索/刮削、Amane 认证任务和 Xray 代理出口尚未通过；核心服务、独立服务均未停止、重建、升级或删除。

## 2026-11-02 - 独立服务网络持久化与 Amane 0.24 兼容

- **源代码修复：** `AmaneApiClient` 在旧的 `/openapi.json` 返回 404 时回退到 Amane 0.24.x 使用的 `/api/openapi.json`；已有健康、认证和任务契约校验保持不变。
- **fnOS Compose：** Server 服务声明现有外部网络 `nas-public-proxy-net`，并同步到 `fnos/cmd/media-auth.compose.yaml`；Gateway、Remote Edge 及独立 MetaTube、Amane、Xray 服务均未加入 LMM 项目。
- **现场验证：** 只读检查确认 Server 同时位于 `localmediamanager_default` 与 `nas-public-proxy-net` 且保持 healthy；MetaTube 检测显示“已连接”，手动代理地址保存为 `http://nas-public-xray:17890`。当前部署的 2.3.8 尚未包含上述源码兼容补丁和 Compose 持久化声明，需随后续正式包验证 App Center 重建/升级行为。
- **测试：** AmaneApiClient、AmaneProvider、ProviderHttpClients 定向测试 34/34 通过。

## 2026-11-02 - 独立刮削服务代理链路审查

- **调查结论：** MetaTube 已通过现有 `metadata.metatube.baseUrl` 调用；Xray 代理入口由 `metadata.network.proxyMode/proxyUrl` 和 `ProviderHttpClients` 控制，LMM Compose 未重新包含 MetaTube、Amane 或 Xray。当前环境没有可用 `trim-cli`，NAS 上三个服务的实际地址、端口、Token 与代理出口未能只读核验。
- **确认缺陷：** 生产 `AmaneProvider` 使用默认 `IHttpClientFactory` 时没有读取统一 Provider Network 设置，Amane 主任务/状态请求可能绕过已配置的 HTTP 代理。
- **处理：** 保留测试注入的 HttpClient 工厂；生产回退改用 `ProviderHttpClients.Create(..., settings.NetworkSettings)`，使 Amane 与 MetaTube/JavBus 共用现有代理配置。未修改 Compose、独立服务、数据库、媒体或安装升级脚本。
- **验证：** Bridge 定向 Amane/Amane API/ProviderHttpClients 测试 33/33 通过；仅有既有 TagCatalog nullable warnings 和测试分析器提示。NAS 真机连接、实际 Amane 任务、MetaTube 刮削及 Xray 出口仍待具备 fnOS 只读管理通道后验证。

## 2026-11-02 - WebView 启动诊断与目录选择恢复

- **根因：** fnOS 启动阶段的临时 HTTP 502 连续达到阈值后调用 `show(true)`，把诊断状态永久标记为 fatal；后续 API 恢复 200 时未清除该状态，`SENTINEL_HIDE_RESULT` 因 `fatal=true` 保留遮罩，遮挡设置页的备份目录和媒体资源目录按钮。
- **处理：** 临时 5xx 只显示诊断，不升级为 fatal；收到成功响应后重置暂态失败计数，并在 React 根节点已渲染时执行 Sentinel 隐藏。同步修正构建入口 `public/webview-bootstrap.js`，避免正式 Web 资源仍打包旧逻辑。真正的网络异常、脚本错误和未处理异常仍保留 fatal 诊断。
- **范围：** 仅修改 `fnos/app/docker/web/webview-bootstrap.js`，未修改 fnOS 安装、升级、Compose 或数据目录逻辑。
- **验证：** `node --check fnos/app/docker/web/webview-bootstrap.js`、`pnpm exec tsc --noEmit`、`pnpm test:web-media-directory` 通过。

## 2026-11-01 - 2.3.2 FNOS 目录选择与 Remote Edge 启动修复候选

- **目录选择根因：** fnOS `pickSharedFile` 只用于新增共享授权；已授权的读写目录在系统选择器中显示为灰色，不能重复授权。媒体库在容器内应复用 `/media-roots` 的受控挂载。`MediaDirectoryBrowser` 原先还把 `LMM_MEDIA_AUTHORIZED=0` 当成唯一拒绝条件，生命周期标记短暂滞后时会把已授权目录误报为未授权。
- **处理：** 媒体库浏览器改为以受控宿主到容器映射和实际 `/media-roots` 目录为准，允许复用已有授权；未授权仍明确提示，未挂载仍明确提示。备份目录保存复用同一写入探针，并显示“备份目录不可写”，媒体资源原有写入校验保留。没有新增页面、没有再次调用灰色目录授权、没有迁移数据。
- **Remote Edge 根因：** `entrypoint.sh` 在缺少证书时会生成 `/certs/edge.crt` 与 `/certs/edge.key`，而 2.3.2 两份 Compose 将 `${TRIM_PKGVAR}/tls` 以只读方式挂载到 `/certs`，缺证书时会以退出码 1 重启。两份受信模板现改为可写的 fnOS 管理 TLS 持久目录，证书生成后保持在该目录。
- **验证范围：** SettingsSaveCoordinator 定向测试 38/38、Web 媒体目录测试 4/4、两份 Compose 字节一致且 TLS 挂载为可写、`git diff --check` 通过。未连接 NAS、未读取或修改 NAS 容器/数据；当前 2.3.2 安装包尚未重建，需后续递增版本后再发布。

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
- 2.2.2 fnOS 安装回调修复：首次安装时 Docker Compose 可能仍在创建容器，`install_callback` 不再因一次暂时性的刷新失败返回非零并触发 App Center 回滚；改为记录 deferred 并由后续 start/status 生命周期重试。保持原有轻量安装流程、数据目录与镜像导入方式不变。
- 2.2.2 fnOS 配置回调同样容忍 Docker 启动窗口内的暂时性刷新失败，记录 deferred 并交给后续生命周期重试，避免 App Center 把安装标记为回调异常。
- 2.2.2 fnOS 启动容错：scraper-proxy 不再硬依赖可选的 xray-egress 健康检查；缺少私有节点配置时主服务、网关和远程边缘仍可启动，代理功能待配置后自动恢复。
- 2.2.2 fnOS 网关增加固定备用访问端口 47832，应用中心入口异常时仍可通过 NAS 地址直接打开界面。

## 2026-10-31 - FNOS-COMPOSE-MANUAL-SERVER-TAKEOVER

- **当前证据：** fnOS 现场存在名为 `localmediamanager-server` 的手工 Server 容器，但没有 Compose project/service 标签；App Center 依赖图因此报告缺少 `localmediamanager-server`，入口出现 Not Found。
- **根因与处理：** media authorization reconcile 仅按 Compose 标签查找服务，无法接管该短名容器。新增受限接管路径：只识别精确短名，核对当前 Release 镜像、`/data` 到应用私有 data 的 bind，以及所有非媒体挂载与可信 Compose 一致；核对通过后 stop/rm 该容器（不使用 `-v`/volumes），再仅通过 Compose 重建 Server 服务，使 fnOS 能重新登记服务。任何镜像、持久数据或其他挂载不一致均拒绝操作。
- **验证状态：** 已完成源码静态审阅与受控单元测试用例编写；尚未构建 FPK 或操作 NAS。部署前需完成 Linux Python 测试、FPK 原生权限/内容门禁及真机入口与数据验收。

## 2026-11-01 - NAS XRAY-SHADOWSOCKS-RUNTIME-FIX

- NAS 私有节点为 Shadowsocks，而旧 xray 入口只支持 VLESS Reality，导致 xray-egress 退出码 23。入口脚本增加受控 Shadowsocks 生成路径，凭据仍只读取 NAS 私有 node.yaml；保留旧入口副本后完成现场替换。
- 现场重启后 Xray healthy、scraper-proxy running，Compose 七个服务均运行；Server/Gateway/Remote Edge/Amane/MetaTube 保持健康。未修改数据库、WAL/SHM、媒体、收藏、评分或标签。
- 10 月 27 日数据库备份在 NAS 当前可见路径中未找到；当前主库 749568 字节，UI/API 仍为 0 影片/媒体库/收藏/播放，等待用户自行恢复数据库后再做前后核对。

## 2026-11-01 - DESKTOP-BACKUP-READONLY-VERIFICATION

- 在桌面发现 `lmm-backup-20261027-100024.zip`，只读解包核验；备份版本 2.0.6，数据库 87,453,696 字节、SchemaVersion 32，包含 2513 部影片、1 个媒体库、2 个目录、396 个收藏、604 个评分状态、155 个播放状态、35 个标签和 1178 条影片标签关联。
- 未将该备份上传、覆盖或恢复到 NAS；当前主库仍保持 749568 字节，等待用户自行执行受控恢复后做前后核对。

## 2026-11-01 - NAS-RESTORED-DATABASE-RESTART-VERIFICATION

- 用户已将桌面备份恢复到 NAS；原 749568 字节主库保留为 `LocalMediaManager.db.before-restore`，当前实际主库 87,453,696 字节，Server 仍绑定 `/vol1/@appdata/localmediamanager/data:/data`。
- 真机网页核对：服务 2.2.2 已连接，影片墙 2512 部，收藏 537 部，播放记录 155 部；影片详情和播放入口可见，任务中心与设置页可打开。
- 受控应用重启后七个 Compose 容器均运行，Server/Gateway/Remote Edge/Amane 健康，Xray healthy 且重启次数 0；三个授权目录仍可在选择器中列出。未执行同步、截图生成、扫描或媒体库修改。
- 当前备份中的媒体库定义显示为离线，待用户后续更换存储文件夹时再重新指向目录；不在本轮自动修复。

## 2026-11-01 — 媒体库旧根修复核对与取消扫描事件

- 将媒体库 1 的两个目录更新为当前 fnOS 授权挂载：`/media-roots/3ed0fb153c36/data` 与 `/media-roots/089f6619d387/电影`；API 返回保存成功，库当前状态为 Online。
- 发现历史 `MediaFiles` 中仍有旧根 `/media-roots/5da85c9b25dd/ca-ES/data`。旧根对应宿主 `/vol1/1000/bcbcbcbc`，新根对应 `/vol1/1000/bcbcbcbc/ca-ES`；不能仅凭库 Online 判断全部路径已修复。
- 曾误启动一次 `POST /api/libraries/1/scan`（task 19216，`autoSync=false`），随后立即取消。任务已处理 2388 项并记录为 Relink；未执行元数据同步。当前再次核对：仪表盘影片 2512、收藏 537、播放记录 155、标签 35，媒体库缺失文件 0；仍需后续受控处理残留旧根，不得再启动扫描。
- 已创建并验证数据库备份：`/data/data/backups/lmm-backup-20261031-181114.zip`，20,056,046 bytes，包含 `database/LocalMediaManager.db`，验证 valid=true。未删除旧数据库或媒体文件。

## 2026-11-01 — 2.3.0 发行预检暂停

- 按版本规则将源码版本统一为 2.3.0，构建了 FPK 和七镜像离线 tar；Server/Remote Edge 使用完整 revision `1574ed7b45bca8b118f9cc9d66d1b167362603e7`，FPK 与镜像 tar 均未上传 NAS。
- FPK 构建、镜像 tar 内容校验、Compose 镜像/挂载预检及本地 53 项媒体控制器回归通过；完整发行预检在 `fnos_native_media_integration.py` 的 `PRIVILEGED_STATUS_DEFERRED_WITHOUT_SERVER` 检查失败，测试 fixture 已保留，未绕过门禁。
- 因新包尚未完成全部发行门禁，未安装 2.3.0，也未开始独立数据目录复制或挂载切换。现有 NAS 仍保持 2.2.2 和已验证数据状态。

## 2026-11-01 — 增量路径 Relink 完成但保留 6 条旧主媒体

- 在已验证数据库备份后执行 `POST /api/libraries/1/scan`，参数 `fullScan=false`、`autoSync=false`；任务 19217 于 03:25:41–03:26:41 完成 2657/2657，日志显示新增/恢复 24、跳过 2633、失败 0，未执行元数据同步。
- 真机核对：仪表盘影片 2513、收藏 537、播放记录 155、标签 35、媒体库缺失文件 0；媒体文件总数 2538。6 部影片仍保留旧根媒体记录且旧记录仍是主媒体，直接播放返回无可播放主文件；当前不满足新版安装门槛。
- Server 已重新启动并健康，临时修复容器已移除；未移动原始影片、未删除数据库或旧媒体记录。


### 2026-11-01 03:52 — Final old-primary playback repair
- After the controlled scan, six movies still had old primary media rows. Five were switched to existing readable duplicates; movie 25 had a stale duplicate under the third mount, so its primary row was transactionally updated to the verified existing path under `/media-roots/3ed0fb153c36/data/已命名电影/...`.
- SQLite integrity check passed. Counts remain 2513 movies, 537 rated/favorite records, 155 played records, and 35 tags. All six movie-level play-source endpoints and stream HEAD checks returned 200 OK.
- Runtime remains 2.2.2. The independent persistence copy is staged at `/vol1/1000/LocalMediaManagerData/data/` and has not replaced the live mount. Version 2.3.0 remains blocked by native preflight failure `PRIVILEGED_STATUS_DEFERRED_WITHOUT_SERVER`; no upgrade was attempted.

## 2026-11-01 - FNOS-INSTALL-UPGRADE-SOURCE-FIX (2.3.1 source)

- fnOS 安装包精简为 Server、Gateway、Remote Edge 三个核心服务；Amane、MetaTube、公共代理独立部署。生命周期不再拉取/加载/扫描镜像、不再重建整个项目或接管容器；新增只读 /data 来源守卫与 Server 数据身份保护；发布门禁要求干净工作树、未用过的版本号、单一 Compose 来源与锁定 FFmpeg 运行层。详见维护规范 CHANGE_LOG 同名条目。未构建、未部署。

## 2026-11-01 - 2.3.1 发布前回归修复

- 授权范围：本次 2.3.1 发布前验收；不升级 NAS、不清理 NAS 容器、不登记已发布版本。
- 证据：旧版迁移测试库没有 `Libraries.IsFolder` 时，手动同步入口仍直接引用该列；备份清单未明确列出 favorites；迁移 runner 已定义“确认升级即创建可验证回滚快照”，对应测试仍期待无备份。
- 处理：同步入口和批量入口在查询前检测 `IsFolder`，旧库按 `LibraryType` 兼容；备份清单明确包含 favorites；迁移测试改为验证无待迁移时仍生成并存在已验证备份。
- 验证：新增 fnOS 数据来源/身份/控制器测试在隔离 Python 容器中 65/65 通过；Bridge 定向回归待重新运行。NAS 数据和容器未改动。
## 2026-11-01 — STORAGE-DIRECTORY-BACKUP-SETTING

- **授权与范围：** 用户明确要求只完善现有媒体资源存储目录显示/选择、备份目录选择与持久化，以及本地 fnOS 媒体授权回归；不执行数据库、图片或历史备份迁移，不修改 NAS 生产数据或现有容器。
- **变更：** `dataBackup.backupDirectory` 纳入 Unified Settings 单事务保存；空值继续使用原数据目录下的 `backups`，自定义目录仅影响后续新建/上传/恢复计划文件，既有备份原位置保留。Web/fnOS 媒体资源设置显示 Server 实际容器路径，不伪造宿主 NAS 路径或 Docker 挂载切换；桌面继续复用现有文件夹选择器。
- **验证：** Web 构建通过；Bridge 全量测试 961/961；SettingsSaveCoordinator 37/37；DataSafetyService 12/12；Web 媒体目录测试 4/4；本地 Docker fnOS media authorization regression 通过（57 项控制器 + 原生 Docker 挂载/授权场景），未执行 fnOS 真机验收。
- **未完成：** 数据目录迁移/切换仍需后续根据真实部署数据源人工制定一次性迁移方案；本次不自动切换。

## 2026-11-01 — FNOS-STORAGE-MOUNTS

- **范围：** 按用户选择 B 释放 fnOS 受控挂载基线；保留 `${TRIM_PKGVAR}/data:/data`、数据库来源和旧资源原位置，不执行任何数据迁移，不接触 NAS 生产数据或现有容器。
- **媒体目录：** Web 继续复用 fnOS 文件夹选择器；保存的 `/media-roots/<授权目录>/<子目录>` 由原生控制器校验授权、真实目录边界和可用性，再渲染为 `/media-storage` 读写挂载并设置 `LMM_IMAGE_ROOT`。默认值仍为 `/data/MediaStorage`。
- **备份目录：** 复用同一选择器和设置保存；控制器将授权目录渲染为 `/backup-storage`，Bridge 通过 `LMM_BACKUP_ROOT` 让新建备份、上传和恢复计划使用实际挂载。默认值仍为 `/data/data/backups`，既有备份不搬迁。
- **持久化与安全：** 两个 Compose 模板保持字节一致；受控挂载仅由 fnOS App Center 生命周期接管，控制器不启动完整项目。授权查询失败、目录不存在、路径越界或设置损坏时不写入新配置；`/data` 物理来源仍强校验。
- **验证：** 原生控制器隔离回归 58/58；Web 目录测试 4/4；Bridge 全量测试 962/962（含 DataSafetyService 12/12）；`pnpm build:web` 通过；两份 Compose 字节一致且 `git diff --check` 通过。NAS 真机挂载/授权仍待验收。

## 2026-11-01 — RELEASE-2.3.2

- **发布依据：** 按正式发布规则将当前 2.3.1 递增为 2.3.2；同步 VERSION、Server/Remote Edge Compose 标签、FPK manifest、Web/Desktop 版本标记。
- **范围：** 仅生成正式 Server、Remote Edge、Gateway 离线镜像包和 fnOS FPK；不上传 GHCR、不修改 NAS、不执行升级或数据迁移。
- **门禁：** 构建前必须提交完整源码改动、保持工作树干净，并通过发布预检、固定 FFmpeg 运行层、镜像 revision/平台校验、Compose/FPK payload 检查。

## 2026-11-01 — FNOS-REGRESSION-FIXTURE-STORAGE-MARKER

- **证据：** 2.3.2 发布预检的原生 Docker 回归夹具仍使用旧的单媒体标记模板；生产控制器现在要求媒体与存储两个受控标记，夹具初始化因此以 `invalid-trusted-template` 失败。
- **处理：** 仅同步隔离回归夹具的两个环境变量和 `LMM_STORAGE_VOLUMES` 标记；不改变生产 Compose、运行时逻辑或数据路径。
- **防复发与验证：** 夹具继续由发布预检调用，修正后重新执行完整预检；版本提交和正式产物以该门禁结果为准。

## 2026-11-01 — FNOS-REGRESSION-EMPTY-MEDIA-MAPPING

- **证据：** 原生 Docker 回归在撤销全部媒体授权后报告 `actual-media-mount-mismatch`。
- **根因：** 新版渲染器在空授权时把 `LMM_FNOS_MEDIA_MOUNTS` 写成 `{}`，而运行态匹配契约要求空字符串，导致空授权状态被误判为不一致。
- **处理与验证：** 空授权继续保留 `LMM_MEDIA_AUTHORIZED=0`，并将映射环境变量写为空字符串；重新运行原生回归和发布预检。
# 2026-11-01 — FNOS-IMAGE-PREFLIGHT-BEFORE-COMPOSE-2.3.4

- **授权与范围：** 用户确认 2.3.3 升级期间已导入的三镜像在 App Center 创建 Gateway 时出现 `No such image: nginx:1.27-alpine`，授权仅修复 FPK 安装/升级的镜像安全门禁；不接管整个 Docker 项目、不修改数据库、媒体或持久卷。
- **根因：** 当前源码没有任何镜像删除逻辑，但 `install_init/upgrade_init` 只检查数据目录；App Center 在包内 callback 前拥有 Compose 项目并可能停止旧服务、清理/重建项目，缺失镜像直到 Gateway 创建阶段才暴露，导致部分容器已创建。Compose 的 `pull_policy: never` 使该失败不可自愈。
- **处理：** 新增 root 生命周期只读 `fnos/cmd/image_preflight.py`。init 阶段从可信 Compose 解析全部精确镜像 tag，校验 `linux/amd64` 与 RepoTag；缺失或不可访问立即返回 79 并写用户可见错误。通过后仅写 0600 一次性标记，callback 必须消费该标记；脚本不执行 pull/load/tag/rm/prune/create/start/stop，未恢复全项目接管。
- **验证：** 新增镜像门禁隔离测试；Python 专项与既有 fnOS Controller、数据守卫、Shell 行尾回归通过，脚本语法与 diff 检查通过。FPK 门禁已加入新 native 文件。真机 App Center 仍待安装 2.3.4 后验证其确实在停止旧项目前执行 init hook；若平台绕过 init，需保留现场日志，不能由本地测试替代平台结论。

## 2026-11-02 - FNOS-GATEWAY-IMAGE-INCOMPLETE-INDEX (2.3.7 source)

- 离线镜像包里的 nginx 是缺少 14 个平台数据的多平台清单，fnOS 导入时静默跳过，导致网关镜像缺失、安装失败。网关改为本项目构建的单平台版本化镜像 `localmediamanager-gateway:<VERSION>`，镜像包生成与发布预检新增完整性校验。未构建、未部署。
## 2026-11-02 - fnOS 目录选择保存修复

- **根因：** fnOS 共享目录选择器返回已校验的 `/media-roots/...` 服务器路径后，设置页 Web 保存逻辑无条件覆盖为 `/data/MediaStorage`，导致媒体资源目录和备份目录选择看起来没有反应。
- **处理：** Web 保存保留选择器返回的受控服务器路径，同时继续清除仅用于桌面端的 fallback 标记；未改变 fnOS 安装、升级、挂载控制器或数据迁移逻辑。
- **验证：** `pnpm exec tsc --noEmit`、`git diff --check` 通过。

## 2026-11-02 - PROVIDER-CHECK-AND-FNOS-STORAGE-2.4.3

- **授权与范围：** 按用户反馈修复 MetaTube/JavBus 检测慢/误报不可用，以及 fnOS 媒体资源和备份目录保存后不触发挂载同步；未修改数据库结构、媒体文件、图片、收藏、评分或独立服务部署。
- **根因：** Provider 检测在 HTTP 请求前重复执行 DNS/TCP/TLS 探测，并让 MetaTube 内网地址继承外部代理；fnOS 存储控制器拒绝授权根目录本身，且普通设置保存没有向 root 生命周期轮询发送同步信号。
- **处理：** 增加单次 HTTP 快速检测（上限 10 秒）；MetaTube 对 loopback、Docker 服务名和 RFC1918 地址强制直连；允许 `/media-roots/<stable-id>` 作为资源/备份根目录；设置保存通过共享 `/run` 标记唤醒 root 状态轮询，由既有 Server/Gateway 受控 reconcile 消费。
- **验证：** Bridge 专项测试 37/37；fnOS media controller 60/60；Python 语法检查和 `git diff --check` 通过。正式 FPK/镜像及 fnOS 真机安装验收待本条版本构建后完成；未上传 GHCR、未操作 NAS。

# 2026-11-02 — JAVBUS-COOKIE-REPLACE-CLEAR

- **授权与范围：** 按用户反馈修复 JavBus Cookie 无法替换/清空及检测继续使用旧值的问题；仅调整 JavBus 设置 DTO、统一保存语义、设置页操作和专项测试，未修改媒体、数据库结构、扫描或独立服务部署。
- **根因：** 统一保存为兼容旧客户端而在收到空 Cookie 时无条件恢复数据库旧值，导致用户清空后仍保留旧 Cookie。
- **处理：** 增加仅用于请求语义的 `cookieUpdateRequested` 标记；未编辑且空值时保留旧密钥，用户编辑、替换或点击清除时明确写入新值/空值。设置页增加清除按钮和提示，保存成功后清除该临时标记。
- **验证：** `SettingsSaveCoordinatorTests.JavBusCookieCanBeExplicitlyReplacedOrCleared` 通过；`pnpm exec tsc --noEmit` 与 `git diff --check` 通过。未连接或修改 NAS。


# 2026-11-02 — MEDIA-STORAGE-MIGRATION-AND-AUTOSYNC-LOOP

- **授权与范围：** 按用户继续任务及补充的同步任务日志，修复媒体资源根目录变更迁移和自动同步重复执行；只处理 LMM 生成的图片、NFO、缓存和 GeneratedCover 路径，不移动或改写 `MediaFiles.FilePath` 电影原文件。
- **证据与根因：** 旧迁移尝试存在 C# 语法错误，且使用 `rowid`/缺失源文件静默跳过会造成数据库路径与文件状态不一致。同步日志显示同一影片每约两分钟重复完整同步；自动计划调用全库同步查询，未排除已标记 `Movies.IsScraped=1` 的影片，导致图片网络超时后仍被下一轮重新排队。
- **处理：** 迁移服务按 `Id` 读取/更新 `Movies.NfoPath`、`Images.FilePath`、`NfoDocuments.FilePath`、`ImageCacheEntries` 两个资源路径及 `GeneratedCoverInfo.GeneratedCoverPath`，复制后逐文件大小/SHA-256 校验，缺失或冲突则整批失败并清理本批新文件；自动计划改为只排队未完成刮削影片，手动库同步保持原行为。
- **验证：** Bridge 项目构建通过（0 错误，保留既有 3 个 nullable 警告）；专项测试正在运行。未连接或修改 NAS，未移动正式媒体。
- **最终验证补充：** `dotnet test ... --filter "FullyQualifiedName~SettingsSaveCoordinatorTests|FullyQualifiedName~MetadataSyncAutomationHandlerTests|FullyQualifiedName~MetadataSyncWorkflowTests"`：140/140 通过；`pnpm exec tsc --noEmit` 通过；`git diff --check` 通过。未连接或修改 NAS。

## 2026-11-02 — MEDIA-STORAGE-AUTOSYNC-FIX-2.4.4-RELEASE

- **授权与范围：** 按用户要求生成可手动导入 fnOS 的测试安装包；包含媒体资源目录迁移、自动同步重复排队修复及此前 Cookie 修复。未上传 GHCR、未安装 NAS、未迁移或覆盖用户正式数据。
- **版本与提交：** VERSION 从 2.4.3 递增到 2.4.4；发布提交 revision 为 `5cc3eda615b62a47ba4ede8d9a216724f7141305`。
- **产物：** `artifacts/fnos-release-2.4.4/localmediamanager-images-2.4.4.tar` 与 `artifacts/fnos-release-2.4.4/localmediamanager-2.4.4.fpk`；FPK 不内置镜像，Compose 仅包含 Server、Gateway、Remote Edge 三个核心服务。
- **校验：** 镜像 tar `IMAGE_TAR_COMPLETE=PASS`，发布预检通过，媒体授权回归通过；FPK SHA-256=`350DCC39A436F3591C32EF7FEBE6BDE2ECF440F117D9A1947B64A0B2D1AAAB1D`，镜像 tar SHA-256=`10F4AE8B14FA5E15F5589413D170262415957AEB84995CC0F40D5CF317ABFF6B`。
- **限制：** `FNOS_PLATFORM_EVENTS=NOT_TESTED`；NAS 真机安装和升级后页面/挂载验收仍待用户手动完成。
## 2026-11-03 — AMANE-BATCH-SUBMISSION-METATUBE-IMAGE-ROUTE-2.5.0

- **授权与范围：** 用户确认按 Amane/MetaTube 官方方案优化同步并构建安装包；Amane 批量提交、MetaTube 图片接口优先、图片下载并发上调；JavBus 调用流程保持不变。未连接、上传或部署 NAS，未删除或迁移数据库、媒体、图片、NFO。
- **处理：** 新增 Amane `/api/tasks/batch/submit` 批量提交客户端，批量同步任务创建后按最多 1000 部一批预提交并把返回的 TaskId 写入对应本地任务；批量预提交失败时保留原有逐部提交回退路径。MetaTube 现有 Provider 已优先生成 `/v1/images/primary/{provider}/{id}` 图片接口地址；图片下载资源门从 8 路提高到 12 路。
- **验证：** Amane API 专项测试 29/29 通过；Bridge 构建通过（保留既有 nullable/未读参数警告）。待完成 Web/Server/Edge 正式构建、镜像 tar、FPK 和发布预检。
- **数据保护：** 批量预提交只写入同步任务 Payload 的远端 TaskId；失败时不清理或覆盖任何用户数据；已有 TaskId 仍按原逻辑恢复查询，避免重复 POST。
## 2026-11-04 - 统一首页与维护页统计口径

- 首页“已同步”改用与影片墙相同的实时元数据计数，不再直接显示可能过期的健康快照；健康分析尚未完成时，缓存刷新也会同步更新已同步、缺少信息和未同步数量。
- 维护统计的缺图片、缺 NFO 改用实际可访问的 Poster、Fanart、NFO 文件判断，避免数据库记录存在但文件已丢失时仍显示正常。
- 未构建安装包，未部署到 fnOS，未修改媒体库和数据库数据。
- 验证：Bridge 定向测试 107/107 通过，`git diff --check` 通过。
## 2026-11-04 - 修复媒体库状态提示和演员头像匹配

- 媒体库离线提示改为说明“上次扫描时不可访问”，同时明确已入库影片仍可播放，避免把历史扫描状态误报成当前播放状态。
- 演员头像下载支持演员主名称、别名及常见分隔符匹配；匹配不到数据库演员时记录明确错误，普通同步与演员补全共用该逻辑。
- 验证：演员资料与头像相关测试 15/15、TypeScript 检查通过；未构建安装包、未部署 fnOS。

## 2026-11-04 - 演员头像、媒体库状态与性能优化

- 演员头像支持 Provider 返回的相对地址，自动按来源地址补全；元数据补全任务接入演员头像下载，并记录成功与失败原因。
- 媒体库页面读取时对启用来源目录进行受控实时探测，单目录超时会保留上次状态，避免 NAS 卡住页面。
- 首页元数据三类计数合并为一次聚合查询；维护读取连接增加单次请求文件探测缓存，减少重复访问不可用路径。
- 未构建安装包，未部署 fnOS。

## 2026-11-04 - 调整媒体库自动扫描默认时间

- 增量扫描默认改为每天 01:30。
- 全量扫描默认改为每周日 01:30，并保留全量优先和调度租约防重叠逻辑。
- 数据库迁移只更新内置计划的时间和周期，不改变用户启用开关。

## 2026-11-04 - 首页冷启动与影片墙请求取消修复

- **授权与范围：** 用户同意修复首页长期加载、影片墙超时和每小时重复扫描；不删除任务历史，不修改媒体、图片、NFO、收藏、评分、标签或业务数据，不部署 NAS。
- **证据与根因：** 首页在首次健康快照完成前一直返回 202；已有数据库仍保留旧的 `library_scan` 小时级调度；影片墙高级搜索未把浏览器取消信号传到 SQLite 查询，超时后后台查询仍可能继续占用资源。
- **处理：** 首页冷启动先返回当前 SQL 统计并让健康分析后台继续；已有缓存时刷新实时计数；新增幂等 0036 迁移，将增量/全量媒体库计划规范为每日/每周日 01:30并清除过期 `NextRunAt`；高级搜索分页查询支持请求取消令牌。
- **验证：** Bridge 编译通过；Web TypeScript 检查通过；首页/迁移专项 15/15 通过；`git diff --check` 通过。未构建安装包、未部署或连接 NAS。
- **防复发：** 冷启动 API 不再仅依赖健康分析完成；扫描计划迁移重复执行安全；重查询必须传播请求取消，避免客户端离开后继续占用 SQLite。

## 2026-11-04 - 2.6.1 安装包构建

- 将本轮首页、扫描计划和影片墙修复版本统一递增为 `2.6.1`，同步 Server、Gateway、Remote Edge、Web、FPK manifest 与 Compose 标签。
- 本条仅记录源码版本和构建产物，未上传或部署 NAS。


## 2026-11-04 - 健康检查审计安全修复（AUD-P1-001）

- **授权与范围：** 按本轮审计修复健康检查只读 SQL，不修改业务数据或媒体文件。
- **根因：** 影片文件检查引用不存在的 `MediaFiles.Path`，迁移 Schema 使用 `FilePath`。
- **处理：** 改用 `MediaFiles.FilePath`，保持原异常判定语义。
- **验证：** 待 Bridge 定向构建与测试；未部署 NAS。
- **防复发：** 以当前迁移 Schema 核对健康检查 SQL 列名。

## 2026-11-04 - 健康检查审计安全修复（AUD-P1-002）

- **授权与范围：** 按本轮审计修复取消/失败快照持久化，不修改业务数据或媒体文件。
- **根因：** 取消令牌已触发时仍用该令牌写回 `FinishAsync`，可能留下 `Running` 快照。
- **处理：** 取消写入 `Cancelled`，失败写入 `Failed`，终结写回使用独立非取消令牌；清理失败不覆盖结果。
- **验证：** 待 Bridge 定向构建与测试；未部署 NAS。
- **防复发：** 终结状态写回不得依赖任务取消令牌。

## 2026-11-04 - 健康检查审计安全修复（AUD-P2-001）

- **授权与范围：** 按本轮审计明确增量/全量边界，仅影响健康检查结果状态。
- **根因：** `full` 参数此前未参与检查选择，增量与全量行为相同。
- **处理：** 增量仅执行数据库关联、路径及任务状态；其余需全量扫描的项目记录 `Skipped` 和阻塞原因，保留兼容数据语义。
- **验证：** 待 Bridge 定向构建与测试；未部署 NAS。
- **防复发：** 新增检查项目必须明确增量安全性后再加入增量集合。

## 2026-11-04 - 健康检查审计安全修复（AUD-P2-009）

- **授权与范围：** 按本轮审计修复健康检查统计计数，不改变影片墙分页或业务数据。
- **根因：** SmartOrganization 结果限制为 500 时，使用截断后的 Issues 数量作为总数。
- **处理：** 使用未截断的分类 `Category.Count` 作为 Total/Affected，样本列表仍受 500 限制。
- **验证：** 待 Bridge 定向构建与测试；未部署 NAS。
- **防复发：** 统计总数与展示样本必须分离。

## 2026-11-04 - 健康检查审计安全修复（AUD-P3-001）

- **授权与范围：** 按本轮审计增加健康检查历史保留策略，不触碰业务表、媒体或用户数据。
- **根因：** `HealthCheckSnapshots` 只插入和读取，长期运行会无限增长。
- **处理：** 每次成功或失败/取消终结后清理超过最近 100 条的已完成快照，失败/取消诊断记录保留。
- **验证：** 待 Bridge 定向构建与测试；未部署 NAS。
- **防复发：** 保留上限集中在服务内，清理仅针对快照表的已完成记录。


## 2026-11-04 审计修复整合

- AUD-P2-002：NFO 设置保存/读取保留 FillEmptyOnly，手动导出应用 OutputDirectory，IncludeImages 控制图片节点；默认行为兼容。
- AUD-P2-003：图片缓存登记批次失败改为有界重试，成功前保留删除保护。
- AUD-P2-004：Dashboard 与元数据健康快照持久化任务可追踪并提供 drain，避免 fire-and-forget 丢失。
- AUD-P2-006：自动化执行期间增加 30 秒租约续期 heartbeat，取消或异常时释放。
- AUD-P3-002：Provider 测试端点传递请求取消令牌。
- AUD-P2-007/AUD-P2-008：备份路径 canonical 边界校验，健康接口隐藏数据库/配置绝对路径。
- AUD-P2-010：跨回收站与数据库的原子语义无法安全确定，保留兼容顺序并记录阻塞原因。
- AUD-P2-011：元数据补全前端轮询增加 300 次上限，超时提示手动刷新。
- AUD-P1-003：影片墙设置加载失败或超时放行默认查询，避免首页永久空白。
- AUD-P2-005：真实 NAS 不可访问状态尚未在本地隔离环境安全复现，暂保留兼容统计逻辑，需 NAS 验收。
- AUD-P2-005：存储盘点增加不可访问状态；网络根目录枚举失败时不把资源计为缺失，并保留上次健康快照。
- AUD-P2-010：删除任务在文件移入回收站后、数据库更新前写入持久化收据；重试可幂等完成数据库阶段，并处理数据库已提交后的中断恢复。

## 2026-11-04 — FINAL-INTEGRATION-NAS-ACCEPTANCE

- 用户授权与范围：最终集成验收；仅使用隔离数据库、临时目录和本机构建，不连接或修改正式 NAS、正式数据库或媒体。
- 处理：补充自动化租约续期隔离回归，验证短租约续期后仍由原 owner 持有且第二 owner 无法抢占；复核首页 fail-open、NAS Unavailable、删除收据恢复和快照停止 drain 的现有实现。
- 验证：租约专项 1/1；Bridge 全量 961/961；Release Bridge、Web 生产构建通过。P1-003/P2-005/P2-010 仍需真实 NAS/回收站环境验收，不能由本机隔离结果替代。
- 数据保护：未部署、未上传、未生成或替换正式 FPK，未修改生产数据。

## 2026-11-04 — FINAL-INTEGRATION-VERIFICATION-2

- 验证：Bridge.Tests 全量 962/962；Web 行为测试 17/17；Release Bridge 与 Web 生产构建通过；租约续期专项 1/1。
- 运行边界：未启动正式安装版，未连接正式 NAS；UI 视觉和真实挂载/回收站行为仍需 Human 在隔离安装或 NAS 测试库执行。

## 2026-11-04 — FINAL-INTEGRATION-TAURI-CHECK

- `cargo check --manifest-path src-tauri/Cargo.toml` 通过，Tauri 壳版本为 2.6.1；本次没有修改 Rust 业务逻辑。
- 补充：`src-tauri/Cargo.lock` 的本地包版本与 `VERSION`/Cargo manifest 对齐到 2.6.1，未改变依赖版本。

## 2026-11-04 — FINAL-INTEGRATION-REPORT-UPDATE

- 用户授权与范围：补充 16 项审计问题的最终验收记录；不连接正式 NAS、不部署安装包、不修改数据库或媒体文件。
- 处理：在验收报告中记录 fnOS Python 回归因本机缺少 `pytest` 未运行，并明确不安装新依赖、不以未运行结果替代真实 NAS 验收；补充未完成项、后续措施和发布边界。
- 验证：保持既有 Bridge 962/962、Web 17/17、Release Bridge、Web build、Cargo check、租约专项和静态发布门禁结果；工作树仅保留用户提供的审计报告未跟踪文件。
- 交付：完成 Tauri Windows Release/NSIS 候选包构建；安装包留在本地 `src-tauri/target/release/bundle/nsis`，未上传、未部署正式环境。SHA-256：`1FF827BD0B924654FDF15138DFC3C48F139D4C61E7C820E95BECD7F9B146177F`。
- 环境证据：本机未发现 `trim-cli`，部署目录核对到的安装项均为历史产物；未执行 NAS 登录、上传或部署。
- 运行时证据：隔离 Vite 预览下首页、影片墙、数据中心和任务路由均返回 HTTP 200；预览进程检查后已停止。
- 真实 NAS 只读验收：192.168.3.17:47931 的 2.6.1 `/health` 返回 200；Dashboard、影片墙、任务页和媒体库列表可读，影片墙首个冷请求 3.0 秒、后续约 0.65 秒，三库状态 Online；自动扫描增量/全量计划有运行记录。仅发起一次 `full=false` 健康检查以复核现场失败状态，未操作媒体、图片、NFO、删除或恢复；该检查仍停在 `orphan-resources`，现场健康检查暂不能判定通过。
- 现场调度差异：NAS 当前有 976 条 Running 任务（180 Pending），健康检查受高负载影响；扫描配置显示 daily/weekly，但旧安装版运行记录按小时产生 incremental occurrence。源码 `AutomationSchedulerCore` 与迁移已改为 daily/weekly，需在候选安装版复核后再判断是否为旧部署二进制或真实回归；本轮未修改 NAS 计划或任务。
- 回归保护：新增 `DailyIncrementalScanDoesNotBecomeHourlyAfterItRuns`，锁定每日增量扫描同日只产生一个 occurrence、下一次触发为次日计划时间；专项测试 1/1 通过。
- 全量复核：Bridge.Tests 全量由 962 项增至 963 项，963/963 通过；新增测试仅保护调度语义，不改变业务数据。

## 2026-11-05 — 2.6.2 候选安装包

- 用户授权与范围：继续完成最终集成验收，并按现场“一小时一次”证据准备新的 Windows 候选安装包；不部署 NAS、不覆盖生产数据。
- 处理：版本由 2.6.1 递增为 2.6.2；保留 0036 迁移对历史小时级媒体库扫描计划的归一化，新增每日增量 occurrence 去重回归。
- 验证：版本同步、Cargo.lock 对齐；Bridge.Tests 963/963；后续执行 Web/Bridge/Tauri Release 构建并记录安装包校验值。
- 交付：Tauri Web/NSIS Release 构建成功；安装包 `src-tauri/target/release/bundle/nsis/Local Media Manager_2.6.2_x64-setup.exe`，82,474,737 bytes，SHA-256 `28C89052DC380A9416FB626B7BFB5808B756A11CD805213753D2DFFDCD23C2B5`。仅生成本地候选包，未上传或部署 NAS。
- 交付后核验：NAS `/health` 仍为 2.6.1，小时级运行记录、976 条 Running 任务和卡住的健康检查均未变化；未自动上传或安装 2.6.2。
- FPK 交付：`artifacts/fnos-release-2.6.2/localmediamanager-2.6.2.fpk` 已通过 FPK 原生内容、Web revision 和 Compose 校验；具体 SHA-256 以最终构建输出记录为准，绑定发布提交 revision。
- 镜像 tar 阻塞：Server 2.6.2 的 Docker `dotnet restore` 在本机网络环境长时间无输出，重试后仍停止；没有用旧镜像冒充新 revision，镜像 tar 待网络恢复后生成。

## 2026-11-09 - FNOS-REMOTE-EDGE-DYNAMIC-HOST-BINDING

- **用户授权与范围：** 用户要求修复 NAS 更换局域网 IP 后无需改源码、重新打包或重装即可继续提供服务；本轮只修改 Remote Edge Compose、证书首次生成配置、桌面端地址提示和发布门禁，不部署 NAS，不修改数据库、媒体文件、Token、历史记录或用户配置。
- **根因：** 两份受信 Compose 曾将 Remote Edge 宿主端口固定绑定到 `192.168.3.17:47931`，路由器换网段后端口发布失效；桌面端虽已支持任意合法主机名，但界面没有提示稳定主机名用法。
- **处理：** 两份 Compose 改为 `0.0.0.0:47931:47931`，保留 HTTPS、`LMM_EDGE_LAN_ONLY=1` 和容器服务名上游；发布门禁拒绝固定宿主 IPv4 绑定。Remote Edge 首次生成证书支持 `LMM_EDGE_CERTIFICATE_HOSTNAMES` 的逗号分隔 DNS/IP（含 IPv6）SAN，已有持久证书不会被自动覆盖；桌面端设置页提示优先使用稳定主机名并可直接修改地址后测试重连。
- **验证：** 两份 Compose 解析为宿主端口 `47931`、目标端口 `47931`、HTTPS `https://0.0.0.0:47931`、LAN-only `1` 和内部上游 `localmediamanager-server:47831`；模板字节一致；Remote Edge 16/16；Web TypeScript/Vite 构建、Shell 语法、发布门禁动态绑定检查和隔离证书 SAN（DNS、IPv4、IPv6）均通过。只读检查发现当前 NAS `192.168.10.21:47931` 尚未可连接，说明源码尚未部署到现场；真实 NAS 重建、fnOS 防火墙/WAN 入口及现有旧证书 SAN 仍需按正式部署流程验收。
- **安全边界：** `0.0.0.0` 仅扩大 Docker 监听接口，代码仍通过 HTTPS、LAN-only RFC1918/ULA 过滤和认证边界；不得配置路由器端口转发。现有证书若只包含旧 IP，必须按受信证书轮换流程处理，不能由启动脚本静默替换。
