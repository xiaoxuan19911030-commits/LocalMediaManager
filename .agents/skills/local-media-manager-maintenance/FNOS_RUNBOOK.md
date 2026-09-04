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

## Compose

- Project 名永远固定为 `localmediamanager`；`fnos/config/resource` 与 Compose `name` 必须一致。
- Server service 固定为 `localmediamanager-server`；状态判断依靠 Compose labels，不依赖完整容器名。
- Gateway service 保持稳定实现，依赖 Server healthy。
- Server 镜像必须是可拉取的版本化 GHCR linux/amd64 镜像；禁止正式包使用 `fnos-test` 或 `pull_policy: never`。
- `/data` 绑定 `${TRIM_PKGVAR}/data`；`/app/target` 绑定 `${TRIM_APPDEST}`。不要混淆 `/var/packages` 的持久目录与 `/var/apps` 的应用目标目录。
- FPK 必须在没有媒体授权时也有合法启动路径；媒体目录不能成为 Project 创建和 APP 打开的前置条件。
- 当前稳定范围是单 Root 到 `/media:ro`。多个授权路径不得拼成 `pathA:pathB:/media`，也不得未经专门验收自动生成多个 mount。
- 禁止依赖未经 fnOS 真实确认的 `docker-compose.override.yaml`。

修改 Compose 前先确认用户任务明确允许；当前任务冻结 Compose 时不得顺手调整变量、healthcheck、Gateway、挂载或网络。

## Lifecycle

fnOS 负责 Docker Project 的创建、启动、更新和停止。package lifecycle 不直接接管 Compose。

- `install_init`、`install_callback`：不得首次生成主 Compose，不得要求 Docker CLI 可用。
- `upgrade_init`、`upgrade_callback`：不得删除数据或创建新 Project 名，不得用动态 Compose 改写稳定安装壳。
- `config_callback`：只做明确批准且不破坏安装的动作；当前实现仅写应用自身目录中的只读授权诊断。
- `uninstall_callback`：默认保留 `/data`、models 和 cache；任何删除选择由 fnOS 卸载界面和用户决定。
- `cmd/main start|stop`：让 fnOS 完成 Docker 生命周期，不自行运行 `docker compose up/down`。
- `cmd/main status`：Running 返回 0；Stopped、容器不存在或 Docker CLI 不可用返回 3；其他非法参数返回 1。

生命周期脚本不得因 Docker CLI 不存在而阻断安装或升级。不得产生 `localmediamanager2`、`localmediamanager3`。

## Gateway

- fnOS 入口为 `/app/localmediamanager`，Gateway 通过 Unix socket `/app/target/app.sock` 对接平台。
- Web 静态资源来自 `/app/target/docker/web`。
- Server 在共享 run 目录生成 Bridge token，Gateway 只在内部读取并为 `/api/` 注入 `X-LMM-Session`。
- token 不返回 Web、不写日志、不持久化到普通配置。
- Gateway 只在 Server healthy 后启动。出现 502 时先区分 Server 退出、healthcheck 失败、token 未生成、Unix socket 不存在和 nginx 路由错误，不要同时改多层。

## Docker 与健康检查

发布前核对：

1. 镜像 tag 与 manifest/Server/Web 目标版本一致。
2. `docker buildx imagetools inspect <image>` 有 `linux/amd64` manifest，并记录 index Digest。
3. `docker pull <image>` 成功。
4. Server entrypoint `/app/target/docker/server-entrypoint.sh` 与 Gateway entrypoint 都在最终 FPK payload 中。
5. Server healthcheck 所用 `curl` 在镜像内存在，实际地址为 `http://127.0.0.1:47831/health`，返回 200。

诊断 unhealthy 时必须先取得：

```text
docker inspect <server-container>
docker logs --tail 300 <server-container>
docker inspect --format '{{json .State}}' <server-container>
docker inspect --format '{{json .State.Health}}' <server-container>
```

明确区分“进程退出”和“进程存活但 healthcheck 失败”，记录 ExitCode、RestartCount、OOMKilled、Error、StartedAt、FinishedAt 和 Health log。只有直接证据证明 healthcheck 配错时才修改 healthcheck。

## 权限与授权目录

