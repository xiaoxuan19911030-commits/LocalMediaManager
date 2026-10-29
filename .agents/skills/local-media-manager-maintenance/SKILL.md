---
name: local-media-manager-maintenance
description: 本地媒体管理器的项目级维护知识：统一 Server、Windows Desktop/Web、Docker、fnOS、GHCR、FPK 与独立刮削服务的维护和发布边界。
---

# 本地媒体管理器维护助手

用于涉及 Local Media Manager、LMM、fnOS/飞牛 NAS、Docker Server、GHCR、FPK、MetaTube、MDC-NG、刮削代理、媒体库迁移、版本发布或真机验收的任务。

## 强制阅读顺序

开始任何分析、修改、构建、发布、部署或验收前，必须完整读取同目录下五个配套规则文件，并按任务检索 [CHANGE_LOG.md](CHANGE_LOG.md) 和 [BASELINE_LOCKS.md](BASELINE_LOCKS.md) 中相关模块、症状或历史修复：

1. [CURRENT_STATE.md](CURRENT_STATE.md)：当前版本、镜像、真机状态、故障、待验事项和回滚点。
2. [FNOS_RUNBOOK.md](FNOS_RUNBOOK.md)：fnOS 打包、Compose、生命周期、诊断和真机验收的标准流程。
3. [INCIDENTS.md](INCIDENTS.md)：已发生事故、根因和以后禁止的做法。
4. [CHANGE_LOG.md](CHANGE_LOG.md)：已实施更新、授权、验证结果，以及需要修复问题的根因和处理方式。
5. [BASELINE_LOCKS.md](BASELINE_LOCKS.md)：用户确认正常或已验收功能的保护范围和重新授权要求。

读取后再检查当前源码、配置、工作树和目标环境。事实优先级为：当前真实部署状态 > 当前代码与产物 > `CURRENT_STATE.md` > 历史记录。发现冲突时先报告差异，不得按旧文档盲目恢复或重新设计已经稳定的架构。

## 项目位置

- 项目：本地媒体管理器 / Local Media Manager
- GitHub：<https://github.com/xiaoxuan19911030-commits/LocalMediaManager>
- 正式源码：`D:\自用软件\源代码目录\本地媒体管理器`
- 部署目录：`D:\自用软件\部署安装目录\本地媒体管理器`
- 只有一份正式源码树；禁止创建 `源码-copy`、`源码-new`、`源码-final`、`源码-backup` 等重复树。

## 永久架构

```text
Windows Desktop UI
        ↓
Unified Server API
        ├─ Windows Docker Server
        └─ fnOS Docker Server
```

- 只有一套 Server 业务实现；不得发展 Local/NAS 两套业务服务。
- Local Bridge 只保留兼容和回滚能力。
- Server 负责数据库、扫描、刮削、NFO、FFmpeg、AI、截图、GeneratedCover、图片、搜索、任务和用户状态。
- Desktop 只负责 Windows 能力：Tauri 文件选择、Explorer/Reveal、外部播放器和 Windows 路径能力。
- Web/fnOS 使用同源 Gateway，不获取长期 `LMM_BRIDGE_TOKEN`；Gateway 内部注入会话凭据。
- Web/fnOS 不得调用 Tauri、Windows Shell 或扫描 NAS 系统路径；Desktop 能力统一经 Platform Adapter 分流。
- React 页面不得直接访问 SQLite、文件系统或 Provider；持久化必须经过 Bridge/API 和 Service 边界。

### 固定容器路径

fnOS 授权媒体目录 → `/media` 保留当前可写挂载，以支持用户明确发起的重命名、整理和删除。未授权时允许应用启动，但媒体 UI/API 必须明确表示未授权，不得创建应用自身 media 目录的假挂载。已授权时必须核验实际 Source 与授权目录一致、Destination 为 `/media`、ReadOnly 为 false；不一致必须明确报错。可写挂载不授权扫描、同步、截图或其他后台自动任务改动原始影片；原始影片的移动与删除仍须走用户确认、预检及现有恢复保护。涉及 `TRIM_DATA_ACCESSIBLE_PATHS`、fnOS 授权或 Compose media volume 的修改必须有明确授权，并通过 `fnOS media authorization regression` 才能发布；不可用模板检查代替实际挂载验证。

