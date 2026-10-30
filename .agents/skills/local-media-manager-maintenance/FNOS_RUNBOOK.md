# fnOS 运行手册

本文件定义 fnOS 安装壳的稳定操作方式。执行前同时读取 `CURRENT_STATE.md` 和 `INCIDENTS.md`，并以当前代码和真实设备状态为准。

## FPK 标准结构

fnpack 输入必须采用官方 Docker App 结构：

```text
<package-root>/
├─ app/
│  ├─ docker/
│  │  ├─ docker-compose.yaml
│  │  ├─ server-entrypoint.sh
│  │  ├─ gateway-entrypoint.sh
│  │  ├─ nginx.conf.template
│  │  └─ web/
│  └─ diagnostics/
├─ cmd/
├─ config/
├─ manifest
├─ ICON.PNG
└─ ICON_256.PNG
```

硬性要求：

- `app/docker/docker-compose.yaml` 在 fnpack staging 中必须已经存在、非空且可独立通过 `docker compose config`。
- fnOS `config/resource` 的 `docker-project.path = "docker"` 会在 callback 前读取该文件；不得依赖 callback 首次生成。
- 只能使用 `fnpack build --directory <clean-staging>`。禁止手工 tar、手工制作 `app.tgz`、解包重压或构建后修改 FPK。
- 构建脚本必须在 fnpack 前检查主 Compose，在 fnpack 后只读解出最终 FPK 的 `app.tgz` 并再次检查 payload。
- 生成新包不得覆盖旧包。

当前标准构建入口：`tools/build-fnos-fpk.ps1`。当前发布前检查入口：`tools/fnos-release-preflight.ps1`。使用前先读脚本并核对其默认版本参数，不能直接相信过期默认值。

原生 root 控制器版本使用官方 Linux fnpack：构建入口通过无网络、无 Docker socket 的临时容器，将发布 staging 复制到 Linux 临时文件系统，设置 cmd 目录/程序 755、模板 644，再执行原版 fnpack。不得使用 Windows 宽权限 staging 直接交付 root 代码。`tools/fnos-linux-package.sh check` 只验证 staging，不生成 FPK；最终归档仍须独立预检。工具下载源以官方 fnpack 页面链接为准，不将工具二进制纳入 Git。

隔离构建必须为 fnpack 提供临时 /tmp 写入空间；仅 staging check 或 --help 不足以证明能打包。build 模式输出前须解包核验原生文件所有权/权限与内容、主 Compose 和模板一致，不得改变最终归档本身。

## Compose

- Project 名永远固定为 `localmediamanager`；`fnos/config/resource` 与 Compose `name` 必须一致。
- Server service 固定为 `localmediamanager-server`；状态判断依靠 Compose labels，不依赖完整容器名。
- Gateway service 保持稳定实现，依赖 Server healthy。
- Server/Remote Edge 必须是与 Compose tag 一致的版本化 linux/amd64 Release 镜像；禁止正式包使用 `fnos-test`。当前正式 Compose 七个运行服务都显式使用 `pull_policy: never`：安装或启动阶段不得触发公网拉取，所有缺失镜像必须先在 Windows 端通过 GHCR 或完整离线 tar 准备，再经局域网导入 fnOS Docker。导入后必须逐项确认七个精确 tag、平台和 Server/Edge revision，之后才能上传 FPK。FPK 不内置镜像，lifecycle 不执行 `docker load`；媒体授权控制器的 Server/Gateway 重建仍显式 `--pull never`。
- `/data` 绑定 `${TRIM_PKGVAR}/data`；`/app/target` 绑定 `${TRIM_APPDEST}`。不要混淆 `/var/packages` 的持久目录与 `/var/apps` 的应用目标目录。
- FPK 必须在没有媒体授权时也有合法启动路径；合法启动不等于创建假的 `/media` 回退挂载。未授权时允许应用启动，媒体 UI/API 明确显示未授权，不得将应用自身 media 目录伪装为授权目录。
- 已授权时实际挂载 Source 必须与 fnOS 授权目录一致、Destination 必须为 `/media`、ReadOnly 必须为 false。Source 不一致或挂载失败必须明确报错，禁止静默回退。可写权限只供用户确认后的文件操作使用；扫描、同步、截图和其他自动任务不得修改原始影片。
- 当前稳定范围是单 Root 到 `/media` 的受控可写挂载。多个授权路径不得拼成 `pathA:pathB:/media`，也不得未经专门验收自动生成多个 mount。
- 禁止依赖未经 fnOS 真实确认的 `docker-compose.override.yaml`。

