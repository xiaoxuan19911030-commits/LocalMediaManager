# fnOS 事故记录

## 11. 媒体库旧根与误启动增量扫描

**现象：** 仅更新 LibraryFolders 后库可显示 Online，但历史 MediaFiles 仍含旧 RootId 路径；一次增量扫描任务 19216 被启动后取消，已处理 2388 项。

**根因：** 旧 RootId 来自宿主目录变化，应用没有运行时别名映射；扫描任务的 Relink 会修改媒体记录，取消也不会回滚已提交单项导入。

**修复：** 立即取消任务并只读核对；收藏 537、播放记录 155、标签 35、仪表盘影片 2512、缺失文件 0 均保持。创建并验证数据库备份后暂停继续扫描，等待受控路径迁移方案。

**以后禁止：** 用户要求暂停同步、截图或等待更换目录时，不得启动扫描；库 Online 不得代替逐条路径校验；任何路径迁移必须先备份、复制/事务校验并保留旧数据，取消任务不得被描述为已回滚。

本文件记录已发生的安装/运行回归及永久禁令。处理 fnOS 任务前必须阅读；新事故按“现象、根因、修复、以后禁止”追加，不把一次性猜测写成事实。

## 1. `fnos-test` 旧镜像事故

**现象：** 正式 FPK 在 NAS 上找不到本地测试镜像，或因 `pull_policy: never` 无法拉取，Project 不能启动。

**根因：** 正式 Compose 引用了开发机局部存在的 `localmediamanager-server:fnos-test`，把本地镜像状态误当成可发布依赖。

**修复：** 正式 Compose 使用版本化 linux/amd64 Release tag；默认由用户先导入经校验的合并镜像 tar，再上传 FPK。GHCR 可保留同 tag 备份，但不是 fnOS 安装前置条件。

**以后禁止：** 正式 FPK 出现 `fnos-test`、未校验 tag，或未确认合并镜像 tar 中 Server/Remote Edge 的 Image ID 与完整 revision 就宣称可安装；不得用安装阶段临时拉取 GHCR 代替用户预先导入本地 Release 镜像。

## 2. FPK 缺少主 Compose

**现象：** fnOS 安装时报：`open /vol*/@appcenter/localmediamanager/docker/docker-compose.yaml: no such file or directory`。

**根因：** 动态目录方案曾让 `docker-compose.yaml` 依赖 callback 首次生成，或打包 staging 只带 template。fnOS 的 `docker-project path = "docker"` 会在 callback 前读取主 Compose，因此安装直接失败。

**修复：** FPK 从一开始自带完整 `app/docker/docker-compose.yaml`；构建脚本在 fnpack 前检查 staging，preflight 在 fnpack 后解出最终 payload 再检查。

**以后禁止：** 只检查源码、不检查 staging/最终 payload；让 callback 首次创建主 Compose；在 fnpack 后手工补文件或重压 FPK。

## 3. `docker-compose.override.yaml` 依赖错误

**现象：** 本地 Compose 看似生效，fnOS Docker Project 安装或更新后挂载未生效，甚至主 Compose 缺失。

**根因：** 假设 fnOS `docker-project` 会按桌面 Compose CLI 规则自动加载 override，但该行为没有真实确认。

**修复：** 正式安装依赖完整主 `docker-compose.yaml`；稳定基线撤出动态 override。

**以后禁止：** 未经官方规范和真机证据依赖 `docker-compose.override.yaml`，或用 override 掩盖主 Compose 不完整。

## 4. 多 Root 冒号拼接错误

**现象：** 多个授权目录被生成成 `pathA:pathB:/media`，Compose 将冒号解释为 volume 字段分隔，导致非法挂载或错误路径。

**根因：** `TRIM_DATA_ACCESSIBLE_PATHS` 是冒号分隔列表，却被当作单一路径直接插入一条 volume。

**修复：** 稳定基线暂时只支持一个媒体 Root 到 `/media:ro`；动态多 Root 和 Root hash mount 已撤出正式包。

**以后禁止：** 把完整 `TRIM_DATA_ACCESSIBLE_PATHS` 当单一 volume source；拼接多路径到一条 mount；未经专项设计、测试和真机验收恢复动态多 Root。

## 5. `localmediamanager2/3` 重复 Project