- package 身份以 `fnos/config/privilege` 和真实 `id` 结果为准，当前配置用户名/组名为 `localmediamanager`。
- `TRIM_DATA_ACCESSIBLE_PATHS` 由 fnOS 应用访问权限提供；多个路径以冒号分隔。只有在真实生命周期环境中读到的值才可作为证据。
- 授权诊断必须在 fnOS package/native lifecycle 身份下运行，不能用 Docker 内 root 或宿主 root 代替。
- 诊断只可检查路径存在、进入、列目录和读取一个普通样本文件；结果只写 `${TRIM_PKGVAR}/run` 等应用自身目录。
- 禁止为通过测试执行 `chmod`、`chown`、`setfacl`、写入或删除媒体文件。
- 远程挂载只验证 fnOS 已存在且可授权的目录，不自动配置 SMB/NFS。

## 更新与发布

1. 读取 `CURRENT_STATE.md`，再核对真实已安装版本和当前工作树。
2. 使用 `SKILL.md` 的统一三段单数位版本规则。历史 `0.9.20` 之后禁止生成 `0.9.21`；未另行指定时使用 `1.0.0`。
3. 统一 About、Web、Server、manifest 和 Compose image tag。
4. 只构建任务涉及的 Server/Web；禁止夹带未验收修改。
5. 发布 linux/amd64 Server 镜像，记录 GHCR 地址和 Digest，执行真实 pull。
6. 从干净 staging 运行 `fnpack build`，不得覆盖旧包。
7. 对最终 FPK 做只读 payload 检查和 SHA-256 计算；生成后不得二次修改。
8. 用户未明确要求时不部署 NAS，不上传 FPK，不触碰正式数据。
9. 将确证的版本、镜像、产物和真机结果更新到 `CURRENT_STATE.md`。

## 发布前强制检查

- FPK 格式、manifest、版本一致。
- `app/docker/docker-compose.yaml` 在 staging 和最终 FPK payload 中均存在、非空。
- 最终包内 Compose 在零媒体 Root 和当前支持的单 Root 场景下 `docker compose config` PASS。
- Server/Gateway entrypoint 和 Web assets 存在。
- Project 固定 `localmediamanager`。
- 无 `fnos-test`、无 `pull_policy: never`、无错误 `/var/packages/.../target`、无 `pathA:pathB:/media`、无 override 依赖。
- GHCR linux/amd64 manifest 和真实 pull PASS。
- lifecycle 无 Docker CLI 时不阻断 install/upgrade；status Running=0、Stopped=3、无 Docker=3。
- `/data` 挂载和 Migration 不因安装壳更新而改变。

其中任何硬检查失败都必须停止，不得向用户交付 FPK。

## FPK 最终 payload 验收

只读解包顺序：

1. 将 FPK 解到临时目录。
2. 确认顶层 `app.tgz` 存在。
3. 将 `app.tgz` 解到另一个临时目录。
4. 验证 `docker/docker-compose.yaml`、entrypoint、nginx template 和 Web assets。
5. 对解出的主 Compose 执行 `docker compose config`。
6. 记录主 Compose大小/SHA-256 和 FPK 大小/SHA-256。
7. 删除临时审计目录，不修改原 FPK。

发布门禁必须明确输出：`FINAL_FPK_CONTAINS_APP_DOCKER_COMPOSE=PASS`。

## 真机验收顺序

1. 记录升级前版本、Project 名、容器状态和 `/data` 基本存在性；不输出敏感内容。
2. 由用户在 fnOS 上传并更新唯一一个候选 FPK。
3. 确认 Project 仍为 `localmediamanager`，没有 `localmediamanager2/3`。
4. 检查 Server 是否持续 Running、RestartCount 是否稳定、Health 是否 healthy、`/health` 是否 200。
5. 检查 Gateway Running、Unix socket 存在、APP 可打开且无 502/白屏。
6. 检查更新后数据库、Migration 版本、评分、收藏、标签和既有影片仍在；禁止删除或重建数据来通过验收。
7. 验证当前支持的单媒体 Root 可浏览和扫描；多 Root 在未明确发布支持前不作为通过条件。
8. 将用户实际确认的结果写入 `CURRENT_STATE.md`；本地模拟不得记为真机 PASS。

## 日志诊断停止条件

一旦已获得能解释故障的真实日志和最小修复点，停止扩展排查。若证据不足，报告缺少的 inspect/log/环境信息，不得同时修改 Compose、Gateway、Server、lifecycle 和数据库。