经用户批准的刮削服务结构：正式 Compose 必须同时定义 `metatube`（8080）和标准 HTTP forward-proxy `scraper-proxy`（17890），并由同一 Compose 管理普通 bridge `scraper-proxy-net`；不得依赖预先人工创建的 external network。Server 同网访问并使用固定服务名。MetaTube 配置放在 `${TRIM_PKGVAR}/scraper/metatube` 等应用私有持久目录；不得把 `/scrape` API 镜像当 HTTP 代理，不得写死容器 IP。FPK 不嵌入刮削或 LMM 镜像归档；发布前至少执行 `docker compose config` 并在隔离网络验证 DNS/端口，真实 fnOS 功能仍需用户验收。

刮削上游固定使用包内只读 `scraper-proxy/upstream.conf`，内容只能是无凭据的 `cache_peer xray-egress parent 18080 0 no-query default`；节点地址和敏感字段只从 `${TRIM_PKGVAR}/scraper/egress/node.yaml` 读取。当前经用户批准的 VLESS+REALITY 适配器为仅在 `scraper-proxy-net` 私网监听 HTTP 18080 的 `xray-egress`（Xray-core 26.9.9）。Squid 最终运行配置强制 `prefer_direct off` 与 `never_direct allow all`。缺失、不可读、无效配置或 Xray 不可用必须非零退出并写不含敏感配置内容的明确错误。MetaTube 同时设置大小写 HTTP/HTTPS/ALL proxy 变量指向 `scraper-proxy:17890`，并用大小写 `NO_PROXY` 排除 LMM 内部服务。发布/真机验收须从 Squid access log 证明 Xray parent route，且不得出现 `HIER_DIRECT`；还必须验证 Reality 握手、实际日本出口和 MetaTube 外部 Provider 可达，结构检查不能替代这些验证。

修改 Compose 前先确认用户任务明确允许；当前任务冻结 Compose 时不得顺手调整变量、healthcheck、Gateway、挂载或网络。

## Lifecycle

### 安装/升级计时与失败留痕

每次 install/upgrade callback 都先建立 `${TRIM_PKGVAR}/run/lifecycle-timing.json` 的一条轮次记录，保留最近 20 轮。记录至少包含 `IMAGE_PREPARE`、`CONTAINER_RECONCILE`、`TOTAL` 的耗时、状态、重试累计和失败原因；镜像准备失败必须在进入 Compose/容器协调前终止。该文件只含阶段元数据，不含凭据、数据库内容或媒体路径。真实验收时还要把数据库迁移、健康检查和总耗时从容器/平台日志补入同一轮报告；本地模拟不得代替 NAS 结果。

fnOS 仍负责整个 Docker Project 的安装、启动和停止。经用户明确批准，媒体同步器是窄例外：
只对固定 `localmediamanager` 项目的固定 Server 应用授权挂载变化，不启动不存在、停止或其他版本的 Server。
Server 健康后，如本次确实发生了 Server 媒体挂载重建，只允许按固定顺序强制重建同项目、预期 nginx 镜像的 Gateway，并等待其 Unix socket/health 恢复；不操作 Edge。无挂载变化时不得重建 Server 或 Gateway。