**现象：** 更新或重试后出现 `localmediamanager2`、`localmediamanager3`，容器、端口和数据挂载分裂。

**根因：** 安装壳、资源配置或 lifecycle 自行创建/改名 Docker Project，而不是让 fnOS 管理固定项目。

**修复：** `config/resource` 的项目名和 Compose `name` 永远固定为 `localmediamanager`；lifecycle 不执行 `docker compose up` 创建旁路项目。

**以后禁止：** 用不同工作目录/项目名规避更新问题；在 callback 中创建第二个 Compose Project。

## 6. lifecycle 中 Docker 不可用

本节历史“不接管 Docker”现有窄例外为用户批准的媒体同步器，详见 Runbook；禁止任意 Compose 操作的约束不变。Docker 暂不可用时只暂存配置/明确状态，不因调用 status 失败中断安装，也不创建替代项目。

**现象：** 安装/升级阶段输出 Docker 不可用并返回失败，导致 fnOS 中断事务。

**根因：** 假设 package lifecycle 环境始终能调用 Docker CLI，或把 status 失败传播到 install/upgrade。

**修复：** fnOS 负责 Project 生命周期；callbacks 不依赖 Docker CLI。`cmd/main start/stop` 只维护必要状态并返回成功，status 在无 Docker 时返回 3。

**以后禁止：** callback 因 `command -v docker` 失败而阻断安装/升级；在 lifecycle 中直接接管 Compose；输出误导性的“docker不可用”作为安装错误。

## 7. status 无条件成功或硬编码容器名

**现象：** Server 已停止但 fnOS 仍显示运行，或 Compose 自动容器名变化后 status 误判。

**根因：** status 曾无条件返回 0，或硬编码完整容器名而忽略 Compose 命名规则。

**修复：** 使用 labels：`com.docker.compose.project=localmediamanager` 与 `com.docker.compose.service=localmediamanager-server`；inspect 实际 `.State.Running`。

**以后禁止：** status 无条件 0；匹配 `localmediamanager-localmediamanager-server-1` 等完整名字；Stopped 或 Docker 缺失仍返回运行。

## 8. 502 / Bridge / Gateway 错误

**现象：** APP 出现 502、Bridge 连接失败、白屏，Gateway 因 Server unhealthy 不启动或 Unix socket 不可用。

**根因：** 可能来自 Server 崩溃、healthcheck 失败、Bridge token 未生成、Gateway 依赖未满足、`/app/target`/socket 路径错误；历史上多层同时改动使根因混淆。

**修复：** 保持稳定 Gateway/nginx/iframe/entrypoint；先用 inspect 和日志区分 Server 进程与 healthcheck，再只修有证据的一层。

**以后禁止：** 看到 502 就同时修改 Gateway、Web base、iframe、Server 和 Compose；在 Server 未 healthy 前把问题归咎于 nginx。

## 9. SQLite WAL readonly 崩溃

**现象：** Server ExitCode 134、RestartCount 持续增长、Health curl exit 7；日志为 `SQLite Error 8: attempt to write a readonly database`。

**根因：** `DatabaseUpgradeRunner.UpgradeAsync` 的升级前检查用 `SqliteOpenMode.ReadOnly` 打开处于 WAL/恢复状态的正式数据库。即使只查询 `SchemaMigrations`，SQLite 也可能需要完成恢复写入，只读连接因此失败并终止 Server。

**修复：** 升级前检查改为 `SqliteOpenMode.ReadWrite`，保留 `Pooling=false`、原备份、Migration 校验和失败保护，让 SQLite 正常完成 WAL 恢复。

**以后禁止：** 删除 `.db-wal`/`.db-shm`、重建数据库、覆盖旧库、强制 `VACUUM`、删除 `/data`，或在没有证据时修改已正确的 healthcheck。

## 10. `/var/apps` 与 `/var/packages` 路径混用

**现象：** entrypoint、Web 或 app socket 找不到，或持久数据写到错误位置。

**根因：** 把应用安装目标和应用持久目录当成同一路径，使用旧的 `/var/packages/.../target` 或把数据写到 `/var/apps`。

**修复：** `${TRIM_APPDEST}` 用于应用 target（fallback `/var/apps/localmediamanager/target`）；`${TRIM_PKGVAR}` 用于持久数据/run/models/cache（fallback `/var/packages/localmediamanager`）。

