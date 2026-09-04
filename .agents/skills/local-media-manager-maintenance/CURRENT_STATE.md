# 当前状态

## 2026-09-04 - 新唯一源码发布基线

- Git commit：`3d6c4901b174a4107f0b47fceb566338c8e49c1e`
- baseline tag：`baseline-1.1.2-20260904`
- 说明：当前正式源码、测试、fnOS 发布源码和维护文档已纳入 Git；本地临时目录、历史产物、TestResults 和 FPK 已通过 `.gitignore` 排除但保留在磁盘。
- 验证：Bridge 605/605；Server/Migration build；Web build；Tauri cargo check；lmm-test `/health=200`；GeneratedCover/Library 专项 24/24；fnOS Compose config PASS。
- 发布限制：尚未发布 GHCR、生成 FPK 或部署 fnOS。

最后核对日期：2026-09-01。以下状态来自当前工作树、本地隔离容器、最终 FPK payload 和 GHCR 只读检查；真实 fnOS 部署仍待用户更新验收。

## 当前版本

- fnOS manifest：`1.0.6`
- Compose Server image tag：`1.0.6`
- Bridge/Migration 项目版本：由根目录 `VERSION` 注入（当前 `1.0.6`）
- Server API/About、Web、User-Agent：由同一 `VERSION` 注入（当前 `1.0.6`）

结论：当前待真机验收的 fnOS 发布包为 `1.0.6`，About、Web、Server、FPK manifest 和 Compose image tag 已统一。后续只维护根目录 `VERSION`，再运行版本同步/打包流程，并按 `SKILL.md` 的三段单数位进位规则递增。

## 当前镜像

- 地址：`ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:1.0.6`
- Digest：`sha256:02d08a505e68d8ce5823b586d6cf6a82b366e7c7cff935e80db60e0ef82a3ca4`
- OCI index Digest：`sha256:0c4c2c92420f7b63af6629de933551480e69bca6ec03fd6530b0268b0bdd7aa2`
- linux/amd64 manifest：`sha256:e78651a3f317355d94adc8ef23cc14627bfa5ea2baaaf14e0c7cff7a886dc5a8`
- 2026-09-01 通过 `docker buildx imagetools inspect` 和真实 `docker pull` 确认 GHCR 可见。

## 当前 FPK

- 路径：`D:\自用软件\源代码目录\本地媒体管理器\artifacts\fnos-version-unified-1.0.6\localmediamanager-1.0.6.fpk`
- SHA256：`019C79C8C2481D6CF778D92A1F7CB9262BE7735E605D198B8CD93F465C12403A`
- 大小：`11,374,808` bytes
- SHA-256：`8537B5B6478F320734E954771CE49D817780A59111BCC017DA894CC9D6BC8AD6`

产物存在不等于已经在真实 fnOS 安装、更新或验收。

## 当前 fnOS 安装壳

- Docker Project 固定为 `localmediamanager`。
- FPK 源码自带 `fnos/app/docker/docker-compose.yaml`。
- Server/Gateway 使用静态 Compose；生命周期不生成或替换主 Compose。
- Server 健康检查：`curl http://127.0.0.1:47831/health`。
- Gateway 等待 Server healthy，通过 `/app/target/app.sock` 对接 fnOS。
- `/data`、`/media`、`/models`、`/cache` 和 `/app/target` 挂载结构当前保持稳定方案。
- `cmd/main status` 通过 Compose project/service labels 查找 Server；Running 返回 0，Stopped 或 Docker CLI 不可用返回 3。
- install/upgrade/config callbacks 当前只执行只读授权诊断，不调用 Docker，也不生成 Compose。

## 当前真机状态

- 已知真机前置状态：`0.9.19` 曾因 SQLite 升级前检查用只读连接打开 WAL/恢复状态数据库而崩溃，表现为 ExitCode 134、持续重启、Server unhealthy、Gateway 依赖失败。
- 当前源码已将 `DatabaseUpgradeRunner.UpgradeAsync` 的升级前检查改为 `SqliteOpenMode.ReadWrite`，并保留 `Pooling=false`、备份、Migration 校验和失败保护。
- `1.0.0` 镜像和 FPK 已生成。其 Server 在隔离容器连续重启 3 次均为 `/health=ok`、`RestartCount=0`，并通过最终 FPK payload preflight；真实 NAS 更新、RestartCount、Health 与页面访问仍待用户验收。

## 当前已知故障与限制

1. Desktop Tauri 和部分业务/User-Agent 仍为历史 `0.9.18`，不属于当前 fnOS 发布包。
2. 当前正式 Compose 只适合单一媒体 Root。`TRIM_DATA_ACCESSIBLE_PATHS` 若包含多个冒号分隔路径，直接作为 volume source 会有解析风险；多 Root 未获稳定验收，禁止在正式包重新启用动态方案。
3. fnOS 目录当前在 Git 中为未跟踪状态，不能声称存在一个可复现的 fnOS Git 提交回滚点。
4. 授权目录诊断已进入 package lifecycle，但其在真实 fnOS 上的用户名/UID/GID、变量值和目录可读性仍需真机结果确认。

## 待验证事项

- 在真实 fnOS 更新 `1.0.0` 后，Server 是否持续运行、RestartCount 不再增长、Health 是否 healthy、`/health` 是否 200。
- Gateway 是否随 Server healthy 后启动，APP 是否无 502、无白屏并正常打开。
- 已有 `/data`、数据库、Migration 0019/0020、评分、收藏、标签和媒体是否原样保留。
- `TRIM_DATA_ACCESSIBLE_PATHS` 在真实生命周期中的实际值、单 Root 可读性及授权诊断输出。
- 以后正式发布前完成五处版本统一和最终 FPK payload preflight。

## 当前回滚点

fnOS 安装壳的已知稳定恢复产物：

- 路径：`D:\自用软件\源代码目录\本地媒体管理器\artifacts\fnos-stable-recovery-final-20260901\localmediamanager-0.9.17-fnos-installfix.fpk`
- 大小：`9,113,968` bytes
- SHA-256：`024D6F11AC4A081438D0B7EC6B5B4DB6B0B4309EA4400BFFFC20DD5FB3BC19E6`

它是 fnOS 安装壳回滚参考，不是整个项目的代码回滚依据。不得用它覆盖新业务代码、Migration、正式 `/data` 或数据库。因 `fnos/` 当前未跟踪，尚无可确认的对应 Git commit；不得编造提交号。

## 状态更新要求

每次更新本文件都要标明证据来源。没有真机日志或用户验收时，写“待真机验证”，不得把本地 Compose、镜像 pull 或 FPK 生成结果写成真机 PASS。