- FPK 必须预带未授权主 Compose；不能依赖 callback 首次创建。原生同步器将最终配置原子发布到 `${TRIM_APPDEST}/docker/docker-compose.yaml`，即 resource 的 `docker` 项目路径。
- `config/privilege.defaults.run-as=root` 仅用于受限控制器；官方 API 查询子进程必须使用 package UID/GID/附加组，不授予包用户 Docker socket 或 docker 组权限。
- 控制器与可信模板放在 root 拥有且组/其他用户不可写的 `cmd` 及祖先目录；不得放进 Gateway 可写的 app/target。拒绝软链接和不可信权限。最终 FPK 内容与安装后的权限必须分别核实。
- Docker 只接受内存中从可信模板生成的文档，固定项目/服务，`--no-deps --no-build --pull never`，禁用环境文件并白名单环境；不得执行磁盘上应用可写 YAML 或用户输入命令。更新前核对 /data 与全部非媒体挂载不变。
- install/upgrade/config callback 调用 refresh；main start 启动原生查询 worker，stop 以代际标记和锁等待 worker 退出。刷新当前 token 时替换 worker；token 仅存在内存/环境，不进入路径缓存、普通配置、命令行或日志。
- 官方 Unix socket API 查询周期为 15 秒；官方 token 有效性与 fnOS 平台原生事件需真机验证，不假设设置授权变更一定触发 callback。有 token 时以官方结果更新持久状态；无当前 token或 socket/API 临时失败时使用最后一次成功的官方授权路径。只有官方查询成功并明确返回空授权时才清除持久路径并进入未授权状态。
- 官方调用文档 `https://developer.fnnas.com/api/calling/` 明确系统调用 cmd/main 等脚本时注入当前 TRIM_API_TOKEN，重装/重新注册/环境变化可能更新；新的 lifecycle 进程须用本次环境启动或刷新 worker，不从文件恢复 token。此官方契约不代替当前 NAS 实际事件验证。
- 授权状态单一真源：`media_auth_controller.py` 负责官方查询及 `${TRIM_PKGVAR}/run/fnos-authorized-media-path` 的原子更新。有效路径生成真实 Source → /media（ReadOnly=false）、LMM_MEDIA_AUTHORIZED=1；官方成功空结果清除持久路径，无 /media bind，授权标志为 0；临时查询失败保留最后成功路径。状态位于同目录 `fnos-media-sync-status.json`，不得再建立独立 shell resolver。
- 只有实际 Mount/环境不匹配时更新；同根新增子目录直接可见，无变化不重建。取消授权不能继续保留旧挂载。配置文件已正确生成不等于运行态已应用：Server 必须使用固定 Compose 参数 `up -d --force-recreate --no-deps --no-build --pull never localmediamanager-server`，健康后若 Gateway 原本运行，再以同样边界重建 `localmediamanager-gateway-proxy` 并等待恢复；不得依赖用户手工 force-recreate。
- Docker 查询暂不可用时只暂存配置并记录状态，安装回调不因此失败。运行更新失败停止该 worker，不无限重建、不自动回滚、不删除数据。status Running=0，Stopped/不存在/Docker 不可用=3。
- 真机升级已确认 callback 可由 package UID 执行，而升级后的 `cmd/main status` 由 root 周期调用。callback 无 Docker 权限时状态流转为 `staged-docker-unavailable`；root status 只在精确 staged 状态下、通过专用非阻塞锁调用现有 reconcile，先写 `privileged-reconciling`。普通 status 和非 root status 只读。
- privileged reconcile 查询 Docker 暂不可用，或平台尚未创建/启动当前 Release Server 时，分别保留 `staged-docker-unavailable` 或 `staged-awaiting-platform-start`，记录 deferred 并由下一次 root poll 重试；不得转换成 failure。实际 Compose 命令、非媒体挂载保护、Server 重建后 Mount 核验、Server health、Gateway 重建/恢复或镜像安全检查失败，才写 `synchronization-failed-privileged-reconcile` 并保留阶段/命令/rc/traceback。成功写 `synchronized`，后续 status 不再重建。不得假设升级后还会额外调用 main start，也不得另建第二套 worker。
- 本地进程锁只协调本应用 worker/callback，不证明与 fnOS 安装事务跨进程串行。真实升级、启停、NAS 重启与存储迁移仍须验收。
- init/uninstall 脚本不得借 root 身份新增数据删除；卸载数据选择仍由 fnOS 和用户决定。禁止 docker load/pull/down、第二个 Project 和任何数据权限旁路。

授权解析、配置发布与实际容器更新必须分别验收。回调写入正确配置或普通 restart 不能证明 Mounts 已改变。

## Gateway

- fnOS 入口为 `/app/localmediamanager`，Gateway 通过 Unix socket `/app/target/app.sock` 对接平台。
- Web 静态资源来自 `/app/target/docker/web`。
- Server 在共享 run 目录生成 Bridge token，Gateway 只在内部读取并为 `/api/` 注入 `X-LMM-Session`。
- token 不返回 Web、不写日志、不持久化到普通配置。
- Gateway 只在 Server healthy 后启动。出现 502 时先区分 Server 退出、healthcheck 失败、token 未生成、Unix socket 不存在和 nginx 路由错误，不要同时改多层。