**以后禁止：** `/var/packages/localmediamanager/target`、把 `/data` 绑定到应用 target、在 Web/Gateway 中发明新的宿主路径。

## 11. fnOS 授权路径只在临时 lifecycle 环境可见

**现象：** fnOS UI 已保存共享媒体目录，但 `config_callback`/启动阶段收到的
`TRIM_DATA_ACCESSIBLE_PATHS` 为空，Server 没有 `/media` 挂载，媒体目录 API 返回未授权。

**根因：** 包把一次 lifecycle 注入的环境变量当作唯一授权来源；未调用 fnOS 官方
`trim.file.getSharedAccessibleFolders` API，也没有持久化授权路径，因此停用→启用或
Compose 重建时无法恢复 UI 中已有授权。

**修复：** 在带 `TRIM_API_TOKEN` 的 callback 中通过
`/var/run/trim_open_gateway_apiscope.socket` 查询官方共享授权并缓存路径。此处早期“无 token 或
查询失败即未授权”的处理已被 `FNOS-MEDIA-AUTH-SINGLE-SOURCE` 取代：无 token 或临时失败使用
最后一次成功的官方授权路径，仅官方成功空结果清除。Compose 继续只生成真实 Source →
`/media:ro`，不创建应用自身 media 假回退。

**以后禁止：** 仅凭模板或单次 `TRIM_DATA_ACCESSIBLE_PATHS` 宣称授权已生效；不得硬编码用户
路径、把 token 写入缓存/日志，或在 API 空/错误时静默回退到 `${TRIM_PKGVAR}/media`。

## 事故处理模板

新增事故时记录：

```markdown
## 标题
**现象：** 可观察错误、退出码和日志。
**根因：** 已由代码、配置或真机证据确认的原因。
**修复：** 已验证的最小修复。
**以后禁止：** 可执行的发布门禁或明确禁令。
```

证据不足时写入 `CURRENT_STATE.md` 的“待验证事项”，不要提前收录为已确认事故。
## 2026-09-09 — FNOS-UPGRADE-IDENTITY

**现象：** fnOS 1.2.5 更新在 `INIT` 阶段报 `native-lifecycle-requires-root`。

**根因：** lifecycle 实际调用 `upgrade_callback` 时为非 root；controller 把 `config/privilege` 的默认运行身份误当成所有回调的运行时保证。

**修复：** 移除 INIT 全局 root 门禁。根据实际 UID 选择受保护的运行状态目录；需要 Docker socket、官方 API 或受保护文件时在具体阶段返回明确错误并写入诊断日志。

**永久规则：** 不得在 lifecycle 入口假设 root；权限检查必须贴近具体操作，且保留阶段、命令、返回码和 traceback 诊断。

## 2026-09-09 — FNOS-UPGRADE-TRUSTED-NATIVE-PACKAGE

**现象：** root 门禁移除后，fnOS 更新仍在 `INIT` 报 `untrusted-native-code`。

**根因：** 官方 TPK 解包文件由 `localmediamanager` 包用户 UID/GID 持有，不是 root；原校验把“非 root 所有”误判为可篡改。

**修复：** `trusted_file()` 允许 root 或解析得到的 package UID，继续拒绝符号链接及 group/world writable 文件和目录。

**永久规则：** fnOS 原生包校验不得假设 root owner；必须基于官方 package UID，并保留不可写与路径完整性检查。

## 2026-09-10 — FNOS-UPGRADE-CONTROL-PATH

**现象：** 非 root lifecycle 通过身份和 trusted-file 校验后，在访问 `media-auth-control` 时于 `/vol1` 报 `Permission denied`。

**根因：** `TRIM_PKGVAR` 是正确的官方运行时持久目录，但自定义安全 walker 要求每个挂载根都能以可读目录 fd 打开；fnOS 的 `/vol1` 只允许 O_PATH 穿越。

**修复：** 保留 `${TRIM_PKGVAR}/run/media-auth-control`，仅在 `O_RDONLY` 被拒绝时使用 `O_PATH|O_DIRECTORY|O_NOFOLLOW` 穿越该组件，不修改系统目录权限。

**永久规则：** fnOS 存储挂载根的权限模型必须通过 descriptor 方式适配，不能为了 lifecycle 状态放宽 `/vol1` 或 @appdata 权限，也不能把控制状态迁移到硬编码目录。

