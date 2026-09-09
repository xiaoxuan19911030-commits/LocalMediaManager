# fnOS 事故记录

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
`/var/run/trim_open_gateway_apiscope.socket` 查询官方共享授权并缓存路径；新原生同步器以当前
查询为权威，不永久沿用无 token 的旧缓存，空/失败保持明确未授权。Compose 继续只生成真实 Source →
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