## Docker 与健康检查

发布前核对：

1. 镜像 tag 与 manifest/Server/Web 目标版本一致；Server 与 Remote Edge 使用同一完整 Git revision。
2. 对当前 Compose 的全部唯一镜像执行 `docker image inspect`，确认 `linux/amd64`、tag 与 Image ID；Server/Remote Edge 额外核对完整 OCI revision 和版本；若同时发布 GHCR 备份，再执行 `docker buildx imagetools inspect <image>` 并记录版本化 Registry Digest。
3. `docker save` 生成单一 `localmediamanager-images-<版本>.tar`，归档内恰含当前 Compose 的全部唯一镜像（当前 7 个 tag）；计算 SHA-256。该 tar 不得进入 FPK。
4. Server entrypoint `/app/target/docker/server-entrypoint.sh` 与 Gateway entrypoint 都在最终 FPK payload 中。
5. Server healthcheck 所用 `curl` 在镜像内存在，实际地址为 `http://127.0.0.1:47831/health`，返回 200。

### FFmpeg 运行层复用检查

Server Dockerfile 的 FFmpeg 及系统依赖必须来自固定、可追溯的 Debian/glibc 运行层。正式构建前不得让每个版本重新从滚动 Debian 源安装未锁定的 FFmpeg 依赖，否则会造成约 432 MB 运行层反复变化，破坏 Docker 层复用。实现固定运行层后，至少要：

1. 连续构建两个不同版本，确认 FFmpeg 运行层 RootFS digest 完全一致，只有应用层发生变化；
2. 在隔离容器核验 `/health`、数据库迁移和 `ffmpeg -version`；
3. 记录首次运行层迁移耗时与后续复用构建耗时；
4. 明确合并镜像 tar 仍是完整归档，不能把层复用结果当作真正的增量安装；
5. 禁止以 Alpine/musl 替代 Debian/glibc，除非重新解决 SQLite 原生库兼容性并完成独立发布授权。

这项检查只优化后续构建和 Docker 层重复解包。若要减少 fnOS 上传完整 tar 的时间，必须另行设计并授权增量分发或注册表拉取流程，不得在本规则下擅自改变手动导入发布基线。

## Registry 分层更新候选流程

当前生产 Compose 的全部运行服务均使用 `pull_policy: never`，阻止 fnOS 应用中心在受控 root lifecycle 之前统一预拉取。开发机使用 `tools/fnos-registry-update-candidate.ps1` 做预检；正式 install/upgrade 由 `cmd/install_init`/`cmd/upgrade_init` 在 Compose 创建前执行受 root 门禁保护的 `lifecycle_preflight.py`；只有确认 init 为 root 且 Docker 可用时才调用 `image_update_controller.py`，否则在 Compose 前失败。root `main status` 仍负责已安装运行态的补偿检查。控制器只补齐镜像，不启动 Compose，不读取或修改 `/data`、`/media`、数据库、配置或 Docker 全局代理。

候选验证顺序固定为：

1. 从现有 Compose/容器标签识别已有安装，动态读取 Compose 中全部唯一镜像引用；七个服务必须都有可加载 tag 并使用 `pull_policy: never`。镜像必须为 `linux/amd64`，并对 Server/Remote Edge 校验完整 source revision。
2. 任一镜像缺失或无效时，使用支持 OCI index 的 Registry 探针；Registry 可用则逐个 pull 缺失镜像，由 Docker 复用本机已有层，完成后复核 Compose 所需镜像全部有效。
3. Registry 不可用或实际 pull/校验失败时，严格检查完整离线 `docker save` tar：tag 集必须与当前 Compose 全部唯一镜像引用完全一致，不含漏项、额外或无 tag 镜像；再执行 `docker load` 并重新核验全部镜像。
4. 当前 Compose 有 7 个唯一镜像；其中 Xray 使用可加载固定 tag `teddysun/xray:26.9.9`，MetaTube/Squid 固定为 `ghcr.io/metatube-community/metatube-server:1.4.0` 和 `ubuntu/squid:6.6-24.04_beta`，禁止 `latest`。Server 与 Remote Edge 额外校验本轮版本和完整源码 revision。
5. Registry 与完整 tar 都不可用或校验失败时终止，不执行 Compose 或版本切换；当前容器和数据卷保持原状。