## 2026-09-10 — FNOS-UPGRADE-AUTH-SUBPROCESS

**现象：** `RESOLVE_AUTH` 启动授权查询子进程时报 `Operation not permitted: '/'`。

**根因：** 父进程已是 euid=984，仍在 `subprocess.run()` 中重复设置 `user/group/extra_groups`；fnOS 非 root 进程不能执行该组切换，异常来源是 Popen 的 pre-exec，而不是授权 API。

**修复：** 查询子进程继承 lifecycle 身份，保留固定脚本/固定 `query` 参数、最小环境、超时和输出捕获；移除重复身份切换及强制 cwd。

**永久规则：** lifecycle 已以 package UID 运行时，不得在子进程再次设置 uid/gid/附加组；只有实际需要且拥有提权上下文时才允许身份切换。

## 2026-09-10 — FNOS-MEDIA-AUTH-SINGLE-SOURCE

**现象：** 官方授权查询曾成功，但后续 worker 因无 token 将其解释为查询失败，清空 `/media`；另一份 shell resolver 的缓存与 Python controller 脱节。

**根因：** 两套授权解析实现各自维护状态，且 controller 子进程未传入 `TRIM_PKGVAR`，无法读取持久授权文件。

**修复：** 以 Python controller 的 `query()` 为唯一授权真源和持久状态写入者，官方 API 成功结果原子写入 `${TRIM_PKGVAR}/run/fnos-authorized-media-path`；无 token 或临时 API 失败读取最后成功值；仅官方成功空结果清除；`reconcile()` 不再写入或清除该状态，并删除重复 shell 实现。

**永久规则：** fnOS 授权解析必须只有一个状态真源；临时查询失败不得清除最后一次成功授权，只有官方明确空授权才允许清除。

## 2026-09-10 — FNOS-MEDIA-AUTH-APPLY-RECONCILE

**现象：** 授权缓存和 `docker-compose.yaml` 已包含正确的媒体 Source、`/media:ro` 与授权环境变量，但现有 Server 容器仍无 `/media`；Server 手工 force-recreate 后 Gateway 仍保留旧上游状态。

**根因：** 原生控制器只发布配置并调用未带 `--force-recreate` 的 Compose `up`，Docker 可能复用旧容器；Server 重新创建后仅向 Gateway 发送 HUP，未刷新 Gateway 容器运行态。

**修复：** 仅在实际 Mount/环境不一致时，由现有受限 reconcile 固定强制重建 Server；Server healthy 后，若 Gateway 原本运行，再强制重建固定 Gateway 并等待 socket/health 恢复。无变化不重建，不操作 Remote Edge、Volume、`/data`、数据库或媒体。

**永久规则：** 仅凭 Compose 文件正确不得宣称授权已应用；不得依赖用户手工 force-recreate，不得以 `down -v`、删除 Volume 或重启 Edge 绕过同步问题。

## 2026-09-10 — FNOS-MEDIA-STAGED-NO-CONSUMER

**现象：** 1.2.7 的 package 用户 upgrade callback 正确生成授权 Compose，但因无 Docker socket 权限写入 `staged-awaiting-platform-start` 后退出；随后 root `status` 只执行 `docker ps/inspect`，运行容器长期无 `/media`。

**根因：** `reconcile()` 的 staged 分支没有绑定任何升级后确定会运行的 privileged 消费者；`main start` 未再次发生，现有 root status 路径只读检查 Running，未调用 reconcile。

**修复：** 复用同一 Controller，把升级后真实存在的 root `cmd/main status` 设为精确 staged 状态的一次性消费者：锁内流转 `staged → privileged-reconciling → synchronizing → synchronized`；普通 status 不触发 reconcile。Docker/权限失败写 `synchronization-failed-privileged-reconcile` 和现有诊断日志。

**永久规则：** 异步 staged 状态必须有真实、确定、可测试的 privileged 消费入口；不得假设平台会再次 start，不得让每次 status 任意重建，也不得另建第二套同步系统。

## 2026-09-11 — FNOS-MEDIA-STAGED-PREMATURE-FAILURE

**现象：** 1.2.8 的 root status 已消费 staged，但首次轮询早于平台创建新 Server；控制器报 `privileged-reconcile-target-unavailable` 并写入 `synchronization-failed-privileged-reconcile`。约 30 秒后 Server healthy，后续 status 因状态已是 failure 而不再同步 `/media:ro`。