- `/data`：持久数据和数据库
- `/media`：媒体库根目录
- `/models`：模型
- `/cache`：缓存
- `/data/MediaStorage`：海报、缩略图、Fanart、预览、截图、GIF、NFO 等媒体资源

fnOS 授权路径持久化规则：lifecycle 不得把某一次回调临时注入的
`TRIM_DATA_ACCESSIBLE_PATHS` 当作唯一来源。收到 `TRIM_API_TOKEN` 时，必须通过 fnOS 官方
Unix socket API `trim.file.getSharedAccessibleFolders` 重新读取当前共享授权，并原子更新应用私有
持久状态。后续生命周期没有短期 token，或 socket/API 临时失败时，继续使用最后一次成功的官方
授权路径；只有官方 API 成功且明确返回空授权时才清除该路径并进入未授权状态。不得把临时查询
失败解释为取消授权，也不得伪造挂载或持久化 API token。授权解析和持久状态必须由同一实现维护，
禁止再建立互不相通的第二套 resolver。
经明确批准的原生同步器可使用 root lifecycle，但官方查询必须降权到 package 用户；特权操作
仅限固定项目 Server 的媒体挂载同步及固定 Gateway 的受控刷新/重建，禁止开放 Docker socket 权限或任意命令。仅在实际状态不一致时重建，Server healthy 后才刷新运行中的 Gateway；无变化不得重建。
fnOS 非 root callback 只能生成配置时，必须将状态明确标记为 staged；升级后已确认会以 root 轮询的 `cmd/main status` 是该 staged 状态的唯一受限消费者。普通 status 保持只读，只有精确 staged 状态才允许在锁内调用同一 Controller 的 privileged reconcile；Server/平台或 Docker 查询暂未就绪时必须保留可重试 staged 供下一次 root status 消费，只有实际 Compose、挂载保护、重建或健康检查失败才写明确 failure；成功写 `synchronized`，禁止永久 staged 且无人消费或把平台时序延迟固化成永久失败。
控制器及其模板必须在 root 保护的 `cmd` 中，不得从应用可写 Compose 执行特权操作；详见
`FNOS_RUNBOOK.md`。修改后必须运行完整 `fnOS media authorization regression`，本地结果不替代真机验收。