6. lifecycle 的镜像更新状态写入 `${TRIM_PKGVAR}/run/image-update/state.json`：`local-complete`、`registry-pulling`、`registry-complete`、`offline-loading`、`offline-complete` 或 `failed`。只有镜像校验完成后，才允许现有媒体控制器进入容器重建。

`tools/fnos-registry-full-offline-fallback-simulation.ps1` 在本机用唯一 loopback tag 隔离验证完整七镜像回退：模拟 Registry 不可达及七个镜像 tag 缺失，检查候选器选择完整 tar、实际 `docker load` 后 7/7 标签和平台有效，并断言原镜像 ID 与容器集合未改变。此模拟不启动 LMM/代理服务，不访问 NAS，不替代目标 fnOS 验收。

Docker 镜像拉取由 NAS 主机上的 Docker daemon/Compose 发起；LMM 容器内 `scraper-proxy` 只用于业务同步和图片等容器请求，不代表 Docker daemon 有代理，也不得把它当作 Registry 出口。只读验收需检查主机 DNS、路由、TLS/Registry 认证挑战及 Docker/Compose 版本，并区分 NAS 主机到 Registry 的链路与 Server 容器业务代理链路。不得擅改 NAS 全局 Docker 代理；不可达时保持完整离线 tar，替代 Registry 仅按可信发布源、digest/platform、认证与 layer reuse 证据评估。

Compose 本地 Registry 模拟与候选工具隔离结果不能代替 fnOS 真机验收。正式交付基线仍同时包含完整合并 tar＋FPK，用户先导入 tar 再上传 FPK；在用户另行授权并通过目标环境完整回归前，不得把 Registry 候选路径当作已获正式验收的替代流程。只有目标环境 pull、认证条件、缺层补齐、完整离线回退、失败时旧容器与数据卷保持，以及原地升级回归均有证据，才可宣称 Registry 路径通过。当前任务禁止部署 NAS。

`tools/fnos-registry-upgrade-simulation.ps1` 用临时绑定数据目录验证升级生命周期：旧/新 LMM Server 健康检查、数据库/配置路径保持、故意不健康镜像触发失败以及恢复上一份已知良好 Compose。它只允许使用临时目录和 `--pull never`，结果不能作为正式 NAS 部署授权。

Server 构建先执行 `tools/build-lmm-runtime.ps1`，生成并核对 `docker/runtime.lock.json`，再构建 `docker/Dockerfile`。正式构建必须记录运行层 image ID、RootFS 层和 lock 值；连续两个应用版本必须保持运行层层摘要一致，并分别验证 `/health`、migration 和 `ffmpeg -version`。运行层第一次迁移的完整导入耗时必须单独披露。

诊断 unhealthy 时必须先取得：

```text
docker inspect <server-container>
docker logs --tail 300 <server-container>
docker inspect --format '{{json .State}}' <server-container>
docker inspect --format '{{json .State.Health}}' <server-container>
```

明确区分“进程退出”和“进程存活但 healthcheck 失败”，记录 ExitCode、RestartCount、OOMKilled、Error、StartedAt、FinishedAt 和 Health log。只有直接证据证明 healthcheck 配错时才修改 healthcheck。

## 权限与授权目录

- package 身份以 `fnos/config/privilege` 和真实 `id` 结果为准，用户名/组名为 `localmediamanager`；root lifecycle 中的授权查询必须显式降权，不能用 root 可读性代替应用权限。
- `TRIM_DATA_ACCESSIBLE_PATHS` 由 fnOS 应用访问权限提供；多个路径以冒号分隔。只有在真实生命周期环境中读到的值才可作为证据。
- 授权诊断必须在 fnOS package/native lifecycle 身份下运行，不能用 Docker 内 root 或宿主 root 代替。
- 诊断只可检查路径存在、进入、列目录和读取一个普通样本文件；结果只写 `${TRIM_PKGVAR}/run` 等应用自身目录。
- 禁止为通过测试执行 `chmod`、`chown`、`setfacl`、写入或删除媒体文件。
- 远程挂载只验证 fnOS 已存在且可授权的目录，不自动配置 SMB/NFS。