**根因：** `consume_staged()` 把 `reconcile()` 明确写回的 `staged-awaiting-platform-start`/`staged-docker-unavailable` 临时结果再次转换为异常，统一异常处理又无条件覆盖成永久 failure，混淆了平台启动时序和真正同步错误。

**修复：** 临时 unavailable 保持对应 staged，记录 deferred 并由下一次 root status 重试；只有 Compose、挂载安全保护、容器重建、Mount 核验或健康恢复实际抛错时才写 privileged failure。成功仍进入 `synchronized`，普通状态仍只读。

**永久规则：** privileged staged 消费必须区分“目标尚未出现”和“同步命令已失败”；不得把 fnOS 平台暂未就绪固化成永久失败，也不得把真实 Docker/安全/健康错误变成无限重试。

## 2026-09-12 — SCRAPER-SERVICES-COMPOSE-PERFORMANCE

**现象：** 真机 Compose 只有 LMM Server/Gateway/Remote Edge，但 Server 仍引用 `metatube:8080`、`scraper-proxy:17890`；容器 DNS 无法解析，MetaTube/JavBus 检测失败。影片墙可见卡片逐张调用 `cover-crop`，造成额外 HTTP 请求。

**根因：** 发布 Compose 模板从未定义刮削 service；前端没有批量 crop 请求。

**处理：** 在三份同源 Compose 中补齐 MetaTube 与标准 Squid forward-proxy service，仅加入 `scraper-proxy-net`；MetaTube 使用 `${TRIM_PKGVAR}/scraper/metatube` 持久目录。新增批量 `/api/videos/cover-crops`，前端按微任务批量聚合并缓存 crop 请求，保留图片懒加载和既有 SQLite/媒体授权语义。

**验证/限制：** Bridge 628/628 与 Web build 通过；隔离 Docker 已验证 MetaTube 8080 与 Squid 17890 启动。真实 fnOS DNS、代理、MetaTube/JavBus 和性能数据待用户安装验收；不得将本地结果替代真机结论。

**永久规则：** 任何 Compose 引用的内部刮削主机必须有同名 service 或经证实的外部服务；协议必须匹配（HTTP forward proxy 不得用 `/scrape` API 冒充）。影片墙不得重新引入逐卡重复 crop 请求。

## 2026-09-12 — SCRAPER-DIAGNOSTICS-LOOPBACK-AND-CROP-BATCH

**现象：** 真机点击 Provider“刷新检测”时，MetaTube 可由 Server 直接访问 `metatube:8080`，但诊断日志同时出现 `127.0.0.1:5800`、`127.0.0.1:9207` 并等待约 30 秒；影片墙批量接口出现 `ids=807`、`807,821` 等累积重复请求。

**根因：** 5800/9207 是 MDC-NG 历史 Web/API 默认地址，ProviderDiagnostics 与 MetaTube 并行执行导致日志观感混淆；MetaTube 地址解析只覆盖 127.0.0.1:8080/localhost:8080，未覆盖旧设置行。crop 聚合只使用 microtask，无法覆盖跨任务到达的可见卡片；image-ticket 没有合并并发请求。

**处理：** Docker Provider 开启时优先使用 `LMM_DOCKER_PROVIDER_METATUBE_URL`；保留 MDC-NG 5800/9207 仅供 MDC-NG。crop 使用 16ms 有界聚合窗口，ticket 使用 in-flight 合并。未找到可信的日本上游代理配置，拒绝硬编码未知出口。

**永久规则：** Provider 诊断的 DNS/TCP/HTTP 必须针对同一 Provider 的实际 URL；历史兼容地址不得污染 Docker MetaTube 结果。批量接口不得因可见卡片分批回调重新形成累积重复请求；无证据时不得伪造代理上游。

## 2026-09-12 — FNOS-SCRAPER-UPSTREAM-MISSING

**现象：** Server 已通过 `scraper-proxy:17890` 发出 JavBus/外部图片请求，但 Squid access log 显示 `HIER_DIRECT`；MetaTube 容器没有代理环境，多个外部 Provider 出现 reset 或 30 秒 timeout。

