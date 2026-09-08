# 当前状态

## 2026-09-08 - fnOS 授权路径持久化修复 1.2.2 发布准备

- 当前版本基线提升为 `1.2.2`。修复 lifecycle 在 `TRIM_DATA_ACCESSIBLE_PATHS` 为空时通过 fnOS 官方 `trim.file.getSharedAccessibleFolders` 重新读取共享授权，并将真实路径缓存到应用 run 目录供后续启动使用。
- 已授权时仍只生成真实 Source → `/media:ro`；API 空/错误时保持明确未授权，不创建应用自身 media 假回退。未修改前端媒体选择器、数据库、媒体数据、Remote、Gateway 或 SQLite。
- 官方 resolver 回归与 `fnOS media authorization regression` 隔离测试通过；Server/Edge 新镜像、合并 tar、FPK 与真机结果待本轮发布后补录，Codex 不上传 NAS。

## 2026-09-08 - fnOS 媒体授权修复 1.2.0 发布准备

- `1.1.9` 已存在，当前修复版本按单数字进位规则调整为 `1.2.0`。
- 发布基线包含 fnOS 授权媒体目录到 `/media:ro` 的永久修复与专项门禁；源码提交、正式镜像、合并镜像 tar 和 FPK 须使用同一 `1.2.0` 基线。
- Codex 只生成并预检本地产物，不上传或安装 NAS；真机 Source、ReadOnly 和目录 API 结果待用户手动导入镜像及安装 FPK 后验收。

## 2026-09-07 - Remote Edge 限流修复 1.1.8 发布阻塞

- 当前源码提交：`2f233e9`；版本已递增为 `1.1.8`。
- 本地 Docker Desktop 4.90.0 / Engine 29.7.2 / buildx 0.36.1 已恢复；Server 与 Remote Edge 镜像本地构建通过，OCI revision 为 `2f233e9`。
- GHCR Push 因当前登录凭据无效返回 `unauthenticated: User cannot be authenticated with the token provided.`；未生成 FPK、未部署或升级 NAS。
- Remote Edge 专项 7/7、Bridge 全量 626/626、Web build、Tauri cargo check 均通过。

## 2026-09-07 - Remote Device 管理 UI 空响应解析阻塞

- 真机手动 Smoke 已确认 Windows 能通过 Remote Edge 创建配对请求，fnOS Web 能显示相同请求。
- fnOS Web 执行批准后，Server 操作已先完成，但前端将成功的空响应强制作为 JSON 解析，显示 `Unexpected end of JSON input`，并阻止列表立即刷新。
- 当前结论：已在 1.1.7 源码中完成最小前端修复，成功空响应不再强制解析 JSON；原认证协议、Remote Auth 表、Gateway、媒体和数据库业务未修改。
- 验证：空响应/正常 JSON 专项 2/2、远程设备筛选 2/2、Web build、Tauri cargo check、Bridge 全量 626/626 通过。1.1.7 镜像、FPK、fnOS 原地升级与真机管理操作刷新仍待执行，完成前 Windows ↔ NAS 客户端不得正式收尾。

## 2026-09-07 - Windows Desktop 1.1.6 正式目录部署候选

- 源码提交：`7808ef4413c13a295631ba59302e00198ef9627b`；正式部署目录：`D:\自用软件\部署安装目录\本地媒体管理器`。
- Desktop 为 `1.1.6`；Bridge/Migration 均为 `1.1.6+7808ef4413c13a295631ba59302e00198ef9627b`，三者来自同一次 Release 构建。
- 实际运行 Desktop 与唯一 Bridge 均来自正式部署目录；本机 `/health` 返回 `1.1.6`、数据库可用。`数据`、`plugins`、`backups`、`tmp` 未被替换。
- 旧程序资源备份位于 `D:\自用软件\备份目录\本地媒体管理器\desktop-deploy-pre-1.1.6-correct-20260907-122839`；三个现有快捷方式均已指向正式目录。
- 当前限制：Local→Remote→Local→Remote 仍需用户在正式安装版手动完成，未通过前不得宣称 Windows ↔ NAS 客户端正式收尾。错误安装目录 `D:\Local Media Manager Next` 尚未删除，也不作为正式验收来源。

## 2026-09-07 - fnOS 1.1.5 局域网 Remote Edge HTTPS Smoke 候选

- 目标版本：`1.1.5`；仅为局域网真机联调新增 Remote Edge `192.168.3.17:47931` 主机映射和 `/vol1/@appdata/localmediamanager/tls:/certs:ro`。
- Server 继续仅内部 `expose: 47831`，Gateway、app.sock、`/data`、`/media`、`TRIM_DATA_ACCESSIBLE_PATHS`、认证协议和媒体业务未修改。
- 测试 CA 根证书已安装到 Windows 当前用户受信任根；Edge 证书 SAN 包含 `IP:192.168.3.17`。证书/私钥不在 Git、镜像、FPK 或 Compose 中；NAS 私钥为 `0600 root:root`。
- 发布门禁：Compose config、Web、Server、Remote Edge、Tauri cargo check 与 Bridge 626/626 已通过。
- 当前限制：镜像、FPK、fnOS 原地升级及 Windows 真机 Remote Smoke 尚未执行；公网入口仍禁止开放。

## 2026-09-06 - fnOS 1.1.4 发布准备与真机升级阻塞

- 发布源码提交：`120c99ce8f105230e524260f511cb7a3eacb1f48`；版本：`1.1.4`。
- Server OCI index digest：`sha256:9328d0d466b0cfd83aad74f6460632eeeb3ea9059a3795533493056753d35975`；linux/amd64 manifest：`sha256:74bad440c26058a729f679a06e32772aba544827dde2eddd88800ffd84022074`。
- Remote Edge OCI index digest：`sha256:bbb44c9bb43c199ed5b2379ea6e56940aa7ffa0311cbb5acb448b9d26492329b`；linux/amd64 manifest：`sha256:36630d99d354fa171a509281eeecc8078816b988861fe0a0df04edebd253c9f0`。
- 两个镜像的 OCI source revision 均为上述发布源码提交；FPK：`artifacts/fnos-1.1.4-release-20260906/localmediamanager-1.1.4.fpk`，SHA256：`773A055B8CF4412E70E76D5ADF5AA4A14E7F3D53C17DE39A86E53DF318797314`。
- 发布前验证：Web、Bridge、Remote Edge 构建通过；Registry 拉取、Compose、FPK payload/preflight 和隔离持久数据升级模拟通过。
- 真机状态：首次升级因 Remote Edge GHCR 包为 Private 而在拉取阶段被安全中止；包已改为 Public 并经匿名 Registry 拉取验证。第二次原地升级进入 80% 后持续无进展，未出现成功或失败终态。未执行卸载、重建数据库、清理 WAL/SHM 或媒体操作；真机健康、页面、RestartCount、日志回归均未完成，禁止宣称部署成功。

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