## 更新与发布

1. 读取 `CURRENT_STATE.md`，再核对真实已安装版本和当前工作树。
2. 使用 `SKILL.md` 的统一三段单数字版本规则；基于当前合法 `VERSION` 默认递增 `0.0.1` 并按十进制进位，不重复正式版本。
3. 统一 About、Web、Server、manifest 和 Compose image tag。
4. 只构建任务涉及的 Server/Web；禁止夹带未验收修改。
5. 构建 linux/amd64 Server 与 Remote Edge，确认相同完整 Git revision，核验 Compose 其余依赖镜像的固定来源/tag；生成包含全部 Compose 镜像的合并 tar 并记录 Image ID、Digest 和 SHA-256。若交付 Registry 候选，发布并核对 Server/Edge 两个版本化 manifest/digest，再逐项验证当前 Compose 镜像的 Registry 可用性；tar 保留为离线备用。
6. 从干净 staging 运行 `fnpack build`，不得覆盖旧包；FPK 不得包含镜像 tar。
7. 对最终 FPK 做只读 payload 检查和 SHA-256 计算；生成后不得二次修改。
8. 产物完成后停止自动部署，只向用户交付 tar/FPK 路径、SHA-256、revision、Image ID 和门禁结果；当前正式流程须先导入完整镜像 tar，再手动上传 FPK。只有 Registry 路径另获授权并通过目标环境完整回归后，才能调整该顺序。
9. 仅在用户确认安装完成后，记录并核验真实 fnOS 版本、容器和真机结果到 `CURRENT_STATE.md`。

## 发布前强制检查

- 涉及 Server 重建的授权更新必须验证现有 Gateway/Edge 上游重连，包括 Docker 分配不同 Server IP 的场景。Server 直连 200 不等于 Web/Remote 已恢复；任何代理运行时操作都须在批准的范围内，不能默认扩大为改配置、重建其他服务或接管整个项目。

- 媒体授权回归必须覆盖“容器先创建，授权 callback 后完成”的真实顺序；从本次实际生成的 Compose 创建/更新容器，再检查 Mounts、环境与目录 API。手工 `docker run --mount` 指定预期路径的测试只能证明 Server 能读取该路径，不能证明 lifecycle 正确。授权、换目录、取消授权分别核验运行态；同根新增子目录不应要求重建，配置未变不应重复重建。`tools/fnos-media-lifecycle-order-experiment.ps1` 仅验证本地 Docker 行为，不替代 fnOS 原生生命周期、Gateway/Edge 或发布门禁。

- 必须通过 `fnOS media authorization regression`：覆盖无授权新安装、有授权新安装、原地升级、禁用后启用、Compose 重建、Docker 存储迁移后重建。每项记录授权状态、实际 Source/Destination/ReadOnly 和目录 API 结果；无授权时应用可启动且明确未授权，有授权时挂载真实目录且 ReadOnly=false，API 返回其子目录。隔离测试还须确认扫描、同步和截图不修改原始影片，重命名、整理和删除只由用户预检确认入口发起。发布产物门禁必须有隔离生命周期和真实 Docker mount/API 证据，不得将六个相同模板渲染冒充回归；真机结果在用户手动安装后另行记录，失败则不得标记发布验收完成。