**根因：** 已发布的 Squid 基础配置只有允许访问的 forward-proxy 端口，没有任何 `cache_peer` parent 或 `never_direct`；MetaTube Compose 也未注入代理变量。项目当前源码、Git 全历史、分支和本机归档中均没有可验证的日本上游地址、端口、协议或认证配置。

**修复：** 增加应用私有 `upstream.conf` 入口，只接受 Squid-compatible parent；运行配置强制禁止 DIRECT，缺配置 fail-closed。MetaTube 外部 HTTP/HTTPS/ALL proxy 指向同一 scraper-proxy，内部服务经 `NO_PROXY` 直连。真实日本节点参数仍须用户提供后验收。

**以后禁止：** 不得以“Squid 端口可访问”代替上游出口验收；不得在缺少 parent 时允许 `HIER_DIRECT`；不得硬编码未知 IP、账号、密码，或把 SOCKS/VLESS/Trojan/Clash 当作 Squid parent 直接使用。

## 2026-09-12 — FNOS-SCRAPER-SINGBOX-REALITY-INCOMPATIBLE

**现象：** 用户提供的 Japan-Tokyo 节点在 Windows verge-mihomo 中正常，但 sing-box 1.13.2/1.14.0 连接时出现 `reality verification failed`；隔离环境无法证明外部出口。

**根因：** 当前节点服务端要求新版 REALITY ClientHello 兼容性；sing-box 适配层未能完成该握手。不能通过关闭 Reality 校验或改用 DIRECT 绕过。

**修复：** 按用户明确批准，移除 sing-box 适配层，改为私网 `xray-egress`，使用 Xray-core 26.9.9、私有 HTTP inbound 18080 和 Squid parent；配置仍只从应用私有 egress 目录读取，Squid 继续 `never_direct` fail-closed。

**以后禁止：** 未通过 Xray Reality 握手、Squid 无 `HIER_DIRECT`、实际日本出口和 MetaTube 外部 Provider 验证前，不得打包或宣称日本出口已生效；不得要求用户更换已在使用的节点。

## 2026-09-28 — MOVIEWALL-INITIAL-LAYOUT-DEADLOCK

**现象：** 影片墙 route/mount/settings/libraries 正常，但 initialLayoutReady=false，测量组件从未挂载，首次影片查询未发出，页面一直 loading。

**根因：** WorkspacePage 的 loading/empty 条件隐藏结果 children，而初始 measure-only grid 位于 children；首次 load 又要求布局已就绪，形成测量与查询的初始化循环依赖。1.4.7 真机日志与本地旧 production bundle 复现共同确认。

**修复：** 1.4.8 将隐藏、零占位、真实 measure-only grid 独立挂载在 WorkspacePage loading/empty 门槛之外；保留 initialLayoutReady=false、真实容量和查询门槛。两分辨率各5次进出、刷新及关联交互本地回归通过，临时日志确认后移除；NAS升级验收待用户进行。

**以后禁止：** 初始化查询依赖布局测量时，不得让测量 subtree 又依赖查询完成、loading=false 或 items 存在；不得用默认ready、固定容量、timeout或删除布局门槛掩盖循环依赖。需保留结构门禁与真实浏览器首次查询顺序回归。

## 2026-10-28 — FNOS-REGISTRY-OFFLINE-TAR-UNTAGGED-XRAY

**现象：** 完整离线镜像归档和严格候选预检无法稳定覆盖 Compose 中的 Xray 服务；digest-only 镜像引用不能作为普通 `docker save`/`docker load` 后可加载的精确 repo tag。

**根因：** 镜像打包流程原先只打包 Server 与 Remote Edge，而当前 Compose 还依赖 Amane、Xray、MetaTube、Squid 和 Gateway proxy。Xray 又只配置 digest 引用，导致离线包无法按 Compose 的确切 tag 恢复完整运行环境。

**修复：** 当前三份生产 Compose 的全部七个服务统一使用 `pull_policy: missing`；Xray 改用同一镜像内容的 `teddysun/xray:26.9.9` tag。打包、预检和候选拉取工具按 Compose 动态收集全部唯一镜像，并在导入/拉取后逐项校验平台、标签及 Server/Edge revision。

**以后禁止：** 不得只打包 Server/Edge 却声称离线包可完整恢复应用；离线 tar 必须精确包含 Compose 所需所有唯一镜像 tag，不得包含未标记镜像或额外镜像。Registry 本地模拟不能代替 fnOS 真机拉取与失败回退验收。