Web/fnOS 只保存容器路径，不保存 `C:\`、`D:\`、`/vol*` 等宿主路径。宿主路径只能出现在经确认的 Docker/Compose volume mapping 中。fnOS `/data` 必须绑定应用持久目录，由 fnOS 安装位置和官方迁移能力管理；Web 不得伪造数据存储池切换。

### 媒体身份与数据归属

- `Movie` 是跨媒体库共享的影片身份；评分、收藏、自定义标签、元数据和图片属于 Movie。
- 一个 Movie 可对应多个 `MediaFile`；路径不是影片身份。
- LMM 重命名必须保持 `MovieId`、`MediaFileId` 和稳定指纹不变，并保留整理历史。
- 远程库不可达时必须标记离线并跳过缺失刷新，不得把离线目录当空目录删除影片。
- 删除重复副本只处理目标 MediaFile/物理文件；不得连带删除 Movie 级共享数据。
- Director、Series 是可选元数据；缺失本身不代表导入失败。

### 刮削服务 Compose 边界

经用户明确批准，fnOS 的 LMM Compose 包含 `metatube` 与标准 HTTP forward-proxy `scraper-proxy` 两个运行服务；MetaTube 与 Xray 仅加入受限的 `scraper-proxy-net`，`scraper-proxy` 同时加入该网络和 Server 已有的项目 default 私网，使原地升级后未改变网络集合的旧 Server 仍可通过 Docker DNS 使用固定服务名 `scraper-proxy:17890`。加入共享私网不等于全局代理，只有明确指向该服务的刮削请求进入代理链。保持内部服务名和端口（MetaTube 8080、代理 17890）。MetaTube 配置必须使用 `${TRIM_PKGVAR}` 下的应用私有持久目录，禁止写入 `/data`、用户媒体或数据库目录；代理配置不得把 token/cookie 写入源码或日志。FPK 不嵌入镜像 tar；刮削镜像由 Compose 固定来源单独取得并验证协议，同时必须包含在完整离线 tar 的当前 Compose 镜像集合中。若镜像来源、协议或持久目录未能由当前源码/产物证实，必须先暂停发布，不得以随机公开镜像替代。

刮削外网出口必须由包内固定且无凭据的 `scraper-proxy/upstream.conf` 指向 `xray-egress:18080`；本项目批准的 VLESS+REALITY 适配器为仅加入 Compose 管理 Docker bridge 的 `xray-egress`（Xray-core 26.9.9），真实节点字段和凭据只保存在 `${TRIM_PKGVAR}/scraper/egress/node.yaml`，不进入源码、Git、FPK 或日志。`scraper-proxy` 必须 fail-closed 并强制禁止 DIRECT；缺少/无效上游或 Xray 不可用时明确失败，不得退回 NAS 本地公网。MetaTube 的外部 HTTP/HTTPS 请求与 Server 的 JavBus/外部图片请求使用同一 `scraper-proxy`，Docker 内部服务名通过 `NO_PROXY` 直连。Xray、Squid、MetaTube 不映射宿主机端口；代理链故障不得成为 Server/Gateway 启动依赖。除本项目已批准的 `xray-egress` 外，其他 SOCKS5、VLESS、Trojan 或 Clash 订阅适配器不得自行添加或开放公网代理。

## 安全红线

Remote Edge TLS 持久目录及其证书、私钥属于需要保护和安全备份的运行凭据。fnOS 卸载、重装、升级或运行层重建不得将其当作临时数据清理；恢复优先使用原证书和原 CA。私钥不得进入 Git、源码、FPK、镜像或日志。

未经用户明确授权，禁止：

- 删除、重建、清空、覆盖或回退正式 `/data`、数据库、WAL/SHM、正式媒体、评分、收藏、自定义标签和元数据。
- 修改已发布 Migration SQL、跳过校验和、用新库覆盖旧库，或用 `VACUUM`、删除 WAL/SHM 代替根因修复。
- 对正式媒体执行危险烟测，或以 `chmod`、`chown`、`setfacl`、root 权限掩盖应用权限问题。
- 把 Token、API Key、Cookie、密码、私钥、`.env`、数据库、媒体或用户模型打进镜像、FPK、Git 或诊断输出。
- 未经要求部署 NAS、上传包、推送镜像、提交或推送 Git、创建 Release/Tag。
- 使用 `reset`、`checkout`、`clean`、`stash` 或其他方式覆盖用户已有工作树修改。

真实 NAS、数据库和媒体只用于用户明确批准的只读诊断或真机验收。普通测试使用隔离目录、隔离容器和 sample fixture。

## 开发纪律

- 先读本 Skill 的四个配套文件，再读任务相关代码；不得从头重构已经解决的 fnOS 安装架构。
- 修改范围服从用户任务；不做邻近清理、顺手修复、无关重构或功能扩展。
- 功能、修复或交付经用户确认完成后，未经用户对后续改动的明确授权，不得继续修稿、调整实现或开展新的修复；发现后续问题时先报告证据、影响和建议范围，等待授权。
- 用户未明确说“同意修改”时，只能分析、说明和记录，不能修改代码、配置或正式产物；沉默、口头描述问题或要求查看结果不视为修改授权。
- 在脏工作树中只改任务文件，保留并避开其他已有修改。
- 诊断任务先取得真实日志、inspect、配置或复现证据；不得以猜测代替根因。
- 产品代码变更做与风险相称的测试；纯文档/Skill 变更至少做格式与 Skill 校验。
- 测试范围必须服从用户明确授权和当前任务：禁止未经授权的全量测试，禁止无关测试、重复已充分验证的测试、视觉验证或截图检查；只执行能直接验证本次变更和受影响基线的最小专项测试。
- 不得把边角问题、邻近模块、顺手优化或额外审计扩展进当前任务；发现范围外问题时只记录证据并报告，等待单独授权。
- 清楚区分“源码存在”“本地测试通过”“产物已生成”“镜像已发布”“真机已验收”；不得互相替代。
- 任何版本、镜像、Digest、FPK、测试数和真机结论都先核验，再写入 `CURRENT_STATE.md`。
- 当前代码或真实部署与文档冲突时先报告，不得静默按文档改代码。

### 任务文本与源码事实边界

部分开发任务会先由 GPT 根据用户描述整理，再交给 Codex 实施。任务文本中关于“当前代码状态、已有实现、文件位置、已完成功能”的描述可能滞后、遗漏或有误；部分小修改、临时修复和细节调整也可能由用户直接与 Codex 完成，未同步回 GPT。因此，任务文本不能作为当前源码状态的绝对事实，也不能覆盖已经存在的更新实现。

- 任务文本负责表达本次修改意图；当前源码、开发文件、需求基线和工作区实时状态负责反映事实。开始修改前必须核对相关源码、现有实现、工作区和适用规范。
- 如果任务文本与当前源码、开发规范、需求基线或已确认规则发生冲突、歧义或明显过期，必须暂停冲突部分，明确说明任务要求、源码实际状态、冲突规则以及按任务执行可能影响的功能，并询问用户最新决定；不得自行猜测、回退现有实现或擅自选择解释继续开发。
- 与本任务无关但已经存在于工作区中的修改默认保留。除非用户明确要求，不得因为任务文本未提及这些修改而删除、覆盖、回退或恢复旧状态。
- 用户最新明确确认的决定拥有最终优先级；在获得决定前，只能进行不改变状态的核对、分析和报告。

## 更新授权与修复追溯

- 每次实际更新项目代码、配置、构建/部署脚本、发布产物或项目维护文档后，均须在 [CHANGE_LOG.md](CHANGE_LOG.md) 追加记录；只读分析、搜索和验证无需记录。
- 记录必须说明日期、用户授权或任务依据、变更范围、验证状态及未完成项；不得记录凭据、个人数据、媒体路径、数据库内容或其他敏感信息。
- 每个需要修复的问题都必须在 `CHANGE_LOG.md` 单独记录：稳定问题标识、受影响范围、当前证据、已确认根因、处理方式、回归验证和防复发措施。未解决时也应记录当前证据与下一步，避免重复猜测。
- 开始处理已知问题时，先按模块、症状和问题标识检索 `CHANGE_LOG.md`；已有记录不能代替当前证据，但必须据此避免重复无效修复。

## 非专业用户保护模式

- 以用户数据和当前可用功能不受破坏为最高优先级；不确定时暂停并报告，不猜测、不强行继续。
- 修改前必须用非技术语言说明问题、修改范围、明确不修改范围、潜在影响、数据保护方式和失败恢复方式，并等待用户明确授权。
- 一次只处理一个明确问题；禁止把顺手优化、重构、样式统一或其他发现混入已授权范围。
- 修改前先保护当前可用版本和用户数据；数据库、设置、收藏、评分、标签、播放记录、图片和媒体文件不得因修复被删除、覆盖或重建。
- 优先使用隔离测试数据验证；正式安装版只接受经过 Release 构建、部署和 Smoke 验证的结果。
- 每次修改后必须验证新问题和相关原有功能；任一关键验证失败，立即停止后续部署并报告未完成，不得宣称可用。
- 用户确认完成的功能必须登记到 `BASELINE_LOCKS.md`；后续任何触碰都必须说明理由并重新取得用户授权。
- 用户报告严重故障时先保护现场：确认实际启动版本、保留必要日志和数据现状，不得先删库、重装覆盖或清理文件。

## 统一版本规则

这是用户明确规定、与菜单助手和 WN 软件中心一致的长期项目规则，后续新版本必须继续执行：

- 版本号固定为三段，每一段只按 `0–9` 十进制进位。
- 默认在当前有效版本基础上递增 `0.0.1`。
- 正确示例：`0.9.9 → 1.0.0`、`1.2.3 → 1.2.4`、`1.2.9 → 1.3.0`。
- 禁止改成传统 SemVer 的无限 patch 递增；尤其禁止 `0.9.20 → 0.9.21`。
- 历史中的 `0.9.12`、`0.9.18`、`0.9.20` 是既有开发过程遗留，不改变此长期规则。当前遗留版本之后的默认新版本应使用下一个符合本规则的版本 `1.0.0`；用户明确指定其他合法版本时服从用户。
- 不得生成与当前已安装版本相同的更新包。
- 每次生成新的正式安装包前，必须以当前 `VERSION` 为基准自动递增一个补丁版本，
  遵循三段单数字规则及十进位进位，并同步镜像 tag、Compose、FPK manifest
  与产物目录；不得重复生成已使用的正式版本。
- 发布前统一 About、Web、Server、FPK manifest 和 Compose Server image tag。
- Server 镜像格式：`ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:<应用版本>`。
- fnOS 发布必须遵循 [FNOS_RUNBOOK.md](FNOS_RUNBOOK.md)，不得手工重压或二次修改 FPK。

### fnOS 手动导入发布基线

- fnOS 正式发布采用“用户手动上传安装”流程：Codex 完成代码、测试、正式 Git 提交、Server/Remote Edge 构建、完整 OCI revision/digest 校验、包含全部 Compose 镜像的合并 tar、FPK、预检和 SHA-256 后停止，不自动上传或部署 NAS。
- 正式发布必须同时交付 `localmediamanager-images-<版本>.tar` 和 `localmediamanager-<版本>.fpk`。镜像 tar 由 `docker save` 精确收集当前 Compose 全部唯一镜像（当前七个 tag）；Server 与 Remote Edge 两个版本化 Release 镜像必须使用同一完整 40 位 Git revision。镜像 tar 不进入 Git、FPK、镜像或源码。
- 首次安装或离线回退时，用户先在 fnOS Docker 的“本地镜像”中导入镜像 tar，并确认当前 Compose 所需七个精确 tag 均存在；已有安装的正常升级由 lifecycle 复用本地层或按需拉取缺失层，通常只需在应用中心上传 FPK 并执行原地升级。
- FPK 不内置镜像，lifecycle 不执行 `docker load`，正式安装不把 GHCR 网络可达作为前置条件；Compose 使用已导入的本地 Release 镜像。GHCR Push 仅作为可选备份和发布记录。
- Codex 完成产物后只报告完整路径、两个文件 SHA-256、完整 Git revision、Server/Edge Image ID 和发布门禁；仅在用户明确确认 fnOS 已安装完成后，才进行真机版本、容器、Web 和日志验收。

### 固定 FFmpeg 运行层与安装耗时基线

- 后续 Server 正式版本必须复用已经验证的 Debian/glibc FFmpeg 运行层；不得在每个版本的 Server Dockerfile 中重新执行未固定版本的 `apt-get update && apt-get install ffmpeg ...`。运行层必须通过固定镜像 digest 或等效的可追溯锁定方式复用，并保留 `curl`、FFmpeg、字体库及其 glibc 兼容性。
- 当前实现入口为 `docker/Dockerfile` 的 `runtime` 构建阶段、`docker/runtime.lock.json` 和 `tools/build-lmm-runtime.ps1`；运行层与 Server 应用层由同一个专用 BuildKit 构建，lock 文件记录运行层 image ID/RootFS 层。任何更新运行层都必须重新完成迁移成本和双版本层一致性验证。
- 下一次实现该规则时，必须在隔离环境连续构建两个不同版本，核对 RootFS layer digest：FFmpeg 运行层必须完全一致，应用层可以变化；同时验证 Server `/health`、SQLite migration 和 `ffmpeg -version`。Alpine/musl 运行层不适用于本项目，禁止作为缩小镜像的替代方案。
- 第一次从现有运行层迁移到新固定运行层仍可能需要导入一次大层，必须在交付报告中单独标为迁移成本；不能把固定运行层描述为已经实现真正的 NAS 增量安装。
- 当前 fnOS 仍保留包含当前 Compose 全部镜像的完整 `docker save` tar，作为首次安装、Registry 不可用和故障回退的离线方案。固定运行层可以减少后续 Docker 构建和层重新解包；已有安装的正常升级由受限 lifecycle 优先复用本地层并按需拉取缺失层，不要求用户每次手动上传完整 tar。
- 禁止 Chrome/浏览器自动上传、Codex 自动操作 fnOS 文件上传、因上传失败重复构建合格产物，或在用户未确认安装完成前宣称 NAS 已升级。

### Registry 分层更新候选规则

- 当前生产 Compose 中每个运行服务都必须设置 `pull_policy: never`，阻止 fnOS 应用中心在 root lifecycle 控制器之前统一预拉取。已存在的精确 tag 继续复用本地镜像；缺少时由受限的 root `main status` 调用 `cmd/image_update_controller.py` 拉取缺失层。媒体授权控制器自身的重建命令继续使用 `--pull never`，不承担镜像拉取。旧候选 fixture 可暂时使用 `missing`，正式 Compose 不得使用。
- `tools/fnos-registry-update-candidate.ps1` 仍用于开发机隔离预检；正式 lifecycle 使用同等安全边界的原生控制器自动判断本地完整、Registry 分层和离线 TAR。两者都从 Compose 动态收集全部唯一镜像引用，校验可加载 tag、linux/amd64 和必要的版本信息，不启动 Compose 或切换服务。
- Registry pull 不可用时，离线备用必须是完整合并 `docker save` tar，精确包含当前 Compose 的全部唯一镜像 tag（当前为 7 个服务镜像），不允许缺项、额外镜像或无 tag 镜像。正式 Compose 使用 `pull_policy: never`，由控制器显式执行 pull，因此禁止浮动 `latest`、digest-only 引用和缺少固定 tag 的服务；MetaTube 与 Squid 使用已核验的固定 tag `ghcr.io/metatube-community/metatube-server:1.4.0`、`ubuntu/squid:6.6-24.04_beta`。Xray 必须使用可加载的固定 tag `teddysun/xray:26.9.9`；构建和导入后核验全部 tag、平台及 Server/Edge revision。
- fnOS 交付仍同时生成完整镜像 tar 和 FPK，便于首次安装及离线回退；已有安装升级时 root lifecycle 优先复用本地层并按需拉取缺失层，用户通常只需上传 FPK。只有配置的离线 TAR 回退才执行受控 `docker load`。FPK 不内置镜像，控制器不修改 NAS 全局 Docker 代理。Registry 失败、缺层或校验失败时必须回退完整 tar，两个来源都不可用则保留现有服务并明确失败。
- Registry 探针必须支持 OCI index，并分别记录目标 tag/manifest 可用性、实际 pull 结果与拉取后镜像校验；不得把 Windows 或开发机结果当作 NAS Registry 条件。
- LMM 的 `scraper-proxy` 仅服务容器内的元数据同步、图片等业务请求；不得假定 Docker daemon/Compose 的镜像拉取会经过该代理或继承 Server 的代理环境变量。验证镜像拉取前先只读核验 NAS 主机的 DNS、路由、Registry TLS/认证挑战与 Docker/Compose 版本；不得为 LMM 修改 NAS 全局 Docker 代理。若目标 Registry 不可达，先保留完整离线 tar 方案，再以官方来源、镜像 digest、平台、认证方式和层复用能力评估替代 Registry 或用户明确配置的局域网 Registry。
- 正式依赖 Registry 前，必须在目标环境核对 Registry 地址、匿名/授权 pull 条件、缺层补齐、完整 tar 回退、失败时旧容器与数据卷保持，以及原地升级回归。Registry 与完整 tar 都不可用时必须失败并保留当前服务，不得尝试永久删除或重建数据。

## 已封板能力

除非任务明确要求，不得对下列能力做无关修改：Range Streaming、Remote Playback、PlaybackRecord、Remote Image/ImageUpload、ONNX/YuNet、Screenshot、GeneratedCover、Smart Search、NFO、Docker Persistence、fnOS Web/iframe、HTML5 播放、Browser 上传/下载和 Desktop-only 平台分流。

## SQLite 锁竞争维护纪律

- 只在有真实 `SQLITE_BUSY`/`SQLITE_LOCKED` 日志和可复现测试时处理锁竞争；不得用修改 Gateway、healthcheck、Compose、数据库结构或业务规则来掩盖问题。
- 可写连接统一使用 `SqliteCacheMode.Private` 并设置有限 `busy_timeout`；只读连接保持现有 Shared 逻辑。重试必须有界、可取消，只针对 busy/locked，不得无限循环。
- 后台 Worker 的一次锁冲突不得逃逸到 Generic Host；应在 Worker 边界记录、退避并继续下一轮。启动恢复写操作同样使用有界重试和异常边界。
- 禁止删除或重建数据库、WAL/SHM，禁止 `VACUUM`、`chmod`、`chown`、`setfacl`，禁止为排查锁竞争触碰正式 `/data`、数据库或媒体。
- 修复必须保持最小范围：仅改实际持锁/失败路径及其回归测试；在根因和测试证据完成前不改版本、不生成 FPK、不部署 NAS。

## Docker 测试环境与发布清理

- 本地 Docker 测试优先复用固定的 `lmm-test` 环境；不得重复创建同类长期容器或 Compose 项目。
- 只有确实需要隔离时才新建临时容器/Compose 项目；验证完成后删除无用途的临时容器、无引用的临时测试镜像并清理对应 BuildKit 构建缓存，不得长期堆积 probe、smoke、e2e 或 lock-pressure 环境。
- Docker Volume 默认受保护，不自动删除；只有明确确认其为纯临时测试数据并获得授权后才可删除。
- 每次正式发布完成后检查历史测试容器、无引用测试镜像和 BuildKit 缓存，清理不再需要的内容；不得影响正式镜像、Volume 或用户数据。

## Git 保存与恢复门禁

每次开始任务时，先记录正式源码仓库绝对路径、当前分支、当前 HEAD
完整 SHA、`git status --short` 结果，以及任务开始前已有的修改和未跟踪文件。

- 不得使用 `git reset --hard`、`git clean -fd`、`git checkout --`、无范围
  `git stash` 或其他会覆盖、删除或隐藏用户已有修改的命令。
- 新文件必须先确认属于源码、测试、配置或长期文档；数据库、媒体、WAL/SHM、
  密钥、Token、Cookie、密码、私钥、`.env`、缓存、构建产物、安装包、诊断归档
  和临时目录不得加入 Git。
- 切换分支、切换 worktree、执行发布构建、清理目录或其他可能影响现场的操作前，
  必须先建立可恢复的保存点，或生成经核对的补丁/备份，并记录基线 HEAD、分支和文件清单。
- 只有用户明确授权时，才可执行 `git add`/`git commit`；提交前必须完成敏感文件检查、
  `git diff --check`、提交文件清单复核和与本次变更相称的验证。
- 本地提交不等于远程保存。`git push`、创建 Tag/Release 或上传远程仓库必须单独获得
  用户明确授权。
- 提交完成后必须记录完整 commit SHA、提交范围、排除范围、验证结果和恢复方法。
  没有提交授权时，只能保留原有脏修改并报告状态和可恢复补丁路径，不得宣称“已保存到 Git”。

## 文档职责

- 永久架构、安全红线、开发纪律或统一版本规则变化：更新本文件。
- 版本、镜像、Digest、产物、真机状态、已知故障、待验事项或回滚点变化：只更新 `CURRENT_STATE.md`。
- fnOS 官方结构、打包、更新、诊断或验收流程变化：更新 `FNOS_RUNBOOK.md`。
- 出现新的可复现事故：在 `INCIDENTS.md` 记录现象、根因、修复和永久禁令。
- 每次实施更新，以及每个需要修复的问题及其处理结果：追加到 `CHANGE_LOG.md`。
- 用户确认完成或验收的功能保护范围：登记或更新 `BASELINE_LOCKS.md`。

普通 Bug、UI 微调和一次性测试输出不得继续堆进 `SKILL.md`。

## Release、部署与最终验收规则

### 1. 严格区分源码与运行环境

正式源码目录、Release 构建产物、实际部署/安装目录、测试环境和用户数据目录必须视为不同环境。开发前必须确认当前修改的是正式源码仓库、用户最终启动的部署版 EXE，以及验收针对开发环境还是正式安装环境。不得在部署目录直接修改源码，不得把开发目录中的临时运行程序当成最终安装版验收依据。开发环境运行正常不代表正式安装版已经更新。

### 2. Build 通过不等于任务完成

涉及桌面端实际功能或 UI 的任务，完整验收链至少为：

`开发修改 → 自动测试 → Web Build → Bridge Build/Publish → Tauri Release Build → 部署到实际运行目录 → 从实际运行目录启动程序 → 正式安装版 Smoke 验证`

仅完成 `pnpm dev`、Tauri dev、浏览器开发服务器、Debug 验证、Web Build 或 Cargo Check，均不能作为最终安装版验收完成的依据。

### 3. 最终验收针对实际部署版

凡报告“已完成”“已部署”或“用户可用”，必须确认实际运行程序来自正式部署目录，并至少记录：Release EXE 完整路径、实际部署目录、实际启动 EXE 路径、部署文件修改时间、当前构建/Commit 信息（项目支持时）和 Smoke 结果。不得仅根据源码状态推断用户当前运行版本。

遇到“代码已改但界面仍旧”时，优先检查：未重新 Release Build、未部署到实际运行目录、用户启动旧 EXE、旧 Web assets 残留、Bridge/Web/EXE 来自不同构建，或部署时文件被运行中程序占用。

### 4. 部署前处理运行中进程

覆盖正式程序文件前，必须检查 Local Media Manager 是否正在运行；如正在运行，应正常关闭或安全终止相关进程，避免 EXE/DLL/资源占用、部分文件更新或新旧前端资源混用。构建失败、复制失败或部署异常时必须立即停止，不得继续后续步骤并宣称部署成功。

### 5. Web、Bridge、Tauri 必须属于同一次 Release

正式部署中的 Web 前端资源、Bridge、Migration 组件、Tauri EXE 和 Resources 必须来自同一套 Release 构建。禁止新 EXE 搭配旧 Web assets、新 Web 搭配旧 Bridge、手工拼接不同 Commit 产物，或只复制少数文件造成版本混用。部署后应检查旧静态资源残留。

### 6. 部署默认保护用户数据

程序文件与用户数据必须分开处理。默认只允许覆盖程序产物和程序资源，禁止因重新部署删除或覆盖用户数据库、设置、媒体库配置、评分、收藏、自定义标签、播放历史、手工元数据、用户选择的图片、媒体文件、缓存以外的原始图片及其他不可重建数据。存在 Schema 变化时必须遵守现有 Migration 和数据安全规则，不得以删除数据库重新生成代替升级。

### 7. 部署脚本必须是数据安全型

本地 Release 部署脚本默认只复制程序产物，不清空整个安装目录；必须明确区分程序文件和用户数据，构建或复制失败立即返回失败，支持检测/关闭占用进程，并尽量执行部署前安全检查。脚本不得删除数据库和配置、修改正式媒体文件，也不得依赖人工记忆决定哪些文件不能删除。已有可靠部署脚本时优先复用，不重复创建第二套部署体系。

### 8. UI 任务必须做安装版 Smoke

UI、导航、影片墙、设置、任务中心等桌面功能完成后，必须至少从正式部署版验证：页面可打开、新功能实际可见、核心交互可执行、页面切换不崩溃、详情进入和返回正常、状态保持符合设计，且无明显旧资源残留。某次 Sprint 的按钮名称、UI 行数和分类数量等一次性条件不得固化为永久 Skill 规则。

### 9. 不把一次性信息写进 Skill

不得因单次任务将临时 Commit ID、分支名、版本号、UI 数量、测试文件、临时路径、临时数据库、某次 Smoke 结果、已失效源码路径或一次性故障现象写入长期 Skill。Skill 只记录未来开发仍然成立的长期规则。

### 10. 任务完成定义

需要交付桌面安装版的任务，只有在 Release 构建成功、安全部署成功、实际部署版启动成功、核心 Smoke 通过且用户数据确认安全后，才可报告已完成并可供用户使用。代码已修改、Build 通过或开发环境可见均不等于完成。