- FPK 格式、manifest、版本一致。
- `app/docker/docker-compose.yaml` 在 staging 和最终 FPK payload 中均存在、非空。
- 最终包内 Compose 在零媒体 Root 和当前支持的单 Root 场景下 `docker compose config` PASS。
- Server/Gateway entrypoint 和 Web assets 存在。
- Project 固定 `localmediamanager`。
- 无 `fnos-test`、无 `pull_policy: never`、无错误 `/var/packages/.../target`、无 `pathA:pathB:/media`、无 override 依赖。
- 合并镜像 tar 存在、精确包含当前 Compose 全部唯一镜像 tag、无漏项/额外/untagged 镜像，Server/Remote Edge 完整 revision 一致，且 SHA-256 已记录；离线安装前必须导入并确认全部精确 tag。
- Registry-first 候选必须检查 Server/Remote Edge 版本化 manifest/digest 和目标环境可 pull；开发机可达不代表 NAS 可达。目标环境条件未验证时，将 Registry 支持标为候选，不宣称真机通过。
- lifecycle 无 Docker CLI 时只暂存配置，不阻断 install/upgrade；status Running=0、Stopped=3、无 Docker=3。原 Windows bash lifecycle mocks 已废弃，门禁使用 Linux 原生控制器测试。
- 最终 FPK 必须含与本次源码一致的 cmd 控制器、可信模板及 root privilege 声明；cmd 原生文件/目录不可组或全局写入，并单独核验真机祖先路径权限。Windows fnpack 宽权限归档不得静默放行，也不得通过解包重压规避标准构建。
- `/data` 挂载和 Migration 不因安装壳更新而改变。

其中任何硬检查失败都必须停止，不得向用户交付 FPK。

## FPK 最终 payload 验收

只读解包顺序：

1. 将 FPK 解到临时目录。
2. 确认顶层 `app.tgz` 存在。
3. 将 `app.tgz` 解到另一个临时目录。
4. 验证 `docker/docker-compose.yaml`、entrypoint、nginx template 和 Web assets。
5. 对解出的主 Compose 执行 `docker compose config`。
6. 确认最终 FPK 未包含 `localmediamanager-images-*.tar`、镜像层或私有凭据；记录主 Compose 大小/SHA-256 和 FPK 大小/SHA-256。
7. 删除临时审计目录，不修改原 FPK。

发布门禁必须明确输出：`FINAL_FPK_CONTAINS_APP_DOCKER_COMPOSE=PASS`。

## 真机验收顺序

1. 记录升级前版本、Project 名、容器状态和 `/data` 基本存在性；不输出敏感内容。
2. 用户先在 fnOS Docker“本地镜像”中导入唯一的合并镜像 tar，并确认当前 Compose 全部唯一镜像 tag 均存在。
3. 用户再在 fnOS 应用中心手动上传并更新唯一一个候选 FPK；Codex 不自动上传。
4. 确认 Project 仍为 `localmediamanager`，没有 `localmediamanager2/3`。
5. 检查 Server 是否持续 Running、RestartCount 是否稳定、Health 是否 healthy、`/health` 是否 200；确认未因 GHCR 不可访问而触发安装失败。
6. 检查 Gateway Running、Unix socket 存在、APP 可打开且无 502/白屏；检查 Remote Edge 状态（若本版本包含）。
7. 检查更新后数据库、Migration 版本、评分、收藏、标签和既有影片仍在；禁止删除或重建数据来通过验收。
8. 验证当前支持的单媒体 Root 可浏览和扫描；多 Root 在未明确发布支持前不作为通过条件。
9. 将用户实际确认的结果写入 `CURRENT_STATE.md`；本地模拟不得记为真机 PASS。

## 日志诊断停止条件

一旦已获得能解释故障的真实日志和最小修复点，停止扩展排查。若证据不足，报告缺少的 inspect/log/环境信息，不得同时修改 Compose、Gateway、Server、lifecycle 和数据库。

## 固定 FFmpeg 层与离线包实测规则（2026-10-28）

- 已测首次构建固定 Debian/glibc＋FFmpeg 运行层为 638 秒，其中约 614 秒用于 207 个 Debian/FFmpeg 依赖；复用运行层后的第二次应用构建约 50 秒。后续版本应固定并复用该运行层，按 Runbook 校验 lock、双版本 RootFS digest、`/health`、数据库迁移和 `ffmpeg -version`。
- 这组数据只证明开发机后续构建更快。七镜像 `docker save` tar 仍是完整离线归档（约 270 MB 的历史对照），不能宣称为 NAS 增量安装，也不能据此承诺 fnOS 更新时间缩短；每次交付都必须另记 tar 导入、FPK 上传、应用启动各阶段的实际耗时。
- 用户确认离线备用 tar 必须包含当前 Compose 的全部七个服务镜像。正式交付仍同时提供完整七镜像 tar 与 FPK，先手动导入 tar、再手动上传 FPK；除非用户另行授权并完成目标 fnOS 真机验收，不改变此流程。