## 2026-10-28 — FNOS-REGISTRY-MISSING-POLICY-LATEST-TAG

**现象：** Compose 采用 `pull_policy: missing`，但 MetaTube 与 Squid 使用 `latest`；这会削弱已有镜像复用目标，使重复启动可能仍尝试 Registry 拉取。

**根因：** Docker Compose 对 `latest` 使用特殊 pull 行为，不能把它等同于普通固定 tag 的 missing 策略。

**修复：** 将三份 Compose 的 MetaTube/Squid 改为固定 tag `1.4.0` 与 `6.6-24.04_beta`。Registry manifest digest 分别与原 `latest` 完全相同；本机 pull 后 Image ID 也保持不变。Candidate 与 release preflight 均拒绝 `latest`。

**以后禁止：** `pull_policy: missing` 的 Compose 不得引用 `latest`；依赖镜像必须固定为经核验的可加载 tag，并纳入完整七镜像离线包。

## 2026-11-01 — FNOS-LIFECYCLE-DUAL-OWNERSHIP（2.1.4–2.3.0 连续安装/升级失败）

**现象：** 2.1.7 “执行更新初始化脚本失败”；2.2.2/2.2.9 升级日志 `dependency failed to start: container localmediamanager-xray-egress-1 is unhealthy` 后 `LMM-UPGRADE-FAILED stage=DOCKER_PROJECT_BOOTSTRAP`；2.3.0 `persistent-data-mount-mismatch`，应用中心回滚登记为 2.2.2，而 2.3.0 容器被手工启动，形成“登记 2.2.2、运行 2.3.0”的混合状态。

**根因（真实诊断日志与 Git 对比确认）：** 为“提速安装”加入的生命周期改造与 fnOS 应用中心争夺 Compose 所有权：回调执行全项目 `compose up --force-recreate`（`dc65092`），使可选 Xray 健康成为升级门槛；去掉 Xray 依赖的修复只改了 app Compose，未改控制器实际使用的 `cmd/media-auth.compose.yaml`；init 镜像门禁反复加入/撤销；离线 tar 扫描会逐个加载用户目录下所有镜像包；2.3.0 引入 `${LMM_PERSIST_ROOT:-/var/packages/localmediamanager}`，平台创建的 Server 挂到另一 `/data`；同版本反复打包、FPK 与镜像版本分离、2.2.3–2.3.0 未提交即安装。FFmpeg 固定运行层只影响开发机构建，不是原因。

**修复：** 见 CHANGE_LOG「FNOS-INSTALL-UPGRADE-SOURCE-FIX」：只保留三核心服务、单一 Compose 来源、`${TRIM_PKGVAR:?}`、只读 init 数据源守卫、Server 数据身份校验、控制器只同步 Server 媒体挂载、发布门禁（干净树、版本未用过、revision=HEAD、锁定运行层）。

**以后禁止：** 生命周期中 pull/load/扫描镜像或全项目 `compose up`；接管或删除非自己创建的容器；Compose 中出现带默认值的持久路径或第二个持久化根变量；Compose 与控制器模板不一致；同版本号重复打包或 FPK/镜像版本分离；用未提交代码或门禁失败的产物安装 NAS；手工修改 NAS live Compose/脚本后不回写源码并重新发布。

## 2026-11-02 — FNOS-OFFLINE-TAR-INCOMPLETE-MULTIPLATFORM-INDEX

**现象：** 用户导入 2.3.x 三镜像 tar 后 fnOS 只显示 Server、Remote Edge，`nginx:1.27-alpine` 不出现；安装被镜像预检或应用中心 `No such image` 拦截，反复失败。

**根因：** 打包机 Docker Desktop（containerd 存储）`docker save` 官方多平台镜像时写入完整 16 平台 index，却只包含 amd64 的 blob；fnOS 导入遇到不完整 index 静默跳过。包检查只看 manifest.json，未发现。

**修复：** 网关改为本项目构建的单平台版本化镜像 `localmediamanager-gateway:<VERSION>`；镜像包生成与预检强制校验 index/manifest 引用的全部 blob。

**以后禁止：** 直接把上游多平台镜像 tag 打进离线包；只凭标签列表判断离线包完整；交付前不做一次干净环境 `docker load` + `docker image ls` 实测。
