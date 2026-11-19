## 2026-11-03 - MEDIA-FORMAT-SWITCH-2.4.5-RELEASE

- **版本：** 按用户要求完成媒体格式、目录显示、旧目录清理、任务清除和图片修复冲突处理，版本递增至 2.4.5。
- **验证：** Bridge 全量回归 950/950；媒体路径及相关图片/NFO专项通过；Web 构建和 Bridge 编译通过。正式镜像 tar、FPK 和 SHA-256 以发布门禁输出为准。
- **边界：** 未自动上传或安装 NAS；并发档位仍需用户在 NAS 上实测确认。
## 2026-11-02 - MEDIA-FORMAT-SWITCH-AND-TASK-CLEAR

- **授权与范围：** 按用户确认开始统一修改媒体资源格式、目录显示、旧资源目录清理和任务中心快速清除；保留中断任务自动恢复，不改变视频文件、数据库身份和普通任务恢复流程。
- **处理：** 资源统一写入 `MediaStorage/<影片编号>/`，文件名采用 `<编号>-poster/thumb/fanart/wallcrop`、`preview-01`、`screenshot-01`、`.gif`、`.nfo`；保存媒体目录配置后只删除根目录下旧的 `WallCrops/Posters/Thumbnails/Fanart/Previews/Screenshots/GIF/NFO` 目录；fnOS 前台优先显示官方语义路径；任务批量操作改为快速清除执行中、排队和等待任务，历史记录保留。
- **验证：** 资源路径专项 12/12、相关 NFO/图片/修复专项 16/16、Web `npm run build:web` 通过。NAS 真机、并发档位和正式安装包尚未验证/生成。
- **防复发：** 旧任务恢复逻辑保持启用；格式切换期间依靠活动任务去重，避免重复排队；旧目录清理限定为白名单目录且不触碰媒体根下其它目录。
## 2026-11-02 - FNOS-AUTHORIZED-PICKER-AND-JAVBUS-DETECTION

- **目录选择：** 媒体资源和备份设置在 Web/fnOS 模式改用与媒体库相同的授权目录浏览器，从 `/media-roots` 读取已授权存储空间并返回容器路径；桌面端仍使用本地文件夹选择器。未改 Docker 网络、挂载根目录或 fnOS 安装机制。
- **JavBus：** 保留当前部署数据库和桌面中的既有 Cookie；收窄通用检测器的 blocked 页面匹配，避免正常页面导航中的宽泛词导致误报。统一保存收到空 Cookie 时保留数据库已有 Cookie，避免保存其它设置时清空凭据。
- **验证：** `pnpm exec tsc --noEmit`、JavBus 设置持久化/挑战页 2 项测试通过；`git diff --check` 通过。未部署 NAS、未重新部署 Amane、未重建正式安装包。

## 2026-11-01 - FNOS-SELECTOR-REUSE-AND-REMOTE-EDGE-CERT-MOUNT

- **证据：** `@trimjs/web-app` 0.5.0 类型定义明确 `pickSharedFile` 用于新增授权，`authorizeSharedFile(path)` 用于已知路径；fnOS 已授权读写目录在选择器中灰显是预期状态。源码同时发现媒体库浏览器依赖可短暂滞后的 `LMM_MEDIA_AUTHORIZED=0`，Remote Edge 入口脚本需要写证书但 Compose `/certs` 为只读。
- **最小修复：** 媒体库浏览器以受控映射和实际挂载判断已授权目录，允许复用现有目录；备份目录对目标或父目录执行写探针并区分错误；两份受信 Compose 模板将 TLS 持久目录改为可写，以支持首次启动证书生成。未改变媒体库只读授权逻辑，未改变 `/data`、数据库或历史资源。
- **验证与边界：** SettingsSaveCoordinator 38/38、Web 媒体目录 4/4、Compose 一致性与差异检查通过。Python 控制器脚本在本机未安装 Python，未伪造结果；未连接 NAS，Remote Edge 现场日志和真机重启回归仍需用户在 NAS 上验收。正式安装包不在本轮重建。

## 2026-10-25 - PROVIDER-COOKIE-REDIRECT-SCOPE

- **隔离运行证据：** 在本机用两个独立 loopback HTTP 服务验证 .NET `HttpClientHandler.AllowAutoRedirect=true`：从 `127.0.0.1` 302 到 `localhost` 后，请求的 `Cookie: lmm_redirect_probe=sent` 仍出现在第二主机。此探针使用虚构 Cookie，未请求外部站点、未使用真实凭据。源码发现 JavBus、DMM/JavDB HTML Provider 与 Minnano 演员来源把用户 Cookie 设置在 `DefaultRequestHeaders`，存在同类跨主机跳转作用域错误；诊断器本身已关闭自动跳转，图片下载器已逐跳限制。
- **候选修复：** 新增 `ScopedProviderHttp`，最多跟随 5 次 HTTP(S) 重定向，并只向原来源主机及其 `www` 对应主机附 Cookie，HTTPS 来源跳向 HTTP 不附 Cookie。相关 Provider 去掉全局默认 Cookie，改为逐次请求；直连/手动代理的含 Cookie handler 关闭自动跳转，系统代理的命名客户端亦关闭自动跳转。保留无 Cookie MetaTube 原有自动重定向。顺带为创建的 Provider HttpClient 增加按次释放，底层共享 handler 仍保留连接复用。
- **镜像作用域：** DMM/JavDB 详情和 JavBus 详情只在目标主机匹配用户已配置的主站或镜像时选择该站点为 Cookie 原点；来自未配置主机的详情地址不继承主站 Cookie。保留 `www`/裸域跳转的同站作用域，不把 Cookie 附给图片 CDN。
- **诊断一致性：** JavBus 与 DMM/JavDB 真实请求失败后的诊断探测现沿用该请求的网络/代理配置；旧路径退回默认系统代理，可能把“代理下失败”误报成另一条连接路径的结果。修正只影响失败诊断内容，不更改用户代理设置。
- **隔离验证准备：** 新增请求级跨主机/同主机/HTTPS 降级断言，以及含 Cookie 客户端必须把 302 留给受控请求器的 loopback 断言。用户明确要求暂不构建，所以这些用例未运行；NAS 仍为 2.0.3，不能宣称来源或头像下载已真机恢复。正式候选验收需覆盖 System/Direct/Manual proxy 三种模式和真实跳转来源。

## 2026-10-25 - IMAGE-REPAIR-SOURCE-SCOPE-AUDIT

- **路由核对：** `ImageRepairCommand` 只携带 MovieIds/All；创建任务 payload 不指定 Source，执行器的 `ReadProviderContextAsync` 默认 `PreferredSource=null`，因而不会主动限制为单个首选 Provider。实际查询前 `ProviderDiagnosticsService.FilterMovieProvidersAsync` 会跳过不可达来源及 MDC-NG 路径不满足项，并在任务日志说明；候选跨来源图片回退仅在 `PreferredSource` 为空时执行，此入口符合该条件。
- **NAS 2.0.3 现场来源面板：** Amane/MetaTube/JavBus 显示 enabled 且 `Available`，MDC-NG enabled 但 `ConfigurationError`；这仅是当前面板健康状态，不证明逐部能找到/下载图片。VG-422 的 JavBus 查询因已确认的 HttpClient 状态异常未发出，不能由“面板 Available”推断其结果。
- **结论：** 现有图片修复的主要先决阻碍是 865 部无保存番号；342 部有番号进入来源路由时，任何被健康检查跳过的来源必须在日志保留“未核查”结论。无需擅自修改用户的全局来源开关。未构建、安装或 NAS 写入。

## 2026-10-25 - IMAGE-SOURCE-READ-ONLY-SAMPLE-VG-422

- **真实来源查询：** 从 NAS 2.0.3 缺 Fanart、持久 Code 非空的影片中选择 VG-422，只调用 Provider Playground，不建同步/图片任务或改媒体。MetaTube 4.44 秒、Amane 2.97 秒均未找到匹配详情；JavBus 在 0 毫秒返回 `This instance has already started one or more requests. Properties can only be modified before sending the first request.`。因此该样本不能判定“所有来源无结果”：JavBus 根本没完成查询。
- **根因与候选：** 已装版 `ProviderHttpClients` 复用发送过请求的 HttpClient，后续设置 Timeout/请求头抛异常；当前候选改为仅复用 handler、每次新建 HttpClient。原有隔离断言只验证两个尚未发送请求的客户端，本轮增加一次真实 loopback HTTP 请求后再创建并设置第二个客户端的回归用例，覆盖现场错误的触发顺序。
- **验证边界：** 新断言按用户“先不要构建”要求未运行；NAS 仍为 2.0.3，JavBus 修复后的来源结果未知。不能把 MetaTube/Amane 的 NoMatch 外推到其余 342 部保存番号的缺图影片。

## 2026-10-25 - NUMBERLESS-IMAGE-LOCAL-RECOVERY-AUDIT

- **入口与执行顺序：** 当前 `EnqueueImageRepairAsync` SQL 在建任务前要求 `Movies.Code` 非空；真正执行时 `RunImageRepairAsync` 会先调用 `RecoverRepairImagesAsync`，随后才依据番号查询 Provider。恢复器可按影片注册视频的精确文件名、同目录同名图片及仅含本影片视频的专属目录寻找本地 Poster/Fanart，不必依赖保存番号；同时核对其他 Movie 引用、用户锁、真实图片解码，已有正常图不覆盖。因此入队门槛确实使无番号影片失去此入口的潜在纯本地恢复机会。
- **暂未放宽批量门槛：** 865 部无番号缺图影片如果全部入队，当前流程会逐部扫描目录和文件并在未找到图片时产生失败任务；前次离线修复只证实 70 张截图关联，并未证实这 865 部有可恢复的 Poster/Fanart。未在没有收益证据时让“修复全部”生成数百个可能无效任务。后续可用既有资源盘点/只读候选预检确认可恢复数量，再实现受限本地恢复，不自动猜番号或访问来源。
- **范围：** 本轮仅源码核对，无构建、部署、NAS 写入或媒体文件更动。

## 2026-10-25 - IMAGE-REPAIR-FULL-ELIGIBILITY-READ-ONLY

- **完整范围的现场只读分组：** NAS 2.0.3 `/api/search/advanced?metadataStatus=missing-fanart` 分页取得全部 1207 个不同 MovieId；逐一读详情中的持久 `Code`，1207/1207 成功：865 部为空、342 部非空。影片墙列表的显示 `code` 会回退为标题，不能用于资格判定；本次以详情持久 Code 为准。健康接口的缺标准番号 865 与之吻合。当前图片异常总数也为 1207，所有缺图项目均缺 Fanart。已保存番号的 342 部仅代表可进入后续判断，不代表来源一定有结果。
- **候选源码改进：** 智能整理在原有一次图片问题扫描中同时统计缺 Poster、缺 Fanart、无番号、有番号；扩展报告 DTO 并在图片卡显示拆分数字，不再另发健康分析请求。无番号问题逐项提示该入口会跳过；页面说明有番号也不保证图片能下载。保留用户图片和番号原值。补充无番号跳过与拆分数字隔离断言，未运行。
- **验证/限制：** 仅只读查询与 scoped diff 检查，未构建、安装、部署或批量修复。NAS 仍运行 2.0.3，候选显示和来源回退效果尚待真机验收；342 部内的号码有效性、来源状态及可落盘数尚未证实。

## 2026-10-25 - IMAGE-REPAIR-MISSING-NUMBER-ENTRY-AUDIT

- **真实只读证据：** 对 NAS 2.0.3 图片异常接口显示的前 500 个不同 MovieId，逐个读取影片详情，500/500 的 `Code` 均为空；未读取或修改原始影片文件。当前 `EnqueueImageRepairAsync` 在 SQL 入队阶段要求 `Code` 非空，因此这些项目点击“修复图片”会 `Skipped`，按“修复全部”也不能靠网络补图。这是图片异常高计数长期不降的重要功能限制，不能把“已检查/已跳过”表述为已修复。全库其余 707 项的番号分布尚未核实。
- **候选改动：** 智能整理图片问题明示同一部影片缺 Poster/Fanart 的类型；无保存番号时明示该入口会跳过，并提示到详情核对番号或上传图片。合并原先两次缺图扫描为一次 SQL 读取，避免每部影片重复文件存在性检查；保留缺图计数和原有资源保护条件。添加无番号条目被跳过的隔离断言，但按用户要求未构建/运行，候选仍未安装或真机验收。
- **后续判断：** 离线恢复已有图片不必依赖番号，而当前图片修复入队门槛会阻止无番号影片进入该阶段；是否在同一入口安全开放无番号的纯本地恢复，需先用真实资源清单估计收益并确认不产生大量无效任务。不得自动猜测或覆盖影片番号。

## 2026-10-25 - SMART-REPAIR-IMAGE-BREAKDOWN

- **真机只读复核：** NAS 2.0.3 `/api/metadata/health` 显示 2485 部 Standard、完整 1199、不完整 1286；缺 Poster 1120、缺 Fanart 1207、缺任一核心图片 1207。当前缺 Poster 的 1120 部也缺 Fanart，另 87 部仅缺 Fanart；只修 Poster 不会让图片异常卡减数。缺标准番号 865、发行日 1102、片商 1132、演员 1258、官方标签 1120、NFO 1103，解释资料修复只补一项时卡片数字仍可能不动。
- **失败任务实证：** 安装版图片任务 #13192 尝试 Poster/Fanart 后仍双缺，日志仅写两个 `HttpRequestException`；#13191 没有可用于刮削的番号。候选源码已有来源/HTTP 失败细分及跨来源继续尝试，但仍未经新安装版验收。不能根据任务结束或“已入队”断言修复成功。
- **页面候选调整：** 智能整理图片卡在同库全 Standard 时显示缺 Poster 与缺 Fanart 各自数量，说明单图补齐时总数可能不变；“修复全部”改为“尝试修复全部缺图”。复用既有健康 API，无数据库或原始媒体修改。仅做 scoped diff 静态核对，按用户要求暂不构建或部署；候选 UI 尚未运行验收。

## 2026-10-25 - SMART-REPAIR-COUNTS-READ-ONLY-AUDIT

- **现场只读证据：** NAS `GET /api/smart-organization?limit=1` 返回资料不完整 1288、图片异常 1207、失败任务 5。图片分类前 500 条均缺 Poster，首项亦缺 Fanart。未发起修复任务或更改影片/图片。
- **计数含义：** 两卡片表示仍缺资料或实际图片文件的影片；仅创建任务、修好截图关联、或只补足 Poster/Fanart 之一，不必然减少总数。旧截图 1382/1220 和曾记录的 1529/1207 与本次读数不是同一快照，不可用来证明修复成效。
- **可修范围与限制：** 离线已有图片可重新关联；已核对番号且来源可用的项目可跨 Provider 定向补全；健康失败、路径不满足、来源无结果、403/404 下载等须逐项记录，不能统称无法补全。候选人工 CSV 只导入空白文字字段，PosterUrl/FanartUrl 整行拒绝；图片走详情页上传。通用下载器未具备不可信人工 URL 的私网地址拦截，未贸然启用 CSV URL 抓图。
- **验证边界：** 遵守用户暂不构建，候选源码未在新安装版验证，本轮未安装或部署 NAS。原始影片和已有用户数据未改动。

## 2026-10-25 - ORPHAN-ALL-MATCHING-SELECTION

- **授权/范围：** 用户要求孤立资源一次全选当前全部结果，代替每页只能选 200 项；只改已确认孤立资源的选择、预览请求和隔离回归。保留列表分页、执行前逐项引用及文件身份复核、确认令牌、任务重用/暂停/取消。不操作 NAS 正在运行的清理任务、不执行删除；按用户要求暂不构建。
- **现场证据/根因：** 2.0.3 页面复选框仅把当前 200 条 ID 存入 `selected`，翻页时清空；Bridge `OrphanPageAsync` 单页上限 200。用户截图的扫描结果为已确认 874 条、任务 #13088 正清理 200 条。只读现场复查时任务进度 183/200、0 失败，列表当前已确认 684 条；总数随正在进行的清理变化。服务端预览旧显式 ID 上限 500，直接提高页长不能实现全部选择。
- **处理：** 新增服务端 `AllMatching` 预览模式，从最新完成扫描快照按 `Confirmed` 与当前资源分类取得全部未删除 ID，并支持排除单项；此模式不受显式 ID 500 项上限。页面“全选”跨页生效，预览仍列出最终数量与预计大小，由用户再次确认才可提交。批量预览逐项复核可能超过原 15 秒请求超时，单独给全选预览 120 秒有界等待。原逐项保护和执行逻辑不变。
- **验证/限制：** 已静态核对选取条件与列表条件、原清理复核/任务保护路径，新增 501 条及排除项隔离用例；相关文件 `git diff --check` 通过。遵照用户“先不要构建”，新用例未运行，NAS 仍为 2.0.3，尚无新页面或真实清理验收。回退可仅移除本次 AllMatching 参数、查询和前端选择状态，不涉及媒体或数据库迁移。

## 2026-10-25 - FNOS-2.0.3-MANUAL-CANDIDATE

- **授权与范围：** 用户要求先核查 2.0.2 安装包，随后重新生成 2.0.3；仅本机构建与候选检查，不上传或部署 NAS，不改媒体、数据库、设置和用户手动数据。构建前保存现有已跟踪修改补丁及未跟踪源码清单/副本到 `D:\自用软件\备份目录\本地媒体管理器\source-pre-2.0.3-build-20261025-003616`。
- **包检查：** 2.0.2 FPK 可解包，manifest 为 2.0.2，主 Compose、Server entrypoint、Web 和原生 controller 均存在；双镜像 tar 仅含 Server/Remote Edge 2.0.2。FPK 另依赖 Amane 0.22.0，但 NAS 本地仅见 0.22.1；缺少该镜像是待验证安装因素，未取得平台拉取失败记录，不能认定为卡在 80% 的根因。
- **候选产物：** 按当前 2.0.3 源码构建 linux/amd64 Server/Remote Edge，生成 `artifacts/fnos-release-2.0.3-candidate/localmediamanager-images-2.0.3.tar`（SHA-256 `8D613CC8B979411D6B91373C6373E61DC611F921D32EBAD8FFBE3EF9B0904381`）、`artifacts/fnpack-2.0.3-candidate/localmediamanager-2.0.3.fpk`（SHA-256 `78851E8564B756FE0646869D604C2E5DE500BC08203D6CFA173540F94BD62E9A`）；单独导出经 version/revision/linux/amd64 校验的 Amane 0.22.0 离线镜像 `artifacts/fnos-dependencies-2.0.3-candidate/amane-0.22.0-linux-amd64.tar`（SHA-256 `2C0DDA8B5E043525B40D8830D92A7CC418E080D66ADE51FCBFFED9CDB1AC1B49`）。Amane 不进入正式双镜像 tar 或 FPK。
- **验证与限制：** 官方 Linux fnpack 的原生权限/内容检查、最终 FPK Compose/Web/版本及镜像归档预检、controller 46/46、隔离真实 Docker 授权生命周期回归通过；临时 tmpfs Server `/health` 返回 2.0.3 且数据库可用。`git diff --check` 全仓因既存大范围空白问题失败，相关 fnOS/版本文件的 scoped diff check 通过。当前工作树含尚未提交的更改，OCI revision `32292189e41e4edd42b876acb62077f43848ab7b` 只是基线 HEAD，不能作为完整候选源码的 Git 提交证明；因此产物保留为本地候选，不标记正式发布或 NAS 验收通过。待 NAS 重启并结束旧“更新中”事务后，用户按手动流程导入缺失依赖、双镜像 tar 和 FPK，再做真机验收。

## 2026-10-25 - FNOS-2.0.2-UPGRADE-80-PERCENT-INVESTIGATION

- **范围/证据：** 用户报告 NAS 升级停在 80%；只读核查飞牛应用中心仍为 2.0.1“更新中”，Docker 引擎健康、2.0.2 两镜像已导入、LMM Compose 未构建且容器 0、Remote Bridge 端口不可连。持久升级诊断日志约 2.4 GB，最新修改 00:01；用户提供的 46 字节同步状态是旧的 23:25 `synchronized`。本轮未改 NAS、日志或媒体。
- **根因/处理：** 本次诊断日志末尾与安装终态尚未取得，根因未确认。现有 `upgrade_callback` 失败时会用 `sed` 扫描整个诊断日志取末尾 stage，2.4 GB 文件可能增加失败返回耗时；仅作为待验证因素，不据此重装或清理。优先取得末尾记录，再按真实失败阶段修复并验收。
- **防复发：** 升级状态必须以平台终态、当前版本、容器和健康检查共同判定；旧 `synchronized` 状态或镜像已导入不能代表升级成功。诊断日志应有受控增长策略，不能在生命周期失败路径无界扫描历史日志。
- **本地预防性修改：** `upgrade_callback` 只读取日志末尾 64 KiB 提取阶段；轮询中的 `status`、`daemon` 和授权 `query` 不再反复写成功阶段，成功 Docker 命令不再记录完整 stdout/stderr；失败时只记录返回码和经过脱敏、限长的 stderr。NAS 当前仍运行旧包，以上改动不构成 2.0.2 安装修复。Linux 控制器隔离回归 46/46、修改后的定向日志用例 1/1、`bash -n` 与 Python 编译通过；未构建或部署 NAS 新包，未改 NAS 原诊断日志。
- **新增现场证据：** 用户放入 Windows 共享的 2,597,584,165 字节原日志末尾 16 MiB 显示最后一个非 `INIT` 阶段为旧 23:25:15 `GATEWAY_RECREATE`，后续只有周期性状态 `INIT` 至 00:01:15，没有新升级回调阶段/异常。2.0.2 FPK Compose 依赖 Amane `0.22.0`，NAS 镜像列表仅见 `0.22.1`；是否因缺失镜像等待拉取，仍需平台/Docker 本次任务记录确认。

## 2026-10-25 - WINDOWS-2.0.3-UPGRADE-CANDIDATE

- **范围/原因：** 用户确认 Windows 2.0.2 刚安装，NAS 2.0.2 正在安装；同版本 NSIS 会拒绝再次安装。按版本规则将源码版本从 2.0.2 单次递增至 2.0.3，并同步 Web、Tauri、Bridge、FPK manifest 与 Compose 版本标记。本轮仅构建 Windows 候选包，未安装到用户当前客户端，未改 NAS 或用户数据。
- **验证/产物：** Bridge 与 Migration win-x64 Release publish、`pnpm tauri:build` 成功；生成 `src-tauri/target/release/bundle/nsis/Local Media Manager_2.0.3_x64-setup.exe`（72,717,224 bytes，SHA-256 `1A9186C92D46E1645ACCA924583E20759F77EF8752E37DCF8D2BBD36C192C2FF`）。桌面 EXE、Bridge DLL 与 Web 标记均为 2.0.3。尚未进行 2.0.3 安装版 Smoke；NAS 当前健康接口连接失败，符合安装期间服务暂不可用，不能推断安装成败。
- **后续边界：** 保留用户刚安装的 Windows 2.0.2 与正在安装的 NAS 版本；待 NAS 完成后先只读核验其健康与真实版本，再测试现有客户端。2.0.3 候选包不能凭构建结果宣称可用于正式升级；若需配套 NAS 2.0.3，应单独构建并核验对应镜像/FPK。

## 2026-10-25 - PERF-20261025-SCAN-PROGRESS-WRITE-CONTENTION

- **范围/数据保护：** 只调整扫描任务的进度持久化节奏及对应隔离回归；不改 SQLite 参数、任务执行并发、原始影片或 NAS 正式数据，不部署 NAS。2.0.2 既有安装候选包早于本次源码修改，不能视为包含此修复。
- **证据/根因：** 2026-10-24 真实诊断中，2694 项扫描总计 44,572.74ms；`PROGRESS_UPDATE` 43 次合计 25,982.64ms，平均 604.25ms、P95 2,301.81ms。现有每 64 项持久化一次，实际 43 次与此吻合，频繁 SQLite 写入在竞争下放大扫描耗时。历史隔离 2500 项扫描的 40 次写入不能代表 NAS 竞争状态。
- **处理：** 进度写入按每 256 项或距上次成功写入 5 秒触发，扫描最后一项仍写入。首次用 2 秒时间兜底在慢速导入测试中产生 59 次写入，因此改为 5 秒，避免兜底比原方案更频繁。
- **验证：** 隔离 `LargeUnchangedScanDoesNotCreatePerFileImportTransactions` 通过：2500 项首次导入 111,582ms、进度写入 23 次、导入事务 2500；不变重扫 1,192ms、进度写入 10 次、导入事务 0，最终任务进度 100%。与真实 NAS 日志的 43 次相比仅能证明写入频次减少，尚无 NAS 同负载修复后 P50/P95 或总耗时，不能宣称正式性能验收完成。
- **防复发：** 进度仅作 UI 提示；同时用项数和时间约束写入频率，保留最终进度，并在真实同负载环境核对写入次数与耗时，避免只看隔离空载耗时。

## 2026-10-24 - WINDOWS-DESKTOP-CONSOLIDATED-AUDIT-20261024

- **范围：** 复核启动、安装升级、Remote Bridge/认证、影片墙、图片、搜索筛选、详情/播放、多文件聚合、文件夹媒体库、任务中心、批量入队/取消、自动化和设置保存入口；未发现新的可归因接口缺失或 DTO/路由不一致。
- **真实桌面验收：** 更新后的 `D:\Local Media Manager Next` 启动后显示前端/服务 2.0.0、Remote `https://192.168.3.17:47931` 已连接；真实库 2485 部、影片墙 311 页，首屏 8 张海报显示，设置页完整加载，无空白、崩溃或 WebView 错误。多文件卡片可见，任务中心现有活动任务保持不变；本轮未提交同步/截图/元数据写入。
- **性能结论：** 远端桌面日志中的图片 ticket 为 4.406–7.246 秒；隔离 Bridge 混合负载中同接口 P50/P95 约 0.6–1.4ms、图片内容约 2–92ms，现有证据指向远端 Bridge/网络/后台调度环境，不能把延迟归因于 `ImageTicketHttp`、SQLite 或 WebView2，因此未扩大修改。
- **交付：** 重新构建并原地安装验证 2.0.0 NSIS 包；安装退出码 0，ProductVersion 2.0.0，Bridge DLL 存在。未部署 NAS，未删除、移动、重命名或覆盖原始影片。

## 2026-10-24 - DESKTOP-MOVIEWALL-IMAGE-CACHE-20261024

- **范围/数据保护：** 针对 Windows 桌面端影片墙加载与重复海报传输做只读诊断和最小前端修复；未改 SQLite、Channels、原始影片或用户数据，未部署 NAS。
- **证据与根因：** 既有真实诊断中图片请求 557 次、缓存命中 395 次、重复读取 112 次，`IMAGE_TOTAL` P50/P95 为 317.6/1202.9ms；`SmartImage` 的资源票据 URL 曾追加每次渲染唯一 `lmmRequestId`，使相同海报产生不同浏览器/Bridge 缓存键。重复海报预览仅显示 64×96，却请求默认原图，造成不必要传输。
- **处理：** 保持资源票据 URL 稳定，诊断 operationId 继续通过事件字段记录；Organizer 重复海报预览改用 `variant=thumbnail`。现有 MovieWall 请求取消、旧响应序列保护、票据 in-flight 去重、懒加载和裁切批量聚合保持不变。
- **验证：** `pnpm test:image-resources` 3/3；性能/图片专项 Bridge 测试 56/56；`pnpm exec tsc --noEmit` 和 Web 构建通过；前端负责人核对 MovieWall/MediaCard 后未发现有证据支持的重复查询缺陷。桌面端继续使用现有 2.0.0 Bridge 和真实数据做只读验收，指标以新诊断会话为准，不把历史混合任务伪装成前后对照。重新生成 NSIS 包并在隔离目录安装验证成功：`D:\自用软件\源代码目录\本地媒体管理器\src-tauri\target\release\bundle\nsis\Local Media Manager_2.0.0_x64-setup.exe`，71,159,936 bytes，SHA-256 `324420DEAABB4BD1EB7AD50F11CEDA8D26C74F77FAB0F73A1771909CED642B08`，安装后 ProductVersion 2.0.0 且 Bridge DLL 存在。

## 2026-10-19 - DELETE-TASK-TERMINATION-AND-STALE-ORPHAN-FENCE

- **范围/数据保护：** 用户授权修复删除任务、孤立资源保护释放和历史隐藏记录清理；仅改源码与隔离测试，不改版本、不部署、不读取或修改 NAS 正式任务/数据库/媒体。
- **根因证据：** 既有事故记录确认 `DeleteMedia` 的 Error 19 根因是旧失败回执把已删除影片的历史 ID 写回 `Tasks.CurrentMovieId` 外键；当前 `SaveMovieReceiptAsync` 已只保留 `ResultJson` 历史 ID、将失效 CurrentMovieId 置空，并有回归覆盖。DeleteMedia 使用 SQLite 单事务级联删除；本轮补齐演员/标签/文件整理日志/影片状态/历史记录等完整迁移 fixture，验证级联及共享实体保留，并用 `ON DELETE RESTRICT` 隔离约束验证失败回滚。
- **DeleteResources 根因：** 清理计划冻结文件身份票据；身份变化时安全拒绝，但没有检查原任务文件隔离收据，也没有终结“旧计划已不可用”的保护路径，导致新确认会复用旧身份失败任务。现增加任务范围收据检查；只有当前身份已变化、原计划没有隔离中的文件、保护归属仍精确匹配且资源数据库引用复核通过时，才解除该资源旧 fence，将资源退回 PendingScan 并要求重新扫描。未知收据、身份仍匹配或发现隔离文件时保持保护。已解决的旧计划资源标记 Superseded，后续确认不再重用该旧身份计划。
- **历史隐藏任务：** `TaskHistoryDismissals` 原先被清理查询永久排除，保护后来解除也无法物理清理。清理入口现在把隐藏仅视为 UI 状态，并重新评估执行器、DeleteProtections、最新孤立扫描快照及文件恢复日志；任一仍有效时继续保留，全部解除后可按原入口删除 Task/日志/隐藏标记。
- **验证：** 删除/任务历史相关隔离回归 58/58；FK blocker/身份 fence 定向用例 5/5；Docker Linux 实际运行 task receipt probe 1/1，覆盖无收据、staged 文件与 done 收据。全 Bridge 测试 789/793；4 项失败均为旧 ProductReader 测试 fixture 未加载 migration 0027，运行时找不到 `TaskHistoryDismissals`（如 LegacyCompletionPart2 与 LibraryWorkflowService 测试），ProductReader 与该路径本次未修改。NAS 历史任务 ID/数量和保护凭据未取得只读连接，正式积压数量及实际可清理数仍待 NAS 核查。
- **防复发：** 不以 Failed/Cancelled、UI 隐藏或创建时间作为可清理条件；每项 stale fence 释放必须同时具备原任务执行已离开该项、任务/计划精确归属、无隔离文件收据、当前文件身份已变化、无数据库引用的证据。所有删除约束失败仍由事务回滚，禁止通过关闭 FK 或清空保护记录处理。

## 2026-10-18 - AMANE-API-ADAPTER-PHASE1-1.8.8

- **授权/范围：** 用户要求替换 MDC-NG 为可选 Amane，先核对实际 API 与隔离效果；明确选择专用 Amane 实例。后续要求 SSH 不可用时先完成本地适配/测试，NAS 验收标记阻塞，复用现有测试环境，不修改 NAS 正式或既有 Docker 项目。本阶段只完成公开 API 客户端与本地预检，未切换卡片或注册 Provider，版本保持 1.8.8。
- **证据/接口差异：** 正式源码基线 935e0ac、工作区开始干净。Amane 官方 0.22.0 镜像 digest be072a60d979d656f68555e3034cf4c1a75571e5ab1aeeba8dfc25feb4c6b7f3，revision fd627d318839011c58e59b738d6822f505792390。按番号 POST /api/tasks、准确 ID 轮询、result.metadata_id 读取 /api/metadata/{id}，与旧 MDC 路径/manual-jobs 不兼容。health 免认证，任务契约要求 Bearer。来源/字段优先级/翻译/SR 为全局设置；raw 快照没有逐站原始时间/TTL，不能假装已满足这些按任务配置或缓存时间要求。
- **处理：** 新增未注册的 AmaneApiClient，支持认证身份/契约核对、明确缓存控制、提交/轮询/结果/取消接口，超时保留 TaskId 不自动重发 POST；核对 task/id/payload、metadata id/number 及 raw 来源番号，拒绝跨片及标题模糊匹配，区分纯无结果和网络失败，保留字段来源与演员关联证据。没有复制 GPL 引擎、新建缓存/队列、直接写媒体数据库或改动现有刮削流程。
- **本地实测：** 独立 Docker 命名卷、仅 127.0.0.1:18086，不挂生产路径；LLM/SR/自动演员任务关闭，worker=2，单请求 5秒/0重试。只读历史导出及 Windows DB 抽取 25 个真实番号，另 1 个无效协议对照。真实样本返回资料 8/25，FC2 2/8、素人3/4、普通字母数字型3/10、日期型0/3；标题非空8、演员非空3、主 Poster 可读7、封面可读6、两者可读6，平均含图片检测6.67秒。7个历史失败/无结果候选本次取得资料，但缺少原来源同条件重测，不报告前后提升比例。8个无结果、9个来源失败（包括526/超时）；内容级错误匹配未人工验收。缓存3站 cache_hit、强制刷新后ok；两个重复提交确实不同ID，精确取消两个排队任务后failed，因此后续必须用LMM原查重及远端ID恢复。最终8项来源编号重新只读核验通过。
- **验证：** Amane新增26项、旧MDC与ProviderEngine相关共94/94；Web类型检查/构建通过。修改与证据详见 docs/audits/2026-10-18-amane-api-feasibility.md；原始样本/结果在忽略目录 artifacts/amane-feasibility-20261018。未做全库刮削、正式部署、版本升级、提交或打包；用户资料未改写。
- **阻碍/防复发：** 指定 xuan1991@192.168.3.17:22 一次非交互认证失败；浏览器只读找到原停止测试项目，新增草稿已取消，无新NAS目录/容器/项目。NAS隔离部署与同出口对比阻塞。本机预检不代替fnOS验收；后续还需统一Settings、卡片原位替换、IMetadataProvider注册、字段/手工保护、演员与受认证图片接入、远端任务恢复/取消及集成测试，不得宣称替换已完成或可正式部署。

## 2026-10-18 - SYNC-TASK-BACKLOG-DRAIN-1.8.5

- **授权/范围：** 用户授权升至 1.8.5、本地提交本次修复并生成 fnOS FPK 与合并镜像 tar；不上传、不部署、不连接 NAS，不更改正式任务、媒体或数据库。
- **证据与根因：** 1.8.4 只读导出含 1,717 项：Pending 1,435、Blocked 77、Failed 162、NoResult 42、DownloadingImages 1。77 个 Blocked 全部是影片无番号，其中 76 个由 `FilteredRepair` 创建、1 个由 `Batch` 创建；74 部影片还同时有 Blocked 和 Pending。117 部影片存在不同状态的历史任务组，但未发现同影片存在多个相同活动状态任务。部分批量图片修复任务因真实工作量形成队列；不能将全部任务描述为重复。SQLite Error 5 共见 9 条、最长等待约 30.76 秒；当前诊断不能证明同步任务是持锁者，写锁根因仍未知。
- **处理：** 同影片活动任务查重与插入改为一个短写事务，避免并发重复入队；`FilteredRepair` 与批量图片修复跳过无番号影片并返回明确 `Skipped`；仅在有空闲执行槽时读取 Provider 配置；任务分页/日志读取将 SQLite 驱动默认等待由 2 秒收紧至 1 秒，不改变 busy_timeout 或任务持久化语义。没有改动已存在任务的状态或删除任务。
- **验证：** 本地隔离测试：Bridge 全量 767/767；本次任务/图片修复专项 66/66；SQLite 锁 3/3，ProductReader 对照等待由 9.32 秒降到 4.47 秒；Web 回归 bridge-response 2/2、图片票据缓存 3/3、播放源 8/8、媒体目录 4/4；fnOS Web 构建通过。Release FPK/tar 与最终门禁另行核验后交付。没有 Schema 变更；NAS 真机与现存队列排空状态仍待用户手动安装验收。
- **防复发：** 活动任务唯一性检查必须与插入同事务；无法执行的筛选/图片修复必须在入队前拒绝并解释；持锁者未知时继续保持 `Unknown`，不得把时间重叠归因于同步任务。构建来源与 Web、Server、Edge revision 必须统一。

## 2026-10-17 - MANUAL-INSTALL-PACKAGE-1.8.4

- 授权/范围：用户要求提供新版本自行安装；在已确认任务分支将VERSION从1.8.3唯一递增为1.8.4并同步版本入口，沿用已有相关修改本地提交授权，构建配套Server/Remote Edge合并镜像tar与FPK。不连接、上传或部署NAS，不改正式数据。
- 内容/验证：打包已验证的图片异常修复、删除历史列表保留期限、旧删除失败回执及孤立资源入口。相关回归165项、最终图片修复13项与历史专项16项已通过；Release构建及产物预检结果以交付目录BUILD-INFO.json为准。无Schema迁移或WAL/备份/媒体权限调整。
- 打包卫生：发现本地未跟踪的Python测试缓存会随fnOS目录复制入包；只在已验证路径范围的生成staging中排除__pycache__，原工作树缓存完整保留。使用官方fnpack重新构建，不手工重压FPK。
- 防复发/验收边界：两个镜像和Web必须匹配同一完整提交，手动先导入tar再上传FPK；旧包和备份不清理。未安装NAS不能宣称正式验收通过，等待用户安装和诊断反馈。详情见docs/releases/1.8.4-manual-install.md。

## 2026-10-17 - SMART-ORGANIZATION-IMAGE-REPAIR

- 授权/范围：仅本地实现智能整理图片异常的单部/选中/全部修复，复用现有任务和图片刮削；保留当前1.8.3及其他未提交修改，不操作NAS、不改版本、schema、WAL、备份、删除执行或扫描规则。
- 证据/根因：原检测按Images路径及文件存在状态报告Poster/Fanart缺失，页面没有修复入口；不能由1884条异常推断全部需要下载。原通用同步仍会写入影片元数据，不能直接拿它作为仅图片修复。历史失效关联在恢复有效同类图片后仍可能产生异常。
- 处理：在现有Sync Tasks中标记ImageRepair并进入图片专用分支，先验证/恢复明确归属的现有图片和失效缩略图缓存，仍缺失时复用Provider设置、请求门限、下载器、路径规范和注册机制；唯一下载后缀保护旧文件。保留用户指定/锁定图片，拒绝共享或有歧义的候选，不写元数据/NFO，不全库递归扫描。所有文件/网络操作在写事务外，短事务提交前再次校验关联和共享引用，复用删除保护。
- 前端：图片异常行修复、全选当前列表、修复选中/全部、总进度和逐部结果；未开始任务批量暂停/继续/取消，任务中心查看/重试。全部查询不受500条显示上限限制。成功重检后局部移除异常并调整图片计数，部分修复保留剩余原因，无全局影片墙刷新。
- 验证：新增13项隔离图片修复测试通过，覆盖Poster/Fanart/同时缺失、本地恢复、错误关联/失效缓存、正常和锁定图片保护、无来源、仅下载所缺类型、批量失败后继续及暂停/取消、501条入队及重复入队、共享/模糊目录保护。暂停Provider请求时无关数据库写入及影片墙查询成功。相关刮削/图片/删除/孤立资源/历史回归165/165通过，最终小调整后图片修复另复跑13/13。Release Web构建、后端测试构建及diff检查通过；没有全量压力测试。
- 防复发/限制：入队不等于成功，不能用通用元数据写入冒充图片专用修复；旧无效关联不能压过有效图片。无法证明归属、用户锁定、访问错误和无来源必须保留失败；不无限重试。未做浏览器手动、真实Provider或NAS验收，未批量修复正式图片，需要后续构建部署。Confidence85%。记录见docs/releases/1.8.3-smart-image-repair-local-review.md。撤销本功能源码即可回退，无数据库迁移或正式数据回滚。

## 2026-10-17 - DELETE-TASK-HISTORY-RETENTION

- 授权/范围：用户要求仅调整影片删除任务历史列表，成功30分钟、失败和部分成功120分钟；保留已有未提交修复，不改删除执行、孤立资源、WAL、数据库结构或NAS。
- 现状/根因：列表没有自动过期规则；空闲任务中心停止轮询。失败任务行及ResultJson可能仍被DeleteProtections和文件收据用于恢复，直接DELETE会损坏恢复链或被保护触发器拒绝；TaskLogs及诊断必须保留。
- 处理：复用CompletedAt及状态，在只读任务列表/分页/计数查询统一执行保留期限过滤；以单次连接固定UTC时间保证列表与计数一致。到期仅退出历史列表，底层任务、日志、保护和回执不销毁，启动及重新访问自动适用，无迁移/清理写锁。只有DeleteMedia/DeleteMetadata的确定终态参与；无结束时间、异常状态、完成计数不足或带错误的Completed不按成功清理。其他任务类型保持原状。
- 前端：复用serialPoll，运行期间仍为原3秒；存在待过期删除历史且空闲时60秒检查一次，只更新任务列表/计数，不重新加载影片墙。服务器休眠或浏览器后台节流时以恢复后的查询为准。
- 验证：新增16项模拟时间/隔离验证通过，覆盖阈值前后、时区、未到期/未来时间、未知终态、非删除任务、两次重开列表、统计一致、日志和影片不变，以及过期失败任务保留保护后安全重试。Web构建通过。额外任务中心锁测试有两项9.4秒超过8秒断言；未加入本次ProductReader改动的对照版本同样失败（9.38/9.41秒），未扩大范围修改既有超时机制。最终相关回归结果见本次交付。
- 防复发/恢复：不得将创建时间当结束时间，不得为历史列表清爽而物理删除恢复数据。撤销本条仅列表策略/刷新修改即可恢复可见性，无业务数据回滚；不自动操作正式任务。Confidence85%，NAS及页面人工验收未执行，需要重新构建部署后生效。

## 2026-10-17 - DELETE-OLD-TASK-RECEIPT-AND-ORPHAN-ENTRY

- 范围：用户提交1.8.3诊断并反馈首页孤立资源卡片点击无效；仅本地修复旧删除任务失败记录及页面入口，不操作NAS或正式任务，不改Schema、WAL、媒体权限或扫描规则。
- 证据/根因：04:37诊断中4980成功，而4935/4936身份检查失败后又出现Error19。Tasks.CurrentMovieId有Movies外键，失败回执无条件写历史MovieId会在影片已不存在时覆盖原始错误；隔离用例复现。旧任务未检查影片是否仍存在，也可能建立无效保护。首页使用/maintenance?tab=orphans，但路由无条件重定向到数据中心，现有孤立资源页面未注册可达路由。
- 处理：文件操作前及准备短事务内检查影片仍存在；缺失时拒绝继续删除，不推断成功、不移除既有恢复依据。失败回执保留历史ID和错误于ResultJson，CurrentMovieId仅引用仍存在的影片。首页改为已注册的/orphan-resources页面，手动扫描入口保持不变。
- 验证：两个新增隔离用例修改前失败、修改后通过；删除/孤立资源相关Release测试47/47通过，Web类型检查与构建通过。浏览器点击验收未执行，未生成或部署本次更新包。
- 新诊断05:01证据：生产1.8.3任务4993为新建12部批量，受理347ms、排队514ms、实际执行28096ms，12成功/0失败/0剩余；14次文件处理全部成功，删除备份阶段跳过。该会话Errors=0，无SQLite Busy/Error5/Error19；不能将此会话推广为所有旧任务已恢复或长期无阻塞。
- 防复发：历史任务ID不等于当前实体存在；失败保存不得重建已删除实体的外键引用。新增页面必须同时核对首页入口及实际路由。Confidence85%，待用户安装后的入口及旧任务处理验收；不自动重试正式删除。

## 2026-10-16 - DELETE-TRIMACL-STAGING-MODE-1.8.3

- 授权/范围：用户批准最小fnOS trimacl兼容修复、使用实际Server身份进行NAS隔离单部/批量验证，通过且无SQLite阻塞后升级现有1.8.2；不修改正式ACL、不批量chmod、不新增授权服务。
- 证据/根因：1.8.2诊断已进入DELETE_FILE，0700严格等值检查失败；只读NAS核查为同UID目录、rw Btrfs trimacl但mode000。实际Server身份对新建的专用测试目录创建/读写/移动/删除均成功。原代码在本地000隔离目录重现失败。
- 处理：将0700等值替换为属主、安全目录检查与有效身份访问校验，文件操作仍逐步校验真实结果。保留全部路径/身份/链接/共享/任务/短事务保护，不改数据库结构、WAL、备份、扫描或影片墙。
- 验证：本地3项目录权限探针及既有非root12项安全探针通过；最终定向测试、镜像/NAS隔离和正式升级结果记录docs/releases/1.8.3-trimacl-delete.md及交付证据，未完成阶段不冒充通过。
- 防复发：权限数字不能单独代表trimacl实际访问能力；不得以批量改NAS权限或忽略操作失败来修复。仅在明确创建的隔离测试文件上做破坏性验证，正式失败任务不自动重试。Confidence80%。

## 2026-10-16 - QUICK-DELETE-ADMISSION-TIMEOUT-1.8.2

- 授权：用户明确要求修复删除失败、延迟和确认弹窗，简化自动整库备份；仅选中视频/记录删除，图片/NFO 保留。沿用手动 NAS 验收，不自动远程操作。
- 证据/根因：1.8.1 fe5d396 诊断 11/11 删除失败，未到文件删除/准备事务；用户任务截图确认为全库媒体写入 admission 30 秒超时。已有无关媒体写入者共享锁也阻塞所有删除，批量逐部累计；每批整库备份另增加最多约23.7秒。不能把这些当作 NAS 权限错误或删除事务错误。
- 处理：原 guard 内增补影片/规范路径 OS 共享/排他锁，删除只排他获取目标范围，冲突最多约250ms后具体提示；所有 EnterAsync 写入入口自动参与，不新增业务队列/服务/schema。持久保护、身份校验和恢复保持。快速删除去掉整库自动备份，DELETE_BACKUP 记录 Skipped；已有备份不清理，其他备份路径保留。
- 处理：Linux 共享引用使用选中路径及别名索引查询；孤立扫描保持原逻辑。简化为一次确认，不显示路径清单、图片、大小或勾选框。任务失败展示真实原因；诊断补阶段、脱敏错误、errno/HResult。
- 验证：新增无关写入复现用例修改前超时失败，修改后通过。Release 定向测试、Linux 非 root 12项真实文件安全检查、最终 Docker 10/50部及恢复/共享/缺失文件结果记录 docs/releases/1.8.2-delete-fix.md 与交付包，不冒充 NAS 真机通过。
- 防回归：目标写入保护冲突必须失败并保留影片；不能通过移除持久保护、提前清理记录或延长 SQLite 超时来提速。应用数据下哈希零字节锁文件运行中不能手工清理。Confidence 80%。

## 2026-10-16 - DELETE-DIAGNOSTICS-MANUAL-NAS-1.8.1

- 授权/范围：用户要求停止高消耗 NAS 浏览器自动操作，改由本地构建后用户自行验收，并补充删除诊断。沿用已批准的本地提交及发布包构建；不上传、不部署、不操作正式数据。
- 证据/根因：快速删除已有短事务与恢复保护，但原控制台性能汇总不完整覆盖 permanent 分支；无法仅据接口响应判断真实文件耗时或数据库等待。
- 处理：复用 PerformanceDiagnosticsService，记录任务受理、排队、备份、单文件、短事务锁等待/事务范围、逐部/整批结果；孤立资源清理记录相同阶段。仅增加诊断，不改变文件删除、保护、WAL、备份或扫描逻辑。
- 安全：默认不开启；记录不含路径/票据，仅任务与影片 ID、计数、耗时、异常类型和 SQLite 码；诊断写入失败不得改变删除结果。未完成阶段为 Incomplete，不假报成功。原 Tasks 继续承担持久恢复。
- 验证：Release 定向测试 54/54；新测试覆盖文件处理延迟、真实权限失败、ZIP 导出阶段与路径保护。Web/镜像/FPK 校验另记录交付报告。版本从 1.8.0 递增一次至 1.8.1。
- 预防/交付：见 docs/releases/1.8.1-delete-nas-manual-test.md。NAS 旧 50 部超时仍待新包手动复核，不宣称真机验收完成。Confidence 80%。

## 2026-10-16 - FAST-DELETE-RELEASE-SOURCE-CHECKPOINT

- 授权：用户明确以当前 1.8.0 任务分支为发布源，允许本地提交本轮相关修改；不推送。其他脏工作树保持原样。
- 问题/根因：HTTP 隔离脚本原先要求全部测试文件消失，与最新“仅删除视频、保留 JPG/NFO”契约不符。
- 处理：保留并提交既有测试断言修正及当前证据报告，不修改产品、WAL、备份或扫描规则。
- 验证：现存 HTTP 报告 PASS，10/50 部 2757.21/4067.19 ms，视频删除且 JPG/NFO 保留；另一轮本地 fixture 包含共享保护、部分失败重试、重扫及188项孤立清理 PASS。不同镜像结果分开记录，不冒充当前 NAS 候选验收。
- 门禁/防复发：NAS 旧50部超时仍未查明；新隔离项目待启动，网页控制连接断开。未构建新正式包、未部署正式应用。详见 docs/releases/1.8.0-delete-release-checkpoint.md；测试应分别断言视频消失与附属资源保留。

## 2026-10-09 - ACTOR-IMAGE-TICKET-GATEWAY-PREFIX-AND-MOVIEWALL-LOADING-1.6.1

- **授权/范围：** 用户授权修复真实 1.6.1 NAS 诊断中确认的演员图片 401、影片墙持续 Loading 及 Stage-1 图片错误提示；未修改数据库、Migration、Gateway 认证协议、性能业务逻辑、Docker Volume、媒体数据或 NAS。
- **证据/根因：** fnOS WebView 的资源 URL 路径含 `/app/localmediamanager` 前缀，`imageResourceFromUrl` 只匹配 `/api/...` 且保留了前缀，导致 ticket 未附加并直接请求受保护演员图片；MovieWall 初始布局测量位于 Workspace 的 loading 分支内，`initialLayoutReady` 无法成立，形成持续 spinner。
- **处理：** 资源解析先剥离 Gateway 前缀并用规范 `/api/...` 路径生成带 ticket URL；布局测量插槽移到 loading 分支外并在 measure-only 模式提前挂载；Stage-1 对图片 resource error（含演员图片 401）仅记录，增加关闭按钮并避免关闭后立即重弹。
- **验证：** TypeScript/Web build PASS；演员图片路径、ticket 拼接、MovieWall layout gate、Stage-1 非致命错误与关闭行为专项测试 `9/9 PASS`。未生成新 FPK/tar，未部署或连接 NAS。
- **未完成项：** 需在后续明确的合法发布版本中重建并在 NAS 真机确认演员图片 200、无图 fallback、影片墙加载结束及原功能回归。
# 更新与修复记录

## 2026-10-24 - MULTIWORKER-MOCK-INFRASTRUCTURE

- **授权/范围：** 用户明确要求先补齐隔离测试基础设施，再执行多类型 Worker 混合验收；仅增加隔离测试开关、模拟 Provider、图片资源服务和任务种子脚本，不改变默认生产 Provider 行为。
- **处理：** `LMM_ENABLE_MOCK_PROVIDER=1` 时允许现有 `MockMetadataProvider` 参与同步，`LMM_TEST_PROVIDER_ORIGIN` 指定本地图片来源；增加隔离 `MockActorProfileProvider`，并提供 `tools/MockProviderServer.ps1` 与 `tools/SeedMixedWorkerTasks.ps1`，生成有效 Sync/Screenshot/Actor 任务载荷和本地演员关联。
- **安全边界：** 默认环境仍排除 Mock；脚本要求显式隔离数据库和媒体资源路径，不包含凭据，不连接 NAS，不修改正式数据。
- **验证：** Bridge Debug 构建通过；演员相关定向测试 6/6 通过。混合运行尚未宣称完成，需在隔离 Bridge 使用这些基础设施后再验收。

## 2026-10-24 - MULTIWORKER-MIXED-ACCEPTANCE-RECHECK

- **范围：** 仅在 `load-clone` 隔离数据库和隔离媒体副本运行现有 Worker；扫描按单例互斥语义创建，不复制扫描任务。
- **结果：** 标记批次一轮 `Sync 8/8 Completed`、`Screenshot 4/4 Completed`、`ActorProfileComplete Cancelled`（前台批量取消实际受理 1，演员头像计数由 116 增至 121）；第二轮加入单个 `Scan` 后 `Scan Completed`，`Sync 30/30 Completed`、`Screenshot 4/4 Completed`，演员任务再次被前台取消，头像计数由 121 增至 131。未发现标记批次重复执行或取消后继续写入。
- **前台数据：** 混合运行期间影片墙 offset 0 P50/P95 641.49/673.07ms，offset 288 652.30/663.10ms；设置保存 200/P50/P95 22.446ms；批量取消 200/3.808ms。图片 ticket 与受保护图片请求均通过真实认证链路；报告为 `tools/results/bridge-mixed-20261024-005310.json`。
- **结论：** 隔离环境已具备并完成一次真实混合执行验收；扫描遵守唯一约束。未引入 Channels/Worker 架构改造，未构建 NAS 安装候选包，未连接或修改 NAS。演员任务因验收清理被取消，因此不能把演员“全量完成”宣称为通过；其实际执行和头像写入已得到证据。

## 2026-10-12 - LMM-1.7.2-P0-TASK-CENTER-FOREGROUND-STARVATION

- **授权/范围：** 用户确认使用 1.7.2 发布工作树 `e74234f6545174b4ebbba089948a525cda7fdb45` 继续修复真机同步任务阻断；仅修改前台 SQLite 让路边界、生产同步并发默认及隔离回归测试，不连接 NAS、不修改 Schema/journal_mode/正式数据，不重新发布。
- **证据/根因：** `/api/tasks/page` 与日志请求在 Busy 后调用 `WaitForBackgroundTurnAsync`，但 API middleware 在请求完成前保持 foreground lease，导致 retry 等待自身 lease；同时前台连续请求可持续刷新 quiet window，后台 worker 没有让路上限而长期停在 Pending。1.7.2 发布源码还默认开启 adaptive sync，已记录的 Phase F 决策却是生产 `FIXED_1`，真实前台 P95 尚未验收。
- **处理：** 前台请求上下文内的 Busy retry 跳过后台让路等待，仍保留有限 retry、取消和 timeout；后台让路增加 2 秒上限，避免前台持续轮询饿死同步/图片/整理 worker；生产 MetadataSync 默认固定 1 并发，Harness adaptive hook 保留。
- **验证：** 隔离任务分页/日志 1/10/30 秒锁竞争 `3/3 PASS`；SQLite priority、同步任务、图片缓存相关专项合计 `10/10 PASS`；Bridge 全量 `691/691 PASS`；TypeScript、clean Web build、WebView diagnostic `PASS`。图片诊断 ZIP 未在指定临时目录取得，图片 P95/缓存命中零未作为已确认根因，本轮未改图片读取主链。
- **待验收：** 用户需在真实 1.7.2 NAS 创建元数据同步任务后复测任务中心首次可操作时间、页面切换及图片 p50/p95；本地隔离结果不能替代 NAS 锁持有者和文件系统延迟证据。

## 2026-10-07 - Phase A-1 MainWriter transaction diagnostics groundwork

- **授权/范围：** Phase A-1 仅增加诊断观测，不做性能优化，不修改正式同步并发、事务边界、SQLite 参数、NAS 或发布行为。
- **处理：** 保留 MainWriter/BackgroundBuffer Phase A-0 观测，增加 MetadataWrite connection/begin、movie/relationship/image/snapshot/commit 阶段计时、runtime schema probe 计时与轻量 `SQLITE_WRITE_SCOPE` overlap 观测；diagnostics 关闭时保持 no-op。
- **验证：** Bridge（排除既有迁移语义测试）659/659 PASS；Bridge build 0 warning/0 error；Harness build 0 warning/0 error。
- **边界：** A-1 矩阵尚未执行；无生产部署、NAS 操作或业务数据修改。

## 2026-10-04 - 纳入任务文本与源码事实边界规范

- **授权/范围：** 用户明确要求将“任务文本表达修改意图、源码反映当前事实；发生冲突时先核对并询问，不回退或覆盖已有实现”的规则加入项目开发规范。
- **处理：** 在 `SKILL.md` 的“开发纪律”下新增“任务文本与源码事实边界”条款，明确 GPT 整理任务可能滞后、需以源码和实时工作区核对、冲突时暂停并报告、无关 dirty 修改默认保留，以及用户最新明确决定优先。
- **验证/边界：** 仅修改项目维护文档并追加本记录；未修改产品代码、测试、配置、产物、镜像、数据库、媒体或 NAS。文档格式和条款位置已核对。

## 2026-09-29 - 修复一键诊断慢操作导出参数绑定

- **问题标识：** `ONE-CLICK-DIAGNOSTIC-ZIP-ARGUMENT-BINDING`。
- **证据/根因：** 真机在检测到核心浏览器请求超过 2000ms 并完成 45 秒现场保留后，于 `Add-ScenarioCoverageToZip` 传入 `List[object]` 时发生 PowerShell 参数类型不匹配，导致 ZIP 未完成场景覆盖写入并以退出码 1 结束。
- **处理：** 仅将慢操作列表显式 materialize 为 `object[]` 并使用命名参数传给 ZIP 写入函数；未修改采集逻辑、业务代码、Server、SQLite、FPK、images tar 或 NAS。
- **验证：** PowerShell 解析 PASS；离线 ZIP 场景覆盖写入回归 PASS（模拟慢操作 2345ms）；桌面/部署副本 SHA-256 一致；未连接 NAS。

## 2026-09-29 - 1.4.9 一键性能诊断场景扩展

- **授权/范围：** 用户要求只更新独立的一键诊断 CMD/PS1，继续使用已安装的 1.4.9；未修改 Server、Bridge、SQLite、FPK、images tar、NAS 或用户数据。
- **处理：** 固定 Chrome 诊断 profile 保持登录态；采集流程覆盖 Dashboard、影片墙、搜索、真实影片详情、返回影片墙、首页、任务中心和再次回到影片墙。浏览器上下文监控核心 API，超过 2000ms 时保留现场 45 秒后提前停止；默认最长 900 秒。
- **覆盖门禁：** 导出 ZIP 写入 `scenario-coverage.json`；缺少 `Dashboard/SnapshotRefresh` 或 settings/all、libraries、search/advanced 任一核心路径时写入 `SCENARIO_COVERAGE_INCOMPLETE.txt`，不得把 ZIP 当作完整复现结果。可选记录 cover-crops 与 tasks。
- **验证：** PowerShell 解析、`git diff --check`、离线能力/场景模拟 `CAPABILITY_CHECK_TESTS=PASS (16 checks; mocked browser only, no NAS connection)`；脚本与桌面交付副本 SHA-256 一致，CMD/PS1 均无额外 BOM。真实 NAS Dashboard 触发仍需用户运行后提供下一份 ZIP。
- **边界：** 真实影片 ID 仅从页面搜索结果取得；不伪造 ID、不执行收藏、评分、编辑、删除、标签、设置保存、扫描或其它写入操作。按现有升级和持久化设计不应影响用户数据。

## 2026-09-28 - MOVIEWALL-INITIAL-LAYOUT-DEADLOCK-1.4.8 正式本地交付

- 授权/范围：用户根据 1.4.7 NAS 诊断授权只修影片墙初始化死锁并生成正式 1.4.8；保留布局门槛与真实测量，验证后移除临时日志。没有连接 NAS、导入/安装/Push，也没有修改数据库/API/Migration/SQLite/FilterBar/UI或持久化挂载。
- 根因/证据：WorkspacePage loading/empty 分支不渲染 children；初始 measure-only grid 位于 children，load 又等待 initialLayoutReady，形成死锁。旧 1.4.7 构建两分辨率均本地复现；新测量独立挂载后取得 MEASURE_RENDER→MEASURE_EFFECT_ENTER→CAPACITY_RESULT→UPDATE_CAPACITY→false→true→ADVANCED_SEARCH_START。
- 最小处理：WorkspacePage 新增可选 layoutMeasurement 插槽，在 loading/empty 外；MovieWall 只在 settings ready、grid、布局未就绪时传入测量；MovieResultContainer 的 measureOnly 分支在正常 items/empty 前返回隐藏零占位真实 grid。初始 false、load guard、真实容量与原防抖不变，不加固定容量或 timeout。
- 回归/防复发：新增结构测试与只访问本地 GET fixture 的真实浏览器脚本。最终 Bridge 664/664（SQLite 4/4）、Web 30/30、Edge 7/7、Controller 44/44、Shell 17/17、构建/Compose/健康/正式预检全部 PASS。1600×900/2560×1440 容量14/48、各5次进出、刷新、封面、搜索/排序/筛选/详情返回PASS；删除临时日志后重建最终bundle并重复PASS。fixture 2383 条未变化，不等于 NAS 数据验收。
- 发布：新提交 4cd33b318d8791a48361fa8a26e157d5082b375a 从新 clean worktree 重建双镜像/Web/FPK/tar，revision一致，不复用诊断产物。交付目录 D:\自用软件\部署安装目录\本地媒体管理器\1.4.8；FPK SHA256 2C501C53DDCD1EE413E96709BF083D23C83D83095B1EC69004EF0C9510B2072F，tar SHA256 B38D9E7618A1C07A26CE8E393912298BF072BC79B1AB1363AB1928E01AFA41A0。版本/Compose/新JS字节/原生权限/shell CR0/tar OCI与层身份审计PASS；完整信息见 RELEASE-REPORT.md。
- 边界：按现有升级脚本和持久化挂载设计，不应覆盖用户数据。未进行真机升级/用户资料验收；date-format、metadata rollback、Dashboard慢问题保留后续任务。旧包/镜像/volumes保留，测试环境收尾。此记录仅追加主树文档，不改变已构建SHA，不覆盖主树已有源码改动。

## 2026-09-28 - MOVIEWALL-TEMP-DIAGNOSTIC-1.4.7 本地交付

- **授权/范围：** 用户批准从正式 1.4.6 的 52ea82fb691366db2407f100a72acbfaff522cc0 生成 1.4.7 影片墙临时诊断 FPK 和配套镜像 tar，后续正式修复固定使用 1.4.8；不连接 NAS、不自动导入或安装。本轮未修影片墙业务，未修改 API、Migration、SQLite 参数、schema、升级脚本和持久化挂载。
- **证据/处理：** 现场已进入 #/media，但没有首次影片查询；最强候选仍为初始布局门槛，未宣称确诊。隔离 Git worktree 仅引入既有四个 MovieWallDiagnostic 日志文件、必要版本同步、诊断测试断言适配和发布准备记录。日志通过 console.info 输出至浏览器 Console，不自动写后端文件或性能 ZIP。
- **构建：** 最终 HEAD / RELEASE_GIT_SHA 为 c7be3afe686e276fe220ed56e29b92f866901cd2，发布 worktree git status 干净。Server/Edge 重新构建为 :1.4.7，完整 OCI revision 相同；FPK 由官方 Linux fnpack 构建，没有手工重压或混入旧 1.4.6 标签。fnOS JS index-Bc78tw7R.js 与本轮构建逐字节一致且包含诊断、版本和提交标识。
- **验证：** Bridge 664/664（SQLite diagnostics 4/4）、Web 29/29、Remote Edge 7/7、Controller 44/44、Shell LF 17/17、TypeScript、Web/fnOS Web build、Compose、隔离 /health 200/version=1.4.7、service_healthy、实际 Docker mount/API/Gateway/Edge TLS 重连及最终 FPK/tar 正式 preflight PASS。首次预检因本轮健康测试与原生集成测试同时占用 lmm-test 失败；清除本轮健康容器/网络（保留 volumes）后按正确顺序重跑 PASS，未降低门禁。
- **产物：** D:\自用软件\部署安装目录\本地媒体管理器\1.4.7-MovieWall-Diagnostic\LocalMediaManager-1.4.7-MovieWall-Diagnostic.fpk，369136 bytes，SHA256 E7C7DE35638F6D566B209572D110258B50326C7794D08203C48D0BD83F1E4678；同目录 localmediamanager-images-1.4.7.tar，269645312 bytes，SHA256 7FCD0BDF27D85514A83A3B55C5F014073B9746EAA5B265D0CDD0D0EE87B26C56。完整报告在同目录 RELEASE-REPORT.md。
- **边界/防复发：** 未连接、导入或安装 NAS；真机事件、升级数据和首个失败步骤仍待用户采集。按现有升级脚本和持久化挂载设计，不应覆盖用户数据。不得宣称真机验收或影片墙修复完成；不得再发布正式修复 1.4.7。刮削运行时未新增验收，冻结实现保留。本记录在主开发树，不改变已构建发布 SHA。

## 2026-09-22 - 修复导航接口 smart-organization 全库重复扫描与 dashboard 网络探测等待

- **授权/范围：** 用户明确要求继续定位并最小修复 `/api/smart-organization`、`/api/dashboard` 及其直接依赖；播放、图片读取主链、影片墙、数据库 schema、scraper-proxy 业务规则、正式数据和 NAS 均不在本轮修改范围。
- **问题标识/证据：** `NAV-SMART-ORG-FULL-SCAN-SINGLE-FLIGHT-1.4.1`。真实 1.4.1 诊断中 smart-organization 24/24 返回 200，P50 `89041.10 ms`、P95 `128101.28 ms`、最大 `128330.18 ms`；按 API 结束时间倒推，多个请求约每 10 秒启动并重叠。`HomePage` 在每次 dashboard 成功后直接触发智能整理，focus、visibility、数据变更和轮询会放大触发。原实现每次扫描全部类别，`limit` 只在全库扫描完成后截断；`Complete`、`ImagePhysical`、`NfoPhysical` 的 SQLite 函数会同步探测媒体路径。
- **dashboard 根因证据：** `DASHBOARD_QUERY_TOTAL` 与 API 总耗时均约 10 秒，但同一 operation 的 `COUNT_QUERY`/`PAGE_QUERY` 通常为毫秒级；源码确认 dashboard 又重复做完整度计数，并在默认 `lmm_file_exists`/缓存文件检查中访问网络路径。dashboard 路由本身不调用 scraper-proxy，因此不能把现场 scraper-proxy 故障直接认定为 dashboard 500 根因。
- **处理：** `SmartOrganizationReader` 按数据库、WAL、SHM 时间戳缓存完整报告；同一数据库只允许一个后台构建任务，分类和 limit 只做内存投影；`/api/smart-organization` 最多等待 250ms，未完成返回 202，避免请求线程排队。HomePage 增加智能整理独立 in-flight、60 秒冷却、取消和数据变更失效；智能整理页面切换分类时取消旧请求，Bridge 对 202 按 retry-after 轮询。Dashboard 完整度兼容计数改为禁止网络探测的本地函数，避免导航查询重复触碰 NAS 路径。
- **回归：** `ProductReaderSmartSearchTests` 59/59（含并发 single-flight 与数据库时间戳变化重算）；`MetadataHealthStatisticsTests` 30/30；Bridge 全量 651/651；前端静态回归 2/2；TypeScript `tsc --noEmit`、`git diff --check` 通过。测试只使用隔离数据库；未连接 NAS、未修改用户数据库/媒体/图片。
- **未完成项：** 原始现场 ZIP 没有记录 smart-organization 内部阶段，因此不能给出旧版本每条 SQL/文件探测的毫秒分解；修复后的首次后台构建仍会按现有功能规则检查报告内容，但不再重复并发构建或阻塞导航请求。真实 1.4.1 以上版本需在用户环境复测 202/缓存命中、dashboard 延迟和错误率。

## 2026-09-22 - 修复 scraper-proxy upstream 配置在正式 FPK 中被转换为 CRLF

- **授权/范围：** 用户明确授权修复 1.3.9 真机 `upstream-config-invalid` 启动故障，并重新生成下一正式版本；仅修改 scraper-proxy 配置的发布行尾保护、FPK 预检和专项回归，不修改代理规则、媒体根、性能诊断、播放、数据库或 NAS。
- **问题标识/证据：** `FNOS-SCRAPER-UPSTREAM-CRLF-RELEASE`。源码 Git blob 的 `fnos/app/docker/scraper-proxy/upstream.conf` 为 LF，但 1.3.9 clean release worktree 与 FPK 中该文件为 CRLF；入口 `awk` 校验把 `default\r` 当作无效 token，输出 `upstream-config-invalid expected=cache_peer-parent-default-only`。
- **处理：** `.gitattributes` 明确将 `upstream.conf` 固定为 LF；FPK 解包预检拒绝该文件包含 CR 字节；Compose 专项测试锁定该行尾属性。validator 继续严格要求唯一 `cache_peer ... parent ... default`，未删除或放宽校验。
- **验证：** `1.4.0` 已从完整 revision `a378e124aff74c343963b5e2c7827a4173517aaa` 构建；Web 与 fnOS Web build、TypeScript 回归 26/26、原生 shell 行尾门禁 17/17、Controller 44/44、真实 Docker 多根授权/重连回归及 FPK/tar 发布预检均通过。最终 FPK 中 `upstream.conf` 无 CR 字节，Compose/FPK 不含镜像归档，镜像 tar 仅含 Server/Remote Edge 两张 linux/amd64 镜像。刮削运行时出口专项未在本轮重跑（源码/Git 中没有可用的私有 `node.yaml`，不得伪造节点配置）；此前 2026-09-16 的隔离 Xray/MetaTube 链路证据仍按原日期有效。不连接 NAS、不上传、不安装。
- **产物：** `artifacts/fnos-release-1.4.0/localmediamanager-images-1.4.0.tar`（SHA-256 `84D5510F1469D5A0023A9303D8DD8C3777524A3C6A197F44A9E331B203931DA9`，266,841,088 bytes）；`artifacts/fnos-release-1.4.0/localmediamanager-1.4.0.fpk`（SHA-256 `843C04FBC94D5175A08FCA21ABAD76B281763C46F4014A4023C748FEA479538D`，4,978,838 bytes）。Server Image ID `sha256:813c91e630b29c8924bd3f9ef421e433826d03cdd85d869c5646c0560649afe2`，Remote Edge Image ID `sha256:fe2f8c21f2e2b084c47ccb4bcc4f8f2b8ff2391963079c3c3bfd94f863c05425`；二者 revision 与上述完整 SHA 一致。
- **未完成项：** 真实 fnOS 平台事件、手动导入镜像 tar/上传 FPK 后的安装、重启/迁移、实际授权挂载和页面验收仍待用户执行；本地产物与隔离 Docker 结果不替代真机验收。

## 2026-09-16 — FNOS-SCRAPER-RUNTIME-DNS-AND-METATUBE-HEALTH-1.3.5

- **授权/范围：** 用户提供 v1.3.4 真机 MetaTube `DNS/TCP OK + HTTP 404` 与 Server 解析 `scraper-proxy:17890` 失败证据，授权仅修这两个正式集成问题并在安装前停止报告。Xray/Japan-Tokyo、Cookie、媒体授权、`/media`、数据库、用户数据、远程挂载、前端、播放器和影片墙冻结。
- **MetaTube 根因：** v1.3.4 诊断把单一 HTTP `200` 当作唯一成功条件；MetaTube 容器即使 DNS/TCP 与 HTTP 服务均已响应，只要探测端点返回 `404` 就被标记不可用。当前官方镜像无 Docker HEALTHCHECK；隔离审计确认根服务信息端点 `/` 返回应用/version JSON，而 `/health`、`/healthz`、`/api/version` 均不存在，禁止猜造接口。
- **MetaTube 处理：** 诊断固定探测配置基址的根服务信息端点，`2xx/3xx` 或明确 `404` 视为 HTTP 服务可达；`5xx`、timeout、DNS/TCP/HTTP 连接失败仍判定不可用。诊断 trace 明示 `Health Endpoint: /`，不再用外部 Provider 搜索结果代替容器健康。
- **Docker DNS 根因：** 三份源码 Compose 已声明 Server 同时加入 default 与 `scraper-proxy-net`，但 v1.3.4 原地升级的授权 reconcile 在 `/media` 状态未变化时不会重建旧 Server；因此旧 Server 保留升级前网络集合，未实际加入新刮削网络，无法解析只位于 `scraper-proxy-net` 的代理服务。
- **Docker DNS 处理：** 仅让 `scraper-proxy` 同时加入项目 default 私网与现有 `scraper-proxy-net`，并在两张网络显式保留 `scraper-proxy` alias。旧 Server 可经原 default 网络解析代理；MetaTube/Xray 仍留在刮削私网，Squid parent 仍为 `xray-egress:18080`、禁止 DIRECT，未写 hosts/IP、未增加宿主端口，也未修改媒体授权控制器。
- **验证：** Bridge 630/630 PASS；Compose 专项 1/1 PASS；三份 Compose `config --format json` PASS；隔离旧 Server/default 网络 → `scraper-proxy:17890` DNS/TCP PASS；`git diff --check` PASS。正式包、真机容器内 DNS/TCP、UI、IPZZ-037 元数据/图片及日本出口链路仍待后续发布与安装验收，当前不得宣称真机修复完成。
- **防复发：** 新服务网络加入必须覆盖“原地升级保留旧主容器网络”的运行态；静态 Compose 声明不能替代容器 inspect/DNS/TCP 验证。MetaTube 可用性不得绑定某个外部 Provider 的搜索结果，也不得把应用明确响应的 404 等同于 DNS/TCP/容器离线。

## 2026-09-16 — FNOS-SCRAPER-XRAY-EGRESS-RELEASE-1.3.4

- **授权/范围：** 用户确认继续正式验收，授权把已完成的 Xray 私有刮削出口集成形成 `1.3.4` 正式本地产物；不上传、不安装、不连接或修改 NAS。媒体授权、`/media`、数据库、用户数据、前端业务、播放器与影片墙冻结。
- **发布计划：** 以最终 Release 提交的同一完整 Git revision 构建 linux/amd64 Server 与 Remote Edge，生成只包含这两张镜像的合并 tar，并由官方 Linux fnpack 生成不含镜像和节点凭据的 FPK。
- **保护要求：** `Japan-Tokyo` 敏感节点字段继续仅由 `${TRIM_PKGVAR}/scraper/egress/node.yaml` 在运行时读取；发布产物不得包含 UUID、公钥、short-id、Cookie、密码或用户数据。任一发布门禁失败即停止交付。
- **验证状态：** 源码静态集成、fnOS 隔离真实出口、MetaTube 真实编号与图片链路已通过；版本同步、完整测试、镜像/FPK 构建、最终 payload 与 SHA-256 待本轮执行后补录。

### 发布门禁修复：FNOS-COMPOSE-CASE-SENSITIVE-ENV-JSON

- **证据/根因：** 正式 Compose 同时保留代理环境变量的大小写形式；Docker Compose JSON 合法且区分 `ALL_PROXY` 与 `all_proxy`，但 PowerShell `ConvertFrom-Json` 默认按不区分大小写建对象，发布脚本因此在解析阶段报重复键并停止。
- **处理：** 仅将合并镜像 tar 与最终发布预检中的 Compose JSON 解析改为 `-AsHashtable`，并使用精确键访问 service/image/volume；不改变 Compose、代理链、镜像内容或运行行为。
- **回归：** 刮削 Compose 专项同时检查两个发布脚本必须使用保留键大小写的解析方式；修复后重新形成最终提交，并以新 SHA 重建两张正式镜像。

## 2026-09-11 - 正式发布准备：1.3.0 SQLITE-FOREGROUND-PRIORITY

- 基于本地 SQLite 前台优先修复及 628/628 Bridge 回归通过，按三段单数字版本规则由 `1.2.9` 递增为 `1.3.0`。
- 本轮仅同步发布版本资源、构建并校验正式 Server/Remote Edge 合并镜像 tar 与不含镜像的 FPK；不修改授权、`/media`、reconcile、前端、数据库结构或用户数据，不上传/安装 NAS。

## 2026-09-11 - 修复：SQLITE-FOREGROUND-PRIORITY

- **现象/证据：** fnOS 1.2.9 真机在影片墙、媒体库保存和导航页面出现长时间等待；同一时段日志持续出现 `SQLite Error 5: 'database is locked'`。受影响的前台读取/保存与多个后台维护 worker 同时访问同一 SQLite。
- **根因：** 部分后台 claim 路径未统一使用既有 `SqliteBusyRetry`，多个 worker 可并发高频抢写；若干连接仍使用 5000ms busy timeout；前台请求没有统一的优先级协调窗口。未改变数据库 schema 或用户数据。
- **处理：** 新增进程内 `SqlitePriority` 协调器；所有非健康 API 请求进入前台活跃窗口；后台 worker 在 claim 前让路并在 `SQLITE_BUSY/LOCKED` 时有限退避；后台连接使用短 bounded timeout，前台读写使用独立 750ms timeout；元数据自动同步并发降为 1；补齐受影响 claim/连接路径的统一保护。事务语义保持不变，元数据修复整批 rollback 语义未拆除。
- **验证：** `LocalMediaManager.Bridge.Tests` 共 628/628 PASS，其中新增前台让路与 bounded busy retry 回归 2/2 PASS；`git diff --check` 无内容错误。本轮仅完成本地隔离回归，未生成发布包、未部署 NAS；真实 fnOS 前台体验与 `database is locked` 日志需后续真机验收。
- **预防：** 以后所有 P2 后台任务必须遵守 `BASELINE_LOCKS.md` 的用户前台优先规则；不得用无限 busy timeout、前端超时、重启容器、清库或永久禁用后台任务掩盖 SQLite 竞争。

## 2026-09-11 - 发布准备：1.2.9 FNOS-MEDIA-STAGED-PREMATURE-FAILURE

- 用户授权依据：基于已通过 42/42 Controller、A/B/C/D 真时序和数据保护回归的临时未就绪重试修复生成正式 fnOS 产物；不再修改业务逻辑，不上传或安装 NAS。
- 范围：版本从 `1.2.8` 唯一递增到 `1.2.9`，同步 Web、Tauri、fnOS manifest、Compose 与可信模板；最终提交后使用同一完整 Git SHA 构建 Server/Remote Edge、合并镜像 tar 与不含镜像的 FPK。
- 发布门禁：必须再次执行 Controller、fnOS media authorization regression、媒体选择器、Remote Edge、Bridge、Web/Cargo、镜像 revision、tar 内容、FPK payload/权限/无镜像检查；任一失败即停止交付。

## 2026-09-11 - 修复：FNOS-MEDIA-STAGED-PREMATURE-FAILURE - 平台暂未就绪被固化为永久失败

- 授权/任务依据：用户提供 1.2.8 真机日志、正确授权持久路径/Compose，以及 root status 首次消费早于 Server 创建、约 30 秒后 Server healthy 的完整证据；授权仅限 staged 临时态分类，不修改授权、挂载、Compose 语义、前端、数据库、媒体或 Remote Edge。
- 准确根因：`consume_staged()` 在 `reconcile()` 已写回 `staged-awaiting-platform-start`/`staged-docker-unavailable` 后又抛 `privileged-reconcile-target-unavailable`，统一异常分支无条件覆盖为 `synchronization-failed-privileged-reconcile`，导致后续 root status 不再消费。
- 处理方式：临时 staged 结果改为记录 `privileged-reconcile=deferred-target-unavailable` 并正常返回，保留给下一次 root status；只有实际抛出的 Compose、挂载保护、容器重建、Mount 核验、健康或镜像安全错误才写 privileged failure。沿用现有 Controller/status/锁，不增加 worker、队列或第二套同步机制。
- 数据保护：不执行 `down -v`、不删除 Volume、`/data`、数据库、媒体、TLS 或授权持久状态；本轮只使用隔离测试数据。
- 回归验证：Controller 42/42 PASS；原生 Docker 时序覆盖首次 root status 无 Server → 保持 staged，平台随后启动 Server → 第二次 status 自动应用 `/media:ro`/刷新 Gateway → synchronized，后续连续三次 status 不重建；真实 Docker Compose 非零错误写 `synchronization-failed-privileged-reconcile`，后续 status 不自动重试。授权/取消/换目录、Remote Edge 不重建及数据保护原回归保持 PASS。本轮不生成包，真机待后续明确发布任务验收。

## 2026-09-10 - 发布准备：1.2.8 FNOS-MEDIA-STAGED-NO-CONSUMER

- 用户授权依据：基于已通过全部回归的 fnOS 媒体授权与 staged privileged reconcile 修复生成正式产物；不再修改授权、挂载、选择器或 reconcile 业务逻辑，不上传或安装 NAS。
- 范围：版本从 `1.2.7` 唯一递增为 `1.2.8`，同步 Web、Tauri、fnOS manifest、Compose、可信模板与最新 fnOS Web bundle；历史哈希 bundle 不进入本次 payload。
- 规范修正：`cmd/main status` 正常状态下只读；仅 root 且状态精确为 `staged-docker-unavailable` 或 `staged-awaiting-platform-start` 时，允许消费 staged 并执行一次 privileged reconcile，不得表述为 status 永远只读。
- 发布边界：最终提交后使用同一完整 40 位 SHA 构建 Server/Remote Edge，生成合并镜像 tar 与不含镜像的 FPK并完成发布门禁；失败即停止交付。

## 2026-09-10 - 交付：1.2.6 FNOS-MEDIA-AUTH-SINGLE-SOURCE

- 用户授权依据：基于已通过 37/37 回归的授权单一真源修复生成正式产物；不上传、不安装 NAS。
- 最终版本：`1.2.6`；发布源代码基线初始提交 `f12fd350174507872119a1c78beacb4a3ac5ed2c`，随后加入测试稳定性修正，当前发布记录待最终提交重新取得完整 SHA。
- 已核验产物（在发布记录提交前的候选构建）：合并镜像 tar SHA256 `FC2AA7C5C43455081E99F61D04AFF524A68E281530ED7CB6E1E03677C17ED78B`；Server Image ID `sha256:8d09b31599ebfeff9b8cae6ef592ae8cc0957f46e3152cc60fb141eead775b4f`；Remote Edge Image ID `sha256:166f6cbac4f6e05ff1fdac991a46badcff3e1a4014801777319e9fa32b01afc6`。发布记录提交后会重新构建并覆盖候选产物。
- 门禁：controller 37/37、媒体选择器 4/4、Remote Edge 7/7、Bridge 626/626、fnOS Web build、Cargo check、原生 Docker 授权/换目录/取消/Gateway 重连/worker 停止、FPK 原生权限/主 Compose/无内置镜像均 PASS；真实 fnOS 安装仍待用户手动验收。

## 2026-09-10 - 发布准备：1.2.6 FNOS-MEDIA-AUTH-SINGLE-SOURCE

- 授权/任务依据：用户要求基于已通过回归的授权单一真源修复生成正式 fnOS 产物，不再修改授权业务逻辑，不上传或安装 NAS。
- 范围：版本从 `1.2.5` 唯一递增到 `1.2.6`，同步 Web、Tauri、fnOS manifest、Compose 和可信模板；重建 fnOS Web，并移除 59 个未被当前入口引用的历史哈希 bundle。未修改前端选择器、数据库、用户媒体、Remote、SQLite、刮削或封面逻辑。
- 发布前验证：授权 controller 37/37、媒体选择器 4/4、Remote Edge 7/7、Bridge 626/626、fnOS Web build、Cargo check、Python/Shell 语法均通过。
- 发布边界：最终提交后以同一完整 40 位 SHA 构建 Server/Remote Edge，再生成合并镜像 tar 与不含镜像的 FPK，并执行原生 Docker 授权和最终 payload 门禁；失败则停止交付。Codex 不上传、不安装 NAS，真机 `/media` 与授权状态仍待用户手动安装后验收。

## 2026-09-09 - 交付：1.2.5 合并镜像 tar 与 FPK

- 用户明确要求安装包，结束仅测试阶段；已提交 cd036f05c1a781aa561825325d7b94ab30a01a87，构建同 revision Server/Edge 1.2.5，生成 artifacts/fnos-1.2.5-release 下唯一 tar 与 FPK，不重复发布 1.2.4。
- 最终验证：Web build、目录分流 4/4、Edge 7/7、Bridge 626/626、原生同步 27/27、真实 Docker 授权与 Gateway/Edge 重连、FPK 原生权限及 payload 门禁 PASS；本机 docker load 成功，两个 Image ID/revision 不变。归档和包 SHA256 见 CURRENT_STATE 与产物目录发布校验信息.md。
- 构建首轮 Server 遇 Docker context meta.json 短暂文件占用，未修改 Docker 设置，后续原命令构建成功。首次 Bridge 进程句柄失效，重新运行全量 Release 测试取得 626/626 成功终态。
- 清理检查：本地测试容器已清空；未删 Volume。Docker dangling 列表含仍有正式 tag 的镜像身份，不能盲目 prune；保留正式历史镜像和本次可复用 Release build cache，未扩大清理范围。未跟踪审计报告未纳入提交。
- 未上传/安装 NAS，未 Push GHCR/Git；用户手动导入镜像并原地安装后再验证真实授权目录和原生生命周期。本地发布门禁不等于真机验收。

## 2026-09-09 - 发布准备：1.2.5 原生媒体授权同步

- 授权：用户明确要求交付安装包；开始正式本地发布，版本从已安装 1.2.4 递增至 1.2.5。此前“仅本地验证、不生成包”的阶段已结束；仍不自动上传或安装 NAS。
- 范围：汇总已通过本地回归的原生授权同步、受限 Server 更新、Gateway HUP、Linux fnpack 及对应测试规范；不新增业务功能，不改变媒体、数据库、Remote 或前端选择器。
- 发布要求：提交最终代码，以同一完整 SHA 构建 Server/Edge，交付合并镜像 tar 和不含镜像的 FPK；执行最终 payload/权限、revision、目录分流和真实 Docker 门禁，记录 SHA256。失败则停止交付，不将临时包当正式版本。
- 真机边界：本条为发布准备，不表示 NAS 已升级；用户先导入镜像再手动安装 FPK，安装后验证平台原生 token、启停和挂载。

## 2026-09-09 - 修复：FNOS-NATIVE-PACKAGING-TMP 与最终载荷验证

- 授权：用户继续剩余本地打包门禁；本轮仅临时容器内构建验证，不交付重复版本或部署 NAS。
- 实际失败：官方 Linux fnpack 在只读容器内创建 /tmp/fnpack.* 返回 read-only file system；此前 staging check 和 build --help 没有覆盖实际构建。
- 最小修复：build-fnos-fpk.ps1 为构建容器增加受限 tmpfs /tmp，不开放网络、Docker socket 或宿主目录写入。fnos-linux-package.sh 在复制输出前只读解包验证 cmd 程序 root:root 755、模板 644，并逐项 cmp 原生文件、主 Compose 和可信模板；不二次重压产物。
- 验证：实际官方 fnpack build 成功，FINAL_FPK_NATIVE_PERMISSIONS_AND_CONTENT=PASS；验证包及解包目录仅存在 --rm 容器 tmpfs，退出后自动清理。未修改版本、未生成宿主正式 FPK、未提交/Push/NAS。原有 27/27 与 Docker 授权/Edge 回归结果不重复冒充本轮新运行。
- 剩余：正式 release revision/镜像/tar/FPK 交付及真实平台生命周期验收仍未完成；临时包通过不等于正式发布或 NAS 恢复。

## 2026-09-09 - 回归：FNOS-MEDIA-AUTH-EDGE-RECONNECT

- 授权：继续本地媒体授权同步门禁；仅扩展隔离测试，不改 Edge/Gateway 生产实现，不操作 NAS。
- 修改：原生集成 fixture 加入同版本现有 Edge，证书/私钥仅留在测试容器 tmpfs；回归入口预检本地 Edge 镜像，禁止临时拉取。先建立 Edge 上游连接，再将 Server 测试 IP 从 .10 改为 .11。
- 结果：27/27 单元测试及完整原生 Docker 联调 PASS。四次授权变化同步完成后，原 Edge 的 HTTPS /health 均返回 200，单次探测 0.053–0.060 秒；这是同步完成后的请求耗时，不是完整重建中断时长。Edge 容器 ID 不变，未重启/重建/发信号；curl 使用 --cacert 校验测试证书，没有忽略 TLS 错误。
- 范围限制：仅证明现有 Edge 在本地 Server 重建后能重新转发健康请求，不替代真实 Remote 配对/播放或 NAS 生命周期验收。测试容器/网络及本次 fixture 已由成功清理路径移除，不删除 Volume，不生成安装包。

## 2026-09-09 - 更新：FNOS-NATIVE-PACKAGING-PERMISSIONS

- 授权：用户继续本地原生同步器修复与剩余发布门禁；不生成正式包、不部署 NAS。
- 证据：既有 Windows fnpack 归档权限过宽；官方 fnpack 页面提供 Linux amd64 工具，标准入口仍为 build --directory。官方 API calling 页面明确 cmd/main 注入 TRIM_API_TOKEN，重新注册/安装/环境变化时可能更新。
- 修改：build-fnos-fpk.ps1 改为 Linux 工具和临时 Linux staging，新增 fnos-linux-package.sh，仅修改本地临时发布副本权限、不触碰 NAS/媒体；固定无网络、无 Docker socket、只读输入、只输出未二次处理的官方 fnpack 产物。Windows exe 打包入口拒绝执行。原生测试增加 refresh 更换 worker token 且不落盘。
- 验证：Linux staging check PASS，cmd 程序 root:root 755、模板 644；官方 Linux fnpack build --help PASS；专项 27/27，真实 Docker Mount/API/授权更换取消/后台停止联调 PASS。未执行 build 模式或最终包校验，不声称完整打包 PASS。
- 防复发：Runbook 固化 Linux staging 与最终归档分别验证、token 当前环境来源；保留 root 权限拒绝门禁，不因工具问题放宽校验。当前状态记录剩余真机边界。未改业务、数据库、前端、Remote、用户媒体或版本。

## 2026-09-09 - 实施：FNOS-MEDIA-AUTH-NATIVE-SYNC（本地候选）

- 授权：用户批准 Root lifecycle 受限同步、package 用户降权查询、定时刷新及固定 Gateway HUP；仅本地实现/测试，不发布、不部署 NAS。
- 根因延续 APPLY-ORDER：真实回调晚于 Server 创建，正确缓存/Compose 未改变已有挂载；普通 package 用户无 Docker 权限；Server IP 改变后 nginx 需要重新解析。
- 修改：新增 cmd/media_auth_controller.py 和 root 保护模板，main 与三个 callback 接入；privilege 切换已批准 root 引导；版本同步/打包预检纳入新模板和原生载荷。API 查询降权，固定 Server 只同步媒体映射，固定 Gateway HUP；不改前端、数据库、媒体、Remote、Gateway 配置。
- 安全：15 秒查询，空/失败清除授权缓存；原子写入路径缓存/Compose，拒绝任意 YAML/命令、路径注入与软链接，保护非媒体挂载。root 私有锁/代际停止、白名单环境、错误日志不含凭据；更新失败停止 worker，不自动回滚。Docker 暂不可用只暂存状态。新查询失败不沿用旧缓存；无 token 重启恢复仍需平台实际 token 事件验收。
- 验证：本地 26/26 原生单元测试通过；模拟官方 Unix API + 真实 Docker Server/Gateway 覆盖授权、换目录、取消、重新授权、真实 Mount/API、Server IP 改变后 HUP 恢复、数据标记及其他容器保持、无变化/新子目录不重建、后台轮询/停止通过。Bridge 626/626、Web build 通过。后台集成采用测试 fork 调度，生产 Popen 启停由单元测试覆盖；不得称为真实 fnOS 平台验收。
- 门禁修正：旧 Windows bash callback/status mocks 及旧顺序实验已废弃，正式媒体门禁执行原生控制器；FPK 预检增加 cmd 文件内容、模板一致性和归档权限检查。只读查看旧 1.2.4 包发现 cmd 归档为宽权限，而此前真机 main 为 root:root 755；新 Python/模板权限不能类推，正式发布前必须解决/核验可信交付，不得放宽 root 校验或二次重压 FPK。
- 规范：维护 Skill、BASELINE_LOCKS、Runbook、事故和当前状态已更新窄权限例外及验证边界；未将本地候选标成用户验收完成基线。未改版本/提交/Push/生成包/NAS。
- 未完成：真实 token 生命周期、平台安装事务协调、Edge 重连、NAS 重启/升级/迁移验收和最终 FPK 原生权限门禁。旧有工作树版本修改及审计报告保持；本轮成功测试容器/网络/fixture 清理，不删除 Volume。
- 最终检查：修正同步中状态后再次运行原生门禁通过；五个 PowerShell 脚本语法及 git diff --check 通过，测试项目容器/网络已确认清空。Skill validator 因缺少 PyYAML 未运行，未新增依赖；frontmatter/引用人工核验，未把该项计为自动测试 PASS。

## 2026-09-09 - 前置回归：FNOS-MEDIA-AUTH-GATEWAY-RECONNECT

- 授权依据：用户批准实施 Root 生命周期受限更新、普通逻辑降权及官方授权定时查询，先本地测试不部署 NAS；既有范围不修改 Gateway。实施前先验证此前未覆盖的代理重连边界。
- 范围：只扩展 `tools/fnos-media-lifecycle-order-experiment.ps1` 和测试 Compose fixture；复用原版 nginx 模板、Gateway entrypoint、1.2.4 Server 与 nginx 镜像。未修改 `fnos/config/privilege`、正式 lifecycle、Gateway 配置、Remote 或用户数据。
- 证据：隔离 Gateway 初始 health 为 200；强制 Server 从测试网络地址 .10 换为 .11，Server 挂载正确且目录 API 为 200，但原 Gateway 请求依次为 curl 28/HTTP 000、502、502。仅发送 HUP 后恢复 200，Gateway 容器 ID 不变，无配置或代码变更。
- 结论：仅更新 Server 的方案未通过 Gateway 重连门禁；静态上游在 Server 地址变化后需重新解析。平滑重载为本地验证的最小恢复动作，非真机已验证修复。未以测试同网段地址替代实际授权路径或写入正式配置。
- 处理：按关键回归失败及范围边界暂停正式特权接入；需将固定 Gateway 的 HUP 平滑重载明确纳入受限操作清单，不开放任意命令，不重建 Gateway，不变更 nginx 配置。其他 root helper 安全、权限、并发、原生 token 与轮询测试尚未实施，不能宣称 Root 方案完成。
- 测试与清理：无 HUP 的重连测试 FAIL；带 HUP 的恢复探测通过且继续执行授权/换目录/取消授权测试。失败运行保留诊断 fixture，所有测试容器/网络由 finally 清理，不创建或删除 Docker Volume，不构建或拉取镜像。无 NAS 操作、无发布包、无版本变更。

## 2026-09-09 - Bug：FNOS-MEDIA-AUTH-APPLY-ORDER - 授权回调晚于容器创建

- 授权依据：用户在获知 lifecycle 不接管 Docker 的规范冲突后，回复“继续”，批准先在本地隔离环境验证同一项目 Server 的受控更新；不授权本轮操作 NAS 或修改正式 lifecycle。
- 真机证据：1.2.4 Server 创建时间为 04:04:11 UTC；官方授权成功诊断、持久缓存及正确 Compose 写入时间为 04:04:15 UTC。运行容器仍无 `/media`，`LMM_MEDIA_AUTHORIZED=0`，目录 API 为 404 / available=false / 空目录列表。宿主缓存与 Compose 已正确，不应继续归因为用户未授权或缓存未写入。
- 准确根因：后置 callback 更新配置文件不改变先前已创建容器的 Mounts/环境；普通 restart 也不会应用新增 bind mount。
- 测试缺口：原 `fnos-media-authorization-regression.ps1` 先渲染，再用手工 `docker run --mount` 验证 API；该结果不能证明 fnOS lifecycle 顺序或实际项目自动更新成功。
- 本轮范围：新增 `tools/fnos-media-lifecycle-order-experiment.ps1` 及其隔离 fixtures；复用空闲 `lmm-test`，使用本地已有 1.2.4 Server，不改 fnos/cmd、正式 Compose、前端、数据库实现、Remote、Gateway 或版本。
- 回归结果：真实 Docker 复现后置回调/普通重启仍 404；同一项目仅 Server 的 `compose up --no-deps --no-build --pull never` 使首次授权、换目录、取消授权、重新授权符合实际 Mount/API 预期；已授权均 Source 正确、RW=false、API 200，取消授权无 mount、API 404。新增子目录无需重建即返回；相同配置不重建。测试数据标记与 /data Source 保持，旁路 witness 容器 ID 不变，Server RestartCount=0。
- 清理：两次运行的测试容器和网络均已清理；未创建或删除 Docker Volume，未构建或拉取镜像。最终脚本运行的测试目录已清理；首次运行保留的测试目录因执行策略拒绝删除而留存，不绕过该限制。
- 文档检查：`git diff --check` 通过；Skill 自带 validator 因当前 Python 缺少 PyYAML 未能运行，未安装额外依赖。此次仅更新配套 Markdown，未修改 Skill frontmatter 或入口元数据。
- 未完成：fnOS package 用户 Docker 权限、授权变更触发机制、与平台安装事务的协调、Gateway/Edge 上游重连和真实生命周期验收均未验证。此次不是正式修复或发布门禁 PASS。
- 后续真机只读核对：应用用户不在 docker 组；Docker socket 为 `0660 root:docker`，以应用用户运行按项目过滤的 `docker ps` 明确返回 `permission denied`。本地实验不能直接接入 package callback。当前 `appcenter-cli` 帮助仅列出安装/卸载/启动/停止等命令，未列出可验证的授权挂载刷新操作；授权变化是否触发 package callback 仍无证据。不修改 socket/用户组/运行身份，不以 root 旁路执行重建；涉及宿主特权执行机制须单独确认。
- 受限机制设计评估（用户批准评估，不代表已接入）：不能仅白名单 `docker compose up <service>`，因为应用可写 Compose、环境、entrypoint 或构建来源仍可扩大宿主访问。候选需使用 root 保护且应用不可改写的 helper/发布配置，固定项目和 Server 身份，以本次官方授权查询为依据，只允许媒体 Source/授权状态变化；拒绝任意命令、任意 YAML、可执行入口/镜像/其他挂载等变更。不得向包用户开放 Docker socket 或 docker 组。
- 触发机制评估：已查官方文档提供查询 API、前端授权路由回调及一般 config callback，但没有证明“应用设置授权变化必触发 package config_callback”，不能把它写成实现保证。若采用原生轻量轮询，应另行明确有限查询频率、当前内存 token 的更新/失效处理和进程停止边界，不持久化 token；当前未创建轮询进程。
- 接入前仍需验证：特权 helper 的 fnOS 官方安装/启动入口和可信文件所有权、当前授权查询上下文、平台事务串行化，以及 Server 地址变化后现有 Gateway/Edge 的真实重连。静态 nginx 上游存在地址刷新风险，仅属待测风险，未证明真机发生。结论：候选方案设计已梳理，不能将本地重建 PASS 升格为可发布的自动授权同步修复；未修改正式功能或权限。
- 在线官方文档复核：直接读取 `https://developer.fnnas.com/docs/core-concepts/privilege`，确认官方支持 `config/privilege` 的 `defaults.run-as=root`，并建议只用于特权准备、再通过 `runuser` 降权启动普通进程；页面未提供“仅某条命令提权”的声明。直接读取 `https://developer.fnnas.com/api/authorization/shared-access`，确认提供授权查询/删除与前端回调，没有文档化的应用设置授权变化订阅。可研究以 Root lifecycle 作为受限 helper 引导入口及有界原生查询，但这改变现有 package 身份与运行机制，不能把设计评估许可视为正式接入/部署许可。
- 防复发：按真机顺序从生成的 Compose 实际创建/更新容器，不再以手工正确挂载或普通 restart 代替授权应用测试。正式 lifecycle 的 Docker 禁令未因本地实验而普遍解除。

## 2026-09-08 - 更新：黑色媒体目录选择器修复发布版本纠正

- 授权/任务依据：发布检查确认 `1.2.0` 已在本轮选择器修复前生成过正式产物；依据“不得用同一版本发布不同内容”的版本规则纠正。
- 范围：仅将本轮正式发布版本从重复的 `1.2.0` 调整为 `1.2.1` 并重新同步、构建和预检；未修改功能、数据库、媒体或 NAS。
- 结果：先前生成的 `1.2.0` 媒体选择器产物作废，不得上传；本轮有效产物统一使用 `1.2.1`。
- 验证：版本一致性、完整 OCI revision、镜像 tar、FPK 和发布门禁随 `1.2.1` 重新执行。
- 未完成项/风险：用户仍需手动导入镜像 tar 并上传 FPK；Codex 不操作 NAS。

## 2026-09-08 - Bug：FNOS-MEDIA-PICKER-ROUTING - 已授权媒体目录误弹白色选择器

- 授权/任务依据：用户要求恢复 2026-09-03 已确认的黑色 `MediaDirectoryBrowser` 流程，允许修改 `LibrariesPage.tsx`，并禁止重新设计。
- 受影响范围：fnOS Web 媒体库文件夹选择分流；未修改数据库、媒体、Remote、Gateway、SQLite、封面或刮削。
- 当前证据：`3d6c4901b174a4107f0b47fceb566338c8e49c1e`（2026-09-04 基线提交）首次包含 `bridge.mediaDirectories('/media')`、`MediaDirectoryBrowser` 和仅在不可用时的系统授权 fallback；其后 `LibrariesPage.tsx` 无提交覆盖。当前代码对所有异常统一 fallback，可能把超时、代理/认证错误误判为未授权。
- 已确认根因：源文件未被 Git 提交退化；分流逻辑的宽泛异常 fallback 是白色选择器回归的可证实风险，另需确保 fnOS Web 资产来自当前构建。
- 处理方式/当前状态：新增 `isMediaDirectoryUnavailableError`，只有后端明确返回“当前媒体目录未授权”或“当前媒体存储尚未挂载”时才调用 `trim.pickSharedFile()`；已授权且 `/media` 可访问时继续进入黑色 `MediaDirectoryBrowser`，其他错误显示为页面错误而不改变授权状态。
- 回归验证：媒体目录分流测试 4/4 通过；Web TypeScript/Vite fnOS build 通过；新 bundle 已包含 `media-directories`、黑色选择器提示与显式未授权文案；`FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS`（六类生命周期、实际 Docker `RW=false`、授权/未授权 API 均通过）。未执行真实 fnOS 安装验收。
- 防复发措施：将“已授权 `/media` 严禁系统白色选择器、仅明确未授权/未挂载可 fallback”登记为受保护基线；发布前检查 Web bundle 与当前源码一致。

## 2026-09-08 - 更新：修正 fnOS 媒体授权修复发布版本

- 授权/任务依据：用户确认 `1.1.9` 已存在，要求使用更高版本。
- 范围：统一 VERSION、Web、Tauri、fnOS manifest 与 Server/Remote Edge Compose tag；未修改业务、数据库、媒体或 NAS。
- 结果：按项目单数字进位规则使用 `1.2.0`，此前同任务生成的 `1.1.9` 产物作废，不得上传。
- 验证：版本同步、正式镜像 revision、合并镜像 tar、FPK 与发布前门禁随 `1.2.0` 重新执行。
- 未完成项/风险：真机安装与验收由用户手动完成后另行确认。

## 2026-09-08 - Bug：FNOS-MEDIA-AUTH-FALLBACK - 授权目录未映射与 RW 差异

- 授权/任务依据：用户明确要求禁止假媒体回退、保护授权目录到 `/media:ro` 的映射，并以六类生命周期专项回归作为发布门禁。
- 受影响范围：fnOS 授权路径、Compose、生命周期和媒体目录未授权响应；未修改 NAS、媒体、数据库、`/data`、Remote、Gateway 或其他业务。
- 当前证据：Docker UI 中当前项目 YAML 与源码均声明授权变量为空时回退到应用自身 media 目录，并附带 `:ro`；容器详情却显示该回退目录到 `/media` 为读写。应用访问权限列表另有用户影片目录。install/upgrade/config callbacks 仅记录授权诊断，main start 不重建挂载；预检脚本手工注入测试授权变量，不能证明真机变量传递。
- 已确认根因：变量为空被 Compose 默认值静默替换为应用自身 media 目录；callbacks 原先只记录诊断，`main start` 也不依据本次生命周期变量生成实际 Compose，导致安装、升级或重建继续复用错误挂载。旧源码中的短格式 `:ro` 只是期望配置，不是运行容器证据；真机 RW 表明已创建容器的 Mounts 未落实该标志，旧流程又没有实际 Mounts 门禁，因此一直未被阻断。
- 处理方式/当前状态：删除应用 media 回退与镜像 `/media` VOLUME；增加稳定模板和生命周期渲染器，无授权生成无 `/media` mount 的 Compose，单一有效授权生成 `create_host_path=false` 的 long-syntax `/media` 只读 bind；install、upgrade、config 和 start 均重新渲染。Server 通过 `LMM_MEDIA_AUTHORIZED=0` 明确返回未授权状态。
- 回归验证：Bridge 626/626、Web build、Tauri cargo check通过；专项隔离回归覆盖新安装未授权/已授权、原地升级、禁用启用、Compose 重建、Docker 存储迁移后重建，真实 Docker inspect 确认授权 mount `RW=false`，授权 API 返回真实子目录，未授权应用正常启动且 API 明确返回未授权。真机 Source/ReadOnly/API 待用户手动安装新包后验收。
- 防复发措施：发布必须通过 `fnOS media authorization regression`，覆盖新安装授权/未授权、原地升级、禁用启用、Compose 重建和 Docker 存储迁移后重建；证据不足须保留未通过状态。

## 2026-09-08 - Bug：REMOTE-EDGE-TLS-MISSING - TLS 持久目录为空

- 授权/任务依据：用户确认 NAS TLS 目录为空，要求仅查找原凭据并交由用户手动上传，同时固化保护规则。
- 受影响范围：Remote Edge 启动所需 edge.crt/edge.key；本轮仅修改维护文档，未修改代码、Compose、NAS 或用户数据。
- 已确认根因：据用户真机确认，Compose 所需证书和私钥缺失；造成文件丢失的具体操作未独立确认。
- 处理方式/当前状态：在本机既有忽略诊断目录找到原 Edge 证书、私钥及 CA；不重新生成，不复制或上传凭据。用户手动恢复尚待执行。
- 回归验证：本机证书/私钥匹配，SAN 含目标 NAS IP，有效期至 2027-09-07；Windows 根证书库已信任对应 CA，证书链验证通过。未输出私钥内容，未验收 NAS 启动。
- 防复发措施：TLS 持久凭据不得随卸载、重装或运行层重建作为临时数据清理，必须保护并安全备份；规则写入 SKILL.md 和基线保护清单。

## 2026-09-07 - Bug：Remote 未认证阻断 Windows 设置恢复入口

- 授权/任务依据：用户明确要求修复正式客户端 Remote 凭据丢失或未认证时无法重新配对的死循环，仅调整设置页恢复入口。
- 受影响范围：Windows 设置页加载门控；未修改 Remote Device 认证协议、DPAPI、Gateway、数据库、媒体、播放或 Bridge 生命周期。
- 已确认根因：设置页通过 `Promise.all` 加载受保护的 Remote 设置接口；缺失 DPAPI 时请求直接失败，随后顶层加载门控提前返回错误页，`DataServerSection`（切换 Local、修改地址、重新配对）从未渲染。
- 处理方式：Remote 模式加载失败时进入受限恢复视图，继续显示数据服务器配置、Local 回退、地址修改和现有配对入口；成功切换或配对后触发原加载流程恢复完整设置页。认证失败仍按原逻辑处理，不绕过认证。
- 验证：新增 Remote 恢复判定测试；待执行 Web build 与正式客户端 Smoke。
- 防复发措施：Remote 未认证/凭据丢失时不得阻断设置与恢复入口；不得将受保护业务请求作为 runtime 恢复控件的唯一渲染前提。

## 2026-09-07 - 更新：恢复 Docker Desktop 发布环境

- 授权/任务依据：用户明确授权重新安装干净 Docker Desktop，并继续 Remote Edge 限流修复发布链路。
- 范围：本机 Docker Desktop/BuildKit 环境；未恢复历史容器、镜像、缓存或 Volume，未修改 NAS、数据库或媒体数据。
- 结果：Docker Desktop 4.90.0、Engine 29.7.2、buildx 0.36.1 恢复；hello-world、Server 1.1.8 和 Remote Edge 1.1.8 本地构建通过，OCI revision 为提交 `2f233e9`。
- 验证：Remote Edge 专项 7/7、Bridge 全量 626/626、Web build、Tauri cargo check 均通过；GHCR Push 因当前凭据认证失败而未完成。
- 未完成项/风险：需提供有效 GHCR 登录凭据后重试 Push；在 Push 成功前不得生成正式 FPK 或部署 NAS。

## 2026-09-07 - Bug：Remote Edge 正常浏览触发 EDGE_RATE_LIMIT

- 授权/任务依据：用户报告 Windows `1.1.7` Remote 模式在正常打开设置、浏览影片墙、加载图片和刷新任务时返回 `EDGE_RATE_LIMIT`，并明确授权只调整 Remote Edge 限流。
- 受影响范围：仅 `remote-edge` 的请求限流和对应自动化测试；未修改 Remote Device 认证、DPAPI、播放协议、Bridge 生命周期、fnOS Gateway、SQLite、媒体数据库或媒体数据。
- 已确认根因：原实现以进程全局固定窗口统一限制所有请求为每分钟 60 次，未区分客户端 IP、认证、普通 API、图片、媒体流、HEAD/Range 或健康检查。现有 Edge 日志未记录拒绝请求，因此无法从历史日志可靠还原具体路径分布；客户端收到的结构化 `EDGE_RATE_LIMIT` 证明了该窗口已耗尽。
- 处理方式/当前状态：改为按来源 IP 和请求类别独立计数：敏感 Remote Auth 为 20 次/分钟，普通 API 为 1200 次/分钟，图片/媒体 ticket/流为 6000 次/分钟，健康检查为 120 次/分钟。429 仅记录类别、无查询串路径、计数、额度和窗口，并携带 `Retry-After`；不会记录 Authorization、Refresh Token 或媒体 ticket。
- 回归验证：Remote Edge 限流专项 7/7、Release build、Bridge 全量测试、Web build 通过。本机隔离 Edge Smoke 中设置、影片墙、图片、任务和流 HEAD 各连续 80 次均为 200；Range 透传为 206，保留 `Content-Range` 和 `Accept-Ranges`。
- 防复发措施：保留按类别独立额度和跨类别隔离测试；后续 Remote Edge 发布前，必须针对普通 API、图片、任务和流量验证不会互相耗尽额度，且拒绝日志不得包含敏感查询参数。
- 未完成项/风险：尚未构建镜像、FPK 或部署 fnOS；NAS 仍运行旧 Edge 镜像，需发布更新包后才能获得该修复。

## 2026-09-07 - Bug：Remote Device 管理成功空响应被前端当作 JSON 解析

- 授权/任务依据：Windows ↔ fnOS Remote Device 手动 Smoke 中，用户在 fnOS Web 批准设备后页面显示 `Unexpected end of JSON input`。
- 受影响范围：fnOS Web 的 Remote Device 批准、拒绝和撤销操作完成后的客户端响应解析与列表刷新；未发现认证协议、Remote Auth 数据或 Token 生命周期异常。
- 已确认根因：三个管理接口先完成服务操作并返回无正文的 `Results.Ok()`；前端 `request<T>` 对所有成功响应无条件调用 `response.json()`，因此在操作已经成功后解析空正文失败，后续 `load()` 未执行。
- 处理方式/当前状态：前端请求层现在先读取成功响应正文；正文为空时返回 `undefined`，有内容时继续按原逻辑解析 JSON。原 Server 接口、认证、数据库和设备生命周期保持不变；版本按规则递增为 `1.1.7`。
- 回归验证：空响应/正常 JSON 专项 2/2、远程设备筛选 2/2、Web build、Tauri cargo check、Bridge 全量 626/626 通过；真机批准/拒绝/撤销后的即时列表刷新仍需在 1.1.7 原地升级后验收。
- 防复发措施：为成功空响应增加前端请求层测试，管理操作 Smoke 必须同时验证后端状态和页面列表刷新。

## 2026-09-07 - Bug：Windows Release 混入旧 Bridge/Migration 资源

- 授权/任务依据：用户要求将最新 Windows 客户端部署到项目规定的正式部署目录，并指出必须遵循项目开发规范。
- 受影响范围：Windows Release 构建与本机程序部署；未修改业务代码、数据库、媒体、fnOS、Gateway 或 Remote Device 协议。
- 已确认根因：首次 Tauri Release 构建前未重新执行 Bridge/Migration publish，`src-tauri/resources` 仍为 `0.9.4`，且误将 NSIS 注册表旧路径 `D:\Local Media Manager Next` 当作项目正式部署目录。
- 处理方式/当前状态：在启动混合版本前由版本门禁拦截并恢复正式目录原程序；随后按 Bridge publish → Migration publish → Web/Tauri Release build 顺序重建，将 Desktop、Bridge、Migration 同步为 `1.1.6` / `7808ef4`，再部署到 `D:\自用软件\部署安装目录\本地媒体管理器`。三个现有快捷方式已备份并改指正式目录；错误安装目录未删除。
- 回归验证：正式目录 Desktop 为 `1.1.6`，Bridge/Migration 为 `1.1.6+7808ef4413c13a295631ba59302e00198ef9627b`；源/目标 EXE SHA256 一致，资源清单一致；实际 Desktop 与唯一 Bridge 均从正式目录运行，`/health` 返回 `1.1.6` 且数据库可用。Local→Remote→Local→Remote 手动 Smoke 仍待用户执行。
- 防复发措施：Windows Release/部署前强制核对 Desktop、Bridge、Migration 的版本与提交；禁止依据卸载注册表推断项目正式部署目录；资源版本不一致时先恢复并停止启动。

## 2026-09-07 - Bug：版本同步脚本错误转码 fnOS 中文 manifest

- 授权/任务依据：用户要求将最新 UI 打包并原地升级 fnOS；发布前版本同步复核发现 manifest 中文显示名被 PowerShell 默认编码错误读取。
- 受影响范围：仅 `tools/sync-version.ps1` 的文本读取编码；未修改 fnOS 生命周期、Compose 结构、Gateway、数据库或媒体。
- 已确认根因：脚本未显式指定 UTF-8，读取 UTF-8 manifest 后再写回时产生乱码。
- 处理方式/当前状态：版本同步读取显式使用 UTF-8，并恢复 manifest 的中文显示名。
- 回归验证：需重复运行版本同步并确认 manifest 中文、版本一致性和最终 FPK payload 均正确后才可部署。
- 防复发措施：发布审计继续检查最终 manifest 显示名和版本，不允许仅依据源码模板判断 FPK 内容。

## 2026-09-07 - 更新：远程设备日常管理列表收口

- 授权/任务依据：用户要求保留现有 Remote Device 配对、DPAPI、Access/Refresh、Remote Edge 与撤销协议，只收口 fnOS 设置中的远程设备日常管理 UI。
- 范围：设置页只显示未过期的 Pending 配对请求和未撤销的 Active 设备；Completed、Approved、Rejected、Expired 及 Revoked 审计记录仍保留在数据库和后端查询契约中，但不再显示于普通 UI。
- 交互：批准、拒绝和撤销成功后立即重新读取并筛选列表；当前页面停留期间，Pending 请求到期也会自动消失。Windows 默认配对流程与凭据生命周期未修改。
- 验证：远程设备显示规则专项测试、Web build、Tauri cargo check 和 Bridge 全量回归按本轮结果记录；未生成安装包、FPK，未部署 fnOS，未修改媒体或数据库结构。

## 2026-09-07 - 更新：fnOS 1.1.5 局域网 Remote Edge HTTPS Smoke 准备

- 授权/任务依据：用户明确授权仅为同一局域网 Windows 真机联调提供可信 HTTPS Edge 入口，通过正常原地升级应用；禁止公网、DDNS、FRP、路由器映射、Server 47831 暴露及数据清理。
- 范围：版本由 1.1.4 递增至 1.1.5；Remote Edge 仅新增 NAS 主机 `192.168.3.17:47931` 映射，并只读挂载 `/vol1/@appdata/localmediamanager/tls`。Server、Gateway、认证协议、`/data`、`/media` 和媒体业务不变。
- 安全处理：测试 CA 与 Edge 私钥仅保存在本机忽略目录和 NAS TLS 持久目录，未进入 Git、镜像、FPK 或 Compose；Windows 当前用户根证书库已安装测试 CA。
- 验证：证书 SAN 含 `IP:192.168.3.17`，本地与 NAS 文件 SHA256 一致，NAS 私钥权限为 `0600 root:root`；Compose config、Web、Server、Remote Edge、Tauri cargo check、Bridge 626/626 通过。
- 未完成项/风险：镜像构建/推送、FPK、fnOS 原地升级及 Windows 配对/API/播放/刷新/撤销/Local↔Remote 真机 Smoke 待执行，不得提前宣称通过。

## 2026-09-06 - 更新：fnOS 1.1.4 发布产物与升级阻塞记录

- 授权/任务依据：用户授权构建、推送、生成 FPK 并通过 fnOS 应用中心进行原地升级验证；禁止卸载、清空数据或媒体。
- 范围：版本由 1.1.3 递增至 1.1.4，正式 Server/Remote Edge 镜像、FPK 和发布前验证；未修改业务逻辑、数据库、媒体目录、Gateway、生命周期或网络配置。
- 结果：镜像与 FPK 已生成并通过 Registry、Compose、FPK payload/preflight 和隔离升级模拟。首次真机拉取发现 Remote Edge GHCR 包不可匿名拉取，已按 NAS 无 Registry 凭据的正式分发需要设为公开并完成匿名拉取验证；第二次升级在 80% 持续无进展，真机验收未完成。
- 验证：Server/Edge 均标记同一 OCI source revision；FPK manifest、Server/Edge tag、`/data`、`/media`、单一授权根、Gateway 和生命周期检查通过；隔离持久数据 sentinel 保留。真机健康、页面和日志检查未执行完成。
- 未完成项/风险：不得在更新对话尚未返回终态时取消、重启或清理 NAS；需在 fnOS 提供明确完成/失败状态后再做容器、页面、媒体目录及日志回归。

## 2026-09-04 - 更新：首页需要处理入口与导航收口

- 授权/任务依据：用户要求撤回侧栏“智能整理/数据中心”入口，把问题、重复影片和失败任务收口到首页已确认方案。
- 范围：首页仅保留核心总览、需要处理、资料状态和可能喜欢；侧栏移除数据中心与智能整理；任务中心增加只读 `attention` URL 筛选。未修改智能整理 Reader/API 规则、数据库、Remote、SQLite、封面、fnOS 或媒体目录。
- 结果：首页“问题”进入既有数据中心问题列表，“重复影片”进入既有数据中心重复影片页，“失败任务”进入任务中心的 Failed/Blocked/NoResult 筛选；数据中心和智能整理路由仍保留，供既有链接和首页调用。
- 验证：Bridge 全量 617/617 通过；`npm.cmd run build:web` 通过；未生成安装包、FPK 或部署。
- 未完成项/风险：首页的问题数量来自已有只读智能整理汇总；没有触发或改变任何修复动作。

## 2026-09-04 - 更新：智能整理第一阶段只读检测

- 授权/任务依据：用户要求统一扫描重复、缺失媒体、资料、图片和失败任务，只展示和筛选，不自动修复。
- 范围：新增只读 `SmartOrganizationReader`、Server 查询接口、桌面/Web 入口与隔离 SQLite 回归测试；未修改数据库结构、文件、任务状态、刮削、封面、推荐、Remote、SQLite 配置、fnOS 或媒体目录。
- 结果：智能整理按相同番号/文件 hash/路径、`Missing` 媒体、既有资料完整度规则、Poster/Fanart 实体与失败/阻塞/无结果任务汇总计数，并为每条记录显示具体原因及影片/任务入口。
- 验证：智能整理专项 1/1、ProductReader 专项 57/57、Bridge 全量 617/617、`npm.cmd run build:web` 通过，`git diff --check` 通过。
- 未完成项/风险：第一阶段没有自动修复或批量操作；任务关联不到影片时仅提供任务中心入口。

## 2026-09-04 - 更新：个人化“可能喜欢”本地规则推荐

- 授权/任务依据：用户要求基于现有影片资料和收藏、评分、播放行为生成可解释的本地推荐，不接入外部 AI。
- 范围：`ProductReader` 实时读取推荐、Dashboard 契约、首页复用影片墙及隔离回归测试；未修改数据库结构、用户行为记录、刮削、封面、Remote、SQLite、fnOS 或媒体目录。
- 结果：首页新增“可能喜欢”影片墙，按本地交集规则返回带原因的候选；没有正向历史时保持空集合。
- 验证：推荐专项 2/2 通过；ProductReader 专项 56/56 通过；Bridge 全量测试通过；`npm.cmd run build:web` 通过。
- 未完成项/风险：推荐仅由本地数据库当前状态计算，不保存推荐结果。

## 2026-09-04 - 更新：影片元数据状态与影片墙筛选

- 授权/任务依据：用户要求以现有元数据计算“已刮削 / 缺少信息 / 未刮削”状态，并在影片墙筛选和轻量提示中呈现。
- 范围：仅调整 `ProductReader` 的状态读取、筛选与汇总语义，增加影片墙筛选入口、卡片状态提示及隔离回归测试；未修改同步/NFO 导入任务、封面流程、SQLite、数据库结构、fnOS、Remote 或媒体目录。
- 结果：Metadata Sync 成功或已导入 NFO 均视为资料来源证据；核心字段完整为“已刮削”，已有来源但缺核心字段为“缺少信息”，无来源证据为“未刮削”。
- 验证：ProductReader/NFO/Metadata Sync 专项测试通过；Bridge 全量测试通过；`npm.cmd run build:web` 通过；`git diff --check` 通过。
- 未完成项/风险：不写入既有影片状态；旧数据仅在读取时按当前事实重新计算。

## 2026-09-04 - 更新：ClientRuntime 动态切换本地 Bridge 生命周期

- 授权/任务依据：用户明确要求 Local / Remote 在 Windows 客户端运行中即时切换，并在 Remote 切回 Local 时按原有安全流程启动本地 Bridge。
- 范围：`src-tauri/src/lib.rs` 的本地 Bridge/Migration 生命周期协调，以及 `src/services/bridge.ts` 的运行时会话分流；未修改 Server、SQLite、数据库、fnOS、播放、媒体目录或用户数据。
- 结果：Remote 到 Local 会串行化切换、检查现有受管 Bridge、检查端口、执行既有 Migration、启动 Bridge 并等待本地健康检查成功后才保存 Local 配置。失败时保留 Remote 配置；Local 到 Remote 立即切换 API 端点且保留受管本地 Bridge，避免频繁启停和重复实例。
- 验证：Tauri `cargo check`、Tauri 单元测试 2/2、Web build、PlaybackSource 回归 4/4 通过，`git diff --check` 通过。
- 未完成项/风险：未从正式安装目录启动桌面壳做端到端进程 Smoke，避免当前脏工作树直接触碰安装资源或用户数据；未生成安装包、FPK 或部署 fnOS。

## 2026-09-04 - 更新：新影片封面任务按同步结果调度

- 授权/任务依据：用户明确要求新影片先完成 Metadata Sync，再按正式封面结果决定截图兜底。
- 范围：`LibraryWorkflowService`、`MetadataSyncWorkflow`、`GeneratedCoverWorkflow`、`ImageWorkflowService` 及封面调度专项测试。
- 结果：ScanImport 同步未结束时不提前生成封面；同步成功且有正式 Poster 时跳过截图，成功无封面或同步失败时创建 Screenshot 兜底；手动、Provider、NFO 封面保持优先。
- 验证：Metadata/Image 相关专项测试通过；新增封面调度策略测试覆盖同步成功、有无封面、失败/处理中及既有封面保护。
- 未完成项/风险：未生成 FPK，未部署 fnOS；真实 Provider 与 FFmpeg 联合流程仍依赖运行环境配置。

## 2026-09-04 - 更新：统一 Local/Remote PlaybackSource 播放源解析

- 授权/任务依据：用户明确要求完成 PlaybackSource 播放源链路，支持 Local/Remote 分流且不改 fnOS、SQLite 或数据库。
- 范围：`src/services/playbackSource.ts`、`src/services/desktopPlayback.ts`、`src/types/media.ts` 及播放源专项测试；兼容现有 Server `HttpStream` wire contract。
- 结果：所有现有播放入口继续通过 `playMovie`，由统一解析层产生 `LocalFile`、`RemoteStream` 或明确 `Unavailable`；远程模式不会把 `/media` 路径交给 Windows 播放器，短期 ticket URL 仍由正式 API 提供。
- 验证：PlaybackSource 专项 4/4；Web build PASS；Tauri `cargo check` PASS；未生成 FPK、未部署 fnOS。
- 未完成项/风险：远程播放仍依赖 Server/Gateway 的正式 stream-ticket、网络可达性和播放器对 HTTP Range 的支持；未修改后端播放 API。

## 2026-09-04 - 更新：Remote 视频流显式支持 HEAD

- 授权/任务依据：用户明确要求完成 Remote Playback Server 链路并验证 Range、206、HEAD 与 ticket 安全。
- 范围：播放流路由和 Bridge 请求安全回归测试；未修改流查询、ticket、认证、路径或文件响应逻辑。
- 结果：`/api/videos/{movieId}/stream` 继续使用带 Range 的 `Results.File`，并显式同时映射 GET/HEAD，便于播放器探测媒体长度和能力。
- 验证：Bridge 全量测试 606/606、Server build、Web build 通过；未生成 FPK、未部署 fnOS。
- 未完成项/风险：真实 Range/206/HEAD 端到端结果仍需在带测试视频和有效 session/ticket 的隔离 Server/Gateway 环境执行。

## 2026-09-04 - 更新：建立新唯一发布基线（准备阶段）

- 授权/任务依据：用户要求以当前源码建立唯一可追溯发布基线，并纳入正式源码、测试、fnOS 发布文件和项目维护文档。
- 范围：完整工作树备份、Git 纳入范围盘点、`.gitignore` 增加本地临时/构建产物排除规则；未生成 FPK、未发布镜像、未部署 fnOS。
- 结果：备份完成；正式文件已进入暂存候选，临时产物保持在磁盘但不纳入 Git。
- 验证：Bridge 全量测试 605/605；Server/Migration build、Web build、Tauri cargo check、lmm-test health、fnOS Compose config 均通过。
- 未完成项/风险：尚未创建 commit/tag；需完成最终 staged 审计后建立基线。

## 2026-09-04 - 更新：SQLite 事务锁竞争诊断（默认关闭）

- 授权/任务依据：用户明确要求增加低侵入、默认关闭的 SQLite 真机锁竞争诊断，不改变锁竞争行为。
- 范围：新增 `SqliteLockDiagnostics`，并在 Organizer、MetadataRepair、Image Replace、NFO、MetadataSync、Library Import 目标事务及 TaskLog 写入处接入观测；新增诊断单元测试。
- 结果：完成；记录 TransactionBegin、FirstWrite、Commit/Rollback/Exception、BUSY 上下文、长写事务告警和轻量写入汇总。
- 验证：Bridge 编译通过；诊断测试 3/3 通过；Bridge 全量测试 605/605 通过；隔离 Docker 诊断镜像启动、`/health`=200、扫描事务日志可见、PID 稳定、RestartCount=0；关闭开关时诊断日志为 0。
- 未完成项/风险：尚未在真实 fnOS 故障现场启用该开关；本诊断不判定唯一持锁者，也不修改 busy_timeout、retry、事务边界或数据库结构。

## 2026-09-04 - Bug：Library Scan SQLite 长事务 - 移出指纹文件 I/O

- 授权/任务依据：用户明确授权降低 Library Scan 导入流程的 SQLite 写锁持有时间；限定 `LibraryWorkflowService` 与专项测试。
- 受影响范围：Library Scan 单文件导入事务；未修改其他 Worker、SQLite 公共配置、数据库结构、Compose、fnOS 或用户数据。
- 已确认根因：`ImportFileAsync` 在开启事务后计算文件指纹；已有媒体还在事务内读取指纹/大小后决定是否计算，文件读取时间被写事务覆盖。
- 处理方式/当前状态：在事务前读取路径元数据、已有指纹/大小并完成必要指纹计算；事务内保留存在性复核、身份匹配、去重、Movie/MediaFile/Task/TaskLog/评分关联写入与提交。加入默认关闭的专项事务计时回调。
- 回归验证：修改前 12 个 1 MiB 样本单次平均事务 4.530 ms、最大 8.995 ms；修改后重复 5 次平均 2.785–3.208 ms、最大 4.213–4.942 ms；LibraryWorkflow 21/21、Bridge 全量 602/602 通过。
- 防复发措施：保留扫描导入、重复媒体、指纹、评分/收藏、自动任务和回滚语义测试；事务计时仅由测试实例回调收集，生产默认无日志输出。

## 2026-09-03 - 更新：隔离本机 Docker 长期测试环境

- 授权/任务依据：用户要求建立可供后续版本复用的永久本机 Docker 测试环境。
- 范围：新增 `docker/compose.test.yml` 和 `tools/lmm-docker-test.ps1`；固定测试项目 `lmm-test`、端口 `47851/47852` 和独立 Docker volumes。
- 结果：完成；测试 Server/Gateway 与生产环境隔离，镜像可按版本参数切换。
- 验证：Compose 配置校验通过；未启动或修改正式生产容器、数据库和媒体数据。
- 未完成项/风险：首次使用需执行 `tools/lmm-docker-test.ps1 -Action up` 拉取指定镜像并创建隔离 volumes。

## 2026-09-04 - Bug：GeneratedCover SQLite BUSY/LOCKED 导致 StopHost

- 授权/任务依据：用户明确授权修复已确认的 GeneratedCover 锁异常导致 Server 停止问题。
- 受影响范围：GeneratedCover 后台 Worker 的启动恢复、设置读取和任务领取边界。
- 已确认根因：SQLite 5/6 异常在 `GeneratedCoverTaskService.ExecuteAsync` 的启动/循环操作中逃出异常边界，触发 Generic Host StopHost。
- 处理方式/当前状态：复用现有有界 `SqliteBusyRetry`；重试耗尽后记录并跳过当前轮次，Cancellation 保持正常退出，非 BUSY/LOCKED 异常不吞掉；新增隔离临时数据库锁测试。
- 回归验证：GeneratedCover 相关测试 11/11 通过，其中新增 SQLite 锁测试 3/3 通过。
- 防复发措施：保留启动阶段、循环阶段和任务领取的 BUSY/LOCKED 边界测试；未修改数据库、Compose、fnOS 或其他锁竞争模块。

本文件记录已实施的项目更新，并为每个需要修复的问题保留可检索的证据、根因和处理方式。它不是长期规则、版本状态或事故禁令的替代品：长期规则更新 `SKILL.md`，当前发布/部署状态更新 `CURRENT_STATE.md`，可复现事故更新 `INCIDENTS.md`。

## 记录规则

- 每次实际更新代码、配置、构建/部署脚本、发布产物或项目维护文档后追加一条记录；只读分析、搜索和验证不记录。
- 不记录凭据、个人数据、媒体路径、数据库内容或其他敏感信息。
- 普通更新使用“更新记录”模板；每个需要修复的问题使用“问题修复记录”模板。未解决时也记录当前证据和下一步。
- 按日期倒序追加；用稳定的问题标识、模块和症状作为标题关键词，便于后续检索。

## 更新记录模板

```markdown
## YYYY-MM-DD - 更新：<简短主题>

- 授权/任务依据：<用户请求或已批准任务>
- 范围：<实际修改的模块或文件类型>
- 结果：<完成、部分完成或失败>
- 验证：<已执行的相关验证；未执行则明确说明>
- 未完成项/风险：<无或具体内容>
```

## 问题修复记录模板

```markdown
## YYYY-MM-DD - Bug：<稳定问题标识> - <简短症状>

- 授权/任务依据：<用户请求或已批准任务>
- 受影响范围：<模块、平台或流程>
- 已确认根因：<仅记录有证据支持的结论；否则写待确认>
- 处理方式/当前状态：<修复内容或未解决状态>
- 回归验证：<实际结果；未执行则明确说明>
- 防复发措施：<测试、门禁或检索提示；无则说明原因>
```

## 2026-09-03 - 更新：维护 Skill 的授权与修复追溯规则

- 授权/任务依据：用户要求更新技能插件，要求功能完成后的修订须再次授权、需要修复的问题可追溯，并记录每次更新。
- 范围：项目维护 Skill 及本记录文件。
- 结果：完成。
- 验证：已核对 Skill 中的阅读顺序、开发纪律、文档职责和本文件模板一致。
- 未完成项/风险：无；未修改业务代码、构建或部署产物。

## 2026-09-03 - 更新：问题修复记录适用于所有需修复问题

- 授权/任务依据：用户明确要求取消修复轮次记录，改为每个需要修复的问题都记录。
- 范围：项目维护 Skill 及本记录文件。
- 结果：完成。
- 验证：已移除所有修复轮次要求和模板字段，并确认问题修复记录模板包含根因、处理方式与验证结果。
- 未完成项/风险：无；未修改业务代码、构建或部署产物。

## 2026-09-03 - 更新：同步已安装包装 Skill

- 授权/任务依据：用户反馈已安装的 `local-media-manager-rules` 界面未显示新增规则，并要求确认相关内容。
- 范围：已安装包装 Skill 的规则入口；项目源码 Skill 仍为权威来源。
- 结果：完成；包装 Skill 现在要求读取 `CHANGE_LOG.md`，并显示后续修订授权、问题修复记录和更新记录要求。
- 验证：包装 Skill 格式校验通过。
- 未完成项/风险：桌面 Skill 列表可能缓存旧内容，需重新加载或重启后显示最新文本。

## 2026-09-03 - 更新：加入非专业用户保护模式和完成基线锁定

- 授权/任务依据：用户说明软件问题对其属于崩溃性风险，并明确要求将防范方案加入规则。
- 范围：项目维护 Skill、完成基线保护清单及已安装包装 Skill 的同步入口。
- 结果：完成；新增未授权不修改、单问题处理、数据保护、失败即停止、正式安装版验证和基线重新授权要求。
- 验证：已核对五个配套规则文件、基线模板、授权门禁和包装 Skill 内容一致。
- 未完成项/风险：具体功能只有在用户确认完成后才能登记为基线；未修改业务代码、构建或部署产物。

## 2026-09-05 - 实施：Server Remote Device 认证第一阶段

- 授权/任务依据：用户明确要求只实现 Server 端 Remote Device 身份、独立迁移与自动化测试，不接 Windows UI、不部署 fnOS。
- 范围：Bridge RemoteDeviceAuthService、认证请求边界、Remote Auth 独立表迁移及回归测试；现有 `X-LMM-Session` 路径保持兼容。
- 结果：完成；配对批准、Access/Refresh 签发与轮换、Refresh 重用废弃 token family、设备撤销已实现，token 仅保存哈希。
- 回归验证：Remote Device 专项及安全边界测试通过；Bridge 全量 625/625 通过。
- 防复发措施：新增迁移校验、未批准/重放/撤销测试和管理 API 必须使用内部会话的路径测试。
- 未完成项/风险：Windows 配对 UI、安全凭据存储、DPoP、Remote Edge、公网部署和视频 ticket 改造均未实现。

## 2026-09-05 - 实施：Windows Remote Device 客户端接入第二阶段

- 授权/任务依据：用户明确要求仅在隔离环境接入 Windows Remote 配对、凭据保存、自动认证与刷新，不部署 fnOS。
- 范围：Tauri DPAPI 凭据存储命令、ClientRuntime Remote Bearer 认证/单次刷新、Remote 配对设置界面；Local 会话与 Bridge 生命周期保持原逻辑。
- 结果：完成；Remote URL/设备信息保存在运行时配置，Access/Refresh 仅写入 Windows DPAPI 保护文件，运行时配置与日志不包含明文 token。
- 回归验证：Web build、Tauri cargo check、Bridge 全量 625/625 通过。
- 防复发措施：Remote 401 单次刷新并串行化、刷新失败清除凭据并提示重新配对；Local/Remote 切换保留远程凭据但不向 Local 请求注入。
- 未完成项/风险：尚未做 Windows 安装版 Smoke、公网 TLS、DPoP、fnOS 配对批准 UI 和 Remote Edge。

## 2026-09-05 - 实施：fnOS Web Remote 设备管理界面

- 授权/任务依据：用户授权补齐 Remote Device 管理查询契约与确认码展示，并在设置内实现设备管理 UI。
- 范围：Remote Auth 独立迁移 0022、配对历史查询、短期确认码管理字段、设置页远程设备区域；未改变 Token 协议或 Gateway。
- 结果：完成；管理端可查看 Pending/Approved/Rejected/Expired/Completed 历史，批准/拒绝和撤销设备操作复用内部会话。
- 安全处理：确认码仅在配对请求有效期间可见，拒绝或完成时清除；Access/Refresh/Bridge Token 不返回管理接口。
- 回归验证：Web build 通过；Bridge 全量 625/625 通过。
- 未完成项/风险：尚未在真实 fnOS Web 与 Windows 设备之间执行端到端联调；Remote Edge 仍未实现。

## 2026-09-05 - 实施：Remote Device 管理查询契约补齐

- 授权/任务依据：用户授权补齐确认码展示和配对历史查询，并完成设置内远程设备管理 UI。
- 范围：Remote Auth 独立迁移 0022、配对历史 API、确认码生命周期处理、设置页批准/拒绝/撤销操作。
- 结果：完成；历史接口区分 Pending、Approved、Rejected、Expired、Completed；过期请求返回空确认码，拒绝/完成后清除确认码。
- 回归验证：Web build 通过；Bridge 全量 626/626 通过；过期确认码专项测试通过。
- 未完成项/风险：真实 fnOS Web ↔ Windows 设备联调及 Remote Edge 仍未执行。

## 2026-09-05 - 实施：Windows Remote Edge 第一阶段

- 授权/任务依据：用户明确要求在隔离 Docker 环境建立独立 HTTPS/TCP Remote Edge，不改 fnOS Gateway、Server 认证协议或业务数据。
- 范围：新增独立 `remote-edge` ASP.NET 代理、Dockerfile 和隔离 compose；仅转发 `/api` 与 `/health`，透传 Bearer/Range/HEAD 流式响应。
- 安全处理：删除外部 `X-LMM-Session`、`Forwarded` 和 `X-Forwarded-*`，限制请求体 64 MiB，固定窗口限流，Edge 不读取或注入 `LMM_BRIDGE_TOKEN`，不参与设备授权决定。
- 验证：Remote Edge 项目构建通过；隔离 Docker/真实 fnOS 联调、TLS 证书和公网入口尚未执行。
- 未完成项/风险：需在隔离环境用测试 Server 验证配对、Bearer、撤销、HEAD/Range 及旧 fnOS Gateway 回归后，才能进入真实 fnOS 公网入口阶段。

## 2026-09-05 - Bug：Remote Edge 请求日志泄露短期媒体 ticket

- 授权/任务依据：用户要求完成 Remote Edge 隔离端到端验收；验收中确认默认 ASP.NET 请求日志和命名 HttpClient 信息日志会输出完整查询串。
- 受影响范围：仅 `remote-edge/Program.cs` 的日志筛选；未修改 Server、认证协议、Gateway、数据库、媒体业务或 fnOS 配置。
- 已确认根因：默认 Information 级别请求与出站请求日志包含 stream 查询参数，短期资源 ticket 因而可能写入 Edge 日志。
- 处理方式/当前状态：将这两个日志类别限制为 Warning；正常请求不会记录完整 URL 查询串，错误和警告仍保留。
- 回归验证：重新构建并启动隔离 Edge；配对、Bearer API、Refresh/撤销、伪造内部会话拒绝、play-source、HEAD 200、Range 206、无效 ticket 401、缺失文件 404 均通过，日志中未发现 `ticket=`；Bridge 全量 626/626 通过。
- 防复发措施：Remote Edge 流媒体验收必须检查日志不含资源 ticket；不得以提高全局日志级别恢复请求查询串记录。

## 2026-09-05 - 更新：fnOS Remote Edge 1.1.3 部署准备

- 授权/任务依据：用户要求将已隔离验收的 Remote Edge 纳入真实 fnOS 部署准备，先做 NAS 内部验证且不开放公网。
- 范围：新增 Remote Edge 独立镜像运行入口和 OCI revision 标签，fnOS Compose 新增无主机端口的 HTTPS Edge 服务；Server 移除旧的主机 47831 端口映射。未修改 Gateway、`/data`、`/media`、媒体授权、生命周期、认证协议或业务数据库。
- 安全处理：Edge 仅在默认 Docker 网络暴露 47931，向 Server 使用内部服务名；不读取或注入 Bridge token。HTTPS 证书保存在应用持久目录的 Edge 专用路径，首次内部启动生成短期自签名证书，不进入镜像、FPK 或日志。
- 验证：Remote Edge/Server 编译、fnOS Web 构建、Compose config 和 Bridge 全量 626/626 通过；真机部署、镜像 digest、FPK SHA256 和 NAS 状态尚未完成。
- 未完成项/风险：本机 Docker Desktop 在回收构建缓存后持续阻塞 Docker CLI/buildx，无法安全构建或推送 1.1.3 镜像、生成 FPK 或执行真机升级；不得在未恢复 Docker 前进行 NAS 部署。

## 2026-09-07 - 更新：固定 Docker 测试环境与发布后清理规则

- 授权/任务依据：用户明确要求新增本地 Docker 测试环境长期规则。
- 范围：项目维护 Skill 的 Docker 测试复用、临时环境清理、Volume 保护及正式发布后检查要求。
- 结果：完成；默认复用 `lmm-test`，仅在必要时创建隔离环境，并要求清理无用途容器、无引用镜像和对应 BuildKit 缓存；Volume 默认不删除。
- 验证：已核对规则与现有数据安全、发布和回滚边界一致；未修改源码、容器、镜像、Volume 或 NAS。
- 未完成项/风险：无。

## 2026-09-07 - 评估：fnOS FPK 内置 Release 镜像

- 授权/任务依据：用户要求评估并实现 FPK 内置 Server/Remote Edge 镜像，降低 fnOS 升级对 GHCR 网络的依赖。
- 范围：仅在隔离环境评估 FPK 载荷、镜像归档和 fnOS lifecycle 兼容性；未部署 NAS、未修改数据库或媒体数据。
- 证据：实验性 `docker save | gzip` 归档约 264,025,119 字节，试验 FPK 约 281,070,478 字节；未找到 fnOS 官方明确的包大小上限或保证在 Compose 启动前自动 `docker load` 的生命周期钩子。
- 已确认根因：在 `install_callback`/`upgrade_callback` 强制执行 `docker load` 会违反本项目受保护的 `LIFECYCLE_NO_DOCKER` 约束；隔离 preflight 在无 Docker CLI 的 lifecycle 环境中因此失败。
- 处理方式/当前状态：撤回未交付的 loader、构建脚本和 callback 改动，保留现有稳定发布链路；未生成可发布的内置镜像 FPK，GHCR 仍是当前 Compose 镜像来源。
- 回归验证：callback shell 语法与工作树差异检查通过；内置镜像隔离升级测试失败于 `install_callback` 的无 Docker 门禁，未进入 NAS 验证。
- 防复发措施：在获得 fnOS 官方、可验证的预加载钩子和更新后的 lifecycle 契约前，不得把 `docker load` 放入安装/升级 callback，也不得将试验 FPK 当作正式产物。

## 2026-09-07 - 更新：fnOS 正式发布改为手动导入合并镜像 tar

- 授权/任务依据：用户明确要求今后 FPK 与 Docker 镜像均由用户手动上传，GHCR 不再作为 fnOS 正式安装必经流程。
- 范围：更新项目维护 Skill、已安装规则入口、fnOS Runbook、事故防复发规则和基线保护；未修改 Compose、lifecycle、构建脚本、NAS、数据库或媒体数据。
- 结果：完成；默认交付物固定为 `localmediamanager-images-<版本>.tar` 与 `localmediamanager-<版本>.fpk`。Codex 完成构建、revision/Image ID/SHA-256/门禁后停止；用户先导入镜像 tar，再手动上传 FPK 原地升级。
- 验证：已检索并消除维护文档中“GHCR pull 是正式安装硬门禁”的冲突表述；维护 Skill 结构与引用关系通过检查。
- 未完成项/风险：无；合并镜像 tar 的生成与本地预检已在后续正式发布任务中补齐。

## 2026-09-08 - 更新：fnOS 手动发布产物工具链

- 授权/任务依据：用户要求按最新 fnOS 发布规范生成当前正式产物，并部署同版本 Windows 正式客户端。
- 范围：新增合并 Server/Remote Edge 镜像 tar 构建工具，更新 fnOS 发布预检为本地 Release 镜像、tar 内容与 FPK 不含镜像校验；未修改 Compose、lifecycle、认证协议、数据库或媒体数据。
- 结果：实现 `localmediamanager-images-<版本>.tar` 的固定产物生成，校验两个 tag、linux/amd64、Image ID、完整 OCI revision 与 Compose 引用一致；GHCR 仅作为可选备份检查。
- 验证：PowerShell 语法、专项测试、Bridge 全量 626/626、Web build 与 Tauri cargo check 通过；正式镜像、tar、FPK、隔离 load 和 Windows Release 结果在本次发布完成后补录。
- 未完成项/风险：本条记录创建时正式产物尚在构建阶段，完成前不得宣称发布门禁通过。

## 2026-09-08 - Bug：FNOS-MEDIA-AUTH-PERSISTENCE - 已授权目录在 lifecycle 中丢失

- 授权/任务依据：用户授权修复 fnOS 已授权媒体目录但 `TRIM_DATA_ACCESSIBLE_PATHS` 为空的问题。
- 受影响范围：fnOS lifecycle 授权路径获取、Compose media bind 渲染与授权诊断；未修改前端选择器、数据库、媒体、Remote、Gateway 或 SQLite。
- 已确认根因：包只读取临时 `TRIM_DATA_ACCESSIBLE_PATHS`，未使用 fnOS 官方 `trim.file.getSharedAccessibleFolders` 后端 API，也未持久化路径；因此回调/重建阶段变量为空时错误进入未授权状态。
- 处理方式/当前状态：新增授权解析脚本；有 `TRIM_API_TOKEN` 时经官方 Unix socket API 查询并缓存真实路径，无 token 启动读取缓存；API 空/错误保持未授权，禁止伪造 `/media` 回退。诊断记录授权来源但不记录 token。
- 回归验证：官方 API resolver（API 查询、缓存写入、无 token 读取）通过；`fnOS media authorization regression` 六类场景及实际只读挂载/API 检查通过。真机新 FPK 安装后的 Source、ReadOnly 与 API 结果待用户手动升级后验收。
- 防复发措施：规则已写入 `SKILL.md`、`FNOS_RUNBOOK.md`、`BASELINE_LOCKS.md` 与 `INCIDENTS.md`；发布门禁强制运行 resolver 与媒体授权专项回归。

## 2026-09-08 - 更新：Docker 发布上下文隔离

- 授权/任务依据：本轮 1.2.2 fnOS 正式镜像构建；构建上下文曾包含本地历史产物，影响构建稳定性。
- 范围：`.dockerignore` 增加 `artifacts`、FPK 和镜像 tar 排除；未改变镜像内容、运行配置或用户数据。
- 结果：后续 Server/Remote Edge 构建只发送源码所需上下文。
- 验证：待重新执行两镜像 Release build。
- 未完成项/风险：无。

## 2026-09-08 - 修复：Remote Edge 根目录构建入口路径

- 授权/任务依据：本轮正式 1.2.2 发布构建在仓库根目录 context 下执行。
- 受影响范围：仅 `remote-edge/Dockerfile` 的 entrypoint 复制路径；未修改 Edge 运行逻辑、认证、媒体、数据库或 fnOS 配置。
- 已确认根因：Dockerfile 使用根 context 时项目文件和入口脚本均位于 `remote-edge/` 子目录，原路径导致 checksum/MSBuild 找不到文件。
- 处理方式：改为 `COPY remote-edge/entrypoint.sh /entrypoint.sh` 并从 `remote-edge/LocalMediaManager.RemoteEdge.csproj` 发布，保持运行时入口内容不变。
- 验证：修复后重新执行 linux/amd64 Release build，并核对完整 OCI revision 与 Server 一致。

## 2026-09-08 - 修复：媒体库选择器取消 fnOS 白色授权回退

- 范围：仅 `LibrariesPage.tsx` 媒体库文件夹选择分流与保护基线。
- 处理：已授权路径继续打开深色 `MediaDirectoryBrowser`；未授权仅显示明确提示；超时、502、认证和代理错误显示原始错误，均不再调用 `trim.pickSharedFile()`。
- 验证：待执行媒体目录选择专项回归。

## 2026-09-08 - 规范：正式包版本自动递增

- 以后生成正式安装包时，自动从当前 `VERSION` 递增补丁版本，并同步所有发布产物，避免重复版本包。

## 2026-09-09 - 修复：FNOS-MEDIA-AUTH-PERSISTENCE 官方授权结果优先级

- 授权依据：用户批准彻底修复已授权目录在 lifecycle/Compose 中丢失的问题。
- 根因：resolver 在同时存在临时环境变量和官方 API token 时优先采用临时变量，可能掩盖授权变化；官方 API 返回空时也未覆盖旧值的回归场景。
- 处理：有 `TRIM_API_TOKEN` 时始终以 `trim.file.getSharedAccessibleFolders` 为权威来源；路径变更原子替换缓存，空结果清除缓存；仅无 token 时读取持久缓存。
- 范围：仅 fnOS 授权路径解析与回归脚本，未修改前端、数据库、媒体、Remote 或 SQLite。
- 验证：官方 resolver（授权、换目录/空结果清除、无 token 状态）及 `fnOS media authorization regression` 全部 PASS。

### 发布结果（1.2.2）

- 验证结果：Remote Edge 7/7、Bridge 626/626、fnOS media authorization regression、发布预检、合并镜像 tar 导入验证均通过；FPK 不含 Docker 镜像且 lifecycle 不执行 `docker load`。
- 产物：镜像 tar 与 FPK 已生成并完成 SHA-256 校验；未上传或安装 NAS，等待用户手动导入和原地升级。
# 2026-09-09 — FNOS-UPGRADE-DIAGNOSTICS

- Scope: diagnostic-only enhancement for fnOS upgrade callbacks.
- Change: `cmd/upgrade_callback` now reports start/success/failure and exit code; `media_auth_controller.py` records lifecycle stages, external command rc/stdout/stderr (with credential redaction), and uncaught tracebacks to the existing `${TRIM_PKGVAR}/run/fnos-upgrade-diagnostic.log` path.
- Business behavior unchanged; no Compose, media, database, or authentication changes.

## 2026-09-09 — FNOS-UPGRADE-IDENTITY

- Evidence: fnOS 1.2.5 upgrade log stopped at `stage=INIT` with `native-lifecycle-requires-root`; the real `upgrade_callback` process was non-root.
- Root cause: controller treated the documented privilege default as a guarantee about every lifecycle invocation and rejected before context loading.
- Fix: removed the global root gate; non-root lifecycle selects an application runtime control directory under `TRIM_PKGVAR/run`, validates ownership at that specific operation, and keeps Docker/API failures explicit at their actual stage. Root uses the existing `/run/localmediamanager-media-auth` path.
- Scope: `fnos/cmd/media_auth_controller.py`, `fnos/cmd/upgrade_callback`, and controller regression test only. Media mounts, Compose business settings, database, Remote, and image tags unchanged.
- Verification: controller unit suite and FPK preflight passed; real fnOS upgrade remains pending user installation.

## 2026-09-09 — FNOS-UPGRADE-TRUSTED-NATIVE-PACKAGE

- Evidence: fnOS unpacked `media_auth_controller.py` and `upgrade_callback` under `/vol1/appcenter-downloads/localmediamanager-1.2.5-tpk/` with package UID/GID `984/979`; upgrade stopped at `INIT` with `untrusted-native-code`.
- Root cause: `trusted_file()` required every file and parent to have UID 0, although fnOS's official TPK extraction uses the `localmediamanager` package owner.
- Fix: accept root-owned files or files owned by the resolved `localmediamanager` package UID when no symlink and no group/world write bits are present; retain the tamper-resistance checks.
- Scope: trusted native-file validation and regression tests only. No media, authorization, Compose business settings, database, Remote, or image-tag changes.
- Verification: 30 controller tests and FPK preflight passed; real fnOS upgrade remains pending user installation.

## 2026-09-10 — FNOS-UPGRADE-CONTROL-PATH

- Evidence: fnOS euid=984 reached `CONTROL=/vol1/@appdata/localmediamanager/run/media-auth-control` but failed in `directory()` while opening `/vol1` with `O_RDONLY|O_DIRECTORY`.
- Official mapping: `TRIM_PKGVAR` is the fnOS runtime-data directory (`/vol1/@appdata/localmediamanager` on this NAS); it is the correct persistent application-private location. The failure was the directory walker, not the location.
- Fix: retain `CONTROL` under `${TRIM_PKGVAR}/run`; when a storage root denies read-open but permits safe traversal, use `O_PATH|O_DIRECTORY|O_NOFOLLOW` for that component, then continue normal descriptor operations. No system permissions are widened.
- Scope: native directory traversal and regression tests only. No media, authorization, Compose business settings, database, Remote, or image-tag changes.
- Verification: 31 controller tests, Python/Shell checks passed; real fnOS upgrade remains pending user installation.

## 2026-09-10 — FNOS-UPGRADE-AUTH-SUBPROCESS

- Evidence: real euid=984 reached `RESOLVE_AUTH`; `subprocess.run` failed with `PermissionError: [Errno 1] Operation not permitted: '/'`.
- Cause: a non-root parent re-applied `user`, `group`, and `extra_groups` in `Popen`; real-identity probes showed plain `cwd='/'` succeeds, while `extra_groups` (with or without the other identity parameters) triggers EPERM.
- Fix: authorization query now inherits the already-correct lifecycle identity and uses only fixed argv, a minimal PATH/token environment, capture, and timeout. No forced cwd, uid/gid, supplementary groups, chroot, or other pre-exec hardening is applied.
- Scope: current_paths() subprocess launch only. Authorization API request, media mounts, Compose, database, Remote, and image tags unchanged.
- Verification: 31 controller tests plus real euid=984 launch matrix passed; real API success remains pending the next FPK installation.

## 2026-09-10 — FNOS-MEDIA-AUTH-SINGLE-SOURCE

- Evidence: official authorization succeeded previously, but `current_paths()` launched `query` with only PATH/token; when the token was absent it failed and the controller cleared the compose path. The separate `fnos/app/authorization/resolve-authorized-media.sh` had an unconnected cache implementation.
- Fix: canonicalized resolution in `media_auth_controller.query()` with atomic `${TRIM_PKGVAR}/run/fnos-authorized-media-path` persistence. Official API success replaces the cache; explicit empty success clears it; token/socket/API failures fall back to the last successful cache. `current_paths()` now passes `TRIM_PKGVAR` to the child; `reconcile()` no longer writes or clears authorization persistence, so `query()` is the only state owner.
- Cleanup: removed the duplicate shell resolver and its standalone regression script; controller tests now cover success, no-token recovery, temporary failure retention, explicit cancellation, and directory replacement.
- Scope: fnOS authorization resolution only. No frontend, media, database, Remote, SQLite, or Compose business configuration changes.
- Verification: 36 controller tests passed; FPK generation intentionally deferred until requested.

## 2026-09-10 - 修复：FNOS-MEDIA-AUTH-APPLY-RECONCILE - Compose 已更新但运行容器未应用

- 授权/任务依据：用户明确批准修复 1.2.6 真机中授权状态与运行容器挂载不一致的问题；禁止修改授权解析、前端选择器、数据库、媒体、Remote、Edge 业务或持久数据。
- 真机证据：持久授权状态与最终 Compose 已正确写入，但旧 Server 容器仍无 `/media`；用户手动 `docker compose ... up -d --force-recreate localmediamanager-server` 后挂载恢复，随后 Gateway 保留旧上游状态，需再次重建才恢复。
- 准确根因：控制器只生成 Compose，并使用未带 `--force-recreate` 的 Server `compose up`；Server 重新创建后仅向 Gateway 发送 HUP，未刷新 Gateway 容器运行态，导致 Docker 未应用新的 Mount/环境及旧 Gateway 上游状态残留。
- 处理方式：仅在实际 Server Mount/环境不匹配时，复用现有受限 Docker reconcile，固定调用 `up -d --force-recreate --no-deps --no-build --pull never localmediamanager-server`；Server health 通过后，若 Gateway 原本运行，再以相同边界强制重建 Gateway 并等待 Unix socket/health 恢复。Remote Edge、Volume、`/data`、数据库、媒体、TLS 和授权持久状态不触碰；无变化直接 `synchronized`，不重建。
- 修改文件：`fnos/cmd/media_auth_controller.py`、`tools/test_fnos_media_controller.py`、`tools/fnos_native_media_integration.py`；Runbook、Baseline 和本日志同步固化该运行态规则。
- 回归验证：controller 37/37 PASS；真实 Docker fnOS media authorization regression PASS，覆盖授权/换目录/取消/重新授权、Server force-recreate、Gateway 随后重建与健康恢复、Remote Edge 不重建、旁路容器与 `/data` 保持、无变化及根目录子目录不重建、worker 轮询和停止；未操作 NAS，未生成发布包。
- 防复发：配置生成与运行态应用分开验收；仅生成 Compose 不再视为完成，禁止依赖用户手工 force-recreate。
- 发布授权：用户确认全部回归后要求生成正式产物，版本依规则从 `1.2.6` 递增为 `1.2.7`；最终提交后使用同一完整 SHA 构建 Server/Remote Edge、合并镜像 tar 与不含镜像的 FPK。Codex 不上传或安装 NAS。

## 2026-09-10 - 修复：FNOS-MEDIA-STAGED-NO-CONSUMER - staged 无 privileged 消费者

- 授权/任务依据：用户提供 1.2.7 真机 callback euid=984 Docker socket 被拒、Compose/授权状态正确、后续 root status 只读且长期 staged 的完整证据；授权仅限生命周期闭环，不修改授权解析、`/media` 规则、选择器、数据库、媒体、Remote Edge 或 SQLite。
- 准确根因：非 root refresh 进入 staged 后，现有代码只假设平台后续 start；真机升级后只发生 root status polling，而 status 仅检查容器 Running，不消费 staged，所以永远不进入 `DOCKER_ACTION`。
- 处理方式：增加现有 Controller 的 `consume_staged()`；root status 仅在状态精确为 `staged-docker-unavailable`/`staged-awaiting-platform-start` 时，以非阻塞专用锁一次性调用原 reconcile。成功沿既有 Server force-recreate → healthy → Gateway force-recreate → health 链写 `synchronized`；失败写 `synchronization-failed-privileged-reconcile`。非 root/普通 status 仍只读，无变化不重建。
- 修改文件：`fnos/cmd/media_auth_controller.py`、`tools/test_fnos_media_controller.py`、`tools/fnos_native_media_integration.py` 及对应 Skill/Runbook/Baseline/Incident/Current State/Change Log。
- 回归验证：Controller 41/41 PASS；真实 Docker 生命周期模拟 PASS：package UID callback 无 Docker → Compose/staged → root status 消费 → `/media:ro` → Gateway 重建恢复 → synchronized；第二次 status 不重建，privileged Docker/目标不可用均改写明确失败状态。原授权/换目录/取消/重授权、Edge 不重建、数据与旁路容器保护、worker 停止均 PASS。
- 发布边界：本轮按要求不生成新包、不上传/安装 NAS；真机新闭环仍待后续正式版本安装验收。
# 2026-09-11 — SQLITE-FOREGROUND-PRIORITY-RELEASE-1.3.1

- 用户依据当前前台优先 SQLite 修复要求生成正式 fnOS 安装产物；版本从 `1.3.0` 自动递增至 `1.3.1`，不触碰授权、`/media`、reconcile、数据库结构或用户数据。
- 发布提交使用最终完整 Git SHA；Server 与 Remote Edge 镜像、合并 tar、FPK 和 Web bundle 均由同一版本构建。Codex 不上传、不安装 NAS，用户手动导入镜像 tar 与 FPK 后验收。
- 产物：`artifacts/fnos-release-1.3.1/localmediamanager-images-1.3.1.tar` SHA-256 `E82C2F3158D67F5CB01F2C2E4B2CB9B63A3A5D69FA633F70613FD4194CC753A7`；`artifacts/fnos-release-1.3.1/localmediamanager-1.3.1.fpk` SHA-256 `81AEAF317B10D71BB399AAD3D8536044510972A458D49CA6F6464861321927FD`。
- 本地验证：Bridge 628/628、Web build、Web 回归 13/13、Release FPK/Compose/镜像内容门禁通过；本机 Docker 原生 fnOS 集成脚本因 Docker Compose 在隔离容器中的 `/dev/null` env-file 路径兼容问题未能完成，未将其标记为 PASS，需在用户环境验收。
- 当前未完成项：真实 fnOS 导航/保存体验和 `database is locked` 日志清零仍待用户安装后确认；未上传、未部署 NAS。

## 2026-09-12 — SCRAPER-SERVICES-COMPOSE-PERFORMANCE

- 用户授权依据：明确批准将 MetaTube 与 scraper-proxy 纳入 LMM fnOS Compose/FPK 发布链路；媒体目录选择、fnOS 授权、`/media:ro`、数据库、Remote 与 SQLite 基线冻结不变。
- 根因：三份正式 Compose 仅声明 Server/Gateway/Remote Edge，却保留 `metatube:8080`、`scraper-proxy:17890` 引用，导致真机 DNS 失败；影片墙卡片可见时逐卡请求 `cover-crop`。
- 变更：同步更新 `fnos/app/docker/docker-compose.yaml`、`fnos/app/docker/docker-compose.media-template.yaml`、`fnos/cmd/media-auth.compose.yaml`，新增 `metatube` 和标准 Squid `scraper-proxy`（仅 `scraper-proxy-net`，MetaTube 配置使用 `${TRIM_PKGVAR}/scraper/metatube`）；新增批量 `/api/videos/cover-crops`，前端以微任务聚合并缓存 crop 请求，未改变图片懒加载、授权或数据库结构。
- 验证：Web build 通过；Bridge 628/628 PASS；隔离 Docker MetaTube 8080 与 Squid 17890 启动 PASS；Compose config 包含两个 service/network。真实 fnOS DNS/代理连通、MetaTube/JavBus 功能及首屏性能对比待用户安装验收。
- 防复发：Compose 引用的内部刮削主机必须有同名且协议匹配的 service；禁止以 `/scrape` API 镜像冒充 HTTP forward proxy；禁止重新引入逐卡重复 crop 请求。

## 2026-09-12 — FNOS-SCRAPER-PERFORMANCE-RELEASE-1.3.2

- 用户明确要求：基于已通过本地回归的刮削服务与影片墙请求优化生成 fnOS 正式安装包和合并镜像 tar；不上传、不安装 NAS，不再修改业务逻辑。
- 发布准备：版本按三段规则从 `1.3.1` 递增至 `1.3.2`；Server 与 Remote Edge 将使用提交后的同一完整 Git revision；FPK 不嵌入 Docker 镜像，lifecycle 不执行 `docker load`。
- 发布门禁：完成 Web/Bridge/Compose/FPK 内容检查后再记录最终产物路径与 SHA-256；真实 fnOS 刮削连通性仍属于用户安装后的验收范围。

## 2026-09-12 — SCRAPER-DIAGNOSTICS-AND-COVER-BATCH-FOLLOWUP

- 用户依据真实 fnOS 诊断日志授权修复 MetaTube 检测地址分流与影片墙重复请求；媒体授权、`/media:ro`、选择器、数据库和 Remote 基线冻结不变。
- 根因：`ProviderDiagnosticsService` 并行探测中，`MdcNgProvider` 的历史默认地址 `127.0.0.1:5800`/`9207` 与 MetaTube 检测结果混在同一诊断窗口；当 Docker Provider 使用旧配置时，MetaTube 未始终优先采用 Compose 注入的 `LMM_DOCKER_PROVIDER_METATUBE_URL`。影片墙批量服务虽已存在，但微任务窗口过短，IntersectionObserver 分批回调造成累积 `cover-crops?ids=807`、`807,821` 等重复请求；图片 ticket 也缺少并发中的请求合并。
- 处理：Docker Provider 启用且存在注入 URL 时，`MetadataProviderSettingsService` 始终以该 URL 作为 MetaTube 地址；保留 `MDC-NG` 的 5800/9207 兼容默认值，仅归属于 MDC-NG。影片墙 crop 聚合改为 16ms 有界窗口并保留 MovieId 去重；`imageResources` 增加同资源 in-flight ticket 合并。未修改刮削协议、媒体挂载或数据库架构。
- 日本上游代理：在当前源码、历史提交和本机项目归档中未找到可验证的日本 parent proxy/cache_peer 配置；因此未凭空写死 IP、账号或出口，现有 Manual Proxy 语义与 `scraper-proxy:17890` 保持不变，真实上游链路待用户提供/真机验证。
- 验证：新增 MetaTube 旧 loopback 配置被 Compose URL 覆盖的 Bridge 测试；更新影片墙请求模型测试。Bridge 全量 629/629 PASS；Web 构建 PASS；Web/Compose/媒体目录/图片 ticket/播放相关回归 15/15 PASS。诊断测试在隔离环境不依赖真实 Docker DNS，验证 settings 边界得到 `http://metatube:8080/`。真实 fnOS Provider/DNS/代理结果仍待用户安装验收。

## 2026-09-12 — 修复：FNOS-SCRAPER-UPSTREAM-ENFORCEMENT

- **授权/范围：** 用户提供 MetaTube 外部 Provider timeout 与 Squid `HIER_DIRECT` 真机证据，授权仅修日本上游出口；媒体选择器、fnOS 授权、`/media`、`media_auth_controller`、MainWriter/BackgroundBuffer、数据库和用户数据全部冻结。
- **历史搜索结果：** 当前源码、Git 全历史/分支及本机项目归档没有可验证的日本 parent 地址、端口、认证或 SOCKS/VLESS/Trojan/Clash 适配配置；未猜测或硬编码出口。
- **根因：** Squid 只有允许直连的基础 forward-proxy 配置，没有 `cache_peer`/`never_direct`；MetaTube 未设置 HTTP/HTTPS/ALL proxy，故 Server 代理请求仍从 NAS 直出，MetaTube 外部 Provider也直出。
- **处理：** 新增 `${TRIM_PKGVAR}/scraper/squid/upstream.conf` 私有入口与无凭据示例；scraper-proxy 入口只接受带 `parent default` 的 `cache_peer`，原子生成临时运行配置并强制 `never_direct allow all`，缺失/无效配置明确非零退出。三份正式 Compose 同步挂载入口；MetaTube 注入大小写 proxy/no_proxy 变量，内部 LMM 服务保持直连。发布预检增加入口、示例、挂载和代理变量门禁。
- **验证：** 刮削 Compose/媒体目录保护 5/5 PASS，媒体授权 Controller 42/42 PASS，三份 Compose config 与 Shell/PowerShell 语法 PASS；真实隔离 origin → parent Squid → child scraper-proxy 请求成功，child 日志为 `FIRSTUP_PARENT` 且无 `HIER_DIRECT`；缺少或无效 upstream.conf 均明确 fail-closed。真实日本节点参数尚缺，MetaTube 搜索、JavBus/IPX-991 与出口地区待 fnOS 配置后验收。
- **防复发：** Squid 监听正常不等于日本出口正常；发布/真机验收必须同时证明 parent route、无 `HIER_DIRECT`、MetaTube 同出口和内部 NO_PROXY。任何真实代理凭据禁止进入源码、Git、FPK、测试或日志。

## 2026-09-12 — FNOS-SCRAPER-XRAY-EGRESS-ADAPTER

- **授权/范围：** 用户明确要求停止 sing-box VLESS+REALITY 适配，改用 Xray-core；仅修改刮削 egress、Squid parent、三份 Compose、专项测试和维护门禁。媒体授权、`/media`、目录选择、数据库、MainWriter/BackgroundBuffer、Remote Edge 与影片墙冻结。
- **处理：** 新增私网 `xray-egress`，固定 Xray-core 26.9.9 镜像摘要，HTTP inbound 18080；从用户私有 YAML 只解析 `Japan-Tokyo` 的 VLESS/TCP/REALITY 字段，生成容器 `/tmp` 配置并在启动前执行 Xray config test。Squid parent 改为 `xray-egress:18080`，继续 `never_direct`/fail-closed；敏感配置只挂载 `${TRIM_PKGVAR}/scraper/egress/`。
- **验证：** Compose 静态专项 PASS；三份 Compose config PASS；Xray config test/监听 PASS；但当前隔离 Docker 到该节点的 Reality 握手仍返回 `REALITY: received real certificate`，外部日本出口、Squid parent 完整链路和 MetaTube 搜索尚未 PASS，因此本轮不得打包、上传或安装。
- **未完成项：** 需要在不改变用户节点的前提下继续确认 Xray-core 26.9.9 与该节点的 ClientHello/REALITY 兼容性，完成真实出口、无 `HIER_DIRECT`、fail-closed 和 MetaTube Provider 验收后再具备发布条件。

## 2026-09-16 — FNOS-SCRAPER-XRAY-EGRESS-FORMAL-INTEGRATION

- **授权/范围：** 用户在 fnOS 隔离环境确认 Xray、Squid parent、MetaTube 真实元数据与图片链路后，授权只完成正式源码/部署配置集成；禁止打包、上传、安装或重建 NAS 正式容器。媒体授权、`/media`、数据库、前端、播放器、影片墙和用户数据冻结。
- **根因/缺口：** 既有半成品已包含正确代理链，但以服务器地址选择节点，并把 `scraper-proxy-net` 声明为无创建入口的 external network；后者在新环境缺失时会让整个 Compose 在容器启动前失败，违背刮削链路故障不得拖死主 Server 的边界。
- **处理：** 三份 Compose 改为按 `Japan-Tokyo` 节点名选择 `${TRIM_PKGVAR}/scraper/egress/node.yaml` 中的全部 VLESS/REALITY 字段；网络改为项目管理 bridge。Xray 只记录 server/port/SNI/fingerprint 与敏感字段是否存在，Squid 启动日志标记固定 parent 和 access log；真实敏感值不进入日志。Server 无 Xray/Squid `depends_on`，代理失败仅使刮削不可用。
- **验证：** fnOS 隔离真机已证明 MetaTube → Squid `FIRSTUP_PARENT` → Xray Reality → 外部 Provider 及图片成功，且无 `HIER_DIRECT`；临时资源已清理。本地专项、三份 Compose config、媒体目录保护 4/4、Controller 42/42、Shell/PowerShell 语法和 diff 门禁执行；正式 NAS 集成仍需后续明确授权，本轮未打包、上传或安装。
- **防复发：** 发布门禁必须校验节点名、私有只读配置挂载、固定 parent、无 DIRECT、无宿主端口、Server 无代理启动依赖及 `/data`/`/media` 原契约；隔离验证不能自动授权修改或启动正式 NAS Project。
# 2026-09-20 - 实施：FNOS-MEDIA-MULTI-ROOTS-STABLE-MOUNT

- **授权/范围：** 用户明确将 fnOS 视为空数据库测试环境，授权仅修复 fnOS 多存储空间媒体授权、独立容器挂载、生命周期持久化和多根选择器；禁止修改 Windows 正式数据库，未触碰 Windows 数据迁移、刮削、代理、影片墙或用户数据。
- **根因：** 既有 `media_auth_controller.py`、Compose 渲染器和 Server 路径选择服务只支持一个授权根，并将其固定挂载到 `/media:ro`；多个官方授权路径会被拒绝或无法生成挂载。
- **处理：** 官方授权结果改为持久化多路径列表；每个规范化宿主路径按 SHA-256 前 12 位生成稳定容器根 `/media-roots/<stable-id>`，独立只读 bind mount；授权增删不按数组序号重排。Server、路径解析、媒体目录浏览和 Web 选择器同步使用 `/media-roots`；保留 Server healthcheck、Gateway/Edge `service_healthy` 依赖及非媒体持久挂载保护。
- **验证：** Bridge 全量测试 630/630 PASS；fnOS path selection 5/5 PASS；Web 媒体目录测试 4/4 PASS；Python 控制器专项 42/42 PASS；三份 Compose `config --quiet` PASS；Web fnOS 构建 PASS。真实 NAS 双存储空间、重启、Compose 重建、FPK 更新和 NAS 重启尚未执行，不能以本地结果替代真机验收。
- **防复发：** 禁止把多个授权路径拼成一条 Compose volume，禁止在只读媒体 bind 内嵌套第二挂载，禁止按当前数组位置生成容器路径；正式验收必须核对稳定 ID、两个独立挂载、healthcheck、重启/重建/升级持久性和空数据库不重建。

## 2026-09-21 - 实施：PERFORMANCE-DIAGNOSTICS-CENTER

- **授权/范围：** 用户明确要求新增默认关闭、低侵入、可导出的性能诊断基础设施，只允许埋点与规则型摘要；禁止修改扫描结果、影片墙加载/分页/虚拟化策略、图片缓存策略、数据库结构、刮削、播放、fnOS 多根挂载及用户数据。
- **处理：** 设置页“日志与诊断”新增本机持久的性能诊断开关和 Session 管理；前端 Operation ID 经请求头贯穿 API/后端，并聚合 Long Task、影片墙渲染/滚动/可见图片和图片传输指标。Server 统一记录 API、数据库、文件/图片和扫描阶段耗时，每 5 秒采样进程资源及只读后台任务快照；JSONL 日志采用单文件 10 MB、总量 100 MB、最多 3 个 Session，生成 JSON/TXT 摘要及可隐藏媒体路径的 ZIP。
- **诊断规则：** 摘要包含 P50/P95/Max、每个 Operation 的高耗时阶段、扫描分解、影片墙指标、图片缓存/传输、重复读取、资源峰值和后台任务时间线；针对 N+1、原图过大、缺少虚拟化、缓存命中低和高频提交给出证据规则。500/2,500/5,000/10,000/20,000 规模仅按已观测分页/DOM 策略标记为 ProjectionNotMeasured，不伪装成真实基准。
- **隐私与数据保护：** 诊断输出过滤 Authorization/Cookie/Token/Password/API Key/私钥字段；导出不扫描或打包数据库、媒体、原图和 NFO。测试只使用系统临时目录的隔离空数据库，未访问或修改 Windows 正式数据库、NAS、正式媒体和用户数据。
- **验证：** 性能诊断前端专项 4/4 PASS，后端专项 12/12 PASS，Web 正式构建 PASS；隔离 Bridge API 已走通 start/status/event/summary/export/stop/cleanup，解包确认仅含日志、摘要和 runtime/version 文件，无 `.db` 与敏感匹配。完整 Bridge 回归及最终 diff 边界见本次任务交付报告；未构建发布包、未部署 NAS、未提交 Git。
- **后续边界：** 2542 部真实扫描、影片墙/滚动/详情返回/搜索/筛选/后台竞争场景及诊断开销对比必须由用户后续在正式环境明确开启诊断后执行；本次不依据尚未采集的数据实施任何性能优化。
# 2026-09-21 - 修复 fnOS 第三个及后续授权媒体根丢失

- **授权/范围：** 用户明确授权修复任意数量 fnOS 授权媒体根未被 LMM 识别的问题，并补充隔离自动化回归；保留稳定 `/media-roots/<stable-id>`、healthcheck、`service_healthy`、性能诊断中心和播放地址修复，不连接 NAS、不安装、不发布外部服务。
- **问题标识/证据：** `FNOS-MEDIA-MULTI-ROOTS-ADDITIONAL-ROOT-DROPPED`；官方 API 可返回多条授权路径，但 `query()` 对每条路径执行包用户视角的 `realpath/isdir/access` 检查，任一 fnOS 存储根不可由包用户直接读取时整批查询失败并回退旧缓存，导致新增第三个根不可见。
- **处理：** 官方 API 已通过路径格式校验并返回授权列表后，直接原子更新多根缓存；不再用包用户本地可见性否定 fnOS 官方授权。Docker Compose 的独立只读 bind mount、稳定 ID 和实际挂载匹配校验保持不变。
- **验证：** 新增包用户不可见的三根查询回归、2→3→删除→重加→顺序变化稳定 ID 回归，并扩展原生隔离 Docker 集成覆盖 1/2/3/0 根及真实独立挂载。完整测试结果在本次提交后记录。
- **未完成项：** 真实 NAS/fnOS 安装验收仍由用户后续手动执行，本次不连接、不请求凭据、不安装。

# 2026-09-21 - 修复 fnOS 原生回归脚本的 Linux 行尾

- **授权/范围：** 用户明确授权仅修复原生 Docker 回归的 CRLF 阻塞并增加 Linux shell 行尾门禁；未修改生产多媒体根逻辑、Compose、Backend、Web、数据库或用户数据。
- **根因：** Git blob 为 LF，但 Windows `core.autocrlf=true` 在 worktree checkout 时将 Linux shell 和无扩展名 fnOS lifecycle 脚本转换为 CRLF；PowerShell 生成的容器 `sh -c` 命令也未显式固定 LF，Alpine 因 `set -eu\r` 报 `sh: set: illegal option -`。
- **处理：** `.gitattributes` 明确约束 Linux shell、fnOS `main`、callback 和 init 脚本为 LF；原生回归脚本用显式 LF 拼接容器命令；新增 `tools/test_fnos_shell_line_endings.py` 对实际字节执行防护检查。
- **验证：** 待新 worktree checkout 后重新执行 Git blob、worktree、staging、Docker context 和容器内部行尾检查，并运行完整原生多根回归；本记录不代表 Docker 回归已通过。
- **防复发：** 发布/原生回归在容器执行前先运行 LF-only 字节门禁，发现 CR 字节立即失败。

# 2026-09-22 - 修复 fnOS 原生回归的授权顺序误判

- **授权/范围：** 用户明确要求继续定位并修复原生 Docker 回归阻塞；仅修改测试断言与本记录，不修改生产 Controller、Compose、挂载或 healthcheck。
- **问题标识/证据：** `FNOS-NATIVE-ORDER-ASSERTION` 。Server 已 healthy，1/2/3 roots 已通过；当官方 API 仅改变授权列表顺序时，Controller 会按既有规则规范化排序，但原生测试仍将未排序列表传给 `matches()`，因而误报 `ACTUAL_MOUNT_3`。
- **根因/处理：** 测试 fixture 的期望顺序未与 Controller 的规范化契约保持一致；断言前对期望路径做相同的排序，stable-id 和实际挂载集合校验保持不变。
- **验证/防复发：** 重跑完整原生授权回归，覆盖顺序变化、删除/重加、5 roots、临时 API 失败和明确空授权；顺序变化的比较必须使用与生产解析相同的规范化形式。

# 2026-09-22 - 发布准备：1.3.9 正式安装产物

- **授权/范围：** 用户要求保留当前最新完整功能并生成正式 FPK 与离线镜像 tar；仅同步发布版本和构建资源，不修改业务、数据库结构、媒体数据或 NAS。
- **版本选择：** 正式源码版本为 `1.3.6`，但 `1.3.7` 与 `1.3.8` 已用于失败的测试候选包；为避免 fnOS 同版本覆盖或缓存混淆，使用下一个未占用且符合三段单数字规则的 `1.3.9`。
- **发布门禁：** 最终提交后从同一完整 Git revision 的 clean worktree 构建 Server、Remote Edge、Web、fnOS Web、FPK 与合并镜像 tar，并核验版本、OCI revision、镜像 tag、FPK payload、LF、healthcheck、`service_healthy` 和多媒体根功能。Codex 不上传、不安装或操作 NAS。

# 2026-09-22 - 修复播放专项在 Windows clean checkout 的 CRLF 误判

- **授权/范围：** 用户要求本地测试失败时定位并修复后继续；仅修改播放专项测试的源码提取正则与本记录，不修改播放地址实现。
- **问题标识/证据：** `PLAYBACK-TEST-CRLF-PARSER`。同一播放实现于主工作树 8/8 PASS，但 clean worktree checkout 后因 TypeScript 文件为 CRLF，测试只匹配 `\n}\n` 而误报 resolver 不存在。
- **根因/处理/防复发：** 测试解析器错误假设源码行尾固定为 LF；改为同时接受 LF 与 CRLF，并在 clean release worktree 重新执行 8/8。Linux shell 的 LF-only 门禁保持不变。

# 2026-09-22 - 修复：PERFORMANCE-IMAGE-DASHBOARD-WAIT

- **授权/范围：** 用户依据真实 NAS 性能现场摘要明确要求停止只读审计，实施图片读取、SQLite 等待、dashboard 健康分析和 dashboard 失败重试的最小修复；不连接 NAS，不修改正式数据库、媒体、图片、收藏、评分、设置、NFO、schema、Compose 媒体挂载或 scraper-proxy 业务规则。
- **问题标识/证据：** `PERFORMANCE-IMAGE-DASHBOARD-WAIT`。用户现场摘要记录 2383 部影片、373 次 dashboard（351 次 500）、图片 `FILE_CHECK -> FILE_OPEN` 约 28 秒、数据库查询偶发约 10 秒及多个 API 集体恢复。当前会话可读取的本地 ZIP 是 0 影片隔离 E2E，不能替代 NAS 原始日志。
- **源码根因：** 图片热路径使用写连接/访问统计，并且 `CoverResolver` 在只读 reader 未释放时做文件校验；缺失缩略图没有按 cache path 合并。dashboard 请求等待单例 `MetadataHealthAnalysisService.analysisLock`；HomePage 的失败重试、focus、visibility、数据变更和轮询存在叠加风险。当前 `/api/dashboard` 没有直接 scraper-proxy 调用，故 proxy 故障与 351 个 500 的直接因果未证明。
- **处理：** 图片候选数据库读取与文件校验分离；缓存命中不做同步 `LastAccessedAt` 写入；图片读连接使用 Private/受限 `SqlitePriority` 配置；缩略图增加 cache-key single-flight 和异常清理；dashboard 改为 stale-while-revalidate，无初始快照返回 202 pending；HomePage 增加 in-flight 合并、AbortController、退避和冷却；`SqliteBusyRetry` 和图片/dashboard 阶段补充轻量诊断事件。
- **修改文件：** `CoverResolver.cs`、`ImageAssetWorkflow.cs`、`MetadataHealthReader.cs`、`Program.cs`、`SqliteBusyRetry.cs`、对应 Bridge 测试、`HomePage.tsx`、`bridge.ts`、`media.ts`、`tests/dashboard-refresh.test.ts` 及性能根因审计报告。
- **验证：** 图片/SQLite/健康分析专项通过；Release Bridge `649/649 PASS`，健康分析专项 `30/30 PASS`，前端根因静态回归 `2/2 PASS`，Web 与 fnOS Web build 通过；本地隔离 Server healthcheck `200`，scraper-proxy 配置解析和 Running/READY 校验通过，`git diff --check` 通过。clean release 构建和正式产物待本次提交后执行。
- **防复发：** 图片读取不得持有数据库连接跨文件 IO；缓存命中不得为非关键访问统计同步写库；缩略图协调只能按 cache path 细粒度 single-flight；dashboard 必须使用快照/后台刷新；后续真机诊断开启后检查 `IMAGE_*`、`DASHBOARD_QUERY_TOTAL`、`METADATA_HEALTH_*` 和 `SQLITE_WAIT` 阶段。
- **未完成项：** 真实 NAS 原始 JSONL 未在本环境取得；dashboard 500 与 scraper-proxy、固定 10 秒等待、ThreadPool starvation、sync-over-async 仍待真机原始阶段日志确认。未连接 NAS、未上传、未部署、未生成 FPK/tar、未创建 Git commit。

# 2026-09-23 - 修复：PERFORMANCE-IMAGE-WALL-FILTER-SNAPSHOT

- **授权/范围：** 用户提供 1.4.3 真机性能依据并明确授权本轮仅处理五项：缩略图 cache-record 阻塞、演员图片非关键写阻塞、MovieWall 初次 pageSize 二次加载、Actor/Genre 慢筛选、Dashboard Snapshot 冷启动持久化。未连接 NAS，未读取或修改真实数据库、用户设置、媒体、图片、收藏、评分或 NFO。
- **版本依据：** 用户确认当前正式版为 `1.4.3`，本机对应 Server/Remote Edge 标签存在；源码 `VERSION` 原为 `1.4.0`，与已正式版本不一致。为避免生成低于现行正式版的包，按规则将发行版本统一递增到 `1.4.4`。
- **问题标识/现场依据：** `PERFORMANCE-IMAGE-WALL-FILTER-SNAPSHOT`。用户提供的 NAS 诊断记录缩略图数据库写入 P95 约 5.02 秒、最大约 15.77 秒；演员图片请求 P95 约 8.28 秒；MovieWall 首次 pageSize 48 随后改为 33/22；Actor COUNT 约 1.83 秒、Genre PAGE 约 7.70 秒；无历史 Dashboard Snapshot 时冷启动需等待后台约 12～16 秒。以上为用户提供的现场数据，本地测试不冒充 NAS 测量。
- **根因与处理：** 缩略图 cache metadata 和图片验证状态写入通过单例 `MainWriter` 及有界去重后台队列执行，图片请求不等待写入；缩略图使用确定性文件路径，已存在且通过验证时无数据库记录也可复用。演员图片验证状态更新复用该后台路径，读连接在文件校验前关闭。MovieWall 等待网格测量后发首个查询，后续容量更新防抖并取消过期请求。真实反向索引方案的隔离计划显示 Actor/Genre 条件原为 Movies 全索引扫描加相关子查询；Genre 关系表缺少 GenreId 反向索引，新增唯一最小迁移 `0023_MovieGenreFilterIndex.sql` 并以 `IN` 子查询配合关系表索引。Dashboard 快照原子写入应用数据根 `cache/dashboard-snapshot.json`，按 schema、兼容的 app 主/次版本、数据库路径哈希及数据库时间戳校验；损坏或不匹配时忽略；有效磁盘快照先返回并触发后台刷新，写盘失败不影响接口。
- **修改文件：** Bridge 图片/快照服务及注册、影片筛选查询、MovieWall 测量/请求、隔离测试、迁移 `0023_MovieGenreFilterIndex.sql`、MovieWall 测试。
- **当前验证：** 图片专项 `33/33`；Bridge 全量曾通过 `657/657`（10 秒写锁覆盖和诊断输出补充后需最终重跑）；筛选专项 `62/62`；3,000 影片 Actor/Genre 隔离测试及前后 EXPLAIN/总耗时输出通过；Web 测试 `29/29`、MovieWall Node `2/2`、Remote Edge `7/7`、fnOS Controller `44/44`、Shell LF `17/17`、TypeScript、Web/fnOS Web build 和主 Compose 配置通过。正式 release 构建、完整 docker health/service_healthy 验证、最终全量回归与交付审计待完成。
- **防复发：** 缓存文件可用性不得依赖 metadata 行写入成功；图片请求不得为访问统计持有写锁；首次 MovieWall 请求必须使用已测量容量；Actor/Genre 计划检查应验证反向索引；持久快照必须校验版本与数据库身份并保持原子替换。数据库 schema 由 22 升至 23，仅新增 `IX_MovieGenres_GenreId`。

## 2026-09-23 - 1.4.4 性能修复本地正式资源完成

- **授权/范围：** 延续 `PERFORMANCE-IMAGE-WALL-FILTER-SNAPSHOT` 已授权范围完成正式本地产物；未连接 NAS，未修改正式数据库、媒体、图片、收藏、评分、设置或 NFO。
- **产物：** 基于完整源码 revision `ebbf4b934cfecd21766fd94a70094fe1934aa011` 的 1.4.4 Server/Remote Edge 镜像、合并 tar 与 FPK；tar SHA-256 `06A308FABF2F9098A9D5E9F63346C794D3A9D740EDCC49B33B7ABB79C5E6CD77`，FPK SHA-256 `0F646E4617B797DD7CC1BE11038E4B08F7DE1F2AB07F7BFFD1ADDEBF013B1C8E`。
- **验证：** Bridge `657/657`、Web `29/29`、Controller `44/44`、Shell LF `17/17`、Web/fnOS Web build、Compose、FPK/tar 内容与权限、真实 Docker 多根授权/重连全部 PASS；fnOS 平台事件仍未测试。
- **交付边界：** 仅完成本地构建和校验；未上传、未安装、未重建 NAS。用户需手动导入 tar、上传 FPK 后再做真机验收。

## 2026-09-24 - 1.4.4 真机回归修复，发布待 SQLite 根因确认

- **授权/范围：** 用户要求仅处理 Dashboard、Smart Organization 202、ReadOnly DB open、Actor 404 四项回归，保留 1.4.4 缩略图异步成果；禁止连接 NAS。本轮仅改隔离源码与测试，未改正式数据、schema、迁移、播放、Compose 或刮削业务。
- **`REGRESSION-DASHBOARD-1.4.4`：** 1.4.4 路由在健康快照之后每次调用 `ProductReader.ReadDashboardAsync`，替换掉 1.4.3 的完整 Dashboard 内存快照服务，导致请求重走约 10 秒计算且异常没有 `DASHBOARD_ERROR` 阶段记录。恢复完整响应 stale-while-revalidate；内存命中立即返回、无快照返回 202、后台单次刷新；完整响应快照启动加载一次、刷新成功后异步原子写盘。测试覆盖 20 并发、单次刷新、普通 GET 不写盘和重启读取。
- **`REGRESSION-SMART-202-1.4.4`：** 1.4.4 移除了 1.4.3 路由中覆盖同步建任务阶段的 `Task.Run`，使 250ms `WaitAsync` 直到同步准备结束后才开始计时。恢复对整条调用链的限时，后台 shared task 继续。真实 Kestrel HTTP 测试将 shared build 阻塞 30 秒，于 0/10/20 秒请求，均在 500ms 内返回 202，完成后返回 200。
- **`REGRESSION-READONLY-OPEN-1.4.4`：** 用户现场 `cover-resolver` 只读打开 P95 7.83 秒，多个 API 同时受影响；根因尚未确认。源码对比发现实际 1.4.3 CoverResolver 为 `Shared/NoPool`、1.4.4 为 `Shared/Pool`；ImageAssetService 的 `Private/Pool` 在两版相同。隔离 WAL 库中 50 并发读 + Dashboard 风格读 + 后台写 A/B：1.4.3 P50 1.28ms/P95 2.34ms/Max 2.45ms，1.4.4 P50 0.69ms/P95 1.44ms/Max 1.53ms；Private/NoPool 参考 P50 3.63ms/P95 45.75ms/Max 60.98ms。未复现 NAS 7–9 秒，故未回退连接策略或声称已修复。防复发须以原始阶段日志及真机锁条件确认阻塞位置，不能按连接参数推测发布。
- **`REGRESSION-ACTOR-404-1.4.4`：** 原实际页面调用链先取得 ticket，随后无条件请求演员图片；无图 actor 因此反复 404。ticket 阶段先用真实图片解析确认 `hasImage`，前端对无图 actor 做会话内负缓存并避免图片 URL 请求；演员资料应用后失效缓存。Kestrel 测试覆盖演员详情 DTO → ticket → 图片链路，3 次访问仅 1 次 ticket、0 次图片 404。
- **当前验证：** 50 并发 SQLite A/B PASS；Bridge 全量最终一次 `661/661` PASS（此前同一旧头像导入测试在全量并行下偶发失败，图片专项 `33/33` PASS，仍需观察）；Web `29/29`、TypeScript、Web build、隔离 fnOS Web build、Controller `44/44`、Shell LF `17/17`、Compose config、`git diff --check` PASS。`/health`、`service_healthy` 与正式 clean release 尚未验证。由于 SQLite 真机根因未确认，未递增版本、未生成 FPK/tar、未连接 NAS。

## 2026-09-24 - `REGRESSION-READONLY-OPEN-1.4.4` 真机原始日志复核及分段诊断

- **授权与数据保护：** 用户提供桌面原始 `performance-0001.log`、摘要及运行信息，授权继续该四项回归、增加必要 SQLite 打开埋点并在全部门禁通过后生成下一测试版；未连接 NAS、未改正式数据库/WAL/SHM、媒体或数据。用户指定的 `D:\自用软件\测试目录\本地媒体管理器\1.4.4真机诊断` 三文件在当前环境不可见，使用本轮附件对应的桌面原始日志分析。
- **真实时间线：** 第一组五个 `cover-resolver` ReadOnly `IMAGE_DB_OPEN` 分别在 UTC 04:33:33.207～33.774 开始，04:33:42.518～42.519 同时结束，耗时 8745～9311ms；第二组五个在 04:51:58.812～58.813 开始，04:52:06.636～06.758 结束，耗时 7824～7944ms。第一组在开始前有 Dashboard 10.55s 结束及快照写盘 98.8ms 完成；第二组在开始前有 Dashboard 10.97s 结束及快照写盘 158.2ms 完成。采样仅显示 33 个 Blocked 和 122 个 CompletedWithWarnings Sync 任务，未见窗口内 `SQLITE_WAIT`/`SQLITE_BUSY`/`SQLITE_LOCKED`、MainWriter 或 thumbnail cache writer 持锁阶段证据；这些缺席不证明相应组件没有活动。
- **计时范围/结论：** `CoverResolver.OpenAsync` 的旧 `IMAGE_DB_OPEN` 从 `BeginSpan` 后包住连接字符串构造、`new SqliteConnection`、`OpenAsync`、`SqlitePriority.ConfigureConnectionAsync` 中的 `PRAGMA foreign_keys=ON; PRAGMA busy_timeout=750`，直到返回连接；不含之后的第一条 `SELECT`。`OpenAsync` 内部可能包含连接池获取、SQLite 打开、WAL/SHM 协调或文件系统等待，旧日志无法再细分，不能唯一指认锁、checkpoint、writer、pool、PRAGMA 或卷层为根因。
- **最小处理：** 仅在 CoverResolver 打开路径记录连接创建、driver open start/end、configure start/end、PRAGMA start/end、第一命令 start，并带 operationId（现有上下文）、connectionMode、pooling、cacheMode、数据库路径哈希、threadId、duration；不记录数据库绝对路径，不修改连接参数、超时、WAL、schema、业务查询或其它功能。`SQLITE_PHYSICAL_OPEN_*` 标识 `SqliteConnection.OpenAsync` 调用边界；启用 pooling 时不能单凭名称断言每次都发生物理新建。新诊断用于下一次 NAS 观察直接区分停在 driver open 还是 PRAGMA 配置。
- **验证状态：** 分段埋点 Bridge 编译及专项日志测试 PASS；Bridge 全量 `662/662`、Web `29/29`、Controller `44/44`、Shell LF `17/17`、Remote Edge `7/7` PASS；其余正式门禁及本地测试版产物待复核，未宣称真机问题已修复。
- **版本：** 用户明确要求若原始日志仍不能唯一定位，则增加诊断并生成下一测试版；按单次递增规则将源码 `VERSION` 从 `1.4.4` 更新为 `1.4.5`，通过现有同步脚本更新 Web、Tauri、fnOS manifest 与三份 Compose。NAS 仍为 `1.4.4`，未连接或部署。

## 2026-09-24 - 1.4.5 回归诊断测试版本地交付

- **授权/范围：** 按用户要求保留 Dashboard、Smart Organization 202、Actor 404 修复，仅为未定位的 `REGRESSION-READONLY-OPEN-1.4.4` 增加必要分段诊断并生成下一测试版；未连接、上传、安装 NAS，未改正式数据、SQLite 策略、schema、Compose 或刮削业务。
- **源码与产物：** 隔离 clean release revision `c13b8e445dd932cdca176f9253300c45d96192e5`，本地分支 `release/1.4.5-regression-diagnostics`。Server/Remote Edge 两镜像同为 linux/amd64、1.4.5 tag 与该完整 OCI revision。合并 tar SHA-256 `2DFC4E338D88FC4BE697B088D3D8949A73C639B4F4642264AA84F58865D4E284`；FPK SHA-256 `9C6BCC495B1CBB4F7AF41A600D98BCB4FD6EC872AB4C5DCF3F6FE2969510D0BB`。产物存于 `artifacts/fnos-release-1.4.5/`，未覆盖旧版。
- **验证：** Bridge `662/662`、Web `29/29`、Remote Edge `7/7`、fnOS Controller `44/44`、Shell LF `17/17`、TypeScript、Web/fnOS Web build、Compose config PASS；隔离 `lmm-test` `/health` HTTP 200、Server healthy 后 Gateway 启动。正式 preflight 核验镜像/tar/FPK、原生权限、Compose、无内置镜像与真实 Docker 授权挂载/API/Gateway/Edge 重连 PASS；测试 Compose 已停止且 volumes 保留。`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- **未完成/防复发：** 1.4.4 真机成批 7–9 秒 ReadOnly open 已证实，但旧日志无法唯一定位驱动 open、PRAGMA、WAL/SHM 或 NAS 卷层；1.4.5 不宣称性能根因已修复。用户手动导入 tar、上传 FPK 后采集新分段日志，再按实际阻塞段作最小修复。

## 2026-09-25 - `REGRESSION-READONLY-OPEN-1.4.5` 单变量候选，发布暂停

- **授权/证据：** 用户提供 1.4.5 分段摘要：同一时间窗五个 `cover-resolver` ReadOnly/Shared/Pool 连接在 `SqliteConnection.OpenAsync` 等待 8.788～9.733 秒，另一个在 PRAGMA 等待 9.733 秒，几乎同时恢复。已定位连接/配置层，尚不能唯一证明 Shared Cache 是根因。Dashboard 后台刷新 10.010 秒但实际 COUNT/PAGE 约 1.08/3.17 毫秒，不能直接认定它持锁。Smart Organization 仅有一次 110 毫秒 HTTP 500 摘要，无异常事件可定位。
- **最小候选处理：** 隔离 revision `7876e81402837db93ea02b989ceb406bf5917605`，CoverResolver 只将 Cache Shared→Private，保持 ReadOnly/Pooling=true；Dashboard 仅加 DB open/PRAGMA/首命令阶段；诊断启动只读记录 journal_mode；Smart Organization 只记录取消或 build 异常类型/阶段并保留原 HTTP 500 行为；既有明确诊断作用域发出 write transaction begin/end。无 WAL、schema、PRAGMA、timeout、其它性能路径或生产数据修改。
- **验证：** Bridge 663/663、Web 17/17、Remote Edge 7/7、TypeScript、Web/fnOS Web build、Compose、Controller 44/44、Shell LF 17/17、原生 Docker 挂载/API/重连和 FPK/tar 预检通过。隔离 `/health` HTTP 200、service_healthy 通过；测试容器已停止，volumes 保留。fnOS 平台事件未测试，NAS 未连接。
- **交付停止原因/防复发：** 用户要求全部明确 writer transaction 有 begin/end，而候选仅覆盖既有 `SqliteLockDiagnostics.Begin` 调用点，尚未完整覆盖；不将隔离 worktree 中的 1.4.6 候选 FPK/tar 作为正式可安装产物交付。NAS 当前 journal_mode 与 Smart Organization 500 的根因未知；需原始事件确认，不能猜测。完成剩余埋点及回归后须使用新的最终 clean revision 重建双镜像、tar、FPK 并重跑正式门禁。

## 2026-10-06 - `STAGE5C-BROWSER-COLLECTOR-LOGIN-FLOW`

- **授权/范围：** 用户授权修复阶段 5-C 认证业务采集器的登录流程；仅修改部署目录中的采集器脚本和一键 CMD，不修改产品源码、数据库、认证逻辑、Docker、NAS 配置或同步任务。
- **处理：** 浏览器默认先打开 fnOS 登录页 `http://192.168.3.17:5666/`，固定等待 10 秒后通过同一页面会话检测认证，再自动进入 LMM `http://192.168.3.17:5666/app/localmediamanager/`；所有业务请求统一使用 `/app/localmediamanager` 网关前缀；`invalid token` 不再误判为成功；增加登录与 60 秒 Dashboard 观察进度，并打印最终 ZIP 路径。
- **数据保护：** 不读取、打印或保存密码、Cookie、Token、Authorization、API Key、响应正文或影片名称；不创建同步任务。
- **验证：** Node 语法检查通过；已核对 fnOS 登录页、LMM 页面和网关 API 前缀的当前部署响应。真实登录后的 5-C 业务采集尚未执行。

## 2026-10-06 - `STAGE5C-BROWSER-COLLECTOR-METRICS-CLEANUP`

- **授权/范围：** 在用户已授权的 5-C 采集器修复范围内继续处理首次认证采集暴露的采集缺口；仅修改部署目录采集器与 CMD，并记录维护变更，不修改产品源码、数据库、认证逻辑、Docker、NAS 配置或同步任务。
- **处理：** 搜索响应递归提取最多 33 个数字 ID（不保存响应正文或名称）；导航窗口前清空 Resource Timing，并只统计 LMM 网关前缀资源，避免把旧的未加前缀 404 混入；CMD 改为 ASCII 提示，避免 Windows 控制台编码乱码。
- **验证：** Node 语法检查通过；首次产物已确认认证 API/Settings 为 200，但 CoverCrop 未取得 ID、导航含旧 404，因此需要用本次修正版重新采集。\r\n

## 2026-10-06 - `STAGE5C-NAS-KERNEL-SUPPLEMENT`

- **授权/范围：** 用户要求继续阶段 5-C；在不重跑浏览器业务的前提下补采 NAS 内核指标。新增部署目录只读 SSH 补充脚本与 CMD，不修改产品源码、数据库、认证逻辑、Docker、NAS 配置或同步任务。
- **采集：** `/proc/vmstat` 的 pgfault/pgmajfault/pswpin/pswpout、memory pressure、LMM Server PID I/O、dm-0/sdd 磁盘计数；窗口 120 秒；不读取 Docker 环境变量中的 Token，不保存密码或响应正文。
- **验证：** Bash 语法与 PowerShell 解析通过；真实 NAS 补充采集尚未执行。

## 2026-10-06 - `STAGE5C-NAS-KERNEL-POWERSHELL-ENCODING`

- **证据：** Windows PowerShell 解析 `LMM-Stage5C-NAS-kernel.ps1` 时因无 BOM UTF-8 中文字符串出现字符串终止符错误；NAS 内核补充采集未开始。
- **处理：** 将补充 PowerShell 脚本提示与输出改为 ASCII，保持只读 SSH、密码仅内存、无 Token 读取、无同步创建；不改产品源码、数据库或 NAS 配置。
- **验证：** PowerShell parser 与 Bash syntax check 均通过；待用户重新运行真实 NAS 补充采集。

## 2026-10-06 - `STAGE5C-FINAL-CONSOLIDATED-EVIDENCE`

- **证据：** 浏览器认证业务包与 NAS 内核补充包均已成功生成并核对。浏览器 API/Settings/CoverCrop/MovieWall 证据有效；内核窗口取得 vmstat、memory pressure、dm-0/sdd 计数。
- **结论：** pgmajfault、pswpin、pswpout 与 pressure 数据已补齐；Server PID I/O 因容器 PID 对应 `/proc/<pid>/io` 不可读仍为 NOT OBSERVABLE，不能对 /vol1 高 busy 做进程级精确归因。
- **产物：** 生成合并脱敏归档 `LMM-Stage5C-NAS-20261006-final.zip`；未修改产品源码、数据库、认证逻辑、Docker、NAS 配置或同步任务。

## 2026-10-06 - `PERFORMANCE-HARNESS-PHASE0A`

- **授权/范围：** 用户明确要求开始《Local Media Manager 性能整改》Phase 0-A；仅新增独立 Performance Harness、合成 fixture、Fake Provider、统一结果文件、Smoke 入口和测试，不修改 Bridge/Web/数据库 schema/同步并发/图片缓存/Provider 正式行为/NAS/Docker/发布产物。
- **隔离与处理：** Harness 固定使用 `D:\自用软件\测试目录\本地媒体管理器\PerformanceHarness\` 和 `D:\自用软件\临时目录\本地媒体管理器\PerformanceHarness\`；启动前 fail-closed 校验 database/media/image/cache 路径，拒绝正式部署目录、正式数据目录、NAS/UNC 和 `/data`、`/media`、`/vol` 路径。fixture 只生成 synthetic IDs/titles/files、独立 SQLite fixture DB 和本地固定图片。
- **新增能力：** 支持 Movies `10/33/100/200`、Tasks `100/500/1000/5000`、Media Sync `10/100`；JPEG/PNG 小中大、坏图和缺图；Fake Provider success、固定延迟、timeout、failure、429、fallback；runId/operationId；`run-manifest.json`、`summary.md`、`timeline.jsonl`、`resource.csv`、`errors.jsonl`。
- **验证：** Harness xUnit `5/5` PASS；既有 Bridge PerformanceDiagnostics/SqliteLockDiagnostics 相关测试 `17/17` PASS；`HARNESS_SMOKE` PASS，10/10 synthetic movies 完成，movie rows `10→10`，task rows `100→100`，errors `0`，正式数据访问 `0`。最终结果保留于隔离目录的 `Results`，Work/Temp 已清理。
- **未完成/防复发：** Phase 0-A 不启动正式 Server、不评价正式性能、不执行完整并发矩阵；下一步仅可在用户另行授权后进入 Phase 0-B，先保持现有路径保护、脱敏和 synthetic-only 边界。

## 2026-10-06 - `PERFORMANCE-HARNESS-PHASE0B`

- **授权/范围：** 用户明确要求继续《Local Media Manager 性能整改》Phase 0-B；仅在独立 Performance Harness 中接入正式 MetadataSyncExecutor 生产同步链，并做 10 部、并发 1、固定 Provider 50 ms 的三轮基准；不开始性能优化，不运行其他并发，不部署或触碰正式数据。
- **实现：** Harness 通过正式 Migration 创建隔离数据库，实例化真实 MetadataSyncExecutor、ImageDownloadService、NfoService、MetadataWriteService、MetadataBackgroundBufferService、MainWriter、TaskLogService；Fake Provider 仅通过 IMetadataProvider 注入，图片使用本地 HTTP handler。新增测试专用 InternalsVisibleTo 与 Buffer/MainWriter 旁路事件，不改变生产默认行为。
- **验证：** 三轮 `PIPELINE_BASELINE_C1` 均 10/10 Completed、correctness gate PASS、BackgroundBuffer INSERT/DELETE 各 10、MainWriter ENTER 10、NFO 10、图片记录 50、TaskLog 160、errors 0；BUFFER_RECOVERY_SMOKE PASS。Harness 测试 7/7，MetadataSync/Image/NFO 相关 Bridge 测试 91/91，PerformanceDiagnostics/SqliteLockDiagnostics 18/18。正式数据访问与公网 Provider 请求为 0。
- **边界/未完成：** LogicalOpen/Configure/PRAGMA 与 process read/write bytes 在当前运行时没有安全旁路观察点，结果明确标记 `NOT_OBSERVABLE`；没有修改同步并发、事务、缓存、Provider 生命周期、前端或 NAS。Phase 0-C 未开始。

- **最终重跑：** 修正正式 migration 总数证据为 24（`SchemaVersion=23` 由最新索引迁移不改版本字段所致），补齐 resource.csv 的 CPU/Memory avg/peak 汇总；最终三轮 Run1/Run2/Run3 均 PASS，结果目录保留在测试根 `Results` 下。
- **隔离修正：** Phase 0-B fixture 只生成图片文件，未再创建或使用 Phase 0-A 简化 `fixture.db`；三轮结果目录均包含 `migration-evidence.json`，对应正式 `data/LocalMediaManager.db`。

## 2026-10-07 - `PERFORMANCE-HARNESS-PHASE0B1-C1-INTEGRITY`

- **授权/范围：** 用户明确要求执行 Phase 0-B.1；仅修正 Performance Harness 的 C1 计时口径和并发完整性观测，不进入 Phase 0-C，不运行 2/4/8/16/32/64，不修改生产并发、Provider、Image、TaskLog、BackgroundBuffer、MainWriter 或正式数据。
- **问题证据与根因：** 初版轮询在遗漏中间状态时把直接观测到的终态错误计为 `ACTIVE_MOVIE_START`，并且按轮询发现顺序更新 activeMovies；Run3 出现 `activeMoviesMax=5`、`activeMoviesCurrentAtEnd=4`，但 10/10 已完成。这是 Harness 观测顺序错误，不是生产并发逻辑证据。
- **处理：** Harness 改读隔离 Tasks 行由生产链路写入的 `StartedAt`/`CompletedAt`，分别输出 `ACTIVE_MOVIE_START`/`ACTIVE_MOVIE_END`；先收集全部边界，再按真实生产时间排序计算 `activeMoviesCurrent`、`activeMoviesMax`、单片 `MovieStart→MovieComplete`、串行关系和两种吞吐窗口。报告明确区分 RunStart、FirstMovieClaim、FirstMovieStart、LastMovieComplete、RunEnd 以及 MovieTotal 定义，并生成每部影片时间表与可复算公式。
- **验证：** PerformanceHarness build 0 warning/0 error；Harness tests `7/7 PASS`；最新 C1 Run1/Run2/Run3 均 `PASS`，每轮 10/10、`activeMoviesMax=1`、`activeMoviesCurrentAtEnd=0`、`serialOrderPass=true`、`Errors=0`、`correctnessGate=true`。三轮结果均保留 `metrics.json`、`timeline.jsonl`、`run-manifest.json`、`summary.md`、`resource.csv`、`errors.jsonl`、`sqlite-diagnostics.jsonl`、`migration-evidence.json`；`phase0b-baseline-comparison.md` 与《LMM Performance Harness Phase0-B.1 基线完整性报告.md》已更新。
- **防复发/未完成：** C1 active 边界必须使用生产时间戳全局排序，不能用轮询顺序推断重叠；`NOT_OBSERVABLE` 项保持原样。Phase 0-C 未开始，未部署 NAS，未触碰正式数据库或媒体。

## 2026-10-07 - `PERFORMANCE-HARNESS-PHASE0C-SCALING-MATRIX`

- **授权/范围：** 用户明确要求执行 Phase 0-C 生产 Pipeline Scaling Matrix `1/2/4/8/16/32/64`；仅增加 Harness-only 并发注入、256 synthetic fixture、独立进程 warm-up/测量编排、资源/GC 采样和 scaling 报告；禁止优化、禁止改变正式默认并发、禁止部署 NAS、禁止进入 Phase A。
- **实现：** 正式 `MetadataSyncExecutor` 保留 `MaxConcurrentSyncTasks=1` 默认值；新增仅供 `LocalMediaManager.PerformanceHarness` 访问的内部测试钩子，只有 Harness composition 在启动前调用 `SetTestConcurrencyForHarness`。生产 Server 未增加配置入口，普通配置不能意外启用矩阵并发。fixture 支持每轮 256 部影片；每个 measured run 新进程、先 8 部 warm-up，再创建全新 measured Database/BackgroundBuffer/Media/Image/Cache/Results。
- **指标边界：** `imageHttpTransferMs` 只表示 Fixture HTTP transfer；IMAGE_VALIDATE/IMAGE_HASH/IMAGE_DECODE/IMAGE_RESIZE/IMAGE_ENCODE 继续 `NOT_OBSERVABLE`。`observedInstrumentedTransactionsPerMovie` 明确只表示 SQLiteTxn diagnostics 观测值，不代表全部 SQLite transactions。资源采样为 Harness-only 250 ms，并记录 GC Gen0/1/2、allocated bytes、pause time 与 sampler overhead。
- **验证：** 7 档 × 3 轮共 21 个 measured runs，固定交错顺序 `1,4,16,64,8,2,32` / `32,2,8,64,16,4,1` / `1,2,4,8,16,32,64`；每轮 256/256，`activeMoviesMax` 达到请求并发，`correctnessGate=true`、Errors/Busy/Locked/Timeout/Cancelled 全为 0，BackgroundBuffer 最终为空。Harness build `0 warning/0 error`，Harness tests `7/7 PASS`。
- **结果：** Phase 0-C C1 Pipeline median `177.62 movies/min`，ScalingEfficiency 使用本次 C1 median；C2 `245.14`、C4 `246.85`、C8 `233.68`、C16 `237.41`、C32 `238.88`、C64 `236.11` movies/min。首次明显收益递减按相邻提升低于 20% 规则为 `2→4`；C2 是当前开发机的暂定甜点位，但不能直接作为 NAS 正式配置。可观察证据更支持数据库事务/单写合并排队放大为第一堵墙候选；MainWriter 独立等待仍 `NOT_OBSERVABLE`，未做超出证据的归因。
- **产物：** `scaling-matrix.csv`、`scaling-summary.md`、`LMM Performance Harness Phase0-C Scaling 报告.md`；每轮目录保留 `run-manifest.json`、`metrics.json`、`timeline.jsonl`、`resource.csv`、`errors.jsonl`，正式数据访问和公网 Provider 请求均为 0。Phase 0-C 完成后停止，Phase A 未开始。
- **验证限制：** Bridge 全量回归中仅有既有 `MigrationChecksumTests` 的 2 条断言仍固定期待 migration/schema 23，而当前工作树已有迁移 0024，实际为 migration 24/schema 24；未修改该迁移或测试。排除该既有冲突后 Bridge 回归 `659/659 PASS`，Harness `7/7 PASS`。
# 2026-10-07 - `PERFORMANCE-HARNESS-PHASEA0-MAINWRITER-OBSERVABILITY`

- **授权/范围：** 用户确认 Phase A-0 迁移语义基线：Available/Applied Migration Version=24，`DatabaseMetadata.SchemaVersion=23`；仅增加 MainWriter/BackgroundBuffer Harness 诊断并重新运行 C1/C2/C4，禁止性能优化、生产并发修改、事务边界修改、NAS 部署和版本发布。
- **Migration 基线：** 修正 `MigrationChecksumTests` 使迁移记录/AppliedVersions 按 24 校验、SchemaVersion 按 23 校验；未修改 0024、Migration runner、正式数据库。记录 `MIGRATION_VERSION_SEMANTICS_REVIEW`，留待后续专项确认两个字段是否应一致。
- **实现：** MainWriter 增加默认关闭的 Harness-only 事件 `MAINWRITER_ENQUEUE/WAIT_START/ENTER/TX_START/TX_END/EXIT`，记录 wait、transaction、total 和 waiting depth；BackgroundBuffer 增加 INSERT/DELETE 起止事件及 `MAINWRITER_WAIT/TX` 链路事件。Diagnostics 关闭时维持原执行路径，不增加生产数据库操作或改变 semaphore/事务语义。
- **验证：** Bridge 全量测试 `666/666 PASS`；PerformanceHarness build `0 warning/0 error`；第二轮 C1/C2/C4 各 3 个 diagnostics ON measured runs及各 1 个 OFF 对照均 `256/256`、Errors/Busy/Locked=0、Correctness PASS。C2/C4 ON/OFF 变化约 1% 级；C1 受单次机器抖动影响超过 3%，因此 C1 观测开销门禁记为 `FAIL/INCONCLUSIVE`，未宣称整体 instrumentation 已通过门禁。
- **结论边界：** MainWriter wait/depth 未随并发增长；transaction p95 从 C1 数毫秒级上升至 C2/C4 约 100ms 级，与 C2→C4 平台化及 SQLiteTxn p95 恶化同向。BackgroundBuffer insert/delete 约 2–3ms p95，TaskLog/movie 保持 16。既有 C64 Provider/Image p95 尖峰作为第二层 saturation 只读复核，未重跑 C64。Phase A-1/Phase B 未开始。

# 2026-10-07 - `PERFORMANCE-HARNESS-PHASEA1-MAINWRITER-TRANSACTION-BREAKDOWN`

- **授权/范围：** 用户授权执行 Phase A-1；仅在隔离 Performance Harness 增加 MainWriter transaction 阶段与 SQLite writer overlap 诊断，限定 C1/C2/C4。禁止性能优化、生产并发/事务/SQLite 参数修改、NAS 部署和版本发布。
- **处理：** 增加 `MW_CONNECTION_OPEN/CONFIGURE/BEGIN`、schema probe、metadata 分段、commit、TaskLog scope 和 overlap 统计；修正诊断归因，使 `MW_*` 与 `SCHEMA_PROBE` 内部阶段不计入旁路 writer overlap。实际旁路 writer 只按已观测 scope 统计。
- **验证：** 完整矩阵 C1/C2/C4 ON 与规定 OFF 对照共 14 个 measured runs，全部 256/256、correctness PASS、Errors/Busy/Locked=0、BackgroundBuffer empty；C1 `activeMoviesMax=1` 且 serial order PASS。Harness build `0 warning/0 error`，Harness tests `7/7 PASS`，Bridge tests excluding migration semantics checks `659/659 PASS`。
- **结论：** C2→C4 transaction p95 增长主要集中在 `MW_BEGIN`；`MW_COMMIT` 与 metadata SQL 阶段没有同幅增长。C2/C4 with-overlap p95 明显高于 without-overlap，唯一观测到的旁路 writer 为 TaskLog；Image/CoverCrop/Settings/Actor/GeneratedCover 保持 `NOT_OBSERVABLE`。C1 diagnostics overhead 按吞吐门禁为 `FAIL/INCONCLUSIVE`，C2/C4 在 3% 范围内。
- **产物：** `LMM Phase A-1 MainWriter Transaction 分解报告.md`、`phase-a1-breakdown.csv`、`phase-a1-summary.md`；每轮 measured 目录保留 `metrics.json`、`timeline.jsonl`、`run-manifest.json`、`sqlite-diagnostics.jsonl`。Phase A-2/Phase B 未开始。

## 2026-10-07 - `PERFORMANCE-HARNESS-PHASEA2-TASKLOG-SQLITE-CONTENTION`

- **授权/范围：** 用户明确要求执行 Phase A-2 TaskLog ↔ MainWriter SQLite 写锁竞争因果验证；仅增加 Harness/diagnostics-only 观测与隔离 contention probe，禁止性能优化、修改生产并发/事务边界/SQLite 参数、批量 TaskLog、NAS 部署、版本发布和进入 Phase B。
- **实现：** 保留 TaskLog `TASKLOG_*`、MainWriter `MW_BEGIN_*` overlap 事件及 C2/C4 probe；将无法计算的 Pearson 相关系数以 JSON `null` 表示，避免 Harness 因 NaN 中止报告生成。`MAINWRITER_TRANSACTION_MODE` 明确标记为 `UNKNOWN`，不猜测 provider 最终 BEGIN 类型。
- **验证：** Harness build `0 warning/0 error`；Harness tests `7/7 PASS`；Bridge（排除 migration semantics）`659/659 PASS`；MigrationChecksum `7/7 PASS`；既有偶发 ImageAssetWorkflow 回归单测 `1/1 PASS`。A-2 C2/C4 各 3 轮均 `256/256`、Errors=0、Correctness PASS、BackgroundBuffer empty。主 Pipeline overlap 与慢 BEGIN 同窗；C2/C4 诊断开销按既有门禁口径约 `-2.99%/-2.12%`，均在 3% 范围内。
- **结论：** 隔离 probe 在 TaskLog pressure 下出现长尾/Busy 失败，但 p95 未稳定复制主 Pipeline 且 probe errors 为 B=1、C=2、D=4；最终证据等级为 `STRONG_CORRELATION`，不升级为 `CAUSAL_SUPPORTED`。消融保持 `ABLATION_NOT_AVAILABLE`；TaskLog 是 Phase B 候选设计方向，不在本阶段实现。Image/CoverCrop/Settings/Actor/GeneratedCover 保持 `NOT_OBSERVABLE`。
- **产物/边界：** 更新 `LMM Phase A-2 TaskLog SQLite 写锁竞争验证报告.md`、`phase-a2-summary.md`、`phase-a2-begin-overlap.csv`；六轮目录保留 `metrics.json`、`timeline.jsonl`、`run-manifest.json`。未访问正式数据库、NAS 或公网 Provider，Phase B 未开始。

## 2026-10-07 - `PERFORMANCE-HARNESS-PHASEB0-WRITER-COORDINATION-EXPERIMENT`

- **授权/范围：** 用户授权执行 Phase B-0 TaskLog/MainWriter 写入协调方案对比实验；仅在隔离 Performance Harness 增加四个 Harness-only arm，限定 C2/C4 各 3 轮，禁止修改正式默认组合、生产并发、事务边界、SQLite journal/synchronous/busy_timeout、BackgroundBuffer 语义、正式数据库、NAS、发布版本或进入 Phase B-1。
- **实现：** 新增 Harness-only `PriorityWriterCoordinator`、bounded `QueuedTaskLogSink`、单写与最多 16 条/最多等待 10 ms 的批量原型；A 保持 direct TaskLog baseline，B 共享优先级协调器，C bounded single writer，D coalesced batch。正式 `TaskLogService` 默认构造仍直接写 SQLite，实验 arm 未接入正式 Program/DI。
- **专项回归：** 增加 ordering/count、visibility/drain、bounded queue、cancellation、coordinator waiter removal 和 production default composition 测试；Harness 专项测试 `12/12 PASS`。Bridge（排除 migration semantics）`659/659 PASS`，MigrationChecksum `7/7 PASS`，Harness build `0 warning/0 error`。
- **矩阵验证：** 24 个 measured child processes（A/B/C/D × C2/C4 × 3），每轮独立进程、8 部 warm-up、256 部 synthetic movies、Fake Provider 50 ms、独立 fixture；24/24 `256/256`、correctness PASS、TaskLog `4096/4096`、lost/pending/errors/busy/locked 全为 0、BackgroundBuffer empty，bounded C/D queue max 不超过 64。
- **结果：** D 在 C2/C4 中位数均同时提高 Pipeline throughput（C2 `321.667`、C4 `358.534` movies/min）并降低 Movie p95（C2 `518.416`、C4 `1144.894` ms），TaskLog transactions/movie 约降至 `2.52/1.426`；C 的可见性长尾明显扩大，B 的协调器使可观测 TaskLog overlap 为 0 但吞吐未超过 baseline。隔离矩阵结论为 `RECOMMENDED_CANDIDATE = D_TASKLOG_COALESCED_BATCH`，仅表示后续候选，不是生产合并授权。
- **产物/边界：** 已生成 `phase-b0-matrix.csv`、`phase-b0-summary.md`、`LMM Phase B-0 SQLite Writer 协调方案实验报告.md`；每个 measured run 保留 `metrics.json`、`timeline.jsonl`、`run-manifest.json`、`errors.jsonl`、`resource.csv`、`sqlite-diagnostics.jsonl`。正式数据访问、NAS 访问、公网 Provider 请求均为 0；Phase B-1 未开始。

## 2026-10-08 - `PERFORMANCE-HARNESS-PHASEB1-CLOSEOUT`

- **授权/范围：** 用户要求完成并交付 Phase B-1 全部结果；本次仅收口报告口径、执行最终本地回归与构建验证，不进入 Phase B-2，不部署 NAS，不发布版本，不生成 FPK。
- **报告修正：** 将 Phase B-1 报告中“生产默认 profile=M”的歧义统一为最终推荐/生产默认 `S = capacity 128 / maxBatchSize 8 / maxWait 5 ms`，与调优结论一致。
- **Benchmark 证据：** Tuning 18 轮与 Scaling 12 轮均 `Passed=True`；每轮 `Errors=0`、`Lost=0`、`Pending=0`，结果目录保留于隔离 PerformanceHarness Results。
- **验证状态：** Bridge 全量 `666/666 PASS`；Performance Harness `27/27 PASS`；Bridge 与 Harness build 均 `0 warning / 0 error`；`git diff --check` 通过；Tuning `18/18`、Scaling `12/12` measured runs 全部通过，所有轮次 `Errors=0`、`Lost=0`、`Pending=0`。
- **边界：** 未修改正式同步并发、MainWriter、BackgroundBuffer、SQLite 参数、Provider、Image workflow、Tasks API、前端、正式数据库、NAS 或发布产物。

## 2026-10-08 - PERFORMANCE-HARNESS-PHASEC-FAST-IMAGE-COVERCROP

- **授权/范围：** 用户明确授权执行 Phase C-Fast；仅处理 YuNet unavailable negative cache、CoverCrop in-flight dedup/bounded parallelism、thumbnail cache record batch writer、同 operation validation/hash memo。冻结 Phase B-1、PersonalRecommendations、MovieWall、AdvancedSearch 已确认成果；不处理 HTTP、Frontend、Provider、Tasks、Metadata concurrency、MainWriter、BackgroundBuffer、TaskLog、SQLite 参数、NAS、发布或 FPK。
- **实现：** YuNet 缺失模型按文件 fingerprint 做 unavailable negative cache，模型出现或服务重启可重新探测；CoverCrop 增加 movie 级 in-flight dedup 和 bounded parallelism；缩略图 cache record 使用单 reader bounded queue、短窗口批事务、drain 和可观测 pending/lost/errors；validation memo 仅按 path/length/last-write/declared MIME 复用。
- **Benchmark：** 33/100 IDs × C1/C2/C4/C8 × 2 轮；YuNet 100 请求仅 1 次加载尝试；CoverCrop 重复 Resolve 实际调用减少 50%；100 条 cache record 合并为 32 次事务；repeated validation/hash 各减少 50%；全部 correctness PASS、errors=0、lost=0、pending=0。
- **回归：** Bridge 669/669 PASS；Performance Harness 27/27 PASS；Bridge/Harness build 均 0 warning / 0 error；报告为《LMM Phase C-Fast Image CoverCrop 性能整改报告.md》，结果保留在隔离 PerformanceHarness Results。
- **结论边界：** CoverCrop C1 在本机最保守且没有被 C2/C4/C8 稳定超过，生产默认保持 bounded parallelism=1；未部署 NAS、未发布、未生成 FPK，Phase C-Fast 完成后停止。
# 2026-10-08 - PERFORMANCE-PHASED-FAST-HTTP-PROVIDER-FRONTEND

- **授权/范围：** 用户授权执行 Phase D-Fast；仅处理 Provider HTTP 客户端生命周期、主要只读请求取消传播、Tasks 轮询边界、Settings 可选状态加载和同页面 GET in-flight 合并。冻结 Phase B-1、Phase C-Fast、PersonalRecommendations、MovieWall、AdvancedSearch；不处理 Metadata 并发、MainWriter、BackgroundBuffer、SQLite 参数、Image/CoverCrop、TaskLog、NAS、发布或部署。
- **实现：** 自定义代理按超时、代理模式、代理地址及凭据配置池化 `HttpClient`，Provider 不再在每次 Search/Detail 后销毁连接池；Tasks bridge 增加 AbortSignal，页面轮询改为 3 秒有界增量合并并在离开页面时取消；ProductReader `/api/tasks` 将请求取消传递到 SQLite reader；Settings 将 data-safety/health/runtime-storage 作为可选结果处理，核心 settings shell 不再被任一可选请求失败阻塞；libraries/allSettings 增加短时 in-flight GET 合并。
- **验证：** Bridge build `0 warning/0 error`；Bridge tests `669/669 PASS`；Web `pnpm run build:web` 通过，TypeScript 与 Vite 构建通过（Vite 保留既有 bundle size warning）。未访问正式数据库、NAS 或公网 Provider，未部署、未发布。
- **未完成项：** Phase D-Fast 专项 benchmark、Provider handler creation/connection reuse 专项计数、Tasks 60 秒请求/流量对比、Settings 首屏计时、导航场景和完整报告尚未执行；不得据此宣称性能目标已验收。
# 2026-10-08 - PERFORMANCE-PHASED-FAST-V-VALIDATION

- **授权/范围：** 用户授权仅验证 Phase D-Fast；禁止继续修改生产逻辑、进入 Metadata Pipeline 并发化、部署 NAS 或发布。
- **验证：** Bridge 全量 `669/669 PASS`；Performance Harness 现有专项 `27/27 PASS`；Web bridge-response `2/2`、image ticket `3/3`、media directory `4/4`、playback source `8/8`；Provider/Cancellation/Tasks/Settings 定向 Bridge 测试 `4/4 PASS`；Web build/typecheck PASS。
- **结论：** `PARTIAL`。仓库没有 Phase D-Fast-V 专用 synthetic runner，无法合法取得 Provider 100+100、1255 tasks 60 秒、Cancellation 导航、Settings 人为延迟及五次导航的两轮性能计数，因此性能变化比例保持 `NOT_RUN`，不填造数据。
- **产物：** 更新 `LMM Phase D-Fast HTTP Provider Frontend 性能整改报告.md`，新增 `phase-d-fast-validation-summary.md`。未访问正式数据库、NAS 或公网 Provider，未修改生产逻辑，未发布。
# 2026-10-08 - PERFORMANCE-PHASEE-FAST-METADATA-BOUNDED-CONCURRENCY

- **授权/范围：** 用户授权执行 Phase E-Fast Metadata Pipeline 有界并发化；冻结 Phase B-1、C-Fast、D-Fast；正式默认 ActiveMovieLimit 保持 1；禁止 NAS、发布及 C64。
- **实现：** 新增独立 Provider、Image Download、Image CPU `ResourceGate`，Harness 通过内部 hook 设置 Active Movies；生产 DI 使用 gate，但默认 ActiveMovieLimit=1。MainWriter、BackgroundBuffer、TaskLog 语义未改变。
- **Benchmark：** 256 synthetic movies、Fake Provider 50 ms，C1/C2/C4/C8/C16 先两轮；C2/C4/C16 因轮间差异超过 20% 各补一轮。全部 measured runs 256/256、Errors=0、Busy=0、Locked=0、TaskLog Lost/Pending/Errors=0、BackgroundBuffer drain。
- **结论：** C1 median 245.94，C2 420.38，C4 499.74，C8 433.35，C16 438.98 movies/min；C8 为第一 saturation point，C32/C64 未测试；隔离候选 `CANDIDATE_ACTIVE_MOVIES=4`。前台 smoke 没有专用 runner，结果为 NOT_OBSERVABLE，报告结论 PARTIAL。
- **验证：** Bridge 669/669 PASS；Harness tests 27/27 PASS（并行执行一次出现既有时序波动，单独重跑全量通过）；Bridge/Harness build 0 warning/0 error；Web build/typecheck PASS。产物为 `LMM Phase E-Fast Metadata Pipeline 并发化报告.md`、`phase-e-fast-scaling.csv`、`phase-e-fast-summary.md`。未部署、未发布。
# 2026-10-08 - PERFORMANCE-PHASEF-FAST-ADAPTIVE-SCHEDULER

- **授权/范围：** 用户授权执行 Phase F-Fast Adaptive Metadata Scheduler；仅新增 1/2/4 三档调度与 Harness 验证，冻结 Phase B-1/C-Fast/D-Fast/E-Fast gate；禁止 NAS、发布、FPK 和其他优化。
- **实现：** 新增 `AdaptiveMetadataScheduler`，稳定窗口逐级升档，Foreground/MainWriter/TaskLog/BackgroundBuffer/Provider/Memory 压力快速降档，严重压力或异常 fail-safe=1；生产上限固定 4，既有 resource gate 不变；Harness 固定并发钩子关闭 adaptive。
- **验证：** Phase F synthetic runner IDLE、FOREGROUND_PRESSURE、DB_PRESSURE、RECOVERY 各 2 runs 全部 PASS；Bridge 全量 `672/672`；MetadataSync/Image/NFO/TaskLog/BackgroundBuffer 专项 `102/102`；Harness `27/27`；Bridge/Harness build `0 warning/0 error`；Web build/typecheck PASS。
- **结论：** 真实 adaptive 256 影片吞吐与完整前台 API p95 尚未测量，推荐生产模式为 `FIXED_1`，待 NAS 总验收决定是否启用 `ADAPTIVE_1_2_4`。报告为 `LMM Phase F-Fast Adaptive Scheduler 报告.md`。未部署、未发布。
# 2026-10-08 - PERFORMANCE-INTEGRATED-TEST-RELEASE-BLOCKED

- **授权/范围：** 用户授权生成 Phase B-1/C-Fast/D-Fast/E-Fast/F-Fast 集成测试版 FPK 与 Server+Remote Edge 合并 tar；禁止 NAS 上传/安装、Adaptive 启用和继续性能优化。
- **已验证：** Bridge `672/672 PASS`、Performance Harness `27/27 PASS`、Web typecheck/build PASS（仅既有 bundle size warning）、Compose config PASS。
- **阻塞：** Docker Desktop Linux 引擎不可用，无法构建/检查 linux/amd64 Server 与 Remote Edge、运行 lmm-test、生成合并 tar 或 FPK；Python 解释器不可用，fnOS controller/shell 门禁未执行。工作树含大量未提交 Phase B-F 改动，当前 HEAD `7fcf03be548b062b723f94fc95438dd9562c46ff` 不能作为已包含 dirty 改动的统一发布 revision。
- **版本：** 已存在 1.4.6 FPK，下一未占用候选为 1.4.7；因发布门禁阻塞，未修改 VERSION、未同步版本、未生成产物。
- **产物：** 已生成阻塞报告 `LMM 性能整改总集成测试版发布报告.md`；未生成、未上传 FPK/tar，未连接 NAS。

## 2026-10-08 - 1.5.7 Phase B-F 集成测试版本地发布

- 授权/范围：用户授权解除本地发布阻塞并生成 Phase B-1/C-Fast/D-Fast/E-Fast/F-Fast 集成版；冻结性能业务逻辑，禁止 NAS 上传/安装和 Adaptive 默认启用。
- 版本与 revision：选择未发现历史产物的 1.5.7；完整 Git SHA `0275e39209196d29834be7f20d962120a3ba664a`。
- 构建：Server/Remote Edge 均 linux/amd64，OCI revision 一致；FPK 不含镜像，合并 tar 仅含两张正式镜像。
- 验证：Bridge 672/672、Performance Harness 27/27、Web build/typecheck、Compose、Shell LF 17/17、Controller 44/44、fnOS native media regression 通过；隔离 lmm-test 新项目健康检查 HTTP 200，数据库迁移正常。旧 lmm-test 卷的 0024 checksum mismatch 被识别为旧测试数据问题，未删除或修改该卷。
- 产物：FPK/tar 位于 `artifacts/fnos-release-1.5.7`；未上传、未安装 NAS，FNOS_PLATFORM_EVENTS 仍待真机验收。

## 2026-10-08 - 1.5.7 Migration 0024 安装前兼容性门禁

- 结论：`BLOCKED_MIGRATION_COMPATIBILITY`。旧 lmm-test volume 的 0024 checksum 为 `4195bae9f21a0a72742388ab9f4b56b4eaf80e922a9a4286efb3902351ace89d`，1.5.7 revision `0275e39209196d29834be7f20d962120a3ba664a` 使用 `1e9a4ddf3c8d13e876c16bc07aa47055f624e5e80f47bf40d5a36d990cb0c850`。
- 根因：`9e287993` 曾向 0024 增加 SchemaVersion=24；1.5.7 携带未增加该语句的内容。隔离 `upgrade --confirm` 在写入前复现 mismatch 并停止。
- 数据保护：旧 volume 只读读取，数据库前后 SHA-256 均为 `A8A2DC42D98BADADB31F68B049C13BA7E1F74375229616F8EC812C8037D4B25E`；未修改 NAS、正式数据库、Migration、runner 或发布产物。

## 2026-10-08 - MIGRATION-0024-DUAL-HISTORY-COMPATIBILITY-1.5.8

- **授权/范围：** 用户授权修复 0024 双历史 checksum 兼容并重新生成本地 1.5.8 测试版；禁止修改 0024 历史 SQL、绕过未知 checksum、连接或修改 NAS。
- **实现：** Migration Runner 仅对 Version=24、Name=0024_PersonalRecommendationDuplicateIndexes 接受已确认的 A/B checksum 白名单；其它 checksum 继续失败并在写入前停止。新增 0025_NormalizeSchemaContractVersion，将独立 SchemaVersion contract 统一为 23，不重写历史记录。
- **验证：** A/B/全新数据库及未知 checksum 隔离 Migration 路径通过；未知 checksum 无写入；Bridge、Performance Harness、Web、Compose、Docker Smoke、FPK/tar preflight 通过。旧 lmm-test volume 只读且哈希未变化；未连接 NAS。
- **发布：** 1.5.7 产物标记 INVALID/DO_NOT_INSTALL；1.5.8 产物由同一最终源码 revision 构建，完整 SHA、镜像 ID、tar/FPK SHA-256 记录在交付报告中。fnOS 安装仍待用户手动验收。

## 2026-10-09 - COVERCROP-15S-BLOCKING-MINIMAL-FIX

- **授权/范围：** 用户授权执行 1.6.2 真机 CoverCrop 15 秒堵塞专项诊断与最小修复；只处理 CoverCrop 超时/取消/批量降级、YuNet fallback 成本和旧 MovieWall 批次取消，不修改数据库 Schema、Migration、Metadata Pipeline 并发、TaskLog、MainWriter、BackgroundBuffer、Provider、演员图片修复或用户数据。
- **证据/根因：** 前端 Bridge 普通请求固定 `15_000 ms`；CoverCrop endpoint 使用请求 CancellationToken；旧 middleware 将请求取消落入通用异常分支并返回 500。CoverCrop 在 YuNet session 探测前先解码、重采样并构造 640x640 Tensor，模型不可用时仍重复支付该成本。ResolveMany 保持 C1 串行，页面卸载前端批处理也没有主动取消。
- **处理：** YuNet 先 probe/negative-cache，再做图片预处理；增加 CoverCrop 阶段诊断、fallback/取消分类和 YuNet probe/cache-hit 事件；ResolveCore 将 request token 传入 DB、AI、保存与 flight，取消不再转换为 fallback；请求取消不再被 API middleware 转成 500；MovieWall 卸载主动取消 CoverCrop batch，批请求传递 AbortSignal。保留 movie-level in-flight dedup、C1 bounded parallelism、cache 与 ticket/图片行为。
- **验证：** Bridge 全量 `677/677 PASS`；CoverCrop/AI 定向测试 `46/46 PASS`；Web 专项 `13/13 PASS`；Web build、fnOS Web build、TypeScript、Bridge build PASS；Phase C-Fast Harness 33/100 IDs 与 C1/C2/C4/C8 全部 correctness/errors=0；YuNet unavailable 100 请求仅 1 次 load attempt。未升版本、未生成 FPK/tar、未连接或修改 NAS。
- **待验：** 真实 NAS 15 秒 500、重叠批次 operationId 逐条阶段计数、13-15 秒 200 的真实阶段占比以及前后真机耗时仍需下一份诊断版验证。

- **追加验证（2026-10-09）：** 新增单 ID 检测超时 fallback 后，CoverCrop 定向筛选 `4/4 PASS`，Bridge 全量 `678/678 PASS`，Node Web tests `33/33 PASS`，当前 Web build 与 Bridge build 均 PASS（Bridge 0 warning/0 error）。未升版本、未生成 FPK/tar、未连接或修改 NAS。
## 2026-10-09 - COVERCROP-FAST-PAGINATION-CANCELLATION

- **授权/范围：** 用户授权在 1.6.3 上仅修复快速翻页 CoverCrop 取消误报和过期 pending 重发；不升版本、不构建 FPK/tar、不安装 NAS，不触碰数据库、Migration、Metadata Pipeline 并发、图片原件、收藏评分或无关 dirty/untracked。
- **证据：** 快速翻页诊断中 CoverCrop 请求的客户端取消先进入通用异常中间件，被记录为 HTTP 500；前端全局 pending 在批次取消后仍保留旧 ID，下一次 16ms flush 会重新提交过期 ID。
- **处理：** Bridge 通用异常中间件在普通异常前识别 `RequestAborted` 的 `OperationCanceledException`，响应未开始时仅设置 499 并重新抛出，由外层性能诊断记录 `Cancelled`；真正异常继续走原 500 路径。Web CoverCrop 增加可取消的代次作用域，MovieWall 在查询代次/页码/筛选变化时切换作用域并清理旧 pending/waiters；旧 promise 通过 generation 检查不得清理新作用域，保留 16ms 聚合、movieId 去重、C1 和共享 resolved cache。
- **回归：** CoverCrop 快速翻页模型 4/4 PASS（20 次翻页、取消后无 16ms 重发、同 movieId 去重、共享作用域隔离）；Web 源码门禁 3/3 PASS；Web 全量 Node 测试 38/38 PASS；Web typecheck/build PASS；fnOS Web build PASS；Bridge CoverCrop 定向 4/4 PASS；Bridge 全量 678/678 PASS；Bridge Release build 0 warning/0 error。之前一次并行运行出现的既有 `ReadOnlyOpenStrategyTests` 临时 test.db 清理竞争，在串行完整复跑中未再出现。
- **未完成项：** 未升版本、未提交发布、未生成 FPK/tar、未上传或安装 NAS；本轮可进入 NAS 测试发布。

## 2026-10-09 - WEBVIEW-STAGE1-ABORTERROR-CANCELLATION-DIAGNOSTIC

- **授权/范围：** 用户授权修复 1.6.4 WebView Stage-1 将预期 AbortError 误报为致命面板的问题；仅修改 `public/webview-bootstrap.js`、对应 Web 测试和本报告，不升版本、不生成发布包、不连接或安装 NAS。
- **证据/根因：** 真机 `/api/videos/cover-crops` 返回 HTTP 200 后，快速翻页取消旧请求产生 `AbortError`；旧 bootstrap 的 fetch catch 与 `unhandledrejection` 对所有异常均调用 `show(true)`，未区分取消。
- **处理：** 增加取消识别和 `CANCELLED` 事件/持久化记录；已取消 fetch 的状态记录为 `CANCELLED` 且不进入 fatal errors；已取消 Promise rejection 同样只记录取消。非取消运行时异常、脚本/样式错误和 HTTP 500 继续触发 Stage-1。
- **验证：** WebView/取消专项 `12/12 PASS`；Web 全量 `39/39 PASS`；TypeScript、Web build、fnOS Web build、`git diff --check` PASS；源码 bootstrap 与 fnOS 构建生成脚本 SHA-256 一致。未修改 CoverCrop、MovieWall、Bridge、Server、数据库或用户数据。
- **待验：** 需要用户在 NAS 1.6.4 真机快速翻页场景复测确认 Stage-1 不再因正常取消自动弹出。
# 2026-10-09 - SQLITE-LOCK-DIAGNOSTICS-CORRELATION

- **授权/范围：** 用户授权补齐 SQLite 锁持有者/等待者诊断；仅修改默认关闭的诊断模块、有限重试观测、关键连接关联和对应测试，禁止修改数据库 Schema、Migration、busy_timeout、WAL/synchronous、事务边界、并发、扫描保存逻辑、Metadata Pipeline、图片/CoverCrop 或 NAS。
- **实现：** `SqliteLockDiagnostics` 增加 connectionId、连接读写角色、operationId、transactionId、事务开始/结束、busy attempt/retry/final、取消状态、容量上限（最多 10,000 条事件）及性能诊断事件关联；扫描导入、MetadataSync/Repair、图片/NFO、TaskLog、BackgroundBuffer、ImageCache、Dashboard 和 ProductReader 关键连接补充关联。诊断关闭时不创建诊断 scope、输出或额外数据库访问。
- **验证：** Bridge 构建 0 warning/0 error；锁诊断专项 5/5 PASS；完整 Bridge 回归两轮均为 676/677，唯一失败为既有 `ImageAssetWorkflowTests.RebuildTaskImportsLegacyActorPortraitAndCompletesThroughTaskCenter`，单独重跑 PASS，未将其宣称为全量 PASS。`git diff --check` 无新增格式错误（仅已有换行提示）。
- **状态：** `BLOCKED`，未升级版本、未构建 FPK/tar、未连接或修改 NAS。下一次 NAS 诊断需启用 `LMM_SQLITE_LOCK_DIAGNOSTICS=1`，同时导出 PerformanceDiagnostics Session 与服务控制台/日志中的 `SQLiteTxnBegin`、`SQLiteTxn`、`SQLiteBusyAttempt`、`SQLiteBusy`、`SQLiteCancelled` 事件。

## 2026-10-10 - SQLITE-LOCK-DIAGNOSTICS-RELEASE-GATE-VERIFICATION

- **授权/范围：** 用户授权执行 SQLite 锁诊断发布前门禁验证；仅新增导出链路和隔离锁竞争测试及验证报告，禁止修改业务事务、busy_timeout、WAL、Migration、数据库、版本、FPK/tar 或 NAS。
- **验证：** 性能诊断 ZIP 能包含带 operationId/connectionId/transactionId 的 SQLiteTxn、SQLiteBusyAttempt、SQLiteCancelled 事件；两连接临时数据库能重建 Busy/Failed/Commit 时间线；Bridge 构建 0 warning/0 error；新增专项 2/2；清理残留 testhost 后全量 679/679。
- **阻塞：** 既有 `ImageAssetWorkflowTests.RebuildTaskImportsLegacyActorPortraitAndCompletesThroughTaskCenter` 连续单测 10 次为 5 PASS/5 FAIL，失败为 `ActorAvatar` 断言 Expected 1 / Actual 0，未发现其经过本次诊断代码。历史 677/678 计数差异无法从当前 Git 历史确认；最终状态 BLOCKED，未发布或连接 NAS。

## 2026-10-10 - SQLITE-LOCK-DIAGNOSTICS-BLOCKED-CLOSEOUT

- **授权/范围：** 用户授权只排查并修复演员头像/缩略图任务测试时序；不修改 SQLite 诊断业务、生产头像导入、数据库 Schema/Migration、扫描、CoverCrop、Metadata Pipeline、版本、FPK/tar 或 NAS。
- **根因与修复：** `ImageCacheTaskService` 将 `Tasks.Status=Completed` 写入先于 `ImageAssetService.cacheRecordQueue` 后台 worker 提交 `ImageCacheEntries`；测试在任务完成后立即读取缓存表，导致偶发 `Expected 1 / Actual 0`。测试停止任务服务后调用测试拥有的 `ImageAssetService.DisposeAsync()` 等待现有队列完成；未添加 Sleep、重试或降低断言。
- **验证：** 目标测试 20/20；Bridge 全量两轮均 679/679；SQLite 诊断专项 7/7；ZIP 导出和两连接锁竞争 PASS；Bridge Debug/Release 构建 0 warning/0 error；未升级版本、未构建 FPK/tar、未连接 NAS。最终状态 `READY_FOR_SQLITE_DIAGNOSTIC_RELEASE`。

## 2026-10-10 - SQLITE-LOCK-DIAGNOSTICS-ONE-CLICK

- **授权/范围：** 用户明确授权有限解除锁定，仅新增媒体库“诊断并扫描（仅本次）”入口、运行时 SQLite 诊断 Session、自动停止、状态及 ZIP 导出；保留普通扫描和所有数据/数据库保护边界。
- **实现：** 新增 `SqliteDiagnosticScanService`，以独立 Session 绑定现有扫描 task，在成功、失败或取消后停止运行时采集并保留性能诊断 Session；`SqliteLockDiagnostics` 增加运行时启停并保留 `LMM_SQLITE_LOCK_DIAGNOSTICS=1` 兼容语义；Web 增加状态轮询与导出按钮。环境变量仍为强制兼容开关，界面明确提示其仍可能记录其他请求。
- **验证：** SQLite/性能/扫描专项 42/42；SQLite 诊断专项 8/8；Bridge 全量 683/683；Bridge Debug 构建 0 warning/0 error；Web build、fnOS Web build、TypeScript、`git diff --check` 通过。未升级版本、未构建 FPK/tar、未连接或部署 NAS。
- **状态：** `READY_FOR_ONE_CLICK_DIAGNOSTIC_RELEASE`；NAS 图标/启动链路尚未在本轮真机验证，不能据此宣称真机验收通过。

## 2026-10-10 - SQLITE-DIAGNOSTIC-409-SESSION-RECOVERY

- **授权/范围：** 用户授权修复 1.6.7 一键 SQLite 诊断启动、Session 状态轮询及 SQLite 事件采集/导出缺失；不修改数据库、事务边界、busy_timeout、扫描并发或业务性能逻辑。
- **根因：** 一键入口把已存在的普通 Performance Diagnostics Session 误判为冲突；页面终态后仍使用永久 1 秒轮询；SQLite 诊断容量计数为进程级且新运行时 Session 未重置，可能在长进程中静默丢弃新 Session 事件。
- **处理：** 诊断扫描先检查真实活动扫描并给出任务号/状态；可复用现有 Performance Session，只有本次创建的 Session 才由诊断流程停止；前端只在非终态使用有界递归定时器轮询，启动拒绝立即显示失败并停止；运行时 SQLite Session 开始时重置容量计数和写入摘要计数。
- **验证：** Bridge 全量 685/685（含新增诊断 Session 冲突/复用专项 2/2）、Bridge build 0 warning/0 error、Web build/TypeScript PASS；未升级版本、未构建 FPK/tar、未连接 NAS。

## 2026-10-10 - 扫描重复写入与事务热点最小优化

- **授权/范围：** 用户授权基于 1.6.8 正式源码集中整改扫描、SQLite 写入和可证实的重复查询；保留数据库 Schema/Migration、busy_timeout、WAL/synchronous、事务边界、扫描并发、Metadata Pipeline、用户数据和 NAS 不变。
- **处理：** `LibraryWorkflowService` 对当前库中 hash/size/状态未变化的单文件增加只读跳过；扫描期建立一次番号标准化索引并在新 Movie 提交后更新；任务进度改为每 16 项或最后一项合并写入；缺失状态仅在 Present/Missing 实际变化时更新。取消时保留已完成数量与进度。
- **验证：** LibraryWorkflowService 定向测试 22/22；2,500 文件隔离重复扫描 PASS，首次导入事务 2,500 次、第二次未变化扫描新增导入事务 0 次；Bridge 全量 687/687；Bridge Release build 0 warning/0 error；Web/fnOS Web build 与 TypeScript、Web 回归测试通过。
- **边界/未完成：** 未修改 SQLite 参数、事务合并策略或并发；未连接 NAS、未升级版本、未构建 FPK/images tar。现场 TaskCenter/Dashboard 500、Busy 持锁者完整配对和 5--15 秒真机目标仍需后续真实证据，不能由本地隔离测试代替。

## 2026-10-10 - 综合性能优化集中报告

- **授权/范围：** 用户要求在 1.6.8 基线上一次完成可证实的扫描性能整改并提交单一中文报告；本记录对应报告生成，不改变数据库、NAS、版本或发布产物。
- **结果：** 报告记录未变化文件跳过、进度合并、状态变化写入和番号扫描期缓存的实现与隔离回归；明确 2,500 文件本地目标未达成、SQLite 持锁者配对与现场接口 500 尚未完全证实，因此状态为 `PARTIALLY_COMPLETED`。
## 2026-10-11 - 综合性能优化收尾

- **授权/范围：** 基于 1.6.8 与提交 7cc25d1，纳入任务中心串行轮询、任务分页读取、图片验证短期有界缓存、前端路由拆包、静态资源压缩缓存和诊断覆盖提示；不修改 Schema、事务边界、SQLite 参数、扫描并发、认证协议或 NAS。
- **处理：** Tasks 查询先分页再按返回页批量解析名称，日志支持取消和 beforeId；前端只在上一请求结束后继续轮询，终态停止日志轮询，批量操作仍按服务端匹配集合执行。图片验证 memo 限制 512 条、2 秒且只缓存有效结果；Performance ZIP 增加 coverage 文件；nginx 对压缩及带 hash 资源设置缓存。
- **证据：** 2,500 文件测试首次 59.844 秒、第二次单独 0.666 秒，第二次导入事务 0；SQLite 诊断专项 9/9；Bridge Debug build 0 warning/0 error；Web 与 fnOS Web build、TypeScript PASS。
- **边界：** 未能在本地重现 NAS 30 秒 HTTP 500，正式数据库 journal_mode 只做隔离比较计划，未修改 NAS；首次扫描和真机 P50/P95 仍需真实环境数据。
## 2026-10-11 - 影片墙诊断计时器清理

- **处理：** MovieWall 的可见图片诊断定时器现在在卸载及查询代次变化时清理，避免旧页面计时任务残留；不改变业务请求和 CoverCrop 策略。
- **验证：** Web TypeScript/build PASS，git diff --check 目标文件 PASS。
- **提交：** `5974e89c34e24bfd68435938864808172d42d9d4`；只纳入授权源码、CHANGE_LOG 与原综合报告，保留无关构建输出和未跟踪历史文件。
## 2026-10-11 - 1.6.9 综合性能优化发布准备

- **授权/范围：** 用户授权基于 `627a664c00c5248914ac10e8d97621dea7e8bafa` 发布已完成的综合性能整改；版本 `1.6.9` 经 Git tags、发布产物目录与部署目录检查未占用。
- **包含内容：** 保留 `7cc25d1` 增量扫描/进度/后处理优化及 `5974e89c` 的任务分页、串行轮询、图片验证有界缓存、静态拆包/缓存和诊断覆盖标记。
- **发布状态：** 版本同步完成，待最终源码构建、Web/Bridge 回归、OCI Revision、FPK/tar 与 SHA-256 门禁。禁止连接或部署 NAS。

- **发布门禁修正：** 首次 clean release Bridge 全量暴露 SQLite 诊断测试的 `Assert.Single` 会把并行测试经进程级 sink 写入的其它有效事务也计入。独立运行该测试 PASS。断言已限定到本测试生成的 module/method/taskId/movieId 唯一关联，不降低字段或事件验证；纳入最终源码后重新锁定 revision 并全量重建。

## 2026-10-11 - `PERF-169-TASK-PAGE-LEGACY-CALLS`

- **授权/范围：** 用户要求依据 1.6.9 真机 Performance ZIP 修复任务中心仍访问旧接口的问题；仅修改退出确认查询调用，不改任务分页 API、状态语义或任务数据。
- **证据与根因：** ZIP 中 `/api/tasks` 有 21 条请求，最长约 17.1 秒，13 条因请求取消结束、8 条成功，Performance Session 的 Error=0；没有 `/api/tasks/page` 请求。`TasksPage` 已走分页接口，但 AppShell 与 Settings 的退出确认仍调用 `bridge.tasks(100)` 全量接口。
- **处理：** 两个旧调用改用 `/api/tasks/page?limit=1&status=active`，使用服务端 `total` 显示准确活动任务数。源码不再有 `bridge.tasks(...)` 调用。
- **验证：** Web 全量专项 17/17、TypeScript、Web build、fnOS Web build 通过。NAS ZIP 未能将请求映射到具体页面组件；其中 AppShell/Settings 调用有 Desktop 条件，现场 bundle 是否与发布源码一致无法仅凭 ZIP 确认。
- **防复发：** 任务列表和状态计数统一复用分页接口；真机仍须核对请求是否为 `/api/tasks/page`。

## 2026-10-11 - `PERF-169-SCAN-UNCHANGED-PREFETCH`

- **授权/范围：** 用户授权继续优化无变化扫描；仅将候选媒体路径现状读取按 400 条分批预取，不改文件识别、番号匹配、写入事务、SQLite 参数或扫描并发。
- **证据与根因：** 每个候选文件原先单独查询 `MediaFiles`，即使随后判定未变化；2,500 条重复扫描对应 2,500 次路径查询。NAS 无变化扫描约 89 秒；发现阶段约 0.07 秒，主要候选处理阶段仍包含重复数据库访问。
- **处理：** 扫描每轮最多 400 个路径参数，批量建立存在记录索引；实际需要更新的路径仍在写事务内重新查询，保留原有并发安全复核。
- **验证：** 隔离 2,500 文件首扫：基线 126,804 ms，本轮 132,885 ms；重复扫描：基线 1,081 ms，本轮 797 ms（约快 26%）；两轮 import transaction 数均为 0，记录数保持 2,500。查询批次从 2,500 收敛为 7（按代码批量大小计算）。NAS 89 秒尚未复测，不把本地计时当作真机结论。
- **防复发：** 继续保留全量发现和完成态校验；未变化文件快速跳过不得跳过必要文件检查或改变已有指纹语义。

## 2026-10-11 - `DIAGNOSTICS-169-BUILD-REVISION-MODE`

- **授权/范围：** 用户要求修复 ZIP 缺少 buildRevision 和 SQLite 采集模式可见性；仅补运行时环境变量与 ZIP runtime-info 字段。
- **证据与根因：** 真机 ZIP `buildRevision=unknown`；Dockerfile 将 `SOURCE_REVISION` 写入 OCI label，却未设置 Server 运行时读取的 `LMM_SOURCE_REVISION`。ZIP 缺 SQLite 事件；该 ZIP 没有一键 SQLite 诊断启动事件，普通 Performance Diagnostics 不自动开启专项采集，旧 ZIP 未记录该环境开关状态。
- **处理：** Docker Server runtime 设置 `LMM_SOURCE_REVISION=$SOURCE_REVISION`；runtime-info.json 新增总启用状态、环境变量启用状态及运行时 Session 状态。
- **验证：** runtime-info 字段回归通过；Dockerfile 静态确认 label 与 runtime 使用同一构建参数。未构建 Docker 镜像，未验证新 OCI 环境中的实际值。
- **扫描阶段说明：** ZIP 记录扫描仍为 Running，Session 结束时扫描尚未完成。现有 `SCAN_TOTAL` 与阶段聚合在扫描结束时写出；因此该 ZIP 缺阶段汇总符合生命周期时序，未改造为中途快照。完整扫描结束后再导出即可包含最终总时长和阶段数据。

## 2026-10-11 - `SAFE-DELETE-LINUX-RECYCLE-BIN`

- **授权/范围：** 用户要求一并排查并修复“删除影片失败”；仅保护 Linux Server 的原始媒体删除入口，不改数据库删除、媒体挂载、授权或用户数据。
- **证据与根因：** Linux Server 调用 `Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(..., SendToRecycleBin)` 会因无桌面 UI 抛出 `PlatformNotSupportedException`。fnOS `/media` 又为只读挂载，不能通过直接删除绕过保护。
- **处理：** Linux `media` 模式在预览和执行入口均明确拒绝，HTTP 返回 422，并说明原始文件和资料均未修改；影片详情页“从资料库移除”仍可仅删除资料、保留媒体文件。Windows 回收站行为不变。
- **验证：** 隔离测试注入不支持回收站环境，确认预览及执行均拒绝、无删除任务被创建、文件及影片资料保持不变；SafeDelete 与 Bridge 全量回归通过。未执行任何真实媒体删除。
- **防复发：** Linux Server 不得调用桌面回收站 API或尝试删除只读 `/media` 内容。

## 2026-10-11 - `TEST-DIAGNOSTIC-GLOBAL-STATE-ISOLATION`

- **授权/范围：** 为验证本轮改动隔离测试中的唯一失败而修复测试夹具，不改生产诊断启停行为。
- **证据与根因：** `SqliteLockDiagnosticsTests` 的“关闭时无诊断”断言单独运行通过、并行全量运行偶发失败；诊断 Session 与环境变量为进程级共享状态，Performance/SQLite Session 测试在不同测试类并行时互相影响。只读打开性能测试清理临时库时另有 Setup 连接池未清除，Windows 因文件仍被占用而失败。
- **处理：** 将使用进程级诊断状态的三个测试类放入禁止并行的集合；只读性能测试清理时额外清理测试初始化连接池。
- **验证：** 隔离失败测试通过；最终 Bridge Release 全量 `688/688 PASS`，Build `0 warning/0 error`。不删除或跳过任何测试断言。
## 2026-10-11 - RELEASE-170-FNOS-STALE-WEB-ASSETS

- **授权/范围：** 用户授权完成已验证性能收尾版本的 1.7.0 发布收口；仅增加 fnOS FPK staging 的干净 Web 生成和 bundle 门禁，不修改任务 API、缓存协议、页面逻辑或其他业务。
- **证据与根因：** 当前 fnOS index 引用的入口已包含分页任务接口，源码 UI 调用点均为 tasksPage；但发布 Web 目录仍有 20 个历史 index-*.js 入口 bundle，包含旧 /api/tasks 调用。FPK 构建原样复制该目录，且 nginx 对哈希 JS 使用 immutable 缓存，导致旧 bundle 继续被打包。
- **处理：** FPK 构建脚本改为在独立临时目录运行 TypeScript 和 fnOS Web build，再仅替换 FPK staging 内的 Web 文件；预检要求 FPK 中只有 HTML 引用的一个入口 bundle，确认该 bundle 调用分页任务 API，并拒绝旧直接调用。源码树中的历史静态文件不删除。
- **验证：** Bridge Release 全量 688/688；Web 专项 18/18、TypeScript、Web build、fnOS Web build PASS；1.7.0 版本同步 PASS。FPK/tar/运行时 buildRevision 门禁须在最终提交后完成；真机未连接。
- **保护：** Linux 原始媒体物理删除仍为 HTTP 422 并提示“从资料库移除”；未修改 /media 挂载权限、数据库、Migration 或正式数据。

## 2026-10-11 - `FNOS-WEBVIEW-RELEASE-MIX-1.7.1`

- **授权/范围：** 用户授权修复 1.7.0 真机启动故障并制作新修复发布包；仅修改 fnOS Web 缓存/资源路由、FPK 图标入口生成与静态资源构建门禁，以及对应测试。未改 Dashboard API、扫描、数据库、媒体或用户资料。
- **证据：** 同一诊断包记录 Server `1.7.0`、buildRevision `6871077855e1bfc0fc9b66c7f44ab7442f460678`，clientVersion `1.6.9`；WebView JSON 记录实际前端 `1.6.9`、旧 revision `dccb2b7a89cc3ca5f9aa0155a204a488ac10c4cc`，根节点未挂载，并报告旧 `LibrariesPage-CRMbdE-B.js` 资源加载错误。日志没有该资源的 HTTP 状态/响应头，不能区分旧 HTML 来自 WebView 缓存还是安装目录旧内容。1.7.0 FPK 的静态入口是 1.7.0 且使用干净单入口构建；本地 fnOS Web 源目录另有历史构建文件。Nginx 原规则对固定名 bootstrap/HTML 缺少禁止缓存，并会将不存在的 JS 资源回退为 SPA index。
- **Dashboard 证据：** ZIP 中 `/api/dashboard` 共 21 次 HTTP 202，诊断窗口约 68 秒、`errorCount=0`；SnapshotRefresh 阶段最高约 9.25 秒。202 表示首份快照尚未生成，不是 HTTP 错误。当前首页对 pending 使用有限重试，耗尽后显示错误提示；没有证据要求修改 Dashboard 数据或业务逻辑。
- **处理：** Nginx 仅对 `assets/` 哈希资源设置长期 immutable；HTML 和固定名 bootstrap 返回 no-store；缺失哈希资源返回 404 而不返回 HTML。FPK 生成版本化 fnOS WebView URL，确保每次升级使用新文档 URL。发布构建启用 Vite manifest 并逐项检查入口、静态资源及动态导入引用；最终 FPK 门禁检查版本化 URL、单一入口、唯一 LibrariesPage chunk 和哈希资源。
- **测试：** 完整 Web 39/39；Bridge Release 688/688；TypeScript、标准 Web build、fnOS clean Web build、manifest 53 个 JS 文件/15 个动态导入、Compose 及 PowerShell 语法通过。MovieWall 只调整一条过度依赖单行格式的测试正则，原行为断言保留。修复提交后 FPK/tar 预检通过；隔离 Nginx 验证 HTML/bootstrap no-store、哈希资源 immutable、旧 chunk 404；FPK 53 个 JS chunk 无缺失相对导入；隔离 Server `/health`、runtime-info 版本和 buildRevision 均匹配修复 SHA；fnOS media authorization regression 通过。NAS 未连接。
- **预防/恢复：** fnOS 入口 URL 随包版本变化；HTML/bootstrap 不长缓存；资源缺失必须可观察为 404。升级先导入匹配镜像 tar，再原地升级 FPK，关闭旧 WebView 并重新打开新版本入口；回退使用对应上一版镜像 tar 与 FPK 原地恢复，不卸载、不清理 `/data`。
## 2026-10-11 — `PERF-171-SCAN-PROGRESS-SQLITE-CONTENTION`

- **授权/范围：** 用户要求基于 1.7.1 真机证据修复无变化扫描进度耗时与任务中心 SQLite 500；仅修改扫描进度持久化和任务分页/日志只读重试，不改 Schema、journal mode、正式数据库、NAS 或版本。
- **已确认根因：** `LibraryWorkflowService` 对每 16 个候选项执行一次 `UPDATE Tasks`；无变化项虽然跳过导入事务，仍会产生约 166 次进度写入。任务中心分页一次请求还包含状态计数和页面读取，日志请求包含存在性读取与日志读取；任一只读命令遇到 `SQLITE_BUSY/LOCKED` 即直接冒泡为 HTTP 500。真机证据能确认等待/失败及进度写入相关性，但没有完整持锁者关联，不能把 81.51 秒全部归因于单一 UPDATE。
- **处理：** 进度持久化批量由 16 调整为 64，完成时仍强制写入，取消/失败路径保留最终状态写入；任务分页和日志读取通过现有有界 `SqliteBusyRetry` 在新只读连接上重试，仅处理 busy/locked 并支持取消。
- **隔离验证：** 2,500 项扫描实际进度写入 `40/40`（首次/无变化复扫），无变化复扫 `308 ms`，导入事务 `0`；旧批量策略按同一候选数为 `157` 次。两连接 `BEGIN EXCLUSIVE` 持锁约 1.1 秒期间，任务分页和日志请求均在释放后成功，专项测试通过，无 HTTP 500、Failed 或未处理 Busy。
- **未确认/待真机：** 现有证据不足以证明 81.51 秒全部来自进度 UPDATE，也不足以确认 NAS 的具体持锁者；1.7.1 升级后仍需在 NAS 采集 `SQLiteBusyAttempt`/事务关联并观察 `/api/tasks/page`、`/api/tasks/{id}/logs` 的 p50/p95、HTTP 500、Busy、Retry、Failed。
## 2026-10-11 — `PERF-171-SQLITE-OPEN-WAIT-BOUND`

- **授权/范围：** 用户要求对 1.7.1 锁竞争和任务中心稳定性做最终隔离收尾；仅调整任务中心只读连接的连接级等待、取消传播和既有 Busy/Locked 重试上限，新增 1/10/30 秒并发矩阵测试，不改 Schema、journal mode、正式数据库或 NAS。
- **发现并修复：** 既有四次重试只覆盖命令执行，`OpenAsync`/PRAGMA 在设置 `busy_timeout` 前仍使用驱动默认约 30 秒等待；1.1 秒独占锁测试实际耗时约 2 分钟后失败。只读连接现在使用 `Pooling=false`、连接级 `DefaultTimeout=2`，PRAGMA 等待传递请求取消；Busy/Locked 最大尝试数由 4 降为 2，避免多个任务中心请求叠加到长尾超时。
- **隔离结果：** 1 秒锁 `Recovered`，约 978 ms；10 秒锁 `BoundedFailure`，约 7,544 ms；30 秒锁 `BoundedFailure`，约 7,562 ms。两个分页/日志请求同时到达，均无无限等待或连接泄漏；短锁恢复后页面和日志均成功，长锁明确返回 SQLite 锁错误供前端显示重试。
- **前端核对：** `TasksPage` 的分页轮询使用 `serialPoll` 和 `AbortController`，轮询不重叠，页面卸载和日志轮询会取消请求；请求异常进入页面错误提示，不静默吞掉 HTTP 500。未发现需要修改的前端缺陷。

## 2026-10-12 — RELEASE-172-NAS-TEST

- 用户授权发布 1.7.2 正式测试包；基线 42f8d13352cd3faf0a41fcfd1b459cf61764c538 包含 1.7.1 与 6f08d6fe 性能修复。仅同步版本并使用干净发布 staging，保留现有数据和全部业务规则，不连接 NAS、不推送镜像或 Git。
- 版本占用检查：当前 Git tags、交付目录没有 1.7.2；Docker 镜像占用及最终回归/OCI/runtime/FPK/tar 门禁须在构建完成后核验。

## 2026-10-12 - PERF-172-IMAGE-READ-OPEN-BOUND

- **授权/范围：** 用户要求继续处理 1.7.2 真机诊断中的 P1 图片加载热点；仅修改图片读取连接的 SQLite provider-level open wait 和对应隔离测试，不改图片鉴权、缓存记录、图片更新、Schema、journal mode、正式数据库或 NAS。
- **证据与根因：** 诊断 ZIP 记录 `Image.Database.SQLITE_PHYSICAL_OPEN_END` 最高约 6243 ms，`SQLITE_CONFIGURE_END` 最高约 6244 ms；当前 `CoverResolver` 与 `ImageAssetService` 的 `OpenAsync` 在 `OpenAsync` 前未设置 `DefaultTimeout`，可能先使用驱动默认连接等待，再执行应用层 busy_timeout 配置。
- **处理：** 图片只读连接增加 2 秒 `DefaultTimeout`，保留现有 Shared/Private cache mode；图片写连接保留 30 秒默认值。连接取消和后续有界 retry 语义不变。
- **验证：** ReadOnly open strategy `2/2 PASS`；ImageAssetWorkflow `38/38 PASS`；Web image ticket tests `3/3 PASS`；TypeScript check PASS；未连接 NAS、未修改正式数据、未构建或发布 FPK/tar。
- **未完成：** 诊断 ZIP 未启用 SQLite 持锁关联，无法从该会话确认 6 秒样本的实际持锁者；真实 NAS 图片 P95 和同步并发体验仍需现场复测。

## 2026-10-12 - RELEASE-173-NAS-TEST

- **授权/范围：** 用户要求基于 1.7.2 发布提交及 P0 `cf97de3`、P1 `4d62516` 修复提交，发布 1.7.3 NAS 测试包；仅同步版本、执行发布回归、构建和预检，不连接 NAS，不修改正式数据、Schema、journal mode 或图片缓存实现。
- **基线与版本：** 当前发布工作树包含两个修复提交；1.7.3 未见 Git tag 或既有交付包。VERSION、Web/package、Desktop、fnOS manifest 和 Compose 镜像 tag 同步到 1.7.3。
- **回归：** Bridge Release 全量 `692/692 PASS`；Web TypeScript、标准 Web build、fnOS Web build PASS；image ticket `3/3`、bridge response `2/2`、快速翻页 CoverCrop `4/4`、actor image/WebView `5/5`、movie wall `3/3` PASS。最终 Docker/FPK/tar 与真机验收结论以独立门禁为准。

## 2026-10-13 - `PERF-178-READONLY-BUSY-TIMEOUT-WHOLE-SECOND`（1.7.8）

- **授权/范围：** 用户明确同意：仅将 SQLite 只读连接 `busy_timeout` 由 1500 恢复为 1.6.9 的 750，并增加短锁回归测试；验证有明显改善且无新增错误后同步版本、提交并生成 1.7.8 NAS 安装包。其他功能、写连接 250、Schema、journal_mode、事务边界、重试、并发和正式数据不变；不连接 NAS。
- **证据/根因：** `42f8d13`（1.7.2）将只读值 750→1500，未在 CHANGE_LOG 记录。Linux 包内 e_sqlite3 的 busy handler 按整秒睡眠：在 Linux 容器中，1500 代码遇到 100 ms 短锁时读取固定等待 1000 ms（新增回归测试在 1500 上失败），750 约 170 ms 返回。
- **处理：** `SqlitePriority.ConfigureConnectionAsync` 只读值改为常量 `ReadOnlyBusyTimeoutMilliseconds = 750`；新增 `SqliteReadOnlyBusyTimeoutTests`（只读 busy_timeout 必须 <1000；100 ms 短锁读取必须 <900 ms）。
- **定向测试：** Linux sdk:8.0 容器内 SqliteReadOnlyBusyTimeout/SqlitePriorityRegression/TaskCenterSqliteConcurrency/ActorImageLockRecovery：750 为 `9/9 PASS`，1500 基线 `7/7 PASS`；长锁有界失败耗时 750 为 6.41 s、1500 为 6.55 s。Windows 宿主上 `TaskCenterSqliteConcurrencyTests` 10 s/30 s 长锁用例在 750 下为 9.3 s，超过测试 8 s 上限（1500 为 7.6 s，Windows SQLite 为毫秒级 busy 睡眠）；Linux 生产运行时不受影响，测试阈值未修改，记录为已知 Windows 宿主偏差。
- **Docker 对比：** 同一 1.7.7 源码（`71ee383`）仅差该常量，两个干净 worktree 分别构建临时镜像；同一合成隔离库（2400 影片/1500 任务/30000 日志）每轮从同一快照恢复；固定种子 4 并发读负载（videos、search/advanced、tasks/page、task logs、libraries、settings/all）+ 写入侧车；每模式 4 轮、顺序 1500→750→750→1500、每轮 90 s。delete 模式（短 EXCLUSIVE 锁 20–60 ms）：≥900 ms 由 493/1684（29%）降至 35/5939（0.6%），p95 1160→187 ms，≥1.4 s 由 71→0，同时间吞吐约 3.5 倍；仍有 35 个 0.9–1.4 s 样本，未完全清零。WAL 模式（短事务 + 周期 checkpoint）：双方 p95 18 ms、无 ≥900 ms 样本，无退化。8 轮 HTTP 500、其他非 2xx、客户端超时、Server 日志 SQLite Error 5/database is locked 均为 0。
- **版本：** VERSION 1.7.7→1.7.8 并经 `tools/sync-version.ps1` 同步。本机原有 1.7.8 Server/Edge 镜像来自已撤销提交 `03f4856` 的未交付候选（无 tar/FPK），已另加 `1.7.8-candidate-03f4856` tag 保留后再构建本版。`fix/lmm-1.6.9-nas-performance-tail` 工作树中未提交的 1.7.8 版本草稿和 119 个 fnOS Web 构建残留保持原样，未删除、覆盖或提交；本版在干净 worktree 分支 `release/1.7.8-readonly-busy-timeout` 构建。
- **待验：** NAS 真机 journal_mode、实际锁竞争形态及 1 秒周期延迟是否消失，需用户导入 tar、原地升级 FPK 后复测；本地隔离结果不代表真机验收。
## 2026-10-14 - `TASKS-PAGE-SCAN-FOREGROUND-YIELD-1.7.8`

- **授权/范围：** 用户要求在 1.7.8 基线上最小修复扫描期间 `/api/tasks/page` 的 SQLite Busy HTTP 500；仅协调正在运行的媒体库扫描写入边界并补隔离并发测试。不改 `busy_timeout`、重试次数、WAL、`TaskLogBatchWriter`、版本、发布产物或 NAS 数据。
- **基线/证据：** 干净的 `release/1.7.8-readonly-busy-timeout` 工作树为 `583c12ae556f35deada7aaeb4bc01347c36e5172`，`VERSION=1.7.8`。任务分页的 `Tasks` 状态汇总查询有真实 Busy 失败记录；扫描只在领取任务前调用 `SqlitePriority.WaitForBackgroundTurnAsync`，运行中的逐文件事务及进度等自动提交写入没有前台让路点。`Library.AutocommitCommand` 与失败重叠，但实际持锁语句仍未确认。
- **处理：** 扫描逐文件事务开始前复用现有有上限的前台让路；Library 自动提交写入在没有前台请求上下文时于执行前让路，不在事务内等待。跳过连接配置 PRAGMA。保留扫描和任务写入语义。
- **验证：** 隔离 SQLite 库中的 65 个独立影片扫描与任务分页、影片搜索同时执行：前台请求期间进度写入让路，分页和搜索成功，扫描随后完成，65 条媒体文件和任务完成计数一致。扫描导入与未变化重复扫描专项 3/3 通过。现有 TaskCenter 极端排他锁测试的 10 秒、30 秒两例仍按预期返回 Busy，但约 9.3 秒超过其原有 8 秒断言；未改该测试涉及的 ProductReader/Retry 路径，作为基线限制记录。
- **待验/防复发：** 本地隔离测试只能证明协作边界和数据完整性，不能证明 NAS 上具体 SQLite 持锁者或 HTTP 500 已消失；后续需在真实 1.7.8 诊断中核对 `Library.AutocommitCommand`、任务分页 Busy 与 HTTP 状态时间线。Windows 宿主的已知任务中心长锁测试阈值未通过，本次不部署或宣称真机修复完成。
## 2026-10-14 - LMM-LOCAL-DISK-MAINTENANCE

- **授权/范围：** 用户仅授权 LMM Windows 开发环境的构建、发布与本地 Docker 测试资源自动维护和确认安全的历史垃圾清理；WN、其他项目、NAS、正式数据、媒体、配置、Docker Volume 与共享 BuildKit 缓存均不在范围内。
- **问题与根因：** 桌面发布脚本按时间仅保留 3 个 `vX.Y.Z` 备份，与 LMM 最近 10 个版本规则冲突；FPK 构建成功后保留 `fnpack-staging-*`；`lmm-test` 工具存在 `down -v` 数据卷删除入口，且没有稳定的测试镜像归属与回收机制。
- **处理：** 新增 `tools/lmm-maintenance.ps1`，以固定 LMM 路径白名单、所有权登记、预览及限量日志管理成功构建的临时目录；构建前检查磁盘空间，桌面部署成功后只处理超过最近 10 个版本、带部署摘要的受管备份。`lmm-test` 固定 Compose 项目只回收停止容器；本地测试构建使用专属 `lmm-test-builder`、镜像标签和当前 tag，结束后仅回收无 tag、无容器引用的 LMM 测试镜像及专属旧缓存。拒绝 `-RemoveVolumes`。接入现有构建、FPK、镜像 tar、桌面部署和 Docker 测试脚本；正式镜像、回滚包、未知旧备份和 Git 工作树均受保护。
- **验证：** PowerShell 脚本解析、受管临时目录生命周期、备份保留预览、Docker 固定项目范围、数据卷删除拒绝、真实 Docker 空资源路径及 `git diff --check` 通过；未运行无关或全量测试。已核对 1.7.8/1.7.9 FPK 与 3 个历史 staging 的 Revision，确认临时图片诊断 `bin/obj` 为可重建编译输出。历史目录删除被自动审批拦截，实际未清理；保留具体候选路径供后续处理。未连接 NAS。
- **收尾：** 用户授权只将此维护功能正式集成并提交。FPK staging 清理失败现会使发布脚本明确失败，不再仅发警告；Docker 测试镜像构建成功后立即清理上一轮无引用、带专用标签的镜像，专用 builder 须有本工作树创建的归属记录才允许使用或清缓存。新增受管临时工作树创建/完成入口，仅允许 `lmm-temp-*`、记录原始提交；完成时若 HEAD 变化或有任何本地/忽略文件即拒绝删除。隔离测试实际删除已登记的生成目录，并在 12 个完整模拟备份中只删除最旧 2 个、保留最新 10 个及一个无部署摘要的失败备份。真实旧工作树和历史目录均保留；未重新构建、发布或连接 NAS。
## 2026-10-15 — `SQLITE-WAL-SAFE-INIT-BACKUP-MAINTENANCE`

- **授权/范围：** 按用户本轮 SQLite WAL 正式修复任务，在可追溯的 1.7.9 工作树 `8779accc344a881001a19d6c4e4c08644919c823` 修改新库日志模式、SQLite 一致性备份及既有库受控离线 WAL 工具；补充运维文档和定向测试。不切换 NAS 正式数据库，不部署、不改 Schema、busy_timeout、同步级别、重试、扫描/同步/图片业务或版本。
- **证据/根因：** NAS 正式库文件头为 `1/1`，当前新库初始化和历史升级未统一采用 WAL；历史数据库升级备份直接 `File.Copy` 主库，可能漏掉 WAL 中已提交页面。NAS Btrfs 隔离 SQL A/B 为 DELETE `13/1560` 次 SQLite Error 5、WAL `0/1560`，只属于 SQL 级证据，非真实 LMM HTTP 验收。
- **处理：** 新数据库初始化明确启用 WAL，并验证重连持久性、文件头 `2/2`、完整性及外键；已有数据库升级不自动切换。新增 `wal-status` 与显式 `wal-enable --confirm --offline` 维护流程，包含本地存储/空间检查、一致性备份、独占访问检查、切换后模式/文件头/完整性/关键表计数及 JSON 审计。升级与正式数据库替换前备份使用 SQLite Backup API，不覆盖历史备份。新增 WAL 离线切换 runbook，并修正数据库设计文档中过时的“checkpoint 后复制”建议。
- **定向验证：** Bridge 测试中的 WAL/迁移检查 `18/18 PASS`；Migration Release Build `0 warning/0 error`。Docker Linux 隔离卷验证新库 WAL、`2/2`、完整性/外键、`wal-status` 和已为 WAL 的受控命令。Backup API 对 16 MiB 隔离 WAL 库并发短写备份：备份约 `75 ms`，写入持续推进，完整性通过。四轮真实 LMM HTTP DELETE/WAL 对照（同一镜像、每轮同一 2,500 影片快照、共享只读媒体目录、每轮完整重启；顺序 DELETE/WAL/WAL/DELETE）共 `34,966` 个请求样本，所有记录的 5xx/客户端失败均为 0，容器日志 SQLite Busy/Error 5 为 0。任务分页：DELETE 两轮 p95 `1057/1060 ms`，WAL 两轮 `20.9/20.9 ms`；图片 ticket p95 约 `5 ms`，单张图片 p95 约 `1.1–1.3 s`，影片墙 48 卡及并发图片端到端 p95 约 `6.5–7.4 s`，未显示稳定 WAL 改善。容器采样 CPU 峰值约 `44–66%`，内存峰值约 `356–412 MiB`。每轮扫描在相同 120 秒观察窗均未完成，因此没有可比较的扫描总耗时；观察窗结束时 WAL 侧文件约 `4.12 MB`，这是被强制停止时的样本，不代表长期增长率或 checkpoint 失效。针对强制停止后的两个 WAL 隔离库执行数据库完整性检查，均为 `integrity=ok`、外键错误 `0`、影片数 `2500`；随后重启容器，真实影片墙接口 HTTP 200 且返回 2500 条总数。前端/浏览器渲染不在 HTTP harness 观测范围。该 HTTP A/B 没有可控 Provider，元数据同步场景未测。数据仅代表本地 Docker 同条件隔离样本，不等价 NAS。
- **防复发/安全限制：** 既有数据库只允许维护命令在操作者确认停服后执行；`--offline` 是操作者声明，工具只能检查 SQLite 独占锁，不能证明所有外部写入者已停止。失败保留审计证据，不删除 WAL/SHM、不自动恢复、不覆盖旧备份。恢复前须另行保存切换后的最新完整状态，不能用旧备份覆盖新业务写入。
- **未完成：** NAS 正式数据库仍为原有回滚日志状态；本轮未连接、切换、部署或修改 NAS，也未确认真实 NAS 业务验收。正式切换须另行取得用户明确批准；元数据同步及 NAS 真机 DELETE/WAL HTTP 对照仍待验证。

## 2026-10-15 - LMM 1.8.0 WAL 修复正式发布准备

- **授权/范围：** 用户授权完成现有 1.7.9 WAL 修复的正式 Release 包及 NAS 只读准备；基于本分支既有 WAL 初始化、SQLite Backup API 和显式离线切换代码。不停服、不备份或切换 NAS 正式数据库、不部署，不改数据库/媒体/图片/配置，不处理 1.5.8 工作树。
- **版本：** 按项目三段单数字进位规则，从当前 `1.7.9` 唯一递增至 `1.8.0`；同步 `VERSION`、Tauri/About、Server/API 构建输入、fnOS manifest 与 Compose image tags。
- **验证：** WAL 维护定向测试 `8/8 PASS`；发布、镜像与 FPK 门禁进行中。NAS 页面只读确认当前 Server/Remote Edge 标签 `1.7.9`，Server revision 为 `be39d8f2ccd391ff6c2a38441bf823ab8f947425`，数据库头仍为回滚日志 `1/1`，`/data` 为 Btrfs。没有在容器内取得只读 SQLite 客户端；未对数据库执行命令。
- **未完成项：** 需完成同一 Release revision 的 Server/Remote Edge 镜像、合并 tar、FPK 及最终预检；实际 NAS image ID、外部数据库访问者和 fnOS FPK 降级行为尚未确认。正式切换需另行取得用户明确批准。
## 2026-10-15 - DELETE-METADATA-ENTRY-AND-REFRESH

- 授权：用户要求修复删除、需要处理与资料状态，仅本地修改、构建和定向验证，禁止NAS部署。
- 证据/根因：资料卡片全部缺筛选参数；首页问题统计与目标列表不是同一reader；重复统计去标点规则与既有处理页不一致；影片墙删除固定media且提交即隐藏；单影片同步提交后不观察任务完成。
- 处理：补既有metadata删除入口、明确实体文件语义；参数映射和同源问题入口；重复统计复用既有处理页查询；任务完成刷新和真实失败提示。未改Schema/WAL/备份/扫描/图片/实体删除权限。
- 验证：相关Bridge119/119、新回归2/2、保护基线8/8、已有Web专项5/5；Web Release构建/类型检查/diff检查通过。UI任务闭环、真实Provider失败原因未验证；没有全量/压力/视觉测试。
- 防复发/未完成：统计入口必须保持查询口径一致；任务入队不能当成功；批量同步自动完成追踪及每类500项以外分页未实现，不宣称全部故障修复。未改版本、提交、打FPK、上传或部署。详情见 docs/releases/1.8.0-delete-metadata-fix-review.md。

## 2026-10-16 - CONTROLLED-PERMANENT-DELETE-SOCKET

- 授权：用户最终确认 Server + 独立 fnOS 应用账号执行器，仅开发、配置准备及隔离测试；禁止 NAS 权限修改、部署及正式影片删除。
- 证据/根因：旧默认删除是回收站或记录移除，不能实现用户确认的永久删除；NAS Server 媒体只读，应用账号虽然能访问媒体目录，却不能读 DB/MediaStorage/旧 run，因此不能让执行器承担数据库和共享引用职责。
- 处理：默认永久确认及完整已登记文件清单；复用 Tasks；Server 共享检查及图片清理；独立非 root Socket 执行器仅操作授权媒体目标。双向 HMAC、SO_PEERCRED、文件身份及路径/挂载校验、单文件暂存 unlink 和持久幂等收据；部分失败保留 DB，成功收据与影片移除同一事务提交。专用目录/只读挂载及原生打包检查仅准备在源码内。
- 验证：Bridge 定向 38/38（含删除后真实重扫、提交与任务回执原子恢复及原有 ProductWriter）；Linux 执行器 9/9、降权生命周期 1/1、C# 实际 Socket/文件联调通过；现有授权控制器 44/44、Compose config 和 Web 构建通过。无全量/压力/视觉测试；未修改 WAL/Backup API/扫描实现。
- 防复发/未完成：提交不算删除成功，不能重认领原路径新文件；保留持久密钥和逐文件收据，不删除暂存文件掩盖失败。不继承 TrimApiUsers，真实 fnOS 最小组权限、持久目录及生命周期/挂载时序仍需部署授权后验证；每部影片删除事务可能暂时等待其他写入，未宣称无性能代价。无新版本、提交、FPK 或 NAS 操作。详见 docs/releases/1.8.0-controlled-permanent-delete-review.md。

## 2026-10-16 - PERMANENT-DELETE-PREFLIGHT-WRITER-BLOCK

- 授权/范围：仅核实正式 fnOS 权限、审查删除事务和隔离启动条件；大事务机制调整需暂停，禁止正式部署或删除影片。
- 证据：用户 NAS 只读输出确认 UID984/GID901+979（不含992）对三个媒体根可读/遍历/写；原生控制器、cmd及/var/lib均root:root755。新增单项隔离WAL测试1/1通过，文件操作被暂停时另一写入在1092ms后报SQLite Error5，释放后恢复。
- 根因：删除每影片立即写事务包住文件检查、Socket、rename/unlink/fsync，WAL仍只能有一个写者；取消期限不是同步IO硬截止。
- 处理/防复发：只新增验证与核查报告，未改产品代码及WAL/备份/扫描。不能为缩短事务把不可恢复删除放到无保护区间；跨事务引用保护涉及关联写入协调，按本轮规则暂停。实际隔离fnOS新目录/挂载/启停联合验收仍缺，Linux测试不冒充fnOS。
- 状态：BLOCKED，未构建正式发布包、未提交、未部署；原有工作树修改全部保留。详见 docs/releases/1.8.0-permanent-delete-preflight.md。

## 2026-10-16 - PERMANENT-DELETE-CROSS-PHASE-GUARD-DESIGN

- 授权：只处理删除事务并发；用户明确要求不能可靠跨阶段保护时先提供最小设计，较大写入架构调整暂停。
- 新核查证据：NFO、图片和文件整理存在先操作文件后写DB的入口；直接SQL资源写入分散于9个源码文件；删除worker恢复不构成其他worker启动屏障；终态任务清理可以删除失败/取消删除任务。Tasks现有状态及执行器幂等日志不是被所有写入口检查的持久引用保护。
- 根因/处理：只提前提交删除事务会产生共享引用和文件覆盖窗口；仅SQL检查或仅内存锁不足。提出复用Tasks、影片/路径级写入租约、短事务建立保护、事务外原执行器执行、短写入逐文件结果、短事务最终清理及释放保护的最小方案，必须联动写入口、启动恢复和任务清理规则。
- 验证边界：本轮静态核查及设计，不重复已确认的1秒探针Error5实验；没有实现后的通过结果。未修改产品代码、schema、WAL、备份、扫描或Socket，保留全部未提交成果，无NAS操作。
- 状态：依照用户本轮条件暂停较大协调协议实施；BLOCKED/未修复，未打包或部署。详见 docs/releases/1.8.0-permanent-delete-cross-phase-design.md。

## 2026-10-16 - SERVER-DIRECT-DELETE-AUTHORIZED-RW-CHECKPOINT

- 新授权：用户明确撤销Server媒体必须RO要求，允许仅其明确授权的媒体目录RW及Server直接永久删除；仅开发/隔离测试，不改NAS正式权限、挂载或部署。
- 实施：复用现有SafeLocalDelete及Tasks/确认/身份/共享检查，Server按授权根直接删文件；移除本轮尚未部署的独立执行器、Socket/HMAC、专用目录配置及打包项。授权控制器仅把已授权媒体bind渲染/核验为RW，非媒体挂载保护不变。没有新增root、Docker Socket或特权模式。
- 验证：直接文件Linux隔离探针12项通过；Bridge39/39包含1项仍然预期复现Error5的诊断；授权单元44/44；实际本地Docker授权切换/RW核验/隔离文件创建删除/启停及Edge回归通过。不是正式fnOS平台验收。
- 未完成/防复发：移除Socket不消除文件IO长写锁；全入口资源许可、持久保护、先恢复保护再启动worker及任务清理约束尚未接入，不能仅提前提交事务或宣称并发修复。根据本轮条件报告具体阻碍并暂停在检查点，不生成正式包。未修改WAL、Backup API、扫描识别规则，无NAS正式操作，保留其他全部未提交修改。
- 详情：docs/releases/1.8.0-server-direct-delete-checkpoint.md；整体BLOCKED/事务问题未修复。

## 2026-10-16 - DELETE-LOCAL-INTERACTION-ADAPTIVE-REFLOW

- 授权：用户要求删除受理后只移除所选卡片、保留其他 DOM/图片、滚动位置与筛选条件；沿用本轮已批准的本地交互隔离验证。
- 证据/根因：本地浏览器隔离影片墙在稳定分页后提交单部删除，首轮测得删除触发 `MediaCardGrid` 容量重算、额外发起 2 次完整影片查询，并替换未选卡片；删除前后测试页 `scrollY` 有 24px 变动。容器高度在移除卡片后变化，ResizeObserver 的延迟容量更新重新驱动 `load()`。
- 处理：删除局部更新时记录并在提交后同步恢复当前 scrollY；短暂抑制本次删除布局变化触发的容量回算，并清除已有容量 debounce。未改普通分页/筛选、初次布局测量或通用影片墙性能逻辑。
- 验证：Release Web TypeScript/Vite 构建通过；稳定页面基线下隔离单部确认后，所选卡片消失、未选卡片 DOM 保持、额外整页搜索 0、全局刷新事件 0、定向卡片读取 0、scrollY 与基线一致。懒加载图像节点在本次采样中未能稳定取样，未将其作为单独通过结论。此前 10/50 项、数据库写入并发与删除恢复的 Linux 隔离结果仍来自本轮先前已完成测试；此修正未重跑 NAS 隔离环境。
- 未完成/防复发：NAS 隔离 Compose 尚未确认启动；正式发布/提交/部署受源码树差异与 fnOS 手工发布边界限制。验收删除局部更新时需等待页面布局初始请求稳定，分别记录页列表请求、卡片 DOM、滚动及图像节点；按钮响应不能代替后台完成验收。

## 2026-10-18 - FNOS-RELEASE-PREFLIGHT-LAZY-TASK-BUNDLE

- 授权/范围：用户已授权将同步任务积压修复提交为 1.8.5 并本地构建 fnOS 安装包；仅修正最终 FPK 的 Web 分页校验位置，不改任务业务、数据库、媒体数据或 NAS。
- 证据/根因：首次 1.8.5 发布预检在 `FINAL_FPK_WEB_PAGINATED_TASK_API_MISSING` 停止。只读解出最终 FPK 后确认 `TasksPage` 为懒加载 chunk，`tasksPage` 调用存在于 TasksPage/入口 bundle，而 `/api/tasks/page` endpoint 存在于独立 `bridge-*.js` bundle；旧门禁错误地要求 endpoint 与调用名同时位于入口 bundle。
- 处理：分别核验唯一 TasksPage chunk 的 `tasksPage` 调用与唯一 Bridge chunk 的分页 endpoint/方法标记，并继续拒绝入口中的旧 `.tasks(...)` 全量调用。
- 验证：新提交 `c37ef1f4a12e77875979b7ed8f6571aa5c2e19c2` 下重建 Server/Edge、合并 tar 与 FPK；完整最终预检通过，包含 `FINAL_FPK_WEB_TASKS_PAGINATION=PASS`、原生权限/Compose/tar 内容门禁及 fnOS 媒体授权回归。Bridge 767/767、Web 17/17（产品修复提交上的专项回归），Controller 44/44。NAS 未连接。
- 防复发：Web 静态资源预检按 Vite manifest 分包职责验证 route/page 与 shared API chunk，不假设懒加载代码会内联到入口 bundle。

## 2026-10-18 - 1.8.5 SYNC-BACKLOG LOCAL FNOS ARTIFACTS

- 授权/范围：用户授权升至 1.8.5、本地提交并构建 fnOS 安装包；不上传、不连接或部署 NAS，不修改正式任务或媒体数据。
- 发布代码 revision：`c37ef1f4a12e77875979b7ed8f6571aa5c2e19c2`。Server Image ID `sha256:b0cc300f67237133ee7dd874c17ccdd38a0969ce38ef3ad88279225e83db9893`；Remote Edge Image ID `sha256:8918f4003d6408cc624148284c14effeafea7199bea7d7a29bfbeca0d06585f1`；均为 linux/amd64 且 revision 一致。
- 产物：`artifacts/fnos-release-1.8.5/localmediamanager-images-1.8.5.tar`，SHA-256 `548AEC22BDD84D01FFCEDFB5476C043B78874164A99DEF16641A8A7E48B4212A`；`artifacts/fnos-release-1.8.5/localmediamanager-1.8.5.fpk`，SHA-256 `C2C0B4F75478AA4A4967ECD4AD2F85FA3DAF6C1B9FF4EF6DB788043C3F62C607`。桌面副本校验一致。
- 验证：Bridge 767/767、Web 17/17、fnOS controller 44/44；原生隔离 Docker 授权挂载/API/lifecycle 回归及完整 release preflight PASS。fnOS 平台事件及真机安装仍 `NOT_TESTED`。
## 2026-10-18 - ORPHAN-RESOURCE-PAGE-200

- **授权/范围：** 用户明确要求将孤立资源每次可选清理量由 50 提高到 200；仅调整资源列表分页、接口默认分页及上限，不改变清理预览、确认、执行、引用复核或数据。
- **证据/根因：** 1.8.5 源码中页面固定请求 50 项并按 50 分页，接口内部将单页限制为 100；切页还会清空选择，因此一次只能选择当前页 50 项。
- **处理：** 页面与 Bridge 默认页长改为 200，资源列表接口默认值及最大页长同步为 200；清理预览 500 项上限保持不变。
- **验证/待验：** 本地 TypeScript 检查通过；相关 SafeDeleteWorkflowTests 48/48 通过，包含孤立资源扫描、预览、执行与重试；未操作正式数据库、媒体、NAS 或发布产物。回退仅需恢复这四处分页参数，用户数据不受影响。

## 2026-10-18 - JAVBUS-IMAGE-URL-SCHEME-IPX-403

- **授权/范围：** 用户提供 IPX-403 手动同步日志并确认修复；只调整 JavBus 图片地址解析及专项测试，不改元数据合并、批量任务调度、数据库、正式媒体或 Provider 设置。
- **证据/根因：** 日志显示番号识别、JavBus 详情、元数据合并与 NFO 写入成功；Poster 和一张演员头像下载失败，错误为 `The 'file' scheme is not supported`。源码中 JavBus `Absolute` 先按任意绝对 URI 接受图片地址，因此非 HTTP URI 可进入仅支持 HTTP 的图片下载器；在具体现场中 `file:` 是源页面直接给出还是相对地址被解析为文件 URI，日志未包含原始地址，不能进一步断言。
- **处理：** JavBus 所有图片地址先相对于 HTTP(S) 页面 URL 解析，再仅接受 HTTP(S) 结果；相同规则覆盖 Poster、Preview 和演员头像，拒绝显式 `file:` 等协议。
- **验证/待验：** 本地 JavBus Provider/同步解析定向测试 52/52 通过，覆盖根相对 Poster/Preview/演员头像及显式 `file:` 拒绝；`git diff --check` 通过。未连接 NAS、未进行真实数据源下载或重新同步正式影片。若实际页面只提供不可访问的图片地址，仍会报告缺图，需要新的页面证据；回退仅恢复 JavBus 地址解析函数。

## 2026-10-18 - BATCH-SYNC-STATUS-AND-WALL-REFRESH

- **授权/范围：** 用户确认检查并修复影片墙批量同步后仍留在“未刮削”的流程；仅调整批量/筛选入队反馈、任务状态读取和影片墙刷新，不操作正式数据库、媒体或 NAS。
- **证据/根因：** “未刮削”由 `Movies.IsScraped` 或 NFO 文档证据判定，已有图片不能使其变为“已刮削”；批量接口原先按所选影片数量报告“已创建”，即使该影片已有活动任务。页面只在入队时显示提示，没有在任务完成后刷新。单项无效影片还会中断后续批量入队。没有现场正式任务队列数据，无法断言用户此前每次批量任务的最终状态。
- **处理：** 区分新建、复用、跳过和未创建，并逐项继续处理；返回任务 ID，提供只读批量状态接口；影片墙跟踪任务完成并刷新列表，让已成功写入元数据的影片退出“未刮削”筛选。完成带警告的任务计入成功，失败/无结果按失败显示。
- **验证/待验：** 批量入队/跳过/状态与筛选重复入队专项测试 3/3 通过，Web TypeScript 检查通过；未连接正式环境，未验证历史积压任务的完成情况或真实 Provider 可用性。页面关闭后仍可在任务中心查看任务；本次未构建、发布或部署。

## 2026-10-18 - FNOS-LOCAL-PACKAGE-1.8.6

- **授权/范围：** 用户要求完成后提供安装包自行试装；按正式 fnOS 手动安装流程将 `VERSION` 从 1.8.5 递增为 1.8.6，同步 Web、Desktop 版本声明、fnOS manifest 与 Compose 镜像标签，准备 Server/Remote Edge 合并镜像 tar 和 FPK。不连接、上传或部署 NAS，不改正式媒体和数据。
- **版本依据：** 本工作树 `VERSION=1.8.5` 且已有 1.8.5 正式本地产物；1.8.6 是下一个符合三段单数字规则的版本。
- **验证：** 1.8.6 Web Release 构建通过；相关 Bridge Release 测试 117/117 通过，涵盖孤立资源、JavBus 图片和批量同步。最终镜像、tar、FPK 及发布门禁在构建完成后核验，未通过不得交付。
- **防复发：** 安装必须先手动导入同版双镜像 tar，再在应用中心上传 FPK 原地升级；保留旧包和用户数据，不能把本地构建当作 NAS 验收。
- **最终产物：** 发布代码 revision `2746506dd549675cb336122b3d251256ee76ffaa`；Server Image ID `sha256:07865bc487cabd9a6b6045af70156a4f673895d4dff5aec94d177cf94966a6b4`，Edge Image ID `sha256:c4558d6b99b053168b540f5aff8ee7e0872f2ecca6346b5a8431437e88f5bf0d`，均为 linux/amd64 且 OCI revision 一致。合并 tar SHA-256 `192E294454B1D47E374713181F86E8CC68CAC30688B7865A99FB1FA87C099353`；FPK SHA-256 `12911FE5FB13B714BC93A819374D34F3B4ED8BCB44938D4F37D3E0B877F23B2C`。桌面副本校验一致。
- **最终门禁：** 静态 FPK/tar/Compose/版本门禁通过；原生 Controller 44/44。首次隔离 Docker 授权回归在第 9 次 Gateway 重建等待 35 秒超时，保留失败 fixture；Docker 构建负载结束后完整重跑通过，包含全部实际挂载、API、Gateway 重连和数据保留场景。`FNOS_PLATFORM_EVENTS=NOT_TESTED`，真机仍待用户安装。

## 2026-10-18 - TASK-CLEANUP-PROTECTED-ROWS-AND-DIAGNOSTIC-ENTRY

- **授权/范围：** 用户确认移除媒体库页面临时“诊断并扫描（仅本次）”入口，并修复任务中心“清除任务”失效；保留设置页性能诊断基础能力，不操作 NAS、正式数据库、媒体或任务数据。
- **证据/根因：** 批量清理按终态状态直接删除 Tasks；删除保护表对仍需恢复的删除任务使用 `ON DELETE RESTRICT`，任一受保护终态任务即可使整个事务回滚，表现为清理无效。
- **处理：** 清理 SQL 检测 `DeleteProtections` 表并排除仍有保护引用的终态任务，使其他终态任务可在同一事务删除；保留受保护任务及其恢复依据。移除 LibrariesPage 临时诊断入口、轮询提示和导出提示，未删除后端诊断服务或 Settings 诊断入口。
- **验证：** 新增隔离回归覆盖受保护终态任务与普通终态任务混合清理；待专项 Bridge 测试和 Web 构建完成后补充结果。未生成安装包、未部署 NAS。
- **防复发：** 任务清理必须先考虑删除保护和恢复收据，不能让受保护行阻塞无关终态任务；临时诊断 UI 移除时保留共享诊断基础设施。

## 2026-10-18 - WINDOWS-INSTALLER-1.8.7

- **授权/范围：** 用户要求生成本次清理任务修复和临时诊断入口移除的 Windows 安装包；版本从 1.8.6 按项目规则递增为 1.8.7。不连接、不部署 NAS，不修改正式数据。
- **内容：** 同步 VERSION、Web/package、Tauri 与 Cargo 版本入口；打包包含任务清理保护修复和媒体库临时诊断入口移除。
- **验证：** Web production build、Bridge/Migration Release publish、Tauri NSIS x64 bundle 均通过；安装包 SHA-256 以交付消息为准。未执行安装后的用户环境验收。


## 2026-10-18 - TASK-HISTORY-CLEANUP-LATEST-SNAPSHOT

- **授权/范围：** 用户提供五项合并开发任务，并明确确认以现有 1.8.7 工作树为基础；保留主源码目录全部脏内容，不升级版本、不部署 NAS。
- **证据/根因：** 既有清理已排除 DeleteProtections，却仍命中 OrphanResourceScan_KeepLatest；触发器使整批事务回滚。类型筛选逐项请求还会吞掉任意异常并误称受保护。
- **处理：** 共享服务端清理按页面归一状态/类型筛选，跳过实时执行器、删除保护、最新扫描快照、文件整理恢复依赖；单项删除复用同一路径，前端一次请求并刷新数量分页。
- **验证/防复发：** 最终相关 Bridge 58/58、HTTP 3000 条约 0.121 秒、Web build PASS；保留真实迁移触发器和混合恢复依赖回归。不修改性能诊断文件及媒体业务数据。

## 2026-10-18 - TASK-HISTORY-OPENING-CLEANUP

- **授权/根因：** 用户正式废止 30/120 分钟规则；原 DeleteTaskHistory 只按时间隐藏记录。
- **处理：** 删除旧实现和过时测试/空闲过期轮询；每次网页文档打开首次健康连接后异步调用同一 cleanup API，StrictMode 去重，失败显示原因。关闭网页不触发取消或清理，仍运行/恢复的任务保留。
- **验证/防复发：** 58/58 专项及 Web build PASS，旧历史随时间消失的测试改为打开前保持可见；多页面清理事务串行。实际浏览器与 NAS 打开/关闭验收待进行。

## 2026-10-18 - ORPHAN-STALE-IDENTITY-AND-DUPLICATE-OWNER

- **授权/证据：** 用户要求修复资源清理，并补充要求重复提交自动复用或重试旧任务。NAS 逐项日志为身份不匹配及其他任务保护，没有本次权限故障证据。
- **根因/处理：** 原确认直接沿用旧扫描身份；新任务与旧任务恢复保护冲突。未保护资源确认前重新验证引用并读取当前身份；重复操作复用/自动重试原任务、保留原计划和收据、跳过成功项。涉及旧任务的重复选择在单次确认前合并旧任务剩余范围并显示实际数量，不增加二次确认。更新统计与分页，完成后重复请求不建空任务。底层失败带原生调用步骤，未放宽文件身份和权限保护。
- **验证：** 最终 58/58 专项、候选真实 Linux API 三项文件/引用保护/原任务重试/统计通过。1.8.7 基线 Linux 原生卷批量物理删除 200/200、权限专项 3/3。Windows bind 的 rename-staging errno=22 单独记录为本地测试挂载限制，未当作 NAS 根因或降低安全条件。
- **未解决/防复发：** NAS 已有身份冲突须以原计划、当前身份及隔离收据进一步只读核实；自动重试仍可能安全失败，禁止清空保护、替换旧票据或跳过校验。本地结果不代替真机恢复验收。

## 2026-10-18 - TASK-BATCH-CANCEL-ACCEPTANCE

- **证据/根因：** 原批量取消逐项查询、更新和写日志，且同步 Cancel 可以等待注册回调，批量累计开销及回调可拖长请求；未取得 NAS 原请求的完整耗时时序，不能断言其唯一耗时环节。
- **处理：** 单个有条件更新事务持久受理和记录逐项结果，再异步通知现有执行器并观察回调错误；不等待任务结束、不覆盖终态、重复提交幂等；cancel-sync 复用。读取现有执行器状态，取消仍在收尾的任务不可清理。未新增独立服务或重构各业务流程。
- **验证/防复发：** 最终 58/58、98 项真实 HTTP 约 0.135 秒；新增阻塞回调快速受理、收尾前清理保护和 98 项重复取消回归。

## 2026-10-18 - TASK-UI-COMPACT-CONFIRMATION

- **授权/处理：** 按本次明确 UI 要求隐藏侧栏常驻提交哈希，保留动态版本/服务状态和 revision 悬停；孤立资源确认只保留标题、动态总数、不可撤销提示、取消/确认清理，删除明细和勾选。
- **验证/边界：** Web TypeScript/production build PASS；未擅自启动安装版验收、未增版本或构建正式包。完整修改文件、本地测试限制及待验项见 docs/audits/2026-10-18-task-center-orphan-cleanup.md；未连接或部署 NAS。


## 2026-10-18 - RELEASE-1.8.8-AND-CANONICAL-SOURCE

- **授权/范围：** 用户明确要求提供安装包，并用新版本覆盖正式源码目录的 1.5.8，今后从正式源码继续开发。本轮仅发布已完成的任务中心/资源清理修复、同步版本并收拢源码，不继续修改业务。
- **版本/产物：** 1.8.7 已发布，按规则递增一次为 1.8.8，准备 Windows NSIS 与同 revision 的 fnOS Server/Edge 镜像 tar、FPK；不上传、不安装 NAS。
- **旧工作保护：** 正式源码原 HEAD ecd4528；18 个已修改文件及补丁已校验备份，61 个未跟踪根条目将完整移入独立恢复备份。旧源码未提交的性能业务修改不混入新版；两条仍有效的最小测试范围/禁止邻近扩展 Skill 规则保留到新基线。
- **开发入口：** 正式源码固定为 D:/自用软件/源代码目录/本地媒体管理器，新工作分支 development/current；旧构建 worktree 仅保留已有发布历史及临时构建记录。旧分支及恢复备份保留，可恢复旧现场。
- **验证状态：** 上一轮本地专项 58/58、Web build、真实 Linux API 已通过；本轮最终产物校验、revision/版本一致性及发布预检完成后另录结果。NAS 历史身份冲突和真机验收仍待处理，不清空任务恢复依据或正式数据。

- **版本入口复核：** Cargo metadata --no-deps 不更新本包 lock 版本；将 Cargo.lock 中本应用包版本同步为 1.8.8，不调整任何第三方依赖。

- **最终交付证据：** 发布代码 c6a7b53f537052df2a522250998f082900164705；Windows NSIS、FPK、同 revision 的 linux/amd64 Server/Edge 合并 tar 生成并校验。正式源码专项 58/58、Web/Windows Release、隔离 /health=1.8.8、Controller 44/44、真实 Docker 授权/重连/数据保留与最终 FPK/tar 预检 PASS。完整文件哈希和 Image ID 已记录到 docs/releases/1.8.8-local-release.md、CURRENT_STATE.md 引用及交付目录报告。
- **源码归并完成：** development/current 已在正式源码目录启用；18 个已修改文件与 61 个未跟踪根条目完整保留于独立恢复备份，并复核条目存在。源码业务内容与发布代码保持一致；本次后续提交仅补交付记录。未推送、未自动部署/安装，NAS 历史身份冲突及平台验收仍待进行。

## 2026-10-18 - AMANE-INTEGRATION-PHASE-2

- **范围：** 在 1.8.8 基线上新增独立 Amane 配置、Provider 适配和设置卡片，保留 MDC-NG 配置/代码以便回滚；Amane 默认关闭，Token 使用 secret 设置类型且不返回状态详情。
- **接入：** 复用第一阶段 AmaneApiClient 的认证、任务轮询、番号校验和缓存协议，注册到 ProviderManager/Composite 及现有元数据同步上下文；结果仍交给 LMM 原有写入、图片和演员流程。
- **验证：** Bridge `dotnet build` PASS；Web `pnpm build:web` PASS。未连接 NAS，未修改正式数据库、媒体或 Docker 项目；图片认证下载和 NAS 隔离验收仍需后续阶段实机验证。

## 2026-10-18 - AMANE-E2E-ACCEPTANCE

- **真实闭环：** 在独立数据库、隔离媒体和本地 Amane 0.22.0 服务中，以 `FC2-PPV-2802445` 走 LMM 元数据补全执行入口；Amane 请求真实完成，Poster 经 Bearer 认证下载并写入数据库，影片墙返回新的封面地址，重启前数据仍可读取。
- **实际修复：** 发现补全工作流图片下载仍套用 JavBus 选项，Amane 资源收到 401；新增按 Provider 选择图片认证选项，仅向 Amane 同源发送 Bearer，不向第三方图片地址发送 Token。修改 `MetadataCompletionWorkflow.cs`。
- **边界：** 本隔离样本 Amane 没有 Fanart/演员结果，NFO 原有保护保持未改；NAS 隔离部署、25 部完整样本和正式发布仍未验收。

## 2026-10-19 - AMANE-FNOS-ISOLATED-DEPLOY-PREP

- **授权/范围：** 按用户要求只准备可导入 fnOS Docker 的 Amane 独立测试项目；新增 `deploy/amane-fnos-test/` Compose、初始化配置及极简操作说明，不部署 NAS、不修改 LMM 业务源码或版本，不操作正式或旧隔离项目。
- **配置依据：** 固定官方 Amane 0.22.0 多架构 Digest（linux/amd64、linux/arm64）；使用独立项目数据目录 bind volume，自动生成并持久化 API Token；按该镜像 revision 的官方 HotSettings 字段关闭 LLM、超分、自动演员抓取，并限制资源下载与 worker 并发。以目录挂载使 Amane 原子写回 config.toml 正常工作。
- **验证/限制：** 本地 Compose/YAML 与镜像架构检查结果见本轮交付；NAS 当前架构及 18086 端口占用未能核实，部署前需在 fnOS 确认。未连接或修改 NAS。

## 2026-10-19 - AMANE-UNIFIED-OFFLINE-BUNDLE-PREP

- **授权/范围：** 用户要求把 Amane 作为独立容器纳入 LMM 统一离线更新包；更新三份 fnOS Compose 模板、镜像 tar 构建/预检及 Amane 默认持久化、健康检查和日志轮转配置。保留独立容器、MetaTube、正式数据卷和旧删除隔离项目边界；未部署 NAS。
- **固定镜像/通信：** Compose 使用 `ghcr.io/sqzw-x/amane:0.22.0`；构建脚本校验 Amane OCI version/revision 与 linux/amd64，并将第三个镜像加入离线 tar。LMM 与 Amane 通过 Compose DNS 服务名通信，Amane 数据和媒体目录位于 `${TRIM_PKGVAR}` 下的独立目录。
- **验证/限制：** 三份 Compose `config --quiet` 通过；本机独立统一烟测中 LMM 镜像探针通过内部 DNS 访问 Amane，Amane 健康、重启后数据标记保留，测试服务已停止。Bridge Amane/Provider 定向回归 92/92 通过。离线 tar 已生成并执行 `docker image load`，包含 Server、Remote Edge、Amane 三镜像；tar 内容、SHA-256 和 fnOS preflight 通过。fnOS 导入/更新未操作，仍需区分镜像导入与 Compose 项目更新。由于当前 Amane 集成源码尚未形成与新 Server/Edge 镜像一致的正式 revision，未生成新的正式 FPK；现有旧 FPK 不应与本 tar 配套使用。

## 2026-10-19 — 1.8.9 unified offline release build

- Built Server and Remote Edge images tagged `1.8.9` from revision `935e0ac0449ac55d9cee2b3f6a115fa3a3f75adc`; Amane is fixed at `ghcr.io/sqzw-x/amane:0.22.0` (digest `sha256:be072a60d979d656f68555e3034cf4c1a75571e5ab1aeeba8dfc25feb4c6b7f3`).
- Produced fnOS package and three-image offline tar under `artifacts/fnos-release-amane-1.8.9`; release preflight passed, including 44 fnOS controller tests and Amane compose/persistence checks.
- Local isolated Compose upgrade smoke passed with the existing Amane data directory: internal DNS health probe succeeded after restart and the persistence marker remained. Services were stopped afterward; volumes/data were retained.
- Bridge targeted regression: 92/92 passed. No NAS or production deployment was performed.

## 2026-10-19 — MOVIEWALL-PERFORMANCE-DB-INTEGRITY

- **范围：** 按用户授权分析 `performance-diagnostics-2026-10-19T06-05-08-633Z.zip`，修复影片墙首屏并发封面只读连接的缓存竞争，并对可访问的本地部署数据库及历史备份做只读完整性核查；未连接或修改 NAS。
- **证据：** 诊断包记录首次 `PAGE_QUERY` 12,493.94 ms、`DATABASE_TOTAL`/API 约 17.24 s；首屏 CoverResolver 多个 SQLite open/configure 等待约 3.0–3.3 s，且读连接使用 Shared cache。后续分页约 110–134 ms。一次事务 rollback 事件不视为数据库恢复。
- **修复：** `CoverResolver` 的只读连接改用 `SqliteCacheMode.Private`，保留 WAL、事务、表结构、超时和用户数据保护；测试同步更新并清理 Private pooled connection。未增加索引或重构数据库。
- **验证：** Bridge 定向回归 `124/124` 通过，`git diff --check` 通过；本地合成并发连接测试通过，但未在 NAS 或同等规模环境重新生成 after 诊断包，因此真实 12.49–17.25 秒下降尚未确认。
- **数据库只读核查：** 本地部署库完整性 `ok`、WAL 正常，Movies/Favorites/Rated/Actors/关联/Tags/MediaFiles 计数与最近 12 个备份稳定；诊断 `databasePathHash` 与 `/data/data/LocalMediaManager.db` 路径约定一致。没有 restore/recovery/backup overwrite/migration/rebuild 日志证据。诊断样本计数与本地部署库不同，且无法访问正式 NAS 当前库及其可信基线，故不能确认 NAS 正式数据无丢失或排除旧数据回退。

## 2026-10-19 — LMM-1.9.0-RELEASE-CANDIDATE

- **授权/版本：** 用户确认正式 NAS 为 1.8.9，并明确指定构建 1.9.0。已统一 VERSION、Cargo/package/Tauri、fnOS manifest 与 Server/Edge Compose tags；Amane 固定 0.22.0。保留 Amane Provider、设置、认证图片保存及 CoverResolver Private-cache 工作树改动。
- **NAS 数据门禁：** 按 fnOS Skill 使用 trim-cli；默认 profile 无 session，独立 OAuth profile 尚待用户完成授权。未猜测密码或访问业务端点。正式 NAS 数据库路径实际文件、WAL、完整性和备份回退状态仍待只读核查，正式升级安全性不可确认。
- **性能证据：** 相关 Bridge 回归 216/216 通过。提供的 NAS 前测为首个 PAGE_QUERY 12,493.94 ms、DATABASE_TOTAL/API 约 17.24 s、后续页 110–134 ms。4 次本地 50 并发读+writer 合成 A/B 中，Shared/Pool P95 为 1.26–1.70 ms，Private/Pool 为 3.68–60.37 ms；此异构环境不足以断言 NAS 端效果，且 Private 策略在此场景未显示更快。待本地发布包/升级模拟及最终门禁结果补记。

## 2026-10-19 — AMANE-STATUS-BOUND-TO-MDC

- **授权/范围：** 用户要求修复 1.9.0 Amane 设置卡片的错误状态并说明 Token 字段；仅调整 Web 设置卡片，未修改刮削调用、配置存储协议、数据库、NAS 服务或版本号。
- **证据/根因：** NAS 截图显示 Amane 卡片“未检测到 / 未安装”；源码 SettingsPage.tsx 的主状态徽标仍读取旧 MDC-NG 状态，Amane 检测结果只映射为“已认证/版本未知”，因此展示错误且隐藏了认证/接口失败原因。
- **处理：** 移除该卡片对旧 MDC-NG 健康检查的调用，主状态改为使用 Amane API 身份、认证及刮削契约检测结果，细分连接/认证/超时失败并显示安全错误说明；版本从成功检测消息呈现。API Token 输入增加用途提示并阻止浏览器自动填充。
- **验证：** pnpm build:web（含 TypeScript 检查）通过；git diff --check 通过。未部署 NAS，需后续构建并安装包含该修复的新版后做真机界面确认。
- **防复发：** Amane 卡片所有健康/认证提示应只绑定 Amane 检测 API，旧 MDC-NG 配置保留用于兼容但不得参与该卡片状态展示。

## 2026-10-19 — TASK-HISTORY-DISMISS-PROTECTED-DELETE-RECORDS

- **授权/版本：** 用户要求交付可移除 3 条受保护失败任务的新版本；从当前 1.9.0 按项目规则递增为 1.9.1。本地发布，不部署 NAS。
- **证据/根因：** NAS 的删除 API 对 `DeleteResources` 返回 HTTP 409；这些终态任务仍被 `DeleteProtections`、最新 `OrphanResourceScan` 快照或文件恢复日志引用，直接删除 Tasks 会破坏原任务恢复和资源归属依据。
- **处理：** 新增任务历史隐藏表与迁移；安全可删的普通终态任务仍按原逻辑删除。若指定终态任务仍有保护/快照/文件恢复引用，则仅从任务中心列表隐藏，底层 Task、日志、保护收据、计划及快照全部保留。隐藏记录不会重复进入批量清理；不改变媒体资源清理、身份校验、保护释放或重试行为。
- **验证：** 任务历史/受保护任务/最新快照及迁移校验、任务中心并发专项合计 16/16；Web TypeScript/生产构建及 `git diff --check` 通过。发布包、数据库升级和完整发布门禁结果待 1.9.1 构建后补充；未访问或修改 NAS 数据。
- **防复发：** 需要恢复依据的任务提供“仅隐藏历史”路径，绝不通过级联删除或清理保护表来满足任务中心清理。

## 2026-10-20 — AMANE-SYNC-WAIT-BOUND-AND-DIAG

- **授权/范围：** 按用户本轮 Amane 慢同步专项，仅改 Amane Provider/API 任务诊断、本地同步任务的远端 Task ID 续接及首次排队耗时日志；不改版本、Provider 顺序、MetaTube、数据保存/保护逻辑、数据库结构、并发上限或 NAS 正式环境。
- **本地隔离证据：** 复用 `amane-unified-smoke-189-run-amane-1` 独立 Amane 0.22.0 容器和独立 bind 数据目录，真实提交并读取 `259LUXU-714`、`ABP-933`、`ABP-583`。三项均得到匹配番号及 metadata_id，耗时分别约 32.46s、22.55s、8.21s；字段详情均成功。259LUXU-714 的远端 scrape 在任务启动后约 30.51s 完成，主要长尾来自 MGStage 额外截图下载，多条 cap_e 请求出现单次约 10s timeout/retry；ABP-933 的 DMM/JavBus 主资料约 3s 内成功，随后自动 actor-scrape follow-up 运行约 25.28s，Minnano 返回 HTTP 403。Amane `/api/metadata/{id}` 请求约 10–19ms，故本地样本未复现详情端点慢或 LMM 丢弃资料。
- **根因边界：** Provider 的单个候选由 LMM 本地番号生成，过去“候选 1 个”并非 Amane 命中数；此前终态失败/无结果被压成 `详情为空`，没有暴露 Amane TaskId、状态及 outcomes。现有同步执行器生产并发固定为 1，因此单个 Amane 等待会阻塞其后的同步项。NAS 中 259LUXU-714 与 ABP-933 原始任务 ID/outcomes 尚未取得，无法确认 NAS 当时究竟是来源无资料、网络错误还是适配丢弃；fnOS trim-cli 当前 profile 和默认 profile 均返回 `saved session is required`。不得把隔离结果当作 NAS 结论。
- **处理：** 单次 Amane 本地总等待预算采用 `min(用户 TimeoutSeconds, 35s)`，覆盖提交及轮询/详情阶段；35s 高于此前成功样本最大 23.67s，并覆盖本轮有效样本最大 32.46s。超时后不取消 Amane、不重复 POST，TaskId 和番号写入原 Sync `PayloadJson`；同一 LMM 任务重试时先查询同一远端 ID，远端 done/failed 后清除 ID。无法访问的已保存远端 ID 在 HTTP 404 后清除，但当前尝试不自动新提交。
- **诊断：** 清楚标记本地番号候选；记录 POST 耗时、TaskId、恢复同一任务、末次状态、远端创建/开始/结束时间推算出的队列等待与执行时长、客户端轮询/详情阶段和 metadata 详情读取耗时、metadata_id、有效字段数及最多 12 条来源 outcome/reason/HTTP 状态。认证 Token 会脱敏；不记录完整 raw/detail 响应。Sync 首次 Claim 另记录创建至开始的队列等待毫秒数。
- **验证：** Amane Provider/API 与 MetadataSyncWorkflow 定向测试 `100/100` PASS（含超时后 TaskId 持久化续查且 POST 仍为 1 次、空结果回退 MetaTube、首启排队耗时记录）；隔离三样本真实 Amane 运行通过并保留数据，服务已停止；`git diff --check` PASS。最新 259/ABP 样本均低于 35s，因此本地真实运行未观察到该硬上限带来的缩短；对原 NAS 39/75s 的改善上界为由新预算限制到 35s，必须在 NAS 后续任务日志验证，不能称为真机实测。
- **防复发/剩余限制：** 失败、无结果、HTTP 403/526、超时及详情校验失败会保留不同状态/outcome；超时远端任务可在同一同步任务重试时续接，避免再提交重复 POST。生产同步仍为单并发，六分钟旧任务是否排队积压只能由新增 create-to-first-start 日志或 NAS 时间戳查明。未获得 OAuth session，未读取或修改正式 NAS、数据库、媒体、任务和容器；版本号未改。既有删除任务修复未提交改动继续保留。

## 2026-10-20 — DELETE-HISTORY-AND-ORPHAN-SNAPSHOT-FINALIZATION

- **授权/版本：** 按用户要求收尾删除任务专项并将已完成修改统一构建；当前版本 1.9.1，按发布规则目标递增为 1.9.2。仅本地构建，不访问正式 NAS 或清理正式任务。
- **旧测试失败根因：** `LegacyCompletionPart2Tests` 与 `LibraryWorkflowServiceTests` 的手工 fixture 未加载 0027，当前 ProductReader 查询要求 `TaskHistoryDismissals`；不是产品逻辑错误。fixture 现在加载 0027；既有用例保留并执行。
- **孤立扫描根因/处理：** 0026 将 latest `CompletedTaskId` 任务行同时用作快照所有者，并以触发器禁止删除；扫描明细又 `ON DELETE CASCADE`，导致每个成功 `OrphanResourceScan` 都只能隐藏。新增 0028 迁移移除最新扫描任务删除触发器，并将快照明细与任务历史解耦；清理终态扫描任务时仅清空 `LastTaskId`，保留 `CompletedTaskId`、孤立资源和最新快照供页面继续读取。下一次扫描完成时事务化替换旧快照，避免 detached snapshot 无限增长。
- **保护边界：** 真实 `DeleteProtections` 和 `FileOperationJournal` 恢复状态仍阻止对应清理任务物理删除；隐藏任务会在后续清理中重新评估。DeleteMedia 外键异常会报告阻塞表并回滚；共享演员/标签和用户状态保护保持原有语义。历史 NAS 任务 ID、数量和恢复依赖未核查，未批量处理正式记录。
- **验证：** Bridge 全量 `802/802` PASS；其中专项覆盖 migration 0028 完整性/外键、成功扫描任务删除且快照仍可读、旧身份保护、DeleteMedia RESTRICT 错误诊断与解除后重试、受保护历史任务解除依赖后物理清理。发布构建及原地升级隔离验证待本次执行结果补记。NAS 正式历史任务积压仍未核查，不能声称真机已清理。
- **防复发：** 扫描快照作为可替换的当前资源证据保存，不再永久依赖任务历史行；只有真实恢复凭据仍可阻挡删除。迁移保留已存在 RetainedResources、快照和保护数据，不删除文件或放宽身份校验。

## 2026-10-20 — 1.9.2 LOCAL ARTIFACT BUILD AND PREFLIGHT

- **授权/范围：** 按用户要求在本地完成删除任务修复收尾及统一打包；未部署 NAS、未修改正式任务或数据。
- **源码/镜像：** revision `607498580376a829be167da79a0cf0836024e7a4`；Server 与 Remote Edge 均为 `1.9.2 linux/amd64`，OCI revision 一致。Amane 固定 `0.22.0 linux/amd64`。
- **产物：** FPK `artifacts/fnos-release-amane-1.9.2/localmediamanager-1.9.2.fpk`（408,136 bytes，SHA-256 `9611D85AB0A08A1788158083E889BD56643D47DBD2819C422EE750DB5EF4EAFA`）；三镜像 tar `artifacts/fnos-release-amane-1.9.2/localmediamanager-images-1.9.2.tar`（409,335,808 bytes，SHA-256 `6FF561BE4BE9DF6118181CF3C7C6026B6F615B5DBD65A9090ECB4818BD9B215D`）。最终 FPK Compose/native/Web/payload 门禁通过，未嵌入镜像。
- **验证：** Bridge 全量 `802/802`（先前已通过）；发布预检中的 Compose/版本/revision/tar contents/FPK payload 检查通过。fnOS native controller `44/44` 通过。真实 Docker 生命周期回归首次在启动阶段 60 秒超时，重跑后启动及若干授权场景通过，但 Gateway 强制重建再次超过 35 秒；因此 `fnOS media authorization regression` 未完整通过，不能判为发布就绪。失败后的本轮测试容器已清理，未删除 Docker volumes。
- **删除任务结果：** 成功的孤立扫描任务无法删除根因及 migration 0028 修复已由隔离 Bridge 测试验证；NAS 既有任务 ID/恢复依赖未核查，也未清理。
- **防复发/限制：** 不放宽生产重建超时以迁就未通过的本机 Docker 回归。FPK 与镜像 tar 仅为已构建候选，待 Docker 生命周期门禁完整通过后再确认可安装；真实 fnOS/NAS 数据仍待用户手动验收。

## 2026-10-20 — AMANE-ACTOR-PROFILE-AND-DOCKER-LIFECYCLE-RELEASE

- **授权/范围：** 按用户要求完成 Amane 演员补全接入、Docker 生命周期回归和统一发布；仅本地隔离验证，不操作 NAS 正式服务、数据库、媒体或删除隔离项目。由 1.9.2 递增为 1.9.3。
- **处理：** Amane 0.22 演员 API 使用严格姓名/别名匹配、独立 `actor_scrape` 任务和详情读取；接入现有演员来源优先级、字段级补缺、Gender/别名保护、认证头像保存及既有缓存/任务日志。Amane 超时保留远端 Task ID，不重复提交；头像 Bearer 仅发往精确 Amane origin。
- **真实隔离证据：** 独立 Amane 0.22.0 真实搜索 `涼森れむ`，actor-scrape 从 queued/running 到 done，详情返回生日、性别、身高、罩杯、出生地、简介、别名和 3 个头像地址；LMM 隔离库实际合并字段并下载/登记 1 张演员头像。Amane outcomes 记录了 Cloudflare challenge、缓存命中和无结果来源，未把模拟响应计为成功。
- **Docker 证据：** 当前工作树构建的 linux/amd64 Server/Remote Edge 实际运行；fnOS Controller 44/44，Server/Gateway 启停与授权变更、9 次 Gateway 重建、Edge TLS 回连、数据哨兵和其他容器保护均通过。此前历史超时没有足够 daemon 事件证据确认单一根因，本轮未复现产品生命周期故障。
- **自动化验证：** Bridge 805/805、Remote Edge 7/7、Web typecheck/production build、git diff --check 通过；正式 NAS 未访问，fnOS 平台事件仍待用户手动安装后验证。
- **发布门禁：** 1.9.3 FPK、合并 Server/Remote Edge 镜像 tar 和 SHA-256 在构建后补记；Amane 仍为独立 0.22.0 容器，不嵌入 FPK。

## 2026-10-20 — MOVIE-WALL-CONTEXT-RENAME-ENTRY

- **授权与范围：** 按用户要求，在影片墙右键菜单接入单片和批量重命名入口；仅调整 Web 菜单路由与现有批量整理界面启动参数，不改命名模板、识别器、同步、查重、数据库或后端文件操作，不操作 NAS。
- **根因：** 影片详情已有单片重命名 Dry Run/确认流程，批量整理已有同一执行流程，但影片墙的单片右键没有重命名项，批量右键项只显示提示，没有进入现有整理页面。
- **处理：** 单片右键新增“重命名”，位于“同步信息”下方；批量右键将选中 MovieId 带入现有批量整理预览并打开重命名对话框。该页面读取设置中保存的命名模板及分隔符，仍需预览和确认后才创建整理任务；冲突仍禁止执行。
- **身份保护核对：** 现有执行器只更新 MediaFiles 路径/文件名及重命名历史，保留 MovieId、MediaFileId、文件指纹及 Movie.Code；扫描依靠路径、指纹/ManagedFileName 和番号重新关联；同步使用 Movies.Code；查重使用影片番号、规范化路径及文件指纹，LMM 重命名标记参与重复候选保留建议。此次没有改动这些实现。
- **验证：** `pnpm run build:web` 通过；Bridge 定向隔离测试 51/51 通过，覆盖重命名身份历史、番号解析及查重相关回归。无版本号变化，未构建发布包，未进行 NAS 验收。

## 2026-10-20 — UI-PLAYBACK-RATING-AND-WALL-TRANSITIONS

- **授权/范围：** 按用户粘贴的六项功能与 UI 优化任务修改收藏/评分语义、详情页、影片墙翻页和 Web 悬浮播放器；不改正式数据库内容、影片/图片/NFO、旧收藏标签、NAS、发布版本或既有播放器源。此前影片墙重命名入口的工作树修改原样保留。
- **收藏与评分根因/处理：** 收藏读取、计数、过滤、推荐和详情状态此前依据独立 `IsFavorite`；卡片与详情也暴露红色收藏状态和单独切换/批量操作。统一改为 `HasUserRating=1` 且评分 1–5 的有效状态；删除独立收藏 UI 操作/标识，保留收藏导航、旧字段和标签原值。评分新写入限定为 1–5 整数，详情采用乐观反馈并串行保存连续点击，失败回读服务端状态。未转换历史半星或收藏-only 记录。
- **详情页与影片墙：** 文件信息/元数据状态改为响应式并列布局，元数据操作使用描边按钮，危险删除仍为红色文字操作；底部原收藏位改为返回，移除顶部返回。翻页闪烁根因是 `WorkspacePage` 在任意请求 loading 时卸载结果并显示整屏骨架；已有结果时保留原卡片直到新页返回。
- **播放器：** 原 Web 播放器为固定 Dialog。改为可拖动/缩放浮层，关闭时暂停并释放当前视频资源，保留原 HTML 视频源和播放链路；新增持久化偏好、默认模式、方向键步进和窗口 bounds 修正。使用现有 `UserMovieState.LastPositionSeconds` 保存/恢复进度，增加定向 API；悬浮窗偏好走独立保存接口，不校验或覆写 Windows 外部播放器路径。保留原遮罩压暗、阻止背景操作及点击遮罩关闭的 Modal 行为。设置缺失时仅读默认值，只有用户保存后才写入。
- **验证：** Web 生产构建通过；Bridge 定向测试 84/84 通过，覆盖收藏派生与旧字段保持、整星输入校验、设置缺失默认/持久化/路径隔离和进度存储。`git diff --check` 通过。未进行浏览器手动拖放/全屏实机体验、视觉截图比对、NAS 或播放设备验证；未改版本及发布产物。
- **防复发/限制：** 所有收藏读取继续由一个后端派生条件计算；旧记录不批量转换。评分保存队列每片串行，播放器偏好与 Desktop 路径分开持久化，分页请求期间继续显示旧结果。浏览器全屏策略、窗口手感及真机播放进度需用户环境体验确认。

## 2026-10-21 — CUSTOM-TAG-CATEGORIES-AND-RATING-SYNC

- **授权/范围：** 按用户要求完善自定义标签分类、分组选择、分类管理接口及评分与星级标签双向同步；保留此前六项 UI/播放器及影片墙重命名未提交修改，不连接 NAS 正式数据库，不修改正式媒体资源。
- **处理：** 新增 migration `0029_CustomTagCategories.sql`，建立分类、分类顺序和标签排序缓存结构，按既定名称初始化七个分类并将历史用户标签归类；增加分类读取、创建、重命名、上下移动、删除保护、标签移类和普通标签合并接口。普通标签删除改为存在影片关系时拒绝，避免静默解除关系。
- **评分同步：** 个人评分写入、批量评分和影片标签保存均在同一事务中维护五星至一星标签，单片最多一个评分标签；清除评分会移除对应星级标签，历史有效评分在迁移中按半星向上取整后补齐星级关系，刮削来源评分不受影响。
- **界面：** 影片详情标签选择改为分类分组、评分标签互斥、保存时才写入；自定义标签创建要求选择普通分类；“标签管理”入口复用现有标签页面。未新增第二套评分、收藏或后台调度系统。
- **验证：** Bridge `ProductWriterTests` 9/9 通过；Bridge 编译通过；Web typecheck/production build 通过；新鲜隔离数据库 migration 001–029 初始化成功；`git diff --check` 通过。NAS 正式数据库和正式部署未操作。

## 2026-10-21 — CUSTOM-TAG-HISTORY-COMPATIBILITY-ACCEPTANCE

- **历史兼容：** 在隔离历史快照（4,419 部影片）上执行 0023–0029，`integrity_check=ok`、foreign key errors=0；重复执行无待迁移。快照实际为 34 个 `LegacyLabel` 与 2 个 `User` 标签，按既有名称规则归入七类，未将状态标签“已收藏/我的收藏/新加入”混入自定义标签；普通标签关系 3,262 条保持不变，评分关系按有效个人评分补齐并去重。
- **排序与分组：** 普通标签按影片关联数降序、名称稳定排序；评分标签固定五星至一星；`TagSortCache` 按自然日复用，首次访问后生成 35 条缓存。修正历史 `LegacyLabel` 未被分组读取的问题。
- **界面验收：** 隔离浏览器实际打开自定义标签管理和分类管理，分类显示 5/8/4/0/1/7/10 个标签，影片墙显示 2,270 部隔离记录及评分控件；未连接 NAS。播放器拖拽、全屏和评分写入交互仍需用户在隔离环境手动体验。
- **测试：** Bridge 编译 0 警告；ProductWriter 10/10；MigrationChecksum 11/11；Web typecheck/production build；`git diff --check` 通过。全量 Bridge 运行受既有长耗时生命周期用例阻塞，未将其标为通过。
## 2026-10-21 — TAG-PICKER-DETAIL-ACTION-BAR-SPACING

- **授权/范围：** 用户反馈详情页底部返回、播放、同步和翻页按钮被“选择我的标签”弹窗遮挡，授权仅调整该弹窗位置与可用空间；不修改标签数据、评分、播放器业务或 NAS。
- **处理：** `MovieDetailPage.tsx` 将标签弹窗向详情信息区域顶部靠近，并缩短内容高度，为底部固定操作栏预留空间；仍复用原有动态定位、滚动和固定操作按钮。
- **验证：** Web TypeScript 检查与生产构建通过；播放器设置定向测试 5/5 通过。新的 NAS FPK/镜像尚未生成，因本机 Docker Desktop 启动失败。
- **阻碍：** Docker Desktop 后端在启动 Ingest server 时无法重命名 `sailor-ingest.sock`，Linux engine pipe 未建立；未连接或修改 NAS。


## 2026-10-21 — FNOS-1.9.4-LOCAL-PACKAGE-RETRY

- **授权/范围：** 按用户要求重新生成并交付本地 NAS FPK 与合并镜像 tar；不上传、不安装 NAS，不触碰正式数据库或媒体数据。
- **源码与镜像：** 发布快照 revision `1f0ed321863eb9d0fc8d2cb7cdbc2b76d99dd064`；Server/Remote Edge 均为 `linux/amd64`，OCI revision 相同。Server Image ID `sha256:d5a4d186544f72a2f6fb07017282e740076da3d3be6e7c56a0adf38509ad046b`，Edge Image ID `sha256:7e1b0c8e40bc25fc2c0a994943bcbaec5240eec0c1d040740a0af6fbf07d46e1`。
- **产物：** `artifacts/fnos-release-1.9.4/localmediamanager-1.9.4.fpk`（417,296 bytes，SHA-256 `F67FE0079AF8B93E4EFE9251E822F0D7F6EF1A6172A977D9255D22A735159A9E`）；`artifacts/fnos-release-1.9.4/localmediamanager-images-1.9.4.tar`（267,814,400 bytes，SHA-256 `58DB7AEADB6E8B129C41E078B071D0B40806DE784BDC989D8AE089501C11A14C`）。旧 tar 保留为带 `pre-retry` 后缀的归档。
- **验证：** 最终预检确认 FPK 原生权限/控制器、版本化 Web、分页 bundle、Compose、FPK 不含镜像、tar 恰含 Server/Remote Edge 两张镜像；fnOS media authorization regression 首次因 Docker `exec` 操作失败，原环境重跑后通过：原生控制器 44/44、真实隔离 Docker 挂载/API/Gateway 回连、数据与其他容器保留均通过。`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- **限制：** 未进行 NAS 真机验收；首次隔离回归的 Docker 瞬时失败已通过重跑消除，未修改代码或数据。

## 2026-10-21 — UI-DIAGNOSTICS-SORT-AND-METADATA-REPAIR-FOLLOWUP

- **授权/范围：** 按本轮界面与功能问题清单，修复排序方向交互、MetadataRepair 预演历史清理、版本区域字面量换行和共享侧栏高度；不修改正式数据库、媒体资源、评分、收藏、标签或自动化任务中心。
- **处理：** MovieWall 对当前排序项重复点击时循环升降序，并保留原各排序默认方向及稳定 MovieId 次排序；MetadataRepair 的 PreviewReady 任务增加明确的“丢弃预演”路径，只删除任务日志和任务记录，不执行修复；AppShell 移除字面量 `\\n`，并让侧栏保持视口高度。
- **验证：** Web TypeScript 检查通过；Bridge 编译通过；定向测试 11/11 通过；首次测试发现默认排序方向兼容问题后已修正。剩余标签智能提示、完整标签页内联管理及多页面视觉验收仍待继续实现/验证。

## 2026-10-21 — CUSTOM-TAG-INLINE-CATEGORY-FILTER

- **处理：** 自定义标签页改为页面内分类导航和分类管理区域，增加普通标签批量选择、移动分类和现有事务合并入口；评分分类与评分标签仍由后端保护。实体列表接口新增分类筛选参数，分页统计与筛选结果保持一致。
- **范围：** 未修改 NAS、正式数据库、影片资源、评分或标签数据；保留现有未提交修改。

## 2026-10-21 — TAG-SUGGESTIONS-AND-DASHBOARD-FAVORITE-COUNT

- **智能提示：** 详情页标签选择增加只读提示接口，依据同演员、同系列和相同刮削标签的历史个人标签共现；要求至少两部关联影片且达到过半比例，不推荐评分标签，不自动选中或保存。
- **统计口径：** 首页收藏卡片改为与收藏列表相同的有效个人评分口径，包含媒体文件暂时缺失的影片，不修改任何用户数据。
- **布局：** 设置页面主内容和底部操作栏限制在统一内容宽度，避免按钮侵入左侧分类导航区域。
- **验证：** Web production build、Bridge build 通过；NAS 正式环境未连接。

## 2026-10-21 — CUSTOM-TAG-MANAGEMENT-COLUMNS-DRAG-AND-MERGE

- **授权/范围：** 按用户专项整改要求，仅调整自定义标签管理页布局、普通标签选择/拖放、分类拖放排序和紧凑合并弹窗；不连接 NAS、不改影片/评分/收藏/标签关系数据，不改其他页面。
- **根因：** 页面仍使用分类筛选按钮、批量管理模式和大型分类管理区，普通标签点击会导航到影片列表，无法直接跨分类拖放。
- **处理：** 自定义标签页改为非评分分类横向列、普通标签纵向列表；评分分类及五个评分标签仅从该管理页隐藏。标签直接点击多选，编辑/删除操作保留；分类和标签均复用现有持久化接口，新增最小分类目标顺序接口支持拖放排序；合并使用现有事务接口并改为紧凑弹窗。
- **保护：** 评分分类/评分标签仍由后端拒绝移动、删除和合并；影片关联只通过既有事务合并/移动逻辑处理。未执行正式数据库写入。
- **验证：** Web `tsc --noEmit` 通过；Bridge 在独立输出目录编译通过（0 警告、0 错误）；本地隔离 Bridge 已重启加载新代码。浏览器视觉和拖放交互待用户在 `http://127.0.0.1:1423/#/tags/custom` 手动验收。
- **限制：** 当前隔离服务保持运行；NAS 正式环境未连接，未生成安装包或发布产物。

## 2026-10-21 — TAG-NAV-CUSTOM-MANAGEMENT-ENTRY

- **授权/范围：** 按用户要求，仅在左侧主导航「标签」对应的标签浏览页添加现有自定义标签管理页入口；不改标签浏览业务、筛选/排序、标签数据、其他导航页或数据库。
- **证据与根因：** 主导航 `/tags` 使用 `TagCategoriesPage`，此前入口只在 `/tags/movie-tags` 子页，故主导航页面右上角缺少入口。
- **处理：** 在 `TagCategoriesPage` 右上操作组中将「自定义标签管理」放在原刷新按钮左侧，复用 WorkspaceToolbar 按钮规格及既有 `/tags/custom` 页面；页面原有 sessionStorage 浏览状态保存/恢复逻辑保持不变。
- **验证：** `pnpm exec tsc --noEmit` 与 `pnpm run build:web` 均通过；隔离 Web 返回 HTTP 200，Bridge `/health` 为 `ok` 且明确 `dataSeparated=true`，数据库位于隔离验收目录。电脑使用工具两次被地址识别限制/用户 Escape 停止，未执行按钮点击验收；未访问或修改 NAS 正式环境。

## 2026-10-21 — CUSTOM-TAG-DELETE-ERROR-DIALOG

- **授权/范围：** 按用户反馈修正自定义标签管理中删除被保护标签时错误仍显示在页面顶部的问题；仅改删除/分类删除的错误呈现，不改变删除权限、标签关联、评分规则或数据。
- **证据与根因：** 第二轮任务要求删除操作通过明确弹窗反馈。当前标签删除预检失败及分类删除失败都调用页面通用 `setError`，由 `WorkspacePage` 在页面顶部显示 Alert；截图中的“系统标签不能删除”即此路径。
- **处理：** 删除预检拒绝、删除执行失败及分类删除失败现在打开居中反馈弹窗并显示服务端原始原因；已有无关联确认、有影片关联保护及成功后的局部更新逻辑保持原样。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；隔离 Web 返回 HTTP 200，Bridge `/health` 为 `ok` 且 `dataSeparated=true`。未执行真实删除写入，未修改数据库或连接 NAS；实际浏览器点验未完成。

## 2026-10-21 — LEGACY-CUSTOM-TAG-MANAGEMENT-SOURCE-MISMATCH

- **授权/范围：** 按用户指出“系统标签不能删除”的提示不符合实际标签身份，修正自定义标签编辑/删除身份判断；不修改数据库中的标签或影片关系，不改变受保护评分/状态标签规则。
- **根因：** 标签目录与分类服务将 `Source=LegacyLabel` 作为历史用户自定义标签展示、移动和合并；`ProductWriter` 的编辑、删除预检和删除执行却仅接受 `Source=User`，导致历史自定义标签被误报为系统标签。评分标签的 `Source=User` 也需要继续按受保护名称拦截。
- **处理：** 编辑与删除共用用户标签身份判断，允许 `User` 和 `LegacyLabel` 普通标签，拒绝已收藏/我的收藏/新加入及五星至一星等受保护名称。删除仍要求无影片关联，并保留原确认令牌与审计/回滚流程。
- **验证：** 隔离 `ProductWriterTests` 定向运行 2/2 通过，覆盖普通用户标签删除保护、历史 `LegacyLabel` 编辑与删除、有关联时拒删及评分标签仍受保护。新 Bridge 已在预览环境启动，Web HTTP 200、Bridge health `ok`、`dataSeparated=true`；NAS 未连接。

## 2026-10-21 — REMAINING-FIVE-ISSUES-INTEGRATED-PREVIEW

- **授权与范围：** 以用户重新提交的《剩余问题集中修复任务》为准，仅实施统计一致性、只读智能标签提示、排序方向与文件大小排序、设置宽度与保存栏、侧栏显示五项；自动化任务中心不属于本轮。保留所有既有未提交修改。
- **根因与处理：** 首页曾复用资源分析旧范围和启动磁盘缓存，导致影片/播放统计滞后；改为当前只读范围及用户状态统计，并在冷启动分析未完成时刷新基础数量。用户状态变化采用轻量刷新，不触发资源全扫描。MovieWall 修正隐式默认方向并复用重复点击切换，ProductReader 统一大小排序 SQL，按非 Missing 的有效 Video 文件大小汇总，未知大小置后且稳定 MovieId 次排序。智能提示按同演员、系列、刮削标签的历史共现计算，至少两部且比例不低于一半，排除评分/状态及片商/导演，不自动写入或选中。设置主区统一宽度、保存栏位于右侧列内；AppShell 已有修复复用。
- **主要文件：** ProductReader.cs、DashboardSnapshotService.cs、Program.cs、TagCatalogService.cs、MovieWall.tsx、HomePage.tsx、SettingsPage.tsx、bridge.ts；新增/扩展 ProductReaderMovieDataTests、TagSuggestionTests、ProductReaderSmartSearchTests。共享文件由主智能体统一集成，无并行覆盖。
- **验证：** 定向 Bridge 测试 24/24 通过；本轮 Web TypeScript 检查及生产构建通过。最初宽泛 Dashboard 筛选涉及无关 MetadataCompletionWorkflow 测试缺少 movie-number-rules.json，未据此扩大修复，最终明确采用本轮测试筛选。预览占用构建 DLL 曾导致 MSBuild 复制失败，停止已核实的隔离 Bridge 后重跑通过，并恢复运行。
- **实际隔离预览：** Web http://127.0.0.1:1423/ 返回 200，Bridge 47852 health=ok、dataSeparated=true；强制刷新首页 2270 与影片墙 2270 一致，收藏 634 与收藏列表一致，播放过 579 与历史列表一致。浏览器实际首页显示同样数字并确认服务连接。隔离数据库位于 D:\自用软件\tmp\lmm-history-0029-acceptance-20261021-g\data\LocalMediaManager.db。前后端保持运行。
- **边界与待验收：** 未连接 NAS、未更改正式数据库/配置/媒体，未变更本轮版本或打包。桌面宽屏设置布局、提示颜色等视觉体验仍待用户本地预览确认；隔离快照不保证真实媒体和图片可用，不连接正式媒体补齐。防复发：统计以同口径查询验证，启动缓存覆盖单测，构建与运行避免共用被锁输出文件。

## 2026-10-21 — LIST-TOOLBAR-FLOATING-FILTER-LABELS

- **授权/范围：** 用户根据最新截图修正筛选控件视觉要求；仅调整影片墙顶部筛选控件为边框嵌入式标签（Floating Label / Fieldset Legend 风格），保留单行工具栏、搜索宽度、筛选业务和操作按钮。
- **处理：** `MovieWall.tsx` 的评分、资料状态、图片、媒体库和排序控件在边框线上显示对应标签，控件值与下拉箭头保持垂直居中；排序仍保留方向箭头和文件大小选项。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；隔离 Web `http://127.0.0.1:1423/` 与 Bridge `http://127.0.0.1:47852/health` 均返回 200。未连接 NAS、未写入数据库或媒体资源。
- **待验：** 浏览器 CDP 在热更新后出现超时，嵌入式标签的最终视觉效果及 1600×900、2560×1440 两种视口仍需用户在本地预览确认。

## 2026-10-21 — LIST-TOOLBAR-FILTER-LEGENDS-COMPLETE

- **补充处理：** 演员与标签列表的媒体库/排序控件也统一为边框嵌入式标签，并统一 40px 控件高度；影片墙五项筛选已使用相同样式。共享 `WorkspacePage` 仍保持单行、84px 工具栏、280–380px 弹性搜索框和完整操作按钮。
- **实际检查：** 隔离预览 `#/media`、`#/actors`、`#/tags` 页面可打开；影片墙和演员页无第二排工具栏，筛选标签与值可见，按钮保持同一工具栏。标签页的管理入口与刷新入口仍保留在同一操作组。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；隔离 Web/Bridge 保持运行。当前扩展浏览器可视区域较窄，截图出现横向滚动条，不能替代 1600×900 与 2560×1440 的完整桌面视口验收，需用户在目标分辨率确认最终无溢出。

## 2026-10-21 — LIST-TOOLBAR-FILTER-WIDTH

- **处理：** 按用户最新截图放宽影片墙筛选控件：评分 126px、资料状态 132px、图片 126px、媒体库 142px、排序 132px；保留嵌入式标签、40px 高度、单行布局和原有下拉逻辑。
- **验证：** `pnpm exec tsc --noEmit` 通过；未修改数据库、媒体资源或 NAS 环境。Web 预览热更新继续使用隔离 Bridge。

## 2026-10-21 — ALL-FILTER-BARS-WIDTH-ALIGNMENT

- **授权/范围：** 用户确认将筛选栏宽度统一调整；仅处理列表筛选控件的尺寸和标签视觉，不改筛选业务、查询、排序或数据。
- **处理：** 共享 `FilterBar` 对其下拉控件统一设置至少 126px、40px 高度及按钮高度；影片墙、演员、标签页继续使用各自已确认的嵌入式标签和明确宽度。任务、查重、整理、数据中心等复用 FilterBar 的页面同步获得统一基线。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；未连接 NAS、未修改数据库或媒体资源。

## 2026-10-21 — LIST-TOOLBAR-70PX-TEXT-DIRECTIONS

- **用户确认调整：** 共享单行列表顶部最小高度改为 70px；筛选控件去掉下拉 V；资料状态“全部”改为“全部数据”；排序方向由箭头改为“正序/倒序”。
- **验证：** `pnpm run build:web`（含 TypeScript）通过；未连接 NAS，未修改数据库或媒体资源。

## 2026-10-21 — ADDITIONAL-PAGE-TOP-ALIGNMENT

- **范围：** 按用户提供的媒体库、任务中心、AI Provider、孤立资源、数据中心、智能整理截图核对顶部布局。
- **处理：** 共享 `WorkspacePage` 的普通顶部卡片补齐 70px 最小高度、统一按钮最小高度和单行对齐约束；公共 `FilterBar` 已统一下拉宽度/高度。保留各页面原有统计、筛选、操作和导航逻辑。
- **验证：** TypeScript 与 Web 构建通过；未连接 NAS 或修改正式数据。宽屏真实截图仍需用户在 1600×900/2560×1440 本地预览确认。

## 2026-10-21 — FULL-TOP-TOOLBAR-AUDIT

- **静态核对范围：** 逐项检查所有 `WorkspacePage` 页面及公共 `FilterBar`，覆盖影片墙/搜索/收藏/最近播放、演员/标签、媒体库、任务中心、AI Provider、孤立资源、数据中心、智能整理、查重/重复整理、诊断/维护、元数据、插件、占位页和设置入口。
- **结论：** 共享顶部普通卡片已统一 70px 最小高度和按钮对齐；单行列表页使用 `listToolbar`；公共筛选栏统一 40px 控件与最小宽度。未发现仍绕过共享顶部组件的业务页面工具栏；设置页内部 sticky 导航和保存栏属于独立设置布局，不纳入列表顶部规范。
- **边界：** 未连接 NAS、未修改数据库/媒体；宽屏最终视觉仍需本地浏览器在目标分辨率确认。

## 2026-10-21 — LIBRARIES-HEADER-FULL-WIDTH

- **授权/范围：** 用户要求修复媒体库页面顶部容器与下方列表宽度不一致；仅处理顶部布局宽度。
- **根因：** `WorkspacePage` 普通头部默认使用 `maxWidth: 1446px` 与 `margin: auto`，媒体库在宽屏下因此被居中限宽。
- **处理：** 新增 `headerMaxWidth={false}` 语义，仅媒体库页面解除顶部 `max-width` 和居中约束；保留 `width: 100%`、内边距、圆角、统计卡片均分、标题/按钮对齐及其他页面默认限制。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；未连接 NAS、未修改数据库或媒体资源。

## 2026-10-21 — ALL-PAGE-HEADER-FULL-WIDTH

- **授权/范围：** 用户确认媒体库之外的截图页面也采用同一顶部宽度规则，设置页明确排除。
- **处理：** `WorkspacePage` 普通顶部和其公共筛选栏默认取消 1446px 最大宽度/居中约束，改为跟随右侧主内容区域 100% 宽度；设置页三个加载分支明确保留 `headerMaxWidth={1446}`。列表单行工具栏原本已是 100%，继续保持。
- **覆盖：** 任务中心、AI Provider、孤立资源、数据中心、智能整理、查重、重复整理、诊断、维护、元数据、插件及其他普通工作区页面。
- **验证：** TypeScript 与 Web 生产构建通过；未连接 NAS、未修改数据库或媒体资源。
## 2026-10-21 — SETTINGS-CONTENT-LEFT-ALIGN-BACKGROUND

- **授权/范围：** 用户要求仅调整设置页布局与背景：设置详情左对齐、保留表单合理宽度，并让右侧背景自然延展；不修改设置业务、数据库、NAS 或其他页面。
- **根因：** 设置内容网格仍使用 `maxWidth: 1446px` 与居中约束，详情列未明确左对齐，导致宽屏下设置区整体居中且右侧出现背景断层。
- **处理：** 移除设置内容网格的固定最大宽度和居中约束；详情外层铺满右侧可用区域并使用主题背景，内部设置表单继续限制为 1200px 且左对齐；Remote 恢复分支同步明确左对齐。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过。未连接 NAS、未修改数据库、设置数据、媒体资源或其他业务逻辑。目标分辨率和深浅主题的最终视觉仍需用户在本地预览确认。

## 2026-10-21 — SETTINGS-HEADER-LEFT-ALIGN

- **授权/范围：** 用户补充要求设置页顶部标题卡片左对齐，并与下方设置工作区保持同一主内容宽度。
- **处理：** 设置页三个加载分支的 `WorkspacePage` 顶部容器改为跟随主内容区域宽度，取消原 1446px 居中限制；设置项、保存逻辑、数据库和其他页面不变。
- **验证：** 待本地浏览器确认顶部与下方设置区域的左右边界及深浅主题表现；未连接 NAS、未修改正式数据。

## 2026-10-21 — SETTINGS-HEADER-DETAIL-COLUMN-ALIGNMENT

- **授权/范围：** 用户进一步明确顶部标题卡片应与红框所示的下方设置详情列同宽、同左右边界；不改变设置分类导航或设置业务。
- **处理：** 为共享 `WorkspacePage` 增加可选顶部样式入口，仅设置页使用；顶部卡片在大屏下避开 230px 分类栏并保留 16px 间距，宽度与详情列一致，小屏恢复全宽。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；未连接 NAS、未修改数据库或正式用户数据。

## 2026-10-21 — SETTINGS-HEADER-FULL-WORKSPACE-ALIGNMENT

- **授权/范围：** 用户以最新截图明确顶部标题区域应覆盖设置页下方完整工作区（分类栏与详情区），按红框范围呈现。
- **处理：** 撤销仅针对详情列的顶部缩进，设置页标题卡片恢复主内容区域 `width: 100%` 左右对齐；未保留未使用的共享样式扩展。
- **验证：** 待本地浏览器确认与红框示意一致；未连接 NAS、未修改数据库或设置业务。

## 2026-10-21 — SETTINGS-HEADER-ASYMMETRIC-WORKSPACE-BOUNDARY

- **授权/范围：** 用户进一步明确顶部标题卡片左边沿整个设置工作区，右边只到下方详情卡片的右边界。
- **处理：** `WorkspacePage` 增加可选顶部左对齐方式；设置页使用 1446px（230px 分类栏 + 16px 间距 + 1200px 详情区）并左对齐，窄窗口仍按可用宽度收缩。其他页面保持原有居中行为。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；未连接 NAS、未修改数据库或设置业务。

## 2026-10-21 — SETTINGS-NAVIGATION-FULL-HEIGHT

- **授权/范围：** 用户确认左侧设置导航应与右侧详情区保持相同总高度，底部对齐到保存栏区域。
- **处理：** 设置页网格改为纵向拉伸，左侧导航面板使用整行高度并保持原菜单、选中状态和大屏 sticky 行为；未修改详情内容或设置业务。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 通过；未连接 NAS、未修改数据库或正式用户数据。

## 2026-10-21 — RENAME-RULE-CHINESE-DISPLAY-AND-SELECTION

- **授权/范围：** 用户要求重命名规则输入框将 `{VID}`、`{Label}`、`{ActorNames}` 等内部代码显示为中文名称，并让底部规则按钮反映已选状态。
- **处理：** 输入框显示中文映射，保存和预览仍使用原始 token；规则按钮按 token 是否存在显示蓝色选中样式，未选中保持默认样式。点击按钮继续追加原始 token。
- **补充：** 相邻 token 的可视化显示使用当前“信息分隔符”（例如“识别码 + 标签 + 演员”），不改变底层模板保存格式。
- **验证：** `pnpm exec tsc --noEmit` 通过；未修改重命名执行器、媒体文件、数据库或 NAS。

## 2026-10-21 — RENAME-RULE-PREVIEW-SEPARATOR-CONSISTENCY

- **授权/范围：** 用户反馈重命名规则中文显示与改名预览不一致。
- **处理：** 预览计算与规则显示共用相邻 token 的隐式信息分隔符逻辑；例如显示为“识别码 + 标签 + 演员”时，预览同步呈现对应分隔符。底层 token 和重命名业务流程保持不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改媒体文件、数据库或 NAS。

## 2026-10-21 — MEDIA-STORAGE-DIRECTORY-GRID

- **授权/范围：** 用户要求资源目录结构中的 8 个目录输入框在大屏下每行 4 个、共 2 行。
- **处理：** `MediaStorageSection` 将目录字段改为响应式网格：大屏 4 列、中屏 2 列、小屏 1 列；字段内容、保存逻辑和路径校验不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SHORTCUT-GRID

- **授权/范围：** 用户要求快捷键说明卡片改为每行左右各一个，并去除单列排列造成的空白。
- **处理：** `ShortcutSection` 改为响应式两列网格；大屏两列、小屏一列，奇数项最后一张横跨整行，避免空白卡位。快捷键内容、开关和恢复默认逻辑不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-WORKSPACE-BACKGROUND-CONSISTENCY

- **授权/范围：** 用户要求设置页右侧空白区域与设置工作区使用一致的主题背景色。
- **处理：** 为 `WorkspacePage` 增加可选页面背景模式，仅设置页启用 `background.paper` 并覆盖完整视口高度；其他页面继续使用原默认背景。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改设置业务、数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-WORKSPACE-BACKGROUND-FIX

- **授权/范围：** 用户反馈设置页右侧仍有一块与工作区不同的灰色区域。
- **根因：** 设置详情外层容器仍使用 `background.default`，形成独立灰色圆角区域，覆盖了页面背景统一效果。
- **处理：** 设置详情外层改用主题 `background.paper`，与设置工作区保持一致；其他页面和设置业务不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-OUTER-MAIN-BACKGROUND

- **授权/范围：** 用户反馈设置页顶部和左侧仍有默认背景色条，与设置工作区颜色不一致。
- **根因：** `AppShell` 主内容区保留默认背景，设置页自身背景只覆盖了内容节点，主区内边距因此显示出颜色条。
- **处理：** 仅当当前路由为设置页时，将 `main` 外层背景同步为主题 `background.paper`；保留主内容内边距，其他路由不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SCREENSHOT-ROW-LAYOUT

- **授权/范围：** 用户要求仅将本轮截图对应的设置分类统一为“左侧功能名称与说明、右侧开关/下拉/输入”的行式布局，未截图分类保持不变。
- **处理：** 新增设置行布局组件并应用于系统、同步行为、外观、AI/封面生成、播放器、搜索与筛选、媒体资源存储、自动备份、个人数据保护、性能诊断、日志清理和重命名基础选项；保留原控件、状态和保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。
- **限制：** 仅完成截图涉及的分类行式整理，未截图的设置分类未作布局改动。

## 2026-10-21 — RENAME-RULE-CONTROL-SINGLE-ROW

- **授权/范围：** 用户要求重命名规则、信息分隔符、标签/演员/类别分隔符三个控件同一行显示。
- **处理：** 重命名规则区改为响应式三列：规则输入占较宽列，两个分隔符选择各占一列；窄屏自动堆叠。内部字段和保存逻辑不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — REMOVE-REDUNDANT-FNOS-STORAGE-ROW

- **授权/范围：** 用户确认设置页中的 fnOS 应用存储状态展示及“打开 fnOS 应用设置”按钮没有实际作用，要求删除。
- **处理：** 移除该状态行和按钮，保留媒体资源存储安全提示；未修改 fnOS 存储管理、数据库、媒体资源或 NAS。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过。

## 2026-10-21 — REMOVE-FNOS-AUTH-DIAGNOSTICS-ROW

- **授权/范围：** 用户确认设置页中的「fnOS 授权目录」检查区域没有实际作用，要求删除。
- **处理：** 移除该区域及「检查 fnOS 授权目录」按钮，同时移除其设置页诊断入口；未修改 fnOS 权限机制、数据库、媒体资源或 NAS。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过。

## 2026-10-21 — SETTINGS-SHORTCUT-DANGEROUS-DELETE-WIDTH

- **授权/范围：** 用户要求「危险删除」快捷键卡片与「清空搜索」保持相同的半宽布局。
- **处理：** 取消快捷键列表最后一项横跨整行的样式，恢复统一两列排列；快捷键行为和设置逻辑不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MOVIEWALL-OPTION-SELECTED-STYLE

- **授权/范围：** 用户提供参考图，要求影片卡片大小/海报方向选项采用蓝色选中状态与灰色未选中轨道，不再整张卡片填充蓝色。
- **处理：** 选中项改为蓝色边框、蓝色标题和蓝色预览轨道；卡片背景保持主题底色，未选中项保留默认边框与灰色轨道。点击和保存逻辑不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLUGIN-CENTER-ROW-LAYOUT

- **授权/范围：** 用户确认采用参考图的紧凑行式布局改造插件中心。
- **处理：** Amane、MetaTube、JavBus 和 FFmpeg 改为统一插件行；左侧显示名称与说明，右侧显示状态、启停开关和操作按钮，配置内容按需展开。保留原有检测、测试、配置、下载和打开目录逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-WORKSPACE-WIDTH-900

- **授权/范围：** 用户要求设置页工作区宽度调整为 900px。
- **处理：** 设置页标题区域、详情工作区、加载/错误状态和底部保存栏统一使用 900px 最大宽度；背景、左侧分类导航及其他页面不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLUGIN-CONFIG-DIALOG

- **授权/范围：** 用户要求插件设置使用统一尺寸弹出窗口，并将 JavBus 的「网络配置」「打开网站」收进设置区域。
- **处理：** Amane、MetaTube、JavBus 的「设置」统一使用 `fullWidth`、`md` 最大宽度的弹窗；JavBus 两个按钮移入设置内容区。FFmpeg 保留原有统一弹窗设置入口。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLUGIN-DIALOG-LEFT-ALIGN

- **授权/范围：** 用户要求插件设置弹窗向左对齐到设置工作区边界。
- **处理：** 统一插件设置弹窗改为左侧起始布局，保留固定 `md` 宽度和响应式边距；清理 JavBus 设置区域中的异常换行文本。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-METATUBE-SERVICE-IN-DIALOG

- **授权/范围：** 用户要求 MetaTube 的「打开服务」也收进设置弹窗。
- **处理：** 移除插件行顶部的「打开服务」，并在 MetaTube 设置弹窗内保留该操作；刷新检测、测试刮削和启用开关不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLUGIN-DIALOG-PANEL-ALIGNMENT

- **授权/范围：** 用户明确说明弹窗应对齐设置分组卡片（设置面板）的左边界，而不是应用主导航边界。
- **处理：** 插件设置弹窗按主内容工作区起点定位，并限制在右侧工作区内；统一弹窗宽度与响应式边距。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLUGIN-DIALOG-SECTION-ALIGNMENT

- **授权/范围：** 用户进一步明确弹窗左边界应对齐「插件中心」设置分组卡片，而不是应用导航或主内容外层。
- **处理：** 大屏下加入设置页内部分类栏宽度和间距计算，使弹窗左边与插件中心卡片一致；弹窗上下继续保持垂直居中，小屏保留主内容起点对齐。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MEDIA-PATH-LABEL-CLEANUP

- **授权/范围：** 用户指出 MDC-NG 已不存在，要求移除设置页中的过时描述。
- **处理：** 将相关标题和说明改为通用「媒体路径 / 媒体路径映射」，明确当前版本不依赖 MDC-NG；路径配置逻辑不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-HEADER-FULL-WIDTH-ALIGNMENT

- **授权/范围：** 用户反馈设置页顶部标题卡右侧少了一截，需要与下方分类栏和详情区整体对齐。
- **处理：** 顶部设置标题区域恢复为 1146px 总宽度（230px 分类栏 + 16px 间距 + 900px 详情区），详情工作区仍保持 900px。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-TOGGLE-RIGHT-ALIGNMENT

- **授权/范围：** 用户建议设置行中的开关统一靠右显示。
- **处理：** `SettingRow` 对开关控件启用右对齐；输入框、下拉框和其他控件保持原有宽度与布局。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-CHOICE-DUPLICATE-LABEL-CLEANUP

- **授权/范围：** 用户要求移除影片卡片大小和海报方向滑块下方重复的选项文字。
- **处理：** 删除滑块下方第二行标签，保留滑块内部选项文字和选中状态。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SEGMENTED-CONTROLS

- **授权/范围：** 用户要求截图中红框的下拉选择改成图示的分段控件，并增加滑动切换效果。
- **处理：** 展示墙图片来源、详情页图片来源、默认视图、封面裁切和 AI 检查范围改为统一分段选择器；蓝色滑块使用平移动画，数字输入框保持原样。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-THEME-SEGMENTED-CONTROL

- **授权/范围：** 用户截图确认浅色 / 深色主题切换也采用分段选择器和滑动效果。
- **处理：** 外观主题切换改为带太阳/月亮图标的分段控件，保留即时预览和保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-CONCURRENCY-SEGMENTED-CONTROL

- **授权/范围：** 用户要求后台并发数 1-4 改为四段选择器。
- **处理：** 将后台并发数输入改为 1、2、3、4 四段选择器，保留原数值保存逻辑和启用条件。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLAYBACK-MODE-SEGMENTED-CONTROL

- **授权/范围：** 用户要求将默认播放模式的下拉框改为与其他设置一致的分段选择器。
- **处理：** 将「悬浮窗口 / 全屏播放」改为带蓝色滑块动画的分段选择器，保留原有播放模式保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SEEK-SEGMENTED-CONTROLS

- **授权/范围：** 用户要求快进、快退秒数改为固定选项选择。
- **处理：** 快进提供 5、10、20、30、60 秒；快退提供 3、5、10、20、30 秒，均使用带滑动动画的分段选择器并保留原保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-BACKUP-SEGMENTED-CONTROLS

- **授权/范围：** 用户要求备份频率和备份保留数量改为分段选择器。
- **处理：** 备份频率提供每天、每 3 天、每 7 天；保留数量提供 5、10、20，均使用带滑动动画的分段选择器并保留原保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-CLOSE-BEHAVIOR-SEGMENTED-CONTROL

- **授权/范围：** 用户要求「关闭主窗口时」的下拉选择改为分段选择器。
- **处理：** 将「退出应用 / 最小化到托盘」改为带滑动动画的分段选择器，保留原有窗口关闭行为保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-LANGUAGE-SEGMENTED-CONTROL

- **授权/范围：** 用户要求「应用语言」下拉选择改为分段选择器。
- **处理：** 将「跟随系统 / 简体中文」改为带滑动动画的分段选择器，保留原有语言保存逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SEGMENTED-CONTROL-SIZE-CLEANUP

- **授权/范围：** 用户确认分段选择器方案并要求主题、检查范围、后台并发数统一为 220px，去除控件上方重复标题。
- **处理：** 三项控件统一宽度为 220px（窄屏自适应），仅保留设置行左侧名称与说明，滑块与保存逻辑不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MOVIEWALL-CHOICE-ROWS

- **授权/范围：** 用户要求影片墙四项显示选择改为四行，仅保留右侧分段选择器文字。
- **处理：** 影片墙显示选项改为四行右对齐布局，隐藏左侧说明和控件上方标题，分段选择器统一 220px；AI 设置保存按钮同步右对齐并统一 220px。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MOVIEWALL-CHOICE-SLIDER-ANIMATION

- **授权/范围：** 用户反馈影片墙显示选择仍为旧的静态按钮背景，要求补齐滑动动画。
- **处理：** 影片墙四项选择统一复用 `SegmentedControl`，滑块按选项位置平移动画，宽度保持 220px，隐藏额外标题。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MOVIEWALL-CHOICE-LABEL-ROWS

- **授权/范围：** 用户进一步确认影片墙四项应为左侧功能名称、右侧 220px 分段滑块的四行格式。
- **处理：** 恢复四项左侧功能名称和说明，右侧统一 220px 分段选择器；控件上方不重复显示标题，保留滑块动画。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MOVIEWALL-ALL-CHOICE-ROWS

- **授权/范围：** 用户反馈图片来源、默认视图、封面裁切仍为三列布局，要求四项统一为左名称、右 220px 滑块。
- **处理：** 四项影片墙选择全部改为统一四行布局，右侧复用带动画的分段选择器；不重复显示控件上方标题。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-MOVIEWALL-CHOICE-DESCRIPTIONS

- **授权/范围：** 用户要求四项影片墙设置左侧补充功能说明，并将「智能识别」文案改为「智能」。
- **处理：** 为图片来源、默认视图和封面裁切补充简短说明；封面裁切选项改为「智能 / 居左 / 居中 / 居右」。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SEGMENTED-DESCRIPTION-AUDIT

- **授权/范围：** 用户要求核对其他分段选择设置，补齐缺少的左侧说明并修正显示文案。
- **处理：** 为默认播放模式、快进、快退、备份频率、保留数量和 AI 检查范围补充说明；统一右侧 220px 控件并移除重复上方标题，保留「智能」文案。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLAYBACK-RESET-BUTTON-ALIGNMENT

- **授权/范围：** 用户要求播放器设置中的恢复默认布局／设置按钮移动到右侧。
- **处理：** 按统一操作控件规则右对齐并固定为 220px 宽度，按钮行为不变。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-PLUGIN-DIALOG-CLOSED-BY-DEFAULT

- **授权/范围：** 用户反馈进入插件中心时 Amane 设置弹窗会自动打开。
- **处理：** 将插件设置展开状态初始值改为空，进入插件中心默认不打开任何插件设置；点击各自「设置」按钮仍可正常打开。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SHORTCUT-BADGE-WIDTH

- **授权/范围：** 用户要求快捷键显示外框按最长快捷键统一宽度。
- **处理：** 快捷键卡片中的按键标识区域在桌面端统一为 96px，以 `Ctrl+G / Ctrl+F` 的最长内容为基准；小屏保持自适应。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-AI-SECTION-COMPACT

- **授权/范围：** 用户要求压缩 AI／封面生成区域、减少内部卡片层级和间距，并移除重复的独立保存按钮。
- **处理：** AI 区域改为影片墙显示分组内的二级标题加分隔线；开关和选项间距收紧；将 AI 设置纳入设置页底部统一保存流程，移除独立「保存 AI／封面生成设置」按钮。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-ROW-SPACING-CONSISTENCY

- **授权/范围：** 用户要求检查其他设置界面，减少多层卡片观感并统一设置行间距。
- **处理：** 保持各独立功能分组边界不变，统一 `SettingRow` 的垂直内边距为 0.5；AI 区域继续使用二级标题和分隔线，不再嵌套大卡片。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-RENAME-SEPARATOR-UNIFICATION

- **授权/范围：** 用户要求重命名规则中的信息分隔符与标签／演员／类别分隔符合并为一个右侧分段选择器。
- **处理：** 合并为「分隔符」设置行，选项为加号、减号、空格；选择后同时写入两个原有分隔符字段，保留重命名规则和预览逻辑。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — SETTINGS-SHORTCUTS-SIMPLIFIED

- **授权/范围：** 用户要求快捷键按键外框统一为最长快捷键宽度，并移除全局快捷键开关及底部恢复提示。
- **处理：** 所有快捷键标识统一为 64px 外框并居中；快捷键页面改为默认开启说明，删除开关、恢复默认按钮和焦点保护提示行。
- **验证：** `pnpm run build:web`（含 TypeScript 检查）通过；未修改数据库、媒体资源或 NAS。

## 2026-10-21 — 自动化开发任务 1：统一调度器与基础架构

- 用户授权：开始实施自动化开发任务 1；本轮不发布、不打包、不部署 NAS。
- 新增 `backend/LocalMediaManager.Migration/migrations/0030_AutomationPlans.sql`，建立持久化计划、执行记录和计划租约，写入五个默认关闭的内置计划，并保护内置计划不可删除或降级。
- 新增 `backend/LocalMediaManager.Bridge/AutomationSchedulerCore.cs`，提供计划到期判断、UTC/本地时间和 DST 转换、OccurrenceKey 幂等、租约判定及最多 3 次额外重试规则。
- 新增 `backend/LocalMediaManager.Bridge/AutomationPlanStore.cs` 与 `UnifiedAutomationScheduler.cs`，接入计划读取、显式启停、租约、执行记录及可注册任务处理器的统一调度壳；业务处理器将在后续任务接入。
- `Program.cs` 新增自动化计划服务注册和计划读取/启停 API；未自动启用任何内置计划。
- `LocalMediaManager.Bridge.Tests.csproj` 纳入 0030 迁移；新增隔离契约测试覆盖内置计划、约束、租约、计划读取和显式启用。
- 验证：Bridge 构建通过（保留既有 TagCatalogService nullable 警告）；AutomationSchedulerContractTests 4/4 通过；隔离迁移完整性通过、外键检查为 0。
- 未完成：扫描、同步、备份、清理等业务处理器尚未接入本调度器，留待后续自动化任务；未连接或修改 NAS。

## 2026-10-21 — 自动化任务 1 基础架构修正：四项顶层计划与扫描子调度

- 用户授权：取消统一失败任务自动重试，仅修正任务 1 基础架构；不执行任务 2～8、不打包、不部署 NAS。
- 0030 仍为未跟踪、未发布迁移；只读扫描未发现正式或隔离数据库已应用 0030，因此按迁移规范直接修正当前文件。
- 顶层内置计划从五项调整为四项：媒体库自动扫描、元数据自动同步、数据库自动备份、自动清理；所有计划及子调度默认关闭。
- 新增 `AutomationPlanSchedules`，将增量扫描和全库扫描归入 `library_scan`，分别保存启停、周期、时间、下次运行、状态和幂等键；全库扫描在同范围调度中优先于增量扫描。
- 执行记录和租约改为子调度粒度，并关联 `PlanId`、`ScheduleId`、`ScheduleKey`、`OccurrenceKey`。
- 移除任务 1 新增的统一失败重试计算、`RetryLimit` 计划契约和默认三次额外重试；保留既有业务重试、Provider 网络重试、SQLite 有界重试及任务中心手动重试。
- `AutomationPlanStore` 和 `Program.cs` 补齐子调度读取/保存、独立启停、下次运行初始化和执行记录查询 API；未注册业务处理器时调度器不执行实际任务。
- 定向验证：Bridge 测试项目构建通过；自动化契约与迁移校验测试 14/14 通过；既有 TagCatalogService nullable 警告仍存在；未连接 NAS。

## 2026-10-21 — 自动化任务 3：元数据自动同步处理器适配器

- 用户授权：仅接入元数据自动同步计划的现有任务队列；不修改共享调度器、Program.cs、数据库迁移或设置界面，不连接 NAS。
- 新增 `MetadataSyncAutomationHandler`，绑定 `metadata_sync/default` 子调度，复用 `MetadataSyncExecutor.EnqueueLibraryAsync`；该入口使用既有 `overwrite=false` 规则，只补充缺失资料并保留已有评分、收藏、标签、播放记录。现有执行器按影片去重活动中的同步任务；批量执行不伪造单一 TaskId，调度运行记录保留空 TaskId，实际影片任务仍由任务中心记录。
- 新增隔离契约测试，覆盖正确委托、错误计划/子调度拒绝及取消令牌传播。
- 验证：`MetadataSyncAutomationHandlerTests` 3/3 通过；未执行真实同步、未访问 NAS。


## 2026-10-21 — 自动化任务 2～7：业务适配、备份清理与设置入口

- 接入媒体库自动扫描与元数据同步适配器；均复用现有任务队列，默认关闭计划不会在启动时执行。
- 接入数据库自动备份处理器；自动备份 manifest 标记为 `automatic`，独立保留最多 14 份，不改变手动备份保留设置。
- 接入安全的自动清理处理器：仅清理达到 24/48 小时保留期的终态任务历史，并保留运行中及文件操作恢复依赖任务。
- 新增自定义计划服务和 API，限定为元数据完整度、孤立资源、长时间任务三类只读检查；计划默认关闭，不删除文件或停止任务。
- 设置页新增“自动化任务”入口，显示四项内置计划及自定义只读检查计划的启停状态和子调度。
- 定向验证：Bridge 构建通过；自动化相关测试 11/11 通过；Web TypeScript 检查及生产构建通过。未连接或修改 NAS，未执行真实扫描、同步、备份或清理。

## 2026-10-22 — PERF-DIAGNOSTIC-DASHBOARD-SQLITE-CONTENTION

- **授权/范围：** 用户要求针对 20.4 秒 SQLiteRetry、46.3 秒 Dashboard 刷新、取消任务后的后台写入及约 15 秒接口共同依赖做因果排查；仅修改隔离验证确认相关的最小共享数据库占用路径，不连接或修改 NAS 正式数据。
- **证据：** 性能诊断中没有 `SQLITE_WAIT`/`SQLITE_BUSY` 事件；20.4 秒和 15.6 秒 SQLiteRetry 外层跨度没有连接、SQL 或任务上下文。Dashboard 原实现把最多 10000 条缓存路径的 `File.Exists` 检查夹在同一个 SQLite 读连接生命周期内，存在慢挂载路径长期保留读快照的风险。
- **处理：** Dashboard 先完成 SQL 查询并在缓存文件检查前关闭 SQLite 读连接；新增 `DASHBOARD_SCHEMA/COUNTS/QUERIES/CACHE_FILES` 阶段计时、ProductReader 连接打开/PRAGMA 计时及后台 SQLite 队列等待计时，便于区分连接、SQL 阶段、文件系统阶段和队列等待。
- **取消路径核对：** GeneratedCover 取消后工作器仅吞掉取消异常；DeleteResources 与 MetadataRepair 取消后的额外数据库写入仅用于把任务状态收敛到 Cancelled，不继续执行正常删除/修复业务写入。相关隔离测试通过。
- **验证：** 隔离数据库强制刷新 Dashboard：修复后约 382.9ms；阶段日志显示 SQL 查询约 100.2ms、缓存文件检查约 273.3ms，且缓存文件阶段记录 `databaseConnectionHeld=false`。Bridge 构建通过（既有 TagCatalogService nullable 警告）；GeneratedCoverSqliteLockTests、MetadataRepairWorkflowTests、OrphanResourceWorkflowTests 共 23/23 通过。未部署 NAS。

## 2026-10-22 — PERF-DIAGNOSTIC-COVERCROP-CONNECTION-SCOPE

- **授权/范围：** 用户要求基于 `performance-diagnostics-2026-10-22T00-21-09-427Z.zip` 继续排查后台 SQLite 队列、图片裁切和 Dashboard；仅处理已确认的封面裁切连接生命周期问题，不修改 NAS、自动化任务、锁策略或已交付阶段包。
- **证据：** 诊断记录 `COVERCROP_SOURCE_RESOLVE` 最长约 1884ms；审查发现 `CoverCropService.ResolveCoreAsync` 原先使用未配置的可写连接贯穿数据库查询、文件检查和人脸检测，且诊断包没有 `SQLITE_BUSY/SQLITE_LOCKED` 事件。`TASK_QUEUE_WAIT` 的 272 次记录来自 `SqlitePriority` 的 2 秒后台让行上限，`Deferred` 表示等待后继续，不等同 SQLite 锁等待。
- **处理：** 裁切读取改为配置过的只读连接，完成数据库查询后立即释放；文件检查和检测期间不持有数据库连接；仅在需要保存自动焦点时重新打开短生命周期的配置写连接。手动设置路径复用同一连接配置。
- **验证：** `CoverCrop` 定向测试 4/4 通过；Bridge 构建通过，保留既有 TagCatalogService nullable 警告。未连接或修改 NAS。
## 2026-10-22 — 自动化任务管理中心收尾：配置、检查与记录

- 保留四项顶层内置计划：媒体库自动扫描（增量/全库子调度）、元数据自动同步、数据库自动备份、自动清理；不恢复统一失败任务自动重试计划。
- 自动化设置页增加内置计划配置、周期和启停保存、下次执行时间、执行记录分类；自定义只读检查计划支持新增、编辑、启停、删除和记录查看。
- 补齐自定义计划编辑 API，并将三类只读检查接入统一调度器的 `CustomCheck` 处理器。检查过程不修改媒体、元数据或任务状态。
- 保留自动计划首次关闭和显式启用持久化规则；本轮仅完成隔离构建和定向验证，尚未在 NAS 正式环境执行扫描、同步、备份或清理。
- 验证：Bridge 构建通过（既有 TagCatalogService nullable 警告）；Web TypeScript/生产构建通过；自动化相关定向测试 11/11 通过。

## 2026-10-22 — 本地预览 Bridge 会话接入

- 浏览器本地预览在非桌面运行时读取 `VITE_LMM_BRIDGE_TOKEN`，并通过 Vite 代理访问隔离 Bridge；仅用于本地预览，不改变 Remote/NAS 认证流程。
- 使用隔离数据库完成 `/api/automation/plans` 访问验证，返回四项内置计划。


## 2026-10-22 — 影片墙图片性能诊断能力补齐

- 用户授权：仅补齐隔离环境性能测量所需的前后端诊断字段；不改变图片加载行为、URL、缓存、并发、数据库或生产配置，不打包、不部署 NAS。
- 前端：记录图片解码、显示、取消事件及低频滚动位置/距离；Resource Timing 不可用时保留未提供值，不以 0 伪造传输或响应大小。
- 后端：为图片 API、响应准备/完成和文件关联记录请求 ID；文件路径改用 SHA-256 前缀脱敏键，重复读取按脱敏键关联；框架无法提供实际传输大小时明确标记不可用。
- 验证：Web TypeScript 检查通过；Bridge 构建通过；定向 Node 测试 7/7；Bridge 性能/图片相关测试 53/53。真实图片浏览器 A/B 测量仍需在含图片记录的隔离库中执行。
- 后续补充：`ImageAssetWorkflow` 的文件检查事件也改为同一脱敏 `pathKey`，避免诊断输出原始媒体路径。

## 2026-10-22 — PERF-IMAGE-PUBLIC-ORIGIN

- 用户授权/范围：为影片墙图片性能隔离测量修复资源链接不可达问题；不改变图片读取、缓存、并发、数据库或正式媒体数据。
- 证据：隔离 Bridge 监听 `0.0.0.0` 时，`/api/videos` 返回的 `coverUrl` 也使用 `http://0.0.0.0:...`，浏览器无法通过该地址加载图片；隔离配置已有 `LMM_PUBLIC_SERVER_ORIGIN`。
- 处理：Bridge 将监听地址与浏览器可达的公共资源地址分离；`LMM_PUBLIC_SERVER_ORIGIN` 用于生成 API/图片资源 URL，监听仍使用 `LMM_BRIDGE_URL`。
- 验证：待隔离 Bridge 重建后验证影片墙、图片 API 和真实浏览器测量；未连接 NAS。

## 2026-10-22 — PERF-LOCAL-PREVIEW-PAIRING-ENTRY

- 用户授权/范围：仅为隔离 Web 图片性能测量启用现有 Remote 配对入口；正式 Web/Gateway、Desktop、认证判断和生产凭据不变。
- 处理：新增 VITE_LMM_LOCAL_PREVIEW_PAIRING=1 开关，使本地预览显示已有数据服务器/配对界面；默认未设置时 Web 能力保持原行为。
- 验证：待隔离 Web 以该开发变量重启后完成浏览器配对及图片实测；未连接 NAS。

## 2026-10-22 — PERF-IMAGE-THUMBNAIL-FAILURE-RECOVERY

- **授权/范围：** 用户要求实施图片缓存异常回退、源图/缓存版本一致性、有限重建、请求取消和重复失败保护；仅修改派生影片墙缩略图链路与隔离定向测试，不修改正式图片来源、URL 选择、缓存键身份语义、SQLite 锁策略、NAS、版本或发布产物。
- **证据：** `ImageAssetService.CreateThumbnailAsync` 对未登记但已损坏的目标文件会直接抛错，后续请求会持续命中同一路径；已有 `ReadCachedCoreAsync` 只验证缓存文件自身有效，没有把缓存键与当前源图内容版本绑定，且缓存文件异常会在请求路径同步打开写连接删除引用。原始 1.9.7 浏览器诊断中 `IMAGE_DECODE` P50/P95 约 4/16.7ms，而 ticket/API 多次出现 5～19秒耗时；该样本同时记录 1,076 次后台队列让行及大量 SQLite 诊断事件，不能作为图片缓存根因或修复前后基线。
- **处理：** 缓存身份绑定当前源图 SHA-256 前缀；生成前、发布前和记录前重新核实源图版本；损坏/无效缓存只撤销对应索引引用，保留旧文件，并使用不可覆盖的新修复路径；缓存索引撤销复用已有有界后台元数据写队列；单资源并发生成按等待者计数，共享任务只在最后一个等待者取消后收到取消信号；失败进入 30 秒单资源重试冷却并回退到仍有效的当前源图；恢复诊断按资源/原因 15 秒限频且不记录完整缓存路径。前端图片 ticket 解析失败、请求取消和有限重试均标记为已终结，卸载时解绑并清除仅由该组件创建的 `Image` 请求处理器。
- **验证：** Bridge 图片链路、ticket 有效期/权限与请求安全定向测试 79/79 通过；前端 TypeScript 检查通过；`git diff --check` 通过。隔离前后浏览器性能 A/B 未完成：历史样本受高频 SQLite/诊断负载污染，当前隔离预览没有可确认的有效浏览器授权状态，不能据此报告性能改善。未连接 NAS、未打包或部署。
- **防复发：** 任何缓存命中须校验缓存身份与当前源图版本；临时产物仅在验证且源图版本未变后发布；共享生成按等待者取消；缓存失败只影响资源自身并有限重试；不得把服务端 ticket/API 长等待直接归因于图片文件或 SQLite 锁。

## 2026-10-22 — PERF-LOCAL-PREVIEW-PROXY-TOKEN

- **授权/范围：** 用户授权继续隔离 Web 图片性能实测；仅修复开发预览 Vite `/api` 代理读取隔离 Bridge 会话令牌的问题，不改变正式认证、Remote 配对协议、图片业务、缓存、数据库或 NAS。
- **证据/根因：** 隔离 Bridge 接受容器配置的会话令牌，而 `vite.config.ts` 固定注入旧的 `codex-local-preview`，导致浏览器代理请求 `/api/libraries`、`/api/settings/all`、`/api/videos` 全部 401；使用同一 Bridge 的真实 `X-LMM-Session` 头直连均返回 200。
- **处理：** `/api` 开发代理优先使用 `VITE_LMM_BRIDGE_TOKEN`，未设置时保留原本地预览回退值；仅影响 Vite 开发服务器。
- **验证：** 待隔离 Web 重启后验证浏览器请求、影片墙真实图片显示和诊断事件；未连接或修改 NAS，未生成发布产物。
- **实际验证补充：** 重启隔离 Web 后，通过 `http://127.0.0.1:1424/api/libraries`、`/api/settings/all`、`/api/videos` 均返回 200；浏览器影片墙实际显示 112 部测试影片及真实 JPEG 海报。`pnpm build:web`、图片 ticket 测试 3/3、Bridge `ImageAssetWorkflowTests` 42/42 通过。当前导出诊断仍混有旧高负载记录，且未形成干净 A/B/滚动 session，因此不报告性能改善百分比；未连接 NAS、未打包。
- **隔离构建身份补充：** 隔离 Bridge 运行容器无 OCI labels，原诊断 revision 为 `unknown`。为本次隔离验收仅在 Bridge 容器环境设置 `LMM_SOURCE_REVISION=dirty-ba3f0af4-status-29adbd06-dll-4B3BCF38`；该值明确表示 dirty workspace status 指纹与现有 DLL SHA 前缀，不代表干净 Git 提交。只重建了隔离 Bridge 容器并保留其专用 `lmm-image-perf-linux` volume；正式版本号、源码构建文件及 NAS 未修改。

## 2026-10-22 — PERF-IMAGE-FINAL-AB-MEASUREMENT

- **隔离基线：** 当前 HEAD `ba3f0af407f3baefdc1e210f71bbb1d4f58a24dd`，工作区 43 项状态；隔离 Bridge 版本 1.9.7，运行 DLL SHA-256 `83860508A1C832602140ECD7428F238AB91B302277DD5FE2115F7D9E91AD9A03`，运行标识 `dirty-ba3f0af4-EEA02CCF`；测试卷为专用 `lmm-image-perf-linux`，未触碰正式数据。
- **浏览器证据：** 之前已确认 1424 页面通过正常认证显示 112 部影片和真实 JPEG；但在本次新 Bridge 产物重启后，浏览器调试连接失效，无法完成可独立归属的首开/再次打开/正常滚动/快速滚动四组事件。现有历史浏览器样本含旧负载，未用于 A/B。
- **纯净后端对照：** Session `perf-20261022T121705Z-5168a196dc834807bf6d7fc09992737b`，2026-10-22 20:17:05～20:17:49（Asia/Shanghai），直接隔离 API 探针 20 轮；`/api/videos` P50/P95 2.01/3.28ms，`/api/settings/all` 1.61/2.12ms，movie image-ticket 0.30/0.51ms；ticket 与普通 API 均未显示长 API 处理。该 session 的 `TASK_QUEUE_WAIT` 87 次，P50 1606.42ms、P95 2014.92ms、最大 2015.27ms；无 SQLITE_BUSY/LOCKED/WAIT；连接打开 P95 0.06ms，PRAGMA P95 0.05ms，MovieWall PAGE_QUERY P95 1.22ms。说明等待是后台让行/调度窗口，不是 ticket SQL 锁等待。
- **结论/限制：** 该轮没有可用于图片传输、解码、显示、滚动或缓存 A/B 的独立浏览器 session，因此不能报告缓存修复前后百分比，也不能宣称具备下一阶段 FPK 构建条件。未连接 NAS、未打包或部署。
## 2026-10-22 - GIT-SAVE-AND-RECOVERY-GATE

- **授权/范围：** 用户明确授权更新项目技能规范；仅修改维护 Skill 与本变更日志，不修改业务代码、版本、数据库、发布产物或 NAS。
- **处理：** 在 `SKILL.md` 增加 Git 保存与恢复门禁，要求任务开始记录分支/HEAD/工作树，保护既有脏修改，禁止敏感文件和临时产物入 Git；在切换 worktree、发布构建或清理前建立可恢复保存点；提交、推送、Tag 和 Release 分别受明确授权控制。
- **验证：** 已完整读取 `CURRENT_STATE.md`、`FNOS_RUNBOOK.md`、`INCIDENTS.md`、`CHANGE_LOG.md` 和 `BASELINE_LOCKS.md`；本次仅做 Markdown 规范变更，完成 Git diff 与格式复核。
- **防复发：** “已保存到 Git”必须由实际 commit SHA 证明；未获提交授权时只能报告脏工作树和补丁/备份路径，不得把构建成功或 `git diff` 当作 Git 保存证据。

## 2026-10-22 - UI-SETTINGS-SEARCH-FILTER-CONTROLS

- **授权/范围：** 用户要求调整设置 → 常规 → 搜索与筛选的控件样式，使两个下拉控件与设置页其他选择控件统一尺寸；仅修改本地 UI，不改变设置字段、默认值或保存行为。
- **处理：** 将默认排序和默认筛选控件统一为 220px 宽、36px 高，并使用圆角外框；保留原有左右布局、选项和变更处理。
- **验证：** `pnpm build:web` 通过；本地预览重启 Vite 后确认两个控件实际尺寸均为 220×36px，页面可正常加载。
- **防复发：** 后续设置页选择控件继续复用 220×36px 的视觉尺寸，避免单个控件恢复为整列宽度。

## 2026-10-22 - DEV-PREVIEW-VITE-POLLING

- **授权/范围：** 用户要求本地 DK 预览保存源码后自动触发 UI 更新；仅调整开发预览 Web 容器和 Vite 文件监听，不改变正式构建、Bridge、数据库或 NAS。
- **处理：** 新增 `LMM_PREVIEW_POLLING=1` 开关；本地预览启用 Vite polling，300ms 检查一次挂载源码变化，正式运行未设置该变量时保持默认文件监听。
- **验证：** 待本地预览 Web 容器重新加载后，通过保存 UI 源码观察 Vite HMR；未连接 NAS。

## 2026-10-22 - UI-SETTINGS-SEARCH-FILTER-ARROW

- **授权/范围：** 用户要求将设置 → 常规 → 搜索与筛选下拉框的箭头移动到当前选中文字右侧；仅修改本地 UI 展示，不改变设置值、选项或保存逻辑。
- **处理：** 隐藏 MUI 默认右侧下拉图标，在排序和筛选的选中值中以内联方式显示向下箭头，使箭头紧跟“最近加入”或“全部”；保留两个控件 220px × 36px 和文字居中。
- **验证：** `pnpm build:web` 通过；本地预览服务健康检查返回 200，浏览器最终视觉复核待页面恢复后完成；未连接 NAS、未打包或部署。
- **后续决定：** 用户随后取消该箭头调整，已撤回对应 UI 代码；保留 220px × 36px 控件尺寸调整。

## 2026-10-22 - DEV-PREVIEW-POLLING-SCOPE-FIX

- **授权/范围：** 用户报告本地预览网页无响应；仅修复开发预览 Vite polling 的监视范围和频率。
- **证据：** Web 容器中的 Vite 进程持续高 CPU，页面 HTTP 请求超时；前端源码 `pnpm build:web` 仍可通过。
- **处理：** 将 polling 间隔调整为 2 秒，并排除 `node_modules`、`.git`、`dist`、`.codex-temp` 和后端目录，避免轮询整个挂载工作区；不影响正式构建。
- **恢复：** Docker 挂载环境仍出现 Vite 高占用和页面无响应，已将持久化预览的 polling 开关关闭，恢复稳定默认监听；`vite.config.ts` 中的 polling 支持保留为显式开关。

## 2026-10-22 - DEV-PREVIEW-DIRECT-BRIDGE-FALLBACK

- **授权/范围：** 用户报告本地预览网页异常；仅为本地开发预览增加显式 Bridge 直连地址，绕过失效的 Vite `/api` 代理。
- **处理：** `VITE_LMM_SERVER_ORIGIN` 仅在 Vite 开发模式生效，预览页面直接访问 `127.0.0.1:47831`；正式 Web 未设置该变量时保持原有网关地址逻辑。

## 2026-10-22 - UI-SETTINGS-SEARCH-FILTER-RESTORE-ARROW

- **授权/范围：** 用户要求恢复搜索与筛选下拉框原有右侧箭头；保留 220px × 36px 尺寸和居中文字。
- **处理：** 移除隐藏 MUI 默认下拉图标的样式，恢复默认箭头位置和交互。
- **补充：** 开发预览仍命中旧的生成样式缓存，增加显式可见覆盖，确保手动刷新后箭头恢复。

## 2026-10-22 - DEV-PREVIEW-DIRECT-BRIDGE-AUTH

- **处理：** 本地 1423 开发预览直连隔离 Bridge 时使用 Local 运行模式，使既有预览令牌正常附加到请求；仅开发预览生效，正式 Web 仍保持 Remote 模式。

## 2026-10-22 - UI-SETTINGS-SEARCH-FILTER-MENU-CENTER

- **授权/范围：** 用户要求搜索与筛选下拉菜单展开后的选项文字居中；保留控件尺寸、箭头位置和选项内容。
- **处理：** 为排序和筛选菜单项统一增加居中对齐样式。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-STYLE

- **授权/范围：** 用户要求将“启动后最小化到托盘”开关改为与设置按钮高度一致的胶囊样式；不改变开关值、保存逻辑或启动行为。
- **处理：** 调整开关为 64×36px，关闭态灰色、开启态主题蓝色，滑块尺寸与圆角同步放大。

## 2026-10-22 - DEV-PREVIEW-HMR-RESTORE

- **授权/范围：** 用户要求恢复之前保存源码即可看到 UI 变化的本地预览体验；仅调整持久化 Web 预览监听开关，不改变正式构建或 Bridge 业务。
- **处理：** 重新启用 `LMM_PREVIEW_POLLING=1`，沿用前端源码范围排除和 2 秒检查间隔，恢复 Docker 挂载目录下的 Vite 热更新。
- **调整：** 该模式在当前 Docker 挂载环境仍导致 Vite 高 CPU 和页面无响应，已关闭 polling 以保护持久预览可用性；容器仍保持持久运行。

## 2026-10-22 - DEV-PREVIEW-SESSION-VITE

- **授权/范围：** 用户要求恢复昨天的 Codex 会话本地预览和快速热更新；停止持久化 Web 容器，改用工作区内置 Vite 开发服务器。
- **处理：** 当前预览由宿主机 Vite 运行在 `127.0.0.1:1423`，保存前端源码后使用原生 HMR；隔离 Bridge 仅作为本地后端数据服务，不使用 Docker Web 预览。
- **验证：** 浏览器手动刷新后正常显示设置页，服务 1.9.7 已连接；未连接 NAS、未打包发布。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-WIDTH-85

- **授权/范围：** 用户要求试用长度 85px 的托盘开关；高度保持 36px，逻辑不变。
- **处理：** 开关宽度调整为 85px，并将开启态位移调整为 49px。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-WIDTH-75

- **授权/范围：** 用户将托盘开关试用长度改为 75px；高度保持 36px。
- **处理：** 开关宽度调整为 75px，开启态位移调整为 39px。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-HEIGHT-28

- **授权/范围：** 用户要求将托盘开关高度改为 28px；宽度保持 75px。
- **处理：** 开关调整为 75×28px，滑块调整为 20px，并同步开启态位移与圆角。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-65X32

- **授权/范围：** 用户要求将托盘开关调整为长度 65px、高度 32px。
- **处理：** 开关调整为 65×32px，滑块调整为 24px，开启态位移为 33px。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-WIDTH-62

- **授权/范围：** 用户要求将托盘开关长度调整为 62px，高度保持 32px。
- **处理：** 开关宽度调整为 62px，开启态位移调整为 30px。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-WIDTH-60

- **授权/范围：** 用户要求将托盘开关再缩短一点，高度保持 32px。
- **处理：** 开关宽度调整为 60px，开启态位移调整为 28px。

## 2026-10-22 - UI-SETTINGS-TRAY-SWITCH-HEIGHT-29

- **授权/范围：** 用户要求将托盘开关高度调整为 29px，长度保持 60px。
- **处理：** 开关高度调整为 29px，滑块调整为 21px，开启态位移调整为 31px。

## 2026-10-22 - DEV-TRAY-SWITCH-SIZE-PREVIEW

- **授权/范围：** 用户要求提供可实时调整托盘开关长高的临时输入框；仅开发预览显示，不写入设置或生产界面。
- **处理：** 在开发模式下增加长度、高度输入框，输入值即时驱动开关预览；生产构建不渲染该调节区。

## 2026-10-22 - UI-SETTINGS-SWITCHES-UNIFY-45X27

- **授权/范围：** 用户要求设置页其他普通开关统一采用临时预览确认的 45×27px 样式，并将临时预览默认值设为 45×27。
- **处理：** 增加共享 `SettingSwitch` 样式组件，统一设置页开关的尺寸、滑块、关闭灰色和开启主题蓝色；临时长度/高度输入框继续保留且仅开发预览显示。

## 2026-10-22 - UI-THEME-DARK-REVERT

- **授权/范围：** 用户报告设置页点击“深色”后界面闪烁并恢复浅色；仅修复主题切换状态回写，不调整自动保存方案及其他设置行为。
- **证据/根因：** `ThemeContext` 每次渲染重新创建 `setMode`，导致设置页加载 effect 的依赖变化并重复读取尚未保存的后端主题值，覆盖刚选择的深色草稿。
- **处理：** 使用 `useCallback` 稳定 `setMode` 引用，避免无关重新加载；继续保留原有后端保存和本地主题预览逻辑。
- **验证：** 待 `pnpm build:web` 及本地预览中浅色→深色、深色→浅色点击回归；未连接 NAS、未修改数据库或生产配置。

## 2026-10-22 - UI-THEME-DARK-REVERT-VERIFY

- **验证：** `pnpm build:web`（含 TypeScript 检查）通过；本次仅确认主题状态回写修复已进入构建，未连接 NAS、未修改数据库或生产配置。浏览器点击回归仍由当前本地预览页面继续确认。

## 2026-10-22 - UI-SETTINGS-AUTOSAVE

- **授权/范围：** 用户明确确认实施自动保存；普通设置自动保存，高风险数据及服务设置继续手动确认。
- **处理：** 所有统一设置字段及 GeneratedCover 设置在状态发生变化后立即自动保存；保存状态显示保存中、已保存或保存失败。后端继续接收统一设置并按差异写入；未变化的 GeneratedCover 设置不再重复提交。
- **保护：** 备份、恢复、清理、删除等实际数据操作仍使用明确按钮和确认流程；底部“保存设置”按钮保留，用于手动重试或补充确认。
- **验证：** 待 `pnpm build:web` 及本地预览中普通设置、失败状态和高风险设置手动保存回归；未连接 NAS、未修改数据库或生产配置。

- **补充处理：** 自动化任务启停沿用独立操作入口，但增加明确确认；周期配置继续使用单独的“保存”按钮，不纳入普通设置防抖自动保存。

- **界面提示：** 设置页顶部说明同步改为普通设置自动保存、高风险设置仍需底部确认，避免继续显示旧的统一草稿提示。

- **浏览器验证：** 本地预览中将默认排序从“最近加入”切换为“最早加入”，等待自动保存后显示“设置已保存”，再切回“最近加入”并再次自动保存；最终恢复原设置。

## 2026-10-23 - UI-PLUGIN-DIALOG-SAVE

- **授权/范围：** 用户要求插件中心打开的插件设置弹窗在“关闭”旁增加“保存插件设置”按钮，并继续支持自动保存。
- **处理：** 插件设置弹窗增加明确保存按钮，调用当前统一设置保存流程，保存成功后关闭弹窗；自动化任务配置继续保留自身配置保存按钮。
- **验证：** 待 `pnpm build:web`；未连接 NAS、未修改数据库或生产配置。

- **并发保护：** 立即保存期间若继续编辑，返回的旧保存结果不会覆盖最新草稿；最新草稿会在当前请求结束后继续提交。

- **输入体验：** 开关和分段选项保持立即保存；文本、数值和规则输入在停止编辑约 500ms 后提交，避免逐字符写入。

- **验证更新：** `pnpm build:web`（含 TypeScript 检查）通过；本地预览已确认插件设置弹窗显示“关闭”和“保存插件设置”两个按钮。

## 2026-10-23 - UI-PLUGIN-ENABLE-LABEL

- **授权/范围：** 用户要求移除插件中心启用开关旁的“启用”文字。
- **处理：** 仅移除文字标签，保留原开关、状态徽章、刷新检测、测试和设置按钮。
- **验证：** 待 `pnpm build:web`；未连接 NAS、未修改数据库或生产配置。

## 2026-10-23 - UI-FFMPEG-ENABLE-SWITCH

- **授权/范围：** 用户要求 FFmpeg 截图工具行增加与其他插件一致的开关。
- **处理：** 为 FFmpeg 设置增加向后兼容的 `enabled` 字段；开关即时保存，关闭后扫描自动截图、备用封面截图和图片生成任务会安全跳过，设置弹窗仍可打开。
- **保护：** 旧配置缺少该字段时默认保持启用；不删除已有截图、视频或插件配置。
- **验证：** 待 Bridge 与 Web 定向构建；未连接 NAS、未修改生产数据库或配置。

- **验证更新：** `dotnet build backend/LocalMediaManager.Bridge/LocalMediaManager.Bridge.csproj --no-restore` 与 `pnpm build:web` 均通过；Bridge 仅有既有 `TagCatalogService` 可空性警告，无新增错误。运行中的本地 Bridge 尚未重启。

## 2026-10-23 - UI-BACKUP-PICKER-COUNT

- **授权/范围：** 用户要求选择备份文件时默认打开应用备份目录，同时保留选择其他文件夹的能力，并在备份页面显示已有备份文件数量。
- **处理：** 桌面文件选择器新增可选初始目录参数，备份选择将当前服务端备份目录作为初始位置；原生选择器仍允许用户导航到其他目录，浏览器上传路径保持不变。数据安全概览新增顶层 ZIP 备份数量，并在页面显示数量与最近备份时间。
- **保护：** 备份目录仅用于打开文件选择器和只读统计；未修改备份、恢复、校验和清理行为，未连接 NAS 或修改正式数据。
- **验证：** `pnpm build:web`、`dotnet build backend/LocalMediaManager.Bridge/LocalMediaManager.Bridge.csproj --no-restore` 和 `cargo check --manifest-path src-tauri/Cargo.toml` 均通过；Bridge 保留既有 3 个 `TagCatalogService` 可空性警告，无新增错误。运行中的本地 Bridge 未重启，因此数量字段要在下次 Bridge 重启后由实际接口刷新。

## 2026-10-23 - UI-AUTOMATION-COMPACT-DIALOGS

- **授权/范围：** 用户要求将设置 → 自动化任务改为紧凑列表、统一配置弹窗和主列表开关即时保存；保留四项内置计划、扫描的增量/全库子调度及现有执行记录 API，不修改调度器和扫描、同步、备份、清理业务。
- **处理：** 内置及自定义计划统一为紧凑表格，显示周期、时间/间隔、本周期状态、自动执行、下次执行和配置入口；媒体库扫描保留父计划及两个子调度。重复的行内“记录”入口移除，执行记录只保留顶部分类。配置改为统一 `Dialog`，周期字段按“每隔 N 小时/每天/每周/手动”显示并按周期切换输入；保存/取消明确分离，自定义计划新建和编辑复用同一弹窗。
- **开关保护：** 计划和扫描子调度沿用现有 API 即时保存，按计划/调度独立防并发；保存失败重新读取服务端状态并提示，不触发立即执行，也不影响其他设置草稿。
- **验证：** `pnpm build:web` 通过；本地预览已确认内置表格显示 4 项计划、扫描父子行、统一配置弹窗和自定义计划入口；未连接 NAS、未构建 FPK 或修改生产数据。

## 2026-10-23 - UI-AUTOMATION-FINAL-STRUCTURE

- **授权/范围：** 用户确认自动化任务最终结构：界面显示三项顶层内置计划，数据库自动备份移至“数据与备份”，保留扫描父子调度、元数据单计划和现有后台调度能力。
- **处理：** 自动化列表过滤数据库备份计划，保留媒体库扫描、元数据自动同步、自动清理三项；数据与备份页面增加定时自动备份入口，复用原 `database_backup` 计划和安全备份处理器，不创建第二套调度。备份配置支持独立启停和时间弹窗，默认保留每天 10:00 与最近 14 份规则。
- **弹窗说明：** 扫描、元数据同步、自动清理及三类自定义只读检查弹窗增加与实际业务范围一致的说明；移除弹窗内重复启停开关，周期仅提供每隔 N 小时、每天、每周。
- **保护：** 未删除历史备份计划、执行记录或备份文件；未新增元数据子调度；未改变扫描、同步、清理处理器；未连接 NAS、未修改生产数据库。
- **验证：** `pnpm build:web` 与 `pnpm exec tsc --noEmit` 通过；本地预览确认自动化页面仅显示扫描、元数据同步、自动清理三项顶层计划，数据与备份页面提供定时备份入口，页面说明与弹窗说明已切换为自动化专用文案；未构建 FPK。

## 2026-10-23 - METADATA-AUTOSYNC-TRIGGER-GUARD

- **核对结论：** 扫描导入和定时同步都复用 `MetadataSyncExecutor.EnqueueAsync` 的按影片活动任务去重；定时计划使用 `overwrite=false`，不会继承手动“重新同步”的覆盖模式。扫描自动同步任务使用 `ScanImport` 触发，定时同步使用 `Library` 触发。
- **最小修复：** 将 `Library` 纳入现有自动触发识别，使定时同步同样执行连续 3 次同原因资源失败后的暂停保护；没有删除“扫描后自动同步”或“失败 3 次暂停”开关，也没有新增同步执行器。
- **限制说明：** 自动扫描适配器明确使用 `AutoSync=false`，不会因自动扫描再额外创建一套同步任务；扫描导入路径只在新影片导入时创建 `ScanImport` 同步任务，已有影片更新不会在扫描结束时重复创建同步任务。
- **验证更新：** Bridge 构建通过（保留既有 3 个 `TagCatalogService` 可空性警告）；`MetadataAutoSyncFailureServiceTests`、`MetadataSyncAutomationHandlerTests`、`LibraryScanAutomationHandlerTests` 共 9/9 通过；Web 构建通过。未连接 NAS。

## 2026-10-23 - UI-AUTOMATION-SWITCH-LINKAGE

- **问题：** 自动化表格的开关同时以计划总开关和子调度开关决定显示状态；单独点击子调度只保存了子调度，计划总开关仍关闭，导致保存成功后页面仍显示灰色。
- **最小修复：** 父计划开关现在同步其全部子调度；启用子调度时自动启用父计划，关闭最后一个子调度时自动关闭父计划。自定义计划总开关同步其唯一调度，保证保存状态与界面显示一致。
- **验证：** 本地预览点击增量扫描开关后，父计划和子调度均显示开启并提示“自动化设置已保存”；关闭后两者均恢复关闭。`pnpm exec tsc --noEmit` 与 `pnpm build:web` 通过；未连接 NAS、未构建 FPK。

## 2026-10-23 - RELEASE-1.9.8-AUTOMATION-SWITCH

- **授权/范围：** 用户要求将自动化开关修复打包后自行安装验证；本次只构建本地 fnOS 候选，不连接、上传或安装 NAS。
- **产物：** 版本从当前 1.9.7 按项目三段版本规则递增为 1.9.8；Server、Remote Edge、FPK 和 Web 使用完整源码 revision `ba3f0af407f3baefdc1e210f71bbb1d4f58a24dd`。镜像 tar 与 FPK 位于 `artifacts/fnos-release-1.9.8`。
- **验证：** Web TypeScript/build、镜像 tar 内容、FPK 原生权限与 Web revision、Compose、FPK 不含镜像、Shell LF、Controller 44 项和真实 Docker 媒体授权生命周期回归均通过；`FNOS_PLATFORM_EVENTS=NOT_TESTED`，尚未进行 fnOS 真机验收。
- **保护：** 未提交或重置原工作区，未修改 NAS、生产数据库、媒体、缓存或更新中心；用户应先导入匹配的镜像 tar，再手动安装 FPK。

## 2026-10-23 - ACTOR-AVATAR-SAFETY-FIX

- **范围：** 演员头像补全与长期本地预览前的最小安全修复；未修改演员 Provider 能力、认证、NAS 或正式数据库。
- **修复：** 补全目标使用受控 `lmm_file_exists` 判断实际头像文件；演员头像解析允许迁移产生的 `LegacyFile` 记录继续进入统一文件校验；头像导入由明确 `ActorId` 传递，兼容的按姓名入口拒绝规范化重名而不再使用 `MAX(Id)`；无头像、下载失败或兜底失败计入跳过并使任务显示 `CompletedWithErrors`。
- **验证：** Bridge 构建通过；现有 ActorProfileProvider/Service、ActorImageLockRecovery 定向测试 13/13 通过。尚未构建发布包，未连接 NAS；长期本地预览数据库验收待启动故障处理完成后继续。

## 2026-10-23 - FNOS-STALE-SERVER-CONTAINER-GUARD

- **证据：** fnOS Docker 项目中发现同一 Compose 项目下同时存在两个 `server` 服务容器；应用中心启用 LMM 时弹出“docker不可用”，随后应用回到“启用”状态并移除桌面入口。控制器原先遇到同项目同服务多个容器即抛出 `ambiguous-project-service`，该错误会被启用流程表现为 Docker 不可用。
- **最小修复：** `media_auth_controller.py` 检查同项目 `server` 容器时，优先选择当前发布镜像的唯一容器；旧镜像容器保留不删除；若当前镜像仍有多个实例或检查结果无效，继续拒绝并记录明确错误。新增对应控制器回归测试。
- **验证：** `wsl python3 -m unittest tools/test_fnos_media_controller.py` 45/45 通过；未删除/重启 NAS 容器，未修改数据库或媒体。已从上一阶段 1.9.8 FPK 与镜像内容制作独立 1.9.9 启动修复候选，FPK 和镜像 tar 已完成原生内容校验。


## 2026-10-23 — TAG-DELETE-409-AND-MOVIEWALL-PHASED-PERF

- **授权/范围：** 用户要求修复隔离环境中自定义标签删除 409 的前端重复提交问题，并对影片墙卡片查询做分阶段诊断与有证据支持的最小优化；不连接 NAS 执行删除、不修改正式数据库或媒体、不构建 FPK。
- **标签删除证据与处理：** 当前代码确认删除确认按钮原先没有同步防重复提交保护；后端令牌仍按原有一次性、短时有效规则校验，令牌消费失败发生在数据库删除之前。`src/pages/EntityPage.tsx` 增加提交互斥、处理中状态、关闭/取消保护；令牌失效时明确说明标签尚未删除，并允许重新获取删除预览。没有放宽令牌校验、自动重试删除或修改服务端令牌生命周期。NAS 现场 409 的具体触发因素（重复请求、进程重启、路由到不同实例或超时）仍需对应时段 Server 日志确认。
- **影片墙诊断与处理：** `backend/LocalMediaManager.Bridge/ProductReader.cs` 增加 `PAGE_SQL_FIRST_ROW`、`PAGE_ROW_READ`、`PAGE_CARD_MAPPING` 分段事件，并在每个只读连接内分别记忆文件/NFO 存在性检查结果；记忆范围限于单次连接，global/local 检查分离，连接释放即失效，不改变缓存、分页、SQLite 锁策略或认证。隔离同库、每页 48 条、offset 0/288/2496 对照显示约 2.3 秒来自 SQL 投影阶段重复文件存在性检查；逐行读取约 0.1–0.2 ms、卡片映射低于 1 ms，深分页未显示为主要因素。优化后 PAGE_QUERY 中位数约 2.52–2.53 秒，相对约 2.71–2.75 秒基线降低约 6.8–7.9%；该结果仅代表隔离容器对照，不宣称 NAS 真机收益。
- **验证：** `pnpm exec tsc --noEmit` 通过；Bridge Debug 构建通过（保留 3 个既有 `TagCatalogService` 可空性警告）；`ProductWriterTests` 与 `ProductReaderSmartSearchTests` 合计 85/85 通过；`git diff --check` 通过。未执行 NAS 删除、未修改正式数据、未构建 FPK。
- **未完成/后续：** 需要 NAS 对应时段 Server 日志才能确认现场 409 的具体运行时原因；仍需在隔离 Web 中补做快速连续点击、令牌失效重新预览及关联影片保护的浏览器级验收。若继续优化，须按相同数据和场景重新采样，不能把隔离容器结果直接外推为正式 NAS 性能。

## 2026-10-23 — MULTI-FILE-FOLDER-LIBRARY-FOUNDATION

- **授权/范围：** 用户要求统一开发同番号多文件聚合、FC2 分段、文件选择播放、文件夹媒体库和影片墙文件数展示；本轮仅本地源码、隔离迁移与定向测试，不构建 FPK、不部署 NAS、不上传更新中心。
- **数据与扫描：** 新增迁移 `0031_MediaFilePartsAndFolderPaths.sql`，为 `MediaFiles` 增加 `PartIndex`、`Edition`、`FolderRelativePath`，为 `Libraries` 增加 `IsFolder` 标记及索引。Folder 逻辑类型兼容旧 `LibraryType` CHECK，实际保存为 `Local + IsFolder=1`；文件夹扫描不识别番号、不自动同步，并保存相对目录。标准库导入及缺失恢复保存分段编号；同番号唯一候选继续复用既有 Movie，多候选仍不自动合并。
- **播放：** 保留原播放器和旧 movieId 接口，新增按 `MovieId + MediaFileId` 校验的播放源、stream ticket 和 stream 路径；详情页及影片墙多文件播放显示文件选择，播放记录继续使用 MediaFileId。不可访问文件不会进入可播放选项。
- **影片墙：** 关联有效视频文件数和 Part 分段数在同一查询投影中返回；新增关联文件数量正/倒序和多文件/多分段标记，未增加逐卡数据库查询。
- **文件夹浏览：** 新增文件夹页 API 与当前目录状态，前端提供目录卡片、多层进入及子目录首位“返回上一级”卡片；文件夹库不复用普通 Local 语义。文件夹项目数量排序、完整的目录专用筛选/统计排除、手动聚合/解除聚合和可靠版本分组仍未完成，不能宣称全部需求已交付。
- **验证：** `pnpm build:web`、`pnpm exec tsc --noEmit`、Bridge build 通过（仅保留既有 TagCatalogService 3 个可空性警告）；迁移、Part/文件数/排序/番号和扫描相关定向测试通过（54 项），LibraryWorkflowService 定向测试通过（25 项）；`git diff --check` 通过。未连接 NAS 写入，未修改正式数据库、媒体或图片。
- **剩余风险：** 影片墙/首页入口的多文件选择已接入共享动作，但仍需浏览器隔离验收；文件夹库需在隔离数据库完成多层目录、删除保护和排序验收后，才可考虑后续补齐未完成项。

## 2026-10-23 — MANUAL-MOVIE-GROUPS-FOUNDATION

- **授权/范围：** 用户要求继续完善多文件影片与文件夹媒体库；本次仅增加普通媒体库的显式影片分组关系，未修改影片详情/影片墙 UI、播放器或文件夹媒体库行为。
- **实现：** 新增迁移 `0032_ManualMovieGroups.sql` 和 `MovieGroupingWorkflowService`。分组仅保存 Movie 关系与排序，保留每个 Movie、MediaFile、评分、收藏、标签及实体路径；支持创建、追加、解除成员和删除分组，并写入 OperationAudit。文件夹媒体库影片被明确拒绝参与分组。
- **验证：** Bridge Debug 构建通过（保留既有 TagCatalogService 3 个可空性警告）；未连接 NAS、未修改正式数据库或媒体。HTTP 路由与 DI 尚需由主智能体集成并做隔离数据库定向测试。
- **未完成：** 多版本 UI、分组读取接入影片墙/详情页，以及迁移测试项目资源引用待主智能体完成。

## 2026-10-23 — MULTI-FILE-FOLDER-LIBRARY-CONTINUATION

- **授权/范围：** 用户继续要求详情页多文件直接播放、文件夹库严格按相对路径独立、文件夹统计排除，以及普通媒体库手动聚合基础；不构建 FPK、不部署 NAS。
- **处理：** 详情页关联文件改为独立区域，桌面每排 7 个，按数值 PartIndex 排序并直接调用既有播放 API；文件夹扫描跳过番号、文件名和指纹聚合，保留同名跨目录文件；文件夹页增加项目数量展示及名称/数量排序参数；文件夹库排除元数据健康和维护缺失统计；新增 MovieGroups/MovieGroupMembers 隔离迁移、服务和 HTTP 路由，聚合不移动或删除实体文件且拒绝 Folder 影片。
- **验证：** `pnpm exec tsc --noEmit` 通过；Bridge 构建通过；文件夹同名隔离测试、MetadataHealthStatistics 定向测试已通过（31/31）；组合定向测试进程因环境测试锁未在本轮完成，未据此宣称全套通过；未连接 NAS、未修改正式数据。
- **未完成：** 手动聚合尚未接入前端操作面板；浏览器实际验收尚未完成；文件夹筛选与完整分页语义仍需隔离浏览器验证。

## 2026-10-23 — MULTI-FILE-FUNCTION-FINAL-CLOSEOUT

- **授权/范围：** 用户要求接入手动聚合界面、补做本地浏览器验收和 0031/0032 隔离迁移验证；不部署 NAS。
- **处理：** MediaPage 接入创建聚合、追加成员、查看成员和解除成员操作，所有关系变更前均需确认；解除提示明确保留影片数据及实体文件。后端继续拒绝 Folder 影片参与聚合。
- **验证：** Web TypeScript 检查通过；Bridge 构建通过；0031+0032 在旧库副本顺序应用测试 2/2 通过。上次组合测试锁等待未重跑；本轮未无限等待。
- **浏览器状态：** 现有 1425 预览指向旧部署目录，详情页仍报旧 `playMovieFile` 导出错误；已启动源码 Vite 1426 并确认服务连接和影片墙可打开。当前隔离库没有多文件影片，且运行中的 47831 Bridge 尚未加载本轮新聚合 API，因此七列多文件和聚合真实写入无法在该会话完成验收；未修改预览数据库。

## 2026-10-23 — MOVIEWALL-READ-PERFORMANCE-RECHECK

- **授权/范围：** 用户要求继续排查每页 48 条影片墙查询的文件存在性耗时，并在隔离环境对比冷启动、翻页和资源变更；不部署 NAS。
- **证据：** 当前 `ReadFilteredCardsAsync` 的文件状态判断仍位于 `MetadataColumnsSql`，每卡最多 Poster/Fanart/Preview/NFO 四类本地物理检查；同请求 memo 仅消除重复路径。EXPLAIN 关联使用已有 `Images(MovieId,ImageType,...)` 索引，主要成本候选是本地/映射盘同步 stat。当前运行 Bridge 对 48 条请求在隔离 12 部数据上 offset 0/288/2496 实测约 131/7/7 ms；历史 2.5 秒样本来自旧 session，并伴随后台任务队列等待，不能作为当前文件检查根因。
- **处理：** 未在证据不足时改写影片墙状态语义；保留既有每请求 memo、资源更新和播放前真实文件校验，避免用可能过期的 ValidationStatus 冒充当前文件存在。仅补齐 ProductReaderSmartSearchTests 的 0031 迁移 fixture。
- **验证：** ProductReaderSmartSearchTests 72/72 通过；Bridge 构建和 TypeScript 检查通过；未修改数据库、媒体或 NAS。
- **遗留：** 当前隔离预览数据不足 48 部，且无法在本轮证明 2.5 秒现象仍可复现。若要继续优化，应先在同一 48 条隔离库和无后台写入条件下采集 PAGE_SQL_FIRST_ROW/ROW_READ/CARD_MAPPING 与文件探测计数，再决定是否引入有失效规则的资源状态快照。
## 2026-10-23 — TASK-FRONTEND-BACKGROUND-CONTENTION-AUDIT

- **范围：** 针对后台数千同步任务期间前台浏览、设置、播放和取消响应变慢的现象，完成 Tasks/Worker/SQLite/TaskLogs 只读审计与隔离锁恢复验证；未修改业务调度、SQLite 锁策略、任务持久化或取消语义，未连接 NAS。
- **当前事实：** Bridge 内有多个独立 BackgroundService 共同轮询 `Tasks` 并写入 `Tasks`/`TaskLogs`；`MetadataSyncExecutor` 并发为 1，其他 worker 仍分别 claim 和更新状态。`TaskLogBatchWriter` 已使用 bounded Channel(128) 和单消费者批量事务。`SqlitePriority` 只在任务领取前让后台等待，不能暂停已经运行的任务。
- **证据：** 历史诊断的 `TASK_QUEUE_WAIT` P50/P95 约 2 秒，表示前台活动期间后台主动让行；同一诊断没有可确认的 `SQLITE_BUSY`/`SQLITE_LOCKED` 事件，任务页曾实测约 57 ms。诊断中的 `transactionId=2216` 是事务诊断序号，不是 2216 个任务，不能作为任务锁死证据。
- **验证：** `TaskCenterSqliteConcurrencyTests` 3/3 通过（SQLite EXCLUSIVE 锁 1/10/30 秒场景分别按既有规则恢复或有界失败）。该测试不代表 2000+ 任务吞吐，也未修改正式数据。
- **结论/停止原因：** 当前仓库没有 2000+ 任务并发基线，无法量化前台 P50/P95、后台吞吐、取消成功率和资源占用；在没有该证据前引入统一分类队列、独立 Worker 或改变任务状态写入路径会扩大共享文件和取消语义风险，因此本轮不实施未经验证的架构改造。
- **后续最小步骤：** 在隔离数据库中生成至少 2000 条 Tasks/TaskLogs，驱动任务页、搜索、设置保存、批量取消及后台状态/日志写入，分别采集 `Tasks` claim/update、TaskLog 队列深度、`SQLiteBusyAttempt`、前台 P50/P95、取消受理与实际停止延迟；只有确认争用来源后再设计有界分类准入或进度写入合并。

## 2026-10-23 — MOVIEWALL-IMAGE-CONCURRENCY-RECHECK

- **范围：** 核对影片墙海报 Ticket、缩略图缓存、可见区域加载和取消路径；仅使用当前源码与隔离 Web，未连接 NAS、未修改数据库或图片业务逻辑。
- **现有机制：** `SmartImage` 使用 `IntersectionObserver`（rootMargin 220px）按可见区域加载；`imageResources.ts` 对同一资源 Ticket 使用过期缓存和 in-flight Promise 复用；`ImageAssetService` 对同一缩略图目标使用单资源 flight、版本指纹校验和失败限频。组件卸载会清除图片请求并记录取消事件。
- **隔离观察：** 当前 1426 源码 Web 可进入影片墙，12 部预览影片的 Ticket 请求并行返回约 14–29 ms；该数据集没有有效海报响应，未产生可用于海报显示、解码或翻页的 48 张真实图片样本。
- **处理决定：** 没有在缺少真实图片和 48 条样本的情况下擅自加入 4/8/12/16 路并发限制、恢复历史 `srcSet` 或修改 Ticket/缓存语义。当前页面仍使用已有可见优先和请求去重机制，兼容多文件与文件夹卡片。
- **未完成：** 需要隔离库补齐至少 48 个可读真实海报后，在相同数据下分别测量冷启动、缓存命中、翻页及后台任务运行时的 4/8/12/16 路并发，记录首屏显示、P50/P95、重复请求、取消和更新失效结果，再决定是否实施最小并发调度改动。

## 2026-10-23 — LOCAL-NAS-PREVIEW-PERSISTENT-STARTUP

- **授权/范围：** 用户要求将已核实的 NAS 只读快照作为长期本地预览数据，并用最新源码重复启动；不连接 NAS 写入、不修改正式数据库或媒体、不构建发布包。
- **处理：** 新增 `tools/start-local-nas-preview.ps1`，固定读取本地快照的数据库、配置数据库和图片根目录，启动当前源码 Bridge/Web，并在启动前核验图片目录与历史 Linux 图片路径的本地 Junction 映射。映射目标不一致或已有位置不是 Junction 时立即停止，不覆盖已有文件。
- **验证依据：** 既有快照 manifest 记录 2,581 部库影片、45,492 个图片文件和 44,503 个已匹配图片引用；当前源码 Web 已在 1427 端口显示真实影片墙和海报。Bridge 使用本地隔离端口 47833，未修改 NAS。
- **恢复与限制：** Junction 仅位于本机 `D:\data\MediaStorage`，删除该映射即可恢复原本地路径状态；脚本每次生成临时会话令牌，不把凭据写入源码或日志。视频播放仍取决于本机映射媒体路径和权限，需单独验收。

## 2026-10-23 — REAL-DATA-PREVIEW-ACCEPTANCE

- **范围：** 使用长期本地 NAS 快照和当前源码进行只读影片墙、分页、标签、图片及性能补充验收；未向 NAS 写入，未修改快照数据库。
- **结果：** 快照完整性检查为 `ok`，外键错误为 0，影片 2,588、演员 465，迁移版本为 30；Web 影片墙显示 2,563 部影片并可翻页，真实海报可显示。48 张海报 Ticket 全部成功，图片请求 48/48 成功。
- **性能数据：** 影片墙 48 条请求 10 次采样：offset 0 P50 160.0 ms/P95 164.0 ms，offset 288 P50 152.4 ms/P95 155.3 ms，offset 2496 P50 154.0 ms/P95 163.8 ms；未复现历史约 2.5 秒问题。图片并发 4/8/12/16 路分别约 523.8/163.3/162.5/144.2 ms，16 路在本机映射数据上最快；缓存复用轮次约 138.1/129.4 ms。
- **阻碍：** 当前快照尚未应用源码中的 0031/0032，`/api/movie-groups` 返回 500，影片详情读取也因新字段缺失失败，文件夹页对普通库按预期返回 409。因此本轮不能宣称真实数据已完成多文件、手动聚合或文件夹浏览验收；需要对本地副本安全应用 0031/0032 后再做写入隔离验收。

## 2026-10-23 — REAL-DATA-MIXED-CONCURRENCY-ACCEPTANCE

- **授权/范围：** 使用本地 NAS 真实数据的隔离副本，应用 0031/0032 后验收多文件、手动聚合、真实海报并发；不连接 NAS 写入、不部署、不构建 FPK。
- **隔离升级：** 通过 SQLite Online Backup 创建 `.codex-temp\\nas-preview-upgraded`，顺序应用 0031、0032；迁移上限为 32，完整性检查通过。原快照和 NAS 数据未修改。
- **多文件与分组：** 当前真实副本包含 2,588 部影片、2/3/4/5/7 文件影片，影片详情已显示关联文件并可按文件直接播放。隔离 API 完成创建分组、追加成员、读取成员、解除成员验证；解除后影片和 MediaFiles 仍保留。此前分组写入报 SQLite readonly 的根因为共享 Cache 连接串导致写连接错误，`MovieGroupingWorkflow.OpenAsync` 已改为显式 `ReadWrite + Private`，修复后 API 写入验证通过。
- **海报并发：** 同一批 48 张真实海报、Ticket 和图片请求均成功；图片传输完成耗时为 4/8/12/16/32/48 路分别 159.0/204.8/186.9/159.3/148.7/168.2 ms。32 路为本次传输样本最快，48 路回升；该数据未包含浏览器解码/实际绘制耗时，不能据此宣称前端显示加速。
- **当前限制：** 真实副本的 `segmentCount` 全部为 0，无法用真实数据验证 Part10 顺序；仅有 Standard 媒体库，没有 Folder 媒体库，无法宣称文件夹层级和目录数量排序已验收。混合元数据/截图/扫描高负载没有在本轮启动未知写入任务驱动，故未虚构前台 P50/P95、吞吐、取消成功率或资源占用结论；应使用专门的隔离任务负载夹具后再测。
- **验证边界：** Bridge 47834 与源码 Web 1428 使用升级副本运行；多文件详情、迁移 31/32、分组 API 和 48 张图片请求已验证。所有写入仅作用于 `.codex-temp\\nas-preview-upgraded`，未修改 NAS、正式数据库或图片。

## 2026-10-23 — MULTI-FILE-CLOSEOUT-AND-MIXED-LOAD-RECHECK

- **授权/范围：** 继续补齐 Part1–Part10、文件夹层级和前后台混合负载验证；仅使用隔离夹具，不部署 NAS、不修改正式数据。
- **Part/文件夹夹具：** 在 `.codex-temp\\part-folder-root` 创建了两组 Part1–Part10 文件及多层目录样本，并保留删除安全检查副本。0031/0032 迁移定向测试 `MediaFilePartsMigrationTests` 2/2 通过。该夹具尚未接入长期预览 Bridge 做浏览器级目录分页验收，因此不能宣称真实 Web 的文件夹排序已完成。
- **混合负载审计：** 现有 PerformanceHarness 只覆盖 10/33/100/200 部合成影片，PhaseF 只评估调度器，不能驱动真实元数据同步、截图生成和媒体扫描 Worker。长期预览 Bridge 不能直接插入 2000+ Tasks，否则会污染长期副本；静态预览令牌也不能替代真实 Remote pairing Bearer。未取得可信的混合负载前台 P50/P95、后台吞吐、取消成功率或资源占用数据。
- **架构决定：** 未发现新的可确认 `SQLITE_BUSY/LOCKED` 根因；现有 `TaskLogBatchWriter` 有界 Channel、`SqlitePriority` 前台让行和任务持久化机制保留。本轮不引入未经负载证据支持的第二套执行器、独立 Worker 或 SQLite 锁策略改动。
- **最小后续步骤：** 复制升级数据库到独立 `load-clone`，加入仅限测试的 2000+ Tasks 种子和专用配对流程，完成空闲/混合负载同场景对比后，再决定是否修改分类调度或进度写入协调。

## 2026-10-23 — LOAD-CLONE-BLOCKER-RECHECK

- **隔离准备：** 已建立 `.codex-temp\\load-clone\\data\\LocalMediaManager.db`，与长期预览副本分离；未启动 Worker、未向长期预览或 NAS 写入任务。
- **阻碍确认：** 仓库现有性能 Harness 没有 2000+ Tasks 种子、真实 Metadata/GeneratedCover/Scan Worker 驱动器或专用 Remote pairing 流程。当前长期预览的静态令牌不能作为压测 Bearer。直接种入并启动真实任务会造成不可控网络、图片和元数据写入，超出本轮安全边界，因此没有伪造混合负载指标。
- **图片并发核对：** 当前 `SmartImage` 只按 `IntersectionObserver(rootMargin: 220px)` 触发可见区域请求；`imageResources.ts` 仅做 Ticket 缓存和 in-flight 去重，没有固定海报并发上限。32 路仍只是历史测试参数。
- **架构结论：** 没有新的可确认锁争用证据，未改动 Channels、SQLite 锁策略、Worker 拆分或取消语义。下一步必须先在 load-clone 中加入有界测试种子和专用配对/Worker 驱动，再做空闲与混合负载复测。

## 2026-10-23 — MIXED-LOAD-HARNESS-2000-SCALE

- **工具修复：** `tools/LocalMediaManager.PerformanceHarness/ProductionPipelineRunner.cs` 修正了近期 `MetadataSyncExecutor`/`ProviderDiagnosticsService` 构造参数变化造成的 Harness 编译错误，使用命名参数避免后续参数错位；`Program.cs` 的 `--phaseb0-run` 增加 `--movies` 参数。
- **实际运行：** 隔离 Fake Provider、隔离图片 HTTP、隔离 MediaStorage/NFO 和真实 `MetadataSyncExecutor → ImageDownloadService → NfoService → MetadataBackgroundBufferService → MainWriter` 路径，以 2 路并发完成 2,000/2,000 部测试影片。结果目录：`D:\\自用软件\\测试目录\\本地媒体管理器\\PerformanceHarness\\Results\\phaseb0-c2-run1-20261023T132333883Z-a56b4a0e1c0c416aa835309295128901`。
- **指标：** 端到端吞吐 593.39 部/分钟，流水线吞吐 601.64 部/分钟；单片 P50/P95 170.05/289.22 ms；事务 P50/P95 0.574/1.224 ms；MainWriter 事务 P95 11.38 ms；TaskLog 可见性 P95 3.067 ms；队列最大深度 1；SQLite BUSY/LOCKED 为 0；CPU 峰值 6.06%，内存峰值约 298.3 MB；错误 0，取消 0。本次是隔离 Worker 管线压测，不是 NAS 性能结论。
- **范围限制：** 该 Harness 使用测试 Provider 和隔离资源，尚未同时驱动真实 Bridge HTTP 前台 API、截图 Worker、媒体扫描 Worker 和批量取消接口；因此没有声称已完成前台 P50/P95 或混合三类任务对比。`load-clone` 与长期预览/NAS 仍隔离。
- **并发结论：** 本次数据未证明需要改动 Channels、SQLite 锁策略或拆分进程；无明确 BUSY/LOCKED 根因，保持现有机制。需补齐真实 Bridge 配对和截图/扫描驱动后，才能决定是否做架构优化。

## 2026-10-23 — BRIDGE-MIXED-HTTP-PROBE

- **隔离工具：** 新增 `tools\\BridgeMixedLoad.ps1`，要求显式 `X-LMM-Session` 或 Bearer，不生成或绕过凭据；并发调用影片墙分页、详情、图片元数据、播放源、图片 Ticket 及受保护海报内容，可选设置保存和隔离任务批量取消。图片 Ticket/content 路径中的 token 在报告中统一脱敏。
- **真实 Bridge 测量：** 在 `load-clone` 专用 Bridge `47835` 运行 4 路、3 秒测试，48 个真实影片 ID，84 个请求；影片墙 offset 0 P50/P95 为 502.785/551.552 ms，offset 288 为 510.211/603.534 ms；详情请求约 6–8 ms，Ticket 通常约 0.5–1.2 ms，受保护海报内容 P95 约 64.8 ms。图片响应成功，播放源错误 12 次均因隔离副本没有可访问的本地媒体文件，不是认证失败。
- **安全发现与修复：** 首次启用设置写入时发现测试报告会带出完整设置 JSON（包含 Cookie/API 凭据）；已删除该报告并修正工具只保存 `path/status/ms`，正文固定为 `REDACTED`，不再记录敏感设置。隔离配置数据库与真实数据副本结构不一致时出现 `app_configs` 迁移提示，未将其当作性能根因。
- **限制：** 本次 Bridge HTTP 测试是在无后台 Worker 持续负载下完成；2000 部真实 Worker 管线结果来自隔离 PerformanceHarness，尚未把截图/扫描 Worker 与 Bridge 前台请求接入同一运行器。因此未实施并发架构修改，也不能宣称已完成三类混合负载前后台对照。


## MIXED-LOAD-SAME-BRIDGE-20261023
- 在隔离 `load-clone` 中启动当前源码 Bridge（47835），使用 `X-LMM-Session` 合法会话认证；HTTP 前台探针与同步 Worker 共用同一进程、同一 SQLite 副本、同一配置数据库和图片资源目录。
- 空闲前台基线（4 并发、8 秒、168 请求）：影片墙 offset=0 P50/P95 632.964/682.047 ms，offset=288 638.120/654.452 ms；图片 Ticket 与受保护图片内容均返回 200。播放源错误仅因 load-clone 未映射正式媒体文件。
- 后台同步+前台持续请求（20 个真实 `/api/videos/batch/sync` 任务、4 并发、20 秒、448 请求）：offset=0 P50/P95 637.380/667.493 ms，offset=288 634.892/666.600 ms；设置写入 52.795 ms，批量取消 11.621 ms；图片受保护内容请求成功。与空闲基线相比没有可重复的 P95 恶化证据。
- 取消验证：15 个同步任务被批量取消并进入 `Cancelled`；同一批次另有 5 个先完成。第二批 20 个任务最终 19 个 `Completed`、1 个 `NoResult`，未出现重复执行或任务丢失。
- 同步任务实际进入 `MetadataSyncExecutor` 路径并访问配置的 Provider；日志显示 JavBus 请求约 281–460 ms、DMM/Amane 等外部服务调用，任务按约 3.7–9 秒间隔完成。这是 Provider/任务执行耗时证据，不是 SQLite `BUSY/LOCKED` 证据。
- 本轮未修改生产调度、SQLite 锁策略或认证；没有证据支持新增 Channels/拆分进程。图片、截图生成和媒体扫描的混合实验尚未扩展，原因是当前最小同步实验尚未复现前台超时，继续扩大范围前需先保留该基线。

## FULL-MIXED-LOAD-RECHECK-20261023
- 复用 `load-clone`、`BridgeMixedLoad.ps1` 与现有 PerformanceHarness 做了同一 Bridge/同一 SQLite 副本的前后台实验准备与复测。
- 已证明前台 HTTP 和真实 MetadataSyncExecutor 同时使用同一隔离资源；空闲与同步并发的影片墙 P95 分别约 682 ms 与 667 ms，未观察到可重复的前台回归。
- 现有 Bridge 同步 Worker 会访问真实配置的外部 Provider，日志显示每次 JavBus 请求约 281–460 ms；未发现 SQLite BUSY/LOCKED 证据。不能据此把 Provider 等待归因于任务队列或新增 Channels。
- 本轮没有把截图、媒体扫描、图片下载处理强行接到 NAS 映射路径：扫描若使用现有 `Z:\` 会触及生产映射，截图任务又缺少已确认的隔离媒体关联。FFmpeg 已确认可用（9.0.1），但尚未把生成样本注册到隔离库，因此未声称完成全任务类型混合压测。
- 未修改产品调度器、SQLite 锁策略、认证或取消系统；保留之前的 BridgeMixedLoad、PerformanceHarness 兼容性改动和隔离报告。

## TASK-WAITING-RESOURCE-20261023
- 在隔离 `load-clone` 同一 Bridge 上完成三组任务状态对照：无 active 任务、约 978 个暂停/等待任务、约 437 个同步任务按现有 Worker 执行。
- 无 active 任务：`GET /api/tasks/page?status=active` 30 次，P50/P95 5.586/9.644 ms；设置保存 10.205 ms。
- 暂停/等待任务：任务列表 P50/P95 12.460/20.739 ms；设置保存 52.033 ms。批量取消 50 个首次 12.857 ms，重复同一批次 2.713 ms 且受理数为 0。
- 正常执行任务：任务列表 P50/P95 12.531/14.945 ms；设置保存 9.192 ms。批量取消 100 个首次 12.386 ms，重复 3.460 ms 且受理数为 0。
- 任务页查询按现有实现分别读取分页项、总数和状态计数；在本次样本中未发现无界重复轮询或明显写入风暴。等待任务会使任务页读取变慢约 2 倍，但仍为毫秒级；设置保存未呈现稳定恶化。
- `CancelBatchAsync` 使用单次 `UPDATE ... RETURNING` 原子筛选非终态任务，并为实际受理项写一条 TaskLog；重复取消返回 0 是终态保护的预期行为，不是无效重试缺陷。未修改取消语义。
- 本轮没有发现足以支持修改 SQLite 锁策略、Channels 或拆分 Worker 的证据；所有任务均在隔离副本操作，未触及 NAS。

## TASK-WAITING-2200-RECHECK-20261023
- 在独立 `load-clone` 中建立 2200 条持久化 `Sync/Paused` 隔离等待任务，任务记录通过 SQLite 事务写入测试副本；不连接 NAS。启动当前 Bridge 后，Worker 不会执行 Paused 任务。
- 2200 active 等待任务时，任务页 `limit=50` 30 次 P50/P95 为 26.697/33.678 ms；设置保存一次采样 57.091 ms，随后 20 次 P50/P95 为 8.214/9.124 ms，未复现持续超时。
- 2200 等待任务期间前台混合探针：影片墙首页 P50/P95 623.256/662.206 ms，翻页 633.969/656.452 ms；设置保存 12.270 ms；批量取消 50 个 12.622 ms，最终受理数量与终态需按任务状态核对。
- 批量取消后核对结果：首次重复请求返回 0，符合 `UPDATE ... WHERE Status NOT IN (terminal)` 的终态保护；没有发现取消接口实际受理数与最终状态不一致的证据。
- 任务页实现每次请求都会执行一次全量 `GROUP BY TaskType,lmm_task_status(...)` 统计，再执行一次分页查询；2200 行时 P95 约 34 ms，50 次 `limit=200` P50/P95 25.194/32.107 ms，最高一次 135.407 ms。现有证据显示是可观测的全表统计成本，但尚未达到需要改变查询语义或调度架构的程度。
- 未实施产品修复：没有稳定的设置保存超时、SQLite 锁等待或无界重复写入证据。若生产任务量远高于本次 2200 且任务页成为瓶颈，后续应在隔离环境先评估按状态计数缓存/增量统计，再决定是否修改 `ProductReader.ReadTasksPageAsync`。

## TASK-2000-SAME-TIME-QUEUE-20261023
- 在 `load-clone` 隔离数据库通过测试种子事务一次建立 2200 条同时存在的待处理任务，覆盖：Sync 1500、GeneratedCover 200、ImageGeneration 200、ImageCacheRebuild 100、ActorProfileComplete 100、Scan 100。任务均带隔离 `Provider=TestFixture`，暂停状态下不执行。
- 双重确认：Bridge `/api/tasks/page?status=active` 返回 `total=2200`、首屏 200；SQLite 直接统计活动状态同样为 2200，并按任务类型得到上述分布。
- 排队测试（Worker 不执行）：任务页 `limit=200` 30 次 P50/P95=41.338/49.036 ms；设置保存 20 次 P50/P95=8.777/9.311 ms；影片墙混合探针首页 P50/P95=623.256/662.206 ms、翻页=633.969/656.452 ms；未出现设置超时。
- 执行测试：将 1500 条隔离 Sync 任务切换为 Pending，启动当前真实 Sync Worker，保持其余 700 条多类型任务暂停作为积压。12 秒后 API/数据库显示活动任务 2107，其中 Sync 1406 Pending、1 FetchingMetadata、87 Blocked，其他类型仍暂停；已有 62 个本轮任务完成。前台混合探针首页 P50/P95=623.198/770.709 ms、翻页=635.202/653.746 ms，设置保存=20.153 ms。Worker 实际领取并更新任务，未修改正式 Provider 配置。
- 取消测试：收集活动任务 2096 个，按接口上限分 5 批（500/500/500/500/96）取消，P50/P95=16.859/21.179 ms；API 最终 active=0，SQLite 最终 active=0。测试种子任务最终全部为 Cancelled（4295 条历史 TestFixture 记录中无活动状态），未发现漏取消、重复执行或误取消。
- 本轮没有扩展截图/扫描真实执行，也没有重构 Channels；Scan、ImageGeneration 等类型用于持久化排队覆盖，保持暂停以避免无效隔离路径触及媒体映射。执行路径实测覆盖真实 Sync Worker。

## PREDEPLOY-STATE-RECONCILIATION-20261023
- 复核上一轮最新 2200 条 `Provider=TestFixture` 种子（SQLite 最新 2200 个 Id，范围 14928..17232）：总数 2200，按类型为 Sync 1500、GeneratedCover 200、ImageGeneration 200、ImageCacheRebuild 100、ActorProfileComplete 100、Scan 100；最终状态全部为 `Cancelled`。
- 因此此前“62 个已完成”属于执行窗口内全局任务统计，不能证明属于最新 2200 条种子；本次以 SQLite 最新 2200 个 Id 为准，修正为：该批次没有可确认的 Completed，2200/2200 均已取消。未发现最新批次遗留 active、重复或漏取消任务。
- 目前尚未通过“多类型真实 Worker 同时执行 + 模拟 Provider/测试媒体”的完整上机前验收，不能生成或宣称通过发布候选包。现有执行证据只覆盖真实 Sync Worker，其他类型为隔离持久化排队并安全取消。

## PREDEPLOY-MULTIWORKER-BLOCKED-20261023
- 核对了隔离资源：现有 `part-folder-root` 中的 MP4 仅为 9 字节文件名占位，不是可解码媒体；PerformanceHarness 的 FakeProvider 只接入独立 MetadataSyncExecutor，不能替代 Bridge 多 Worker 真实执行。
- 当前 Bridge 的 Scan、GeneratedCover、ImageGeneration、ImageCacheRebuild、ActorProfileComplete 任务分别依赖有效 Library/MediaFiles、FFmpeg 可解码视频、图片资源或演员任务载荷；将无效载荷切换为 Pending 会触发真实路径失败，或可能落到 `Z:\` 映射，不能作为安全的“混合负载通过”。
- 因此本轮没有伪造多类型完成状态，也没有生成 NAS 安装候选包。已有 2200 排队/取消状态复核保留；多类型真实 Worker + 模拟 Provider + 测试媒体的完整验收仍是阻塞项。

## MULTIWORKER-REAL-MEDIA-RECHECK-20261024
- 用户授权后，从 E:\完成 复制 3 个视频到隔离 `load-clone\media-fixture`，并复制 40 个可解码短视频副本；原文件未修改。隔离媒体目录共 44 个视频。
- 在隔离数据库创建 Library 2 与对应 LibraryFolders，仅指向 `load-clone\media-fixture`。真实 Bridge 扫描任务 17242 完成 44/44。
- 通过真实 `/api/videos/filter-images/screenshot` 创建 43 个截图任务；截图 Worker 实际完成部分任务。随后前台混合探针运行期间首页影片墙 P50/P95=557.148/693.831 ms、翻页=526.649/681.426 ms、设置保存=36.013 ms；批量取消受理 41 个截图任务。剩余截图任务因本轮结束主动取消，避免后台继续运行。
- 本轮确认真实扫描和截图路径可用，但未完成元数据同步、扫描、截图、图片处理、演员补全等多类型同时执行及 10 倍并发积压；未使用模拟 Provider 驱动 Bridge 全部 Worker，也未生成 NAS 安装候选包。
# 2026-10-24 — 2.0.0 本地安装候选构建

- 用户明确授权构建安装包供手动测试；本次未自动安装、未部署 NAS、未上传更新中心。
- 版本已从工作区实际 `1.9.8` 统一同步为 `2.0.0`，修正此前镜像标注 `1.9.9` 但安装后实际显示 `1.9.8` 的追溯问题。
- 构建源码 revision：`ba3f0af407f3baefdc1e210f71bbb1d4f58a24dd`；工作区仍有既有未提交修改，候选不是干净 Git 发布快照。
- FPK：`artifacts/fnos-release-2.0.0/localmediamanager-2.0.0.fpk`，SHA-256 `70AC94E85818F00937C451D67BD7C64B5309641C7FC7323C0F8F7FA55B37AEF1`。
- 镜像 tar：`artifacts/fnos-release-2.0.0/localmediamanager-images-2.0.0.tar`，SHA-256 `7A40EDE45E05DA533CC984FF64B556339BF2536FF117AF4818C71510A2FBF168`。
- Server 镜像 ID：`sha256:bc0da0a7060beb0a177ef23d9cc03662f577223d031230c8ac7a632a8d9a58bb`；Remote Edge 镜像 ID：`sha256:fb92b18df2968a6d4889c8586c9387ceb111e29c9f4efee58430ae8a20e55729`。
- `fnos-release-preflight.ps1` 通过；最后一项为 `FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS`，该项是原生控制器 + 模拟官方 API + 真实 Docker 回归，不等同 fnOS 真机验收。

# 2026-10-24 — LMM 2.0.0 性能与资源异常专项修复（本轮）

- `TASK-QUEUE-SCREENSHOT-BATCH-20261024`：附件两份诊断显示 `TASK_QUEUE_WAIT` P50 800–899ms、P95 约 2005ms，`/api/videos/filter-sync` 两次约 15,039ms；根因是筛选截图入队对每部影片独立打开连接、查重、插入和提交，且返回值把复用任务计入新建。`ImageWorkflowService.EnqueueFilteredScreenshotsAsync` 已改为单连接短事务批量查重/插入，返回新建、复用及任务 ID，保留去重和取消语义。未修改 worker 并发上限。
- `MODEL-PATH-DOUBLE-PREFIX-20261024`：`LMM_MODEL_ROOT=/models` 与相对资源 `models/ssd_mobilenet_v1_12-int8.onnx` 组合为 `/models/models/...`，导致人物检测模型无法加载并降级。`AiModelRegistry.GetRequiredPath` 已在根目录末级为 `models` 时去除重复前缀；新增回归测试，专项测试 10/10 通过。
- `JAVBUS-REFERER-CREDENTIAL-SCOPE-20261024`：图片下载选项原先在 Cookie 为空时直接返回，且把 CDN 图片请求限制到 JavBus 主机，造成跨 CDN 请求未带 Referer。现始终应用来源页面 Referer，Cookie/Bearer 仅发送到配置来源主机；演员头像兜底传递来源与 Cookie，导入仍 `overwrite=false`。Bridge 构建 0 errors；相关真实 403 字段未出现在附件性能日志，故未宣称线上 403 已真机复现。
- 验证：Bridge `dotnet build --no-restore` 成功（0 errors，3 个既有 TagCatalog CS8600 警告）；FaceDetection/ActorProfile 专项测试 21/21 通过。未部署 NAS，未触碰正式数据库或媒体。
- 遗留：扫描 43 项进度更新累计 25,982.642ms、扫描总计 44,572.74ms，与同期 SQLite 前台优先等待相关；本轮未扩大到扫描进度写入策略。附件未提供 403 原始请求行，需后续带真实 provider 日志的隔离复现后再决定是否继续。

# 2026-10-24 — LMM 2.0.0 横向任务入队与 Windows 桌面交付

- `TASK-QUEUE-BATCH-SYNC-HORIZONTAL-20261024`：复核全部同步与筛选同步入口后确认两者仍逐项调用单任务入队，存在重复连接/事务/查重和 `TASK_QUEUE_WAIT` 放大。新增 `MetadataSyncExecutor.EnqueueManyAsync`，批量校验、去重、插入集中到单连接短事务，准确返回新建、复用、跳过、失败、任务 ID 和问题明细；未改变单项入口、worker 并发或数据库结构。Library 自动同步入口保留原有无番号语义，未擅自改写。
- `MODEL-PATH-YUNET-FALLBACK-20261024`：核对全部 AI 模型资源后发现随包 YuNet 在 `/models` 根下会被错误拼接为 `/models/AppResources/...`；仅在挂载根为 `models` 且挂载目录缺少 YuNet 时回退应用随包资源，普通自定义模型根不变。
- 真实 Windows 交付：使用正式 2.0.0 源树完成 Web、Bridge、Migration、Tauri NSIS 构建；安装到隔离目录 `D:\Local Media Manager Next`，安装向导显示成功，启动后桌面前端显示 `2.0.0`，服务显示 `2.0.0 已连接`。未覆盖旧安装目录，未修改原始影片文件。
- 最终安装包：`src-tauri/target/release/bundle/nsis/Local Media Manager_2.0.0_x64-setup.exe`，SHA-256 `A6CA33B7C4EFB7BF6AB11BA4F84BF94E5F162BFF3E9432C5580528554B24933F`，大小 70,385,619 bytes。
- 验证：`pnpm run build:web` 通过；Bridge/Migration Release publish 通过；Bridge 构建 0 errors；定向 Bridge 测试 86/86 通过；最终 NSIS 包安装并启动验证通过。未部署 NAS。
- 限制：本轮未在真实数据上执行批量同步/截图/元数据写入操作，避免在桌面安装验收期间产生不可逆外部资源变更；原始媒体删除、移动、重命名、覆盖均未执行。任务入口的真实 NAS 前后台并发体验仍待用户在安装包上手动验收。
- 桌面真实数据只读验收：最终安装客户端任务中心显示 74 个任务、56 个活动任务、3 个已完成、13 个失败；页面显示前端/服务端均为 2.0.0。由于已有活动队列较大，本轮未再提交新的真实同步或截图写入任务，避免把旧积压与本轮结果混淆；未删除、移动、重命名或覆盖原始影片文件。
## 2026-10-24 - REMOTE-IMAGE-TICKET-AUTH-WAIT-CANDIDATE-20261024

- **实际环境：** Windows 客户端文件版本 2.0.0；运行时 Remote URL 为 `https://192.168.3.17:47931`；NAS `/health` 返回 2.0.0、`databaseAvailable=true`、`writeEnabled=true`。
- **分段证据：** 同一 Windows 电脑直测 NAS `/health` 10 次 P50/P95 为 6.8/146.3ms；未认证 movie/actor image-ticket 401 P50/P95 为 6.8/7.1ms。此前已认证桌面 ticket 为 4.406–7.246s。电影 ticket 生成仅为内存随机 token；海报、演员头像和详情图片均经过同一 Remote Bearer 中间件。
- **根因：** `RemoteDeviceAuthService.ValidateAccessTokenAsync` 授权查询成功后同步等待 `RemoteDevices.LastUsedAt` 写入。图片突发请求共享该路径，后台写竞争会把请求卡在认证阶段；原有 30 秒限频仍会阻塞首次 touch。
- **候选修复：** 保留每请求授权查询和撤销即时生效，把 `LastUsedAt` 更新改为限频、后台 best-effort，不再阻塞已通过认证的图片请求；增加 `ACCESS_TOKEN_VALIDATE` 分段诊断事件。未修改 SQLite 参数、Channels、图片并发上限或票据生成逻辑。
- **验证与交付边界：** RemoteDeviceAuthServiceTests 3/3，Bridge Debug 构建 0 错误（3 个既有可空性警告）。候选 Bridge 包已生成于 `artifacts/remote-bridge-candidate-20261024.zip`，SHA-256 `33D967CE755BE2E1DAB74CC4E33700438A7D3434D14BFBC69D57467B43801C03`；仅候选，未部署 NAS。安装后必须用同一认证浏览器/桌面会话重测 ticket、首屏海报和完整图片 P50/P95。

## 2026-10-24 — LAN-REMOTE-CANDIDATE-20261024

- **授权与范围：** 用户明确要求取消设备配对和令牌刷新，保留简单的局域网访问控制，并要求 Windows/NAS 候选包；未授权自动部署 NAS。本次只完成既有 LAN 改动的镜像构建、打包与本机预检，以及 Edge Docker 构建输入范围修复。未修改数据库、正式媒体、收藏、评分、TLS 私钥或 NAS 运行服务。
- **DOCKER-EDGE-CONTEXT-20261024 证据与根因：** `remote-edge/Dockerfile` 的 `COPY . .` 使 Edge 构建传输整个脏工作区；取消前已传输超过 220 MB，且本机 Docker Desktop 曾因 WSL 数据盘已挂载错误停在启动状态。Docker Desktop 已通过退出进程、正常关闭 WSL 后单次启动恢复，镜像、容器和卷仍可列出。将 Dockerfile 改为仅复制版本、项目、Edge C# 源码和入口脚本；重新构建时上下文为约 12 KB。后续 Edge 构建应维持显式输入，避免再次传输工具和构建产物。
- **镜像与归档：** Server/Remote Edge 均从当前工作区重建为 `linux/amd64`，分别为 `sha256:3fdf31356ce6e0a436bc8c0071a4f8f25724a56a457e3bdbddb5e8374754165b` 和 `sha256:9603b294bd3a91d58203e010f71454779a274033bc5a5dd28f90c57ce6ba3a00`。两者标记相同 HEAD revision `32292189e41e4edd42b876acb62077f43848ab7b`；工作区有未提交修改，该标记不能单独代表可复现的干净源码快照。合并镜像归档 `artifacts/fnos-release-2.0.1-lan-candidate/localmediamanager-images-2.0.1.tar`，SHA-256 `4EE0BAFC09E5680C0F663439157D6F93FC7D88733894424B95B9268418F1A779`，只含两张 2.0.1 镜像。
- **候选 FPK 与验证：** 既有 `artifacts/fnpack-2.0.1-lan-candidate/localmediamanager-2.0.1.fpk`，SHA-256 `243FFB05F1E5B57A7ED6F3E7E94971CCCF4B0551E3A62FBB1B07FBD59AD2B25E`，429032 bytes。发布预检确认镜像、版本、Compose、Web、原生控制器权限/内容和 FPK 不含镜像，原生控制器测试 45/45；隔离 Docker 媒体授权、实际挂载/API、Gateway 重连、数据保留回归通过，最终 `FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS`。Docker Desktop 结束时为 `running`。这不是 fnOS 真机事件或 NAS 图片性能验收，候选未上传、未安装、未发布镜像。

## 2026-10-24 — INSTALLER-SAME-VERSION-20261024 / WEBVIEW-EXPECTED-401-OVERLAY-20261024

- **用户授权与证据：** 用户截图显示 2.0.1 安装器提示“已安装相同或更高版本”；本机 `D:\Local Media Manager Next` 已安装客户端文件版本 2.0.1，故前一轮仍交付 2.0.1 安装包无法原位升级。真实桌面启动检查另发现 2.0.1 WebView 在本地服务 401 `INVALID_SESSION` 时弹出占据界面的 Stage-1 诊断面板；源码 `public/webview-bootstrap.js` 对所有非图片 4xx 调用 `show(true)`，造成普通 API 错误被当作致命启动错误。旧 1.8.4 客户端与 2.0.1 隔离客户端曾同时运行，本次 401 不能当作 NAS 图片性能样本。
- **处理：** 在已有 `VERSION=2.0.1` 基础上按项目单数位三段规则递增一次至 2.0.2，运行 `tools/sync-version.ps1` 同步 package、Tauri、fnOS manifest 与三份 Compose 镜像标签；重新发布 Windows Bridge/Migration，构建 Windows NSIS、fnOS FPK、linux/amd64 Server/Edge 镜像及双镜像归档。Stage-1 bootstrap 仍记录所有 HTTP 状态，但 4xx 不再触发致命遮罩；真实脚本、样式、未处理异常和连续 5xx 仍保留原诊断。前一份 2.0.1 NSIS 已保留到 `artifacts/windows-2.0.1-lan-before-diagnostic/`，未覆盖正式媒体或用户数据。后续交付前须比对已安装版本并确保新安装器严格更高。
- **验证：** `node --test tests/webview-diagnostic.test.mjs`、`pnpm build:web`、Windows Bridge/Migration Release publish、`pnpm tauri:build` 均通过；生成安装器文件版本、产品版本和内置 EXE 均为 2.0.2，安装器 SHA-256 `F34CF565A68CB9ADFD4AF3ADB6F0930FBF6FBAB77A3C414785465A4BAEBC5747`。fnOS 2.0.2 FPK SHA-256 `68DF709874F8277D568A98BAE3986CBB2E258BBEC2E2D546134ACC9DDEA2FF89`；镜像 tar SHA-256 `FB8C4AC2E167A4A685B99B81724AC524089CFAC2F5B78BBF9D4CC47FC389C453`，Server/Edge Image ID 分别为 `sha256:4ee1e59c8e0617aa038ede74964ba516b59ecf1456a05c3de6a80f7eff296dff` 与 `sha256:861d90de362c359a47a20fce43095a7ee7f13aa28706b73e61e15902c3de7639`。发布预检确认版本、Compose、FPK payload、原生权限、45 项控制器测试及隔离 Docker 媒体授权回归全部通过。源码工作区仍脏，镜像 OCI revision 只是共同 HEAD 标签，不代表干净可复现快照。
- **未完成：** 检测到用户正在操作 2.0.1 隔离窗口，未强制关闭或覆盖安装；2.0.1→2.0.2 Windows 原位升级和修复后的 WebView 实际运行尚未验收。NAS 仍运行 2.0.0，仅 `/health` 只读确认；2.0.2 候选未上传、未安装，真实图片 Ticket/海报性能及 fnOS 平台事件未验收。不得把本机预检当作真机完成。

### 2.0.2 Windows 原位升级补充验收

- 当前注册的 `Local Media Manager` 安装项为隔离目录 `D:\Local Media Manager Verify-2.0.0`，升级前注册版本与 EXE 文件版本均为 2.0.1；另一个旧的 `Local Media Manager Next` 安装项和正式媒体数据未操作。
- 在关闭由本次验证启动的 LMM 测试窗口后，对该隔离安装项运行 2.0.2 NSIS 静默升级；安装器退出码 0，注册版本与实际 EXE 文件版本均变为 2.0.2。启动实际安装的桌面端后，UI 显示 LMM 2.0.2，普通 API 401 不再触发阻挡界面的 Stage-1 诊断面板；设置页可进入，原 Remote URL `https://192.168.3.17:47931` 保留，局域网模式文案显示不使用配对/访问令牌/刷新。测试窗口随后正常关闭。
- NAS `/health` 仍返回 2.0.0；在 NAS 旧认证服务与 2.0.2 无配对客户端的混用状态下，Dashboard 401 和 Remote 不可达提示符合版本不匹配现状，不能据此验收影片墙、图片或后台任务。2.0.2 NAS 候选仍未部署，需用户手动导入 tar 后上传 FPK，才能进行同服务浏览器/桌面真实对照。

## 2026-10-25 - FNOS-2.0.3-UPGRADE-PREFLIGHT-AND-PENDING-CONFIRMATION

- **授权与范围：** 用户要求在其休息期间继续安装 2.0.3；仅原位升级准备，不删除、移动、覆盖媒体和持久数据，不卸载应用或重建数据库。NAS 重启后旧“更新中”状态已结束，应用中心仍显示 2.0.1、未启用；Compose 项目为 0 容器。系统日志显示重启时自动启用失败，原因为 Compose 项目异常；现有证据不足以证明缺少 Amane 0.22.0 是唯一根因。
- **保护与执行：** 在应用未运行状态下，先复制主数据库、WAL、SHM 和设置数据库到应用持久目录 `data/data/backups/pre-2.0.3-20261025`，核验四个文件存在。将 2.0.3 FPK、Server/Remote Edge 合并镜像 tar、Amane 0.22.0 镜像 tar 上传 NAS 用户文件夹；通过 Docker UI 分别导入，清单核验 Amane 0.22.0、Server 2.0.3、Remote Edge 2.0.3 三个 tag，合并镜像导入成功。原始媒体、数据库及旧镜像未清理。
- **当前门禁：** 应用中心选择 2.0.3 FPK 后显示“未经验证应用”的责任确认，尚未同意、尚未安装。等待用户在 NAS 页面亲自确认；然后核验平台终态、应用版本、Compose 容器、Server/Edge 健康、数据保留和真实功能。离线包上传与镜像导入不能替代 FPK 升级或真机验收。
- **上传校验：** 通过 NAS 的 SMB 共享只读重算已上传三个文件的 SHA-256；FPK 为 `78851E8564B756FE0646869D604C2E5DE500BC08203D6CFA173540F94BD62E9A`，合并镜像 tar 为 `8D613CC8B979411D6B91373C6373E61DC611F921D32EBAD8FFBE3EF9B0904381`，Amane tar 为 `2C0DDA8B5E043525B40D8830D92A7CC418E080D66ADE51FCBFFED9CDB1AC1B49`，均与本地源产物一致；文件长度分别为 429,243、267,328,512、141,871,616 字节。

## 2026-10-25 - FNOS-WINDOWS-2.0.3-REAL-RUNTIME-ACCEPTANCE-IN-PROGRESS

- **授权与保护：** 用户要求继续 2.0.3 升级和 NAS/Windows 真实验收，亲自完成 fnOS“未经验证应用”确认。保留升级前主库/WAL/SHM/设置库备份；未删除、移动、重命名或覆盖原始影片，未更改收藏、评分或手动数据。
- **部署与版本证据：** fnOS 应用中心最终显示 2.0.3“打开”；Compose 7 容器运行，Server 2.0.3。Remote Edge `/health` HTTP 200、主库/设置库可用。Windows 隔离 NSIS 安装项从 2.0.2 升级到 2.0.3，安装器退出码 0；注册版本和实际运行 UI 均为 2.0.3，旧 Next 安装项未改。
- **真实功能证据：** NAS Web 与 Windows 桌面均显示 2,485 部影片、491 收藏；NAS 影片墙、翻页、ABF-112 详情/头像/剧照、任务中心及设置页可打开。Windows 实际 48 张海报页可见。NAS Web 清除搜索单次 3.4 秒显示计数、4.1 秒出现 10 张海报；翻页约 3.0 秒出现至少 8 张。性能诊断会话收集 97 操作、361 慢操作、0 错误并已关闭，摘要已生成但导出文件尚未取回，不能据此声称 P50/P95 达标。
- **遗留与防复发：** `STRS-145` 备用封面任务因 FFmpeg 60 秒超时及 EBML 错误失败，未处理原始媒体。2.0.3 实际媒体挂载为读写，和历史只读基线不一致；先核实现行文件操作业务规则，未经确认不改挂载。需继续同页桌面/浏览器定量对照、Ticket 分段统计、后台任务并发及核心写入功能验收；仅有安装和启动成功不足以宣布全面完成。
## 2026-10-25 - SMART-REPAIR-COUNTS-AND-IMAGE-FALLBACK

- **授权/范围：** 用户要求核实“资料不完整/图片异常”长期不下降、两个修复入口的实际效果；仅调整统计口径、图片修复的来源尝试及入口说明。不删除或覆盖原始影片、现有图片、收藏、评分、手动资料；NAS 保持 2.0.3，按用户要求不构建、不部署。回退限本次统计/UI/图片修复源码，不需要数据迁移。
- **真实证据/根因：** NAS 只读查询时 2485 部 Standard 影片、1372 部未达到完整规则；智能整理“资料不完整”在其上额外累计 Failed/Blocked/NoResult 的历史 Sync 任务，所以任务失败增加时卡片数字也会上升。图片异常是缺少可访问 Poster 或 Fanart 的影片去重数，当时为 1211，并非缺失截图数。离线元数据修复 Dry Run #13183 扫描 2485 部，只找到 70 张安全可重新登记的 Screenshot，涉及 5 部；预计完整影片数 1113→1113，Poster/Fanart 也不变。定向补全 Dry Run #13184 识别 1372 部不完整，484 部满足本轮自动补全条件，但单次只计划 20 部；其余 864 部低置信度、22 部番号冲突、2 部多番号。这些数字是候选资格，不代表外部来源一定能补齐。
- **处理：** 智能整理“资料不完整”只统计影片，历史任务保留在独立“失败任务”类。图片专用修复按每张图片真实 Provider 施加各自的 Referer/凭据作用域，单个图片地址失败后继续尝试其他已启用来源的同番号图片；每个类型成功后不再重复下载，现有有效图片仍不覆盖。备用查询检查至多两个同番号候选的全部图片 URL，并记录来源/主机/错误而不暴露凭据。页面解释统计口径、离线关联和 20 部批次，数据中心入口改为“关联已有图片/NFO”。
- **验证/限制：** NAS 2.0.3 只读 API 和两项 Dry Run 已实际完成；Dry Run 不请求 Provider 或修改图片/元数据。相关源码 `git diff --check` 通过，新增统计回归断言和图片首地址 403 后备用地址成功的隔离用例；遵照用户“先不要构建”，新用例未运行，新源码未在 NAS 真机执行，不能声称图片修复后数量已下降。NAS 当时仍有大量待运行 Sync 任务，未追加 1211 部全量修复。
- **旧版功能真机小批验收：** 经用户先前授权真实数据验收，复核 #13183 仅含 70 项安全 Screenshot 关联后在 NAS 2.0.3 执行，终态 Completed，70 applied、0 skipped、0 failed，可回滚。真实截图覆盖影片数 769→774；完整影片 1113→1113、Poster 1361→1361、Fanart 1274→1274。随后“图片异常”仍为 1211，符合统计口径；“资料不完整”仍随历史失败 Sync 任务上升，进一步证明混计问题。没有移动、删除、覆盖影片或图片文件。该验收只证明旧版离线关联路径，不证明新源码图片跨站下载已真机通过。
- **定向补全真机小批验收：** NAS 2.0.3 的 #13184 Dry Run 选择 20 部并执行，终态 CompletedWithErrors：Completed 1、Partial 5、NoResult 14、Failed 0；Provider 实际请求计数 MDC-NG 57、Amane 32、MetaTube 20、JavBus 44，部分请求返回 HTTP 526。真实完整影片 1113→1117、图片异常 1211→1207；旧智能整理“资料不完整”却随历史失败任务增到 1593，而元数据健康真实不完整数为 1368。20 项 Markdown/CSV 已导出到 NAS `/data/reports/metadata-completion-13184-20261025-000600.*`；现有 CSV 是只读结果报告，没有回导能力。真实补录导入仍待实现及后续构建验收，不能称已完成。
- 同一报告已通过现有下载端点保存到 Windows 桌面 `LMM-待补全-任务13184-20261025.csv`；另生成只含 19 部未全目标完成影片的便于人工查询的 `LMM-人工待补录-任务13184-20261025.csv`，有番号、仍缺字段和空白填写列。后者为一次性导出样例，不是已可回导的产品格式；不得直接用它覆盖数据库。
- **防复发：** 卡片计数应以同一影片实体去重，不混入历史任务；图片合并后必须按图片自己的来源应用请求凭据，并在失败时追踪全部允许的备用来源；每个自动修复入口显示预检可修数量与剩余原因。

## 2026-10-25 - MANUAL-METADATA-ROUNDTRIP-SOURCE

- **授权/范围：** 用户要求全部已启用来源无可用结果后导出番号和缺失项，人工查询填写并导入。只增加完成后的定向补全会话的人工 CSV 模板、预检和填空式文本导入；保留原始影片、图片、NFO、评分、收藏、已有字段与手动标签。按用户要求不构建、不安装、不部署 NAS。回退仅移除新增路由/页面/服务和来源字段修正，不涉及 Schema 或正式数据。
- **证据/根因：** 2.0.3 真机 #13184 能导出含番号/缺失字段的执行报告，但 CSV 只有结果和日志，没有可填写列，也无导入 API。直接复用普通刮削导入会改变刮削状态；任意手填图片 URL 走通用下载器还缺少适合该入口的外部地址保护，不能在本轮安全宣称支持图片网址回导。现有 MetadataWriteService 新建演员一律标记 MetaTube 来源，人工补录会错误归因。
- **源码处理：** 定向补全终态可下载 15 列可填写 CSV，仅列出 NoResult/Partial 影片及当前仍缺字段；上传同模板时按原任务 MovieId/番号、当前影片数据和空字段预检，HMAC 确认令牌绑定 CSV 内容，冲突或图片 URL 不可回导时拒绝执行。确认后逐部持有媒体变更保护，调用现有 MetadataWriteService 以 `overwrite=false` 填入标题、简介、日期、厂商、演员、标签、导演、系列，记录任务和结果；原有非空值不覆盖。演员新建时写入实际 Provider 来源，人工数据标记 ManualImport。图片仍使用现有上传/自动来源路径。
- **验证/限制：** 新增隔离用例涵盖图片 URL 拒绝、CSV 被改后确认令牌失效、只补缺失演员、现有标题/简介/日期保留和演员来源；源码静态差异/新文件空白检查通过。遵照“先不要构建”，尚未编译、运行测试或真机导入，不能宣布导入功能可用。图片/NFO 人工回导与全库导出尚未完成；当前只针对完成的单个定向补全会话（最多 20 部）。发布前必须执行专项回归和实际安装版验收。
- **后续静态复核：** 人工补录沿用写入器时会意外把 `IsScraped/ScrapeStatus` 标记为自动刮削完成；新增默认保持旧行为的 `markScraped` 参数，仅人工导入传 `false`，并在未运行的隔离用例中断言原状态保持。2026-10-25 NAS 2.0.3 只读复查：2485 部 Standard，健康统计真实不完整 1342，智能整理旧卡片 1583（含历史任务）；图片异常 1207，缺 Poster 1120、缺 Fanart 1207；可见单靠重新关联已有文件不能解决大部分缺图。以上属于旧安装版现场数，未验证新源码。

## 2026-10-25 - METADATA-COMPLETION-MDC-PATH-MAPPING-RETRY

- **授权/范围：** 用户要求查明反复修复无效的原因、检查全部启用来源并修复同类问题；本次只修正定向补全遇到 MDC-NG 路径映射缺失时的确定性重试和结果文案。保留其他来源顺序、影片及图片、评分和收藏；失败可回退本次分类与重试分支。按用户要求不构建、不部署。
- **真实证据/根因：** NAS 2.0.3 定向补全 #13184 的一部缺 Fanart 影片，Amane 有响应但未贡献缺失字段，MetaTube/JavBus 无结果；MDC-NG 的路径映射规则数为 0，同一 `path mapping is not configured` 错误重试 3 次，最终错误被展示为笼统 `NoData`。该配置错误不会因立即重试自愈，且未完成所有来源核查，不应称“全部来源无可用结果”。
- **处理/验证：** 源码将映射缺失归为 `PathMappingMissing`，该错误只尝试一次，继续此前或之后的其他已启用来源；若没有任何字段贡献，明确说明 MDC-NG 未完成核查、需配置映射后重试。新增隔离用例断言一次请求、结果分类及影片资料未变。尚未运行用例，未在 NAS 验证新行为。
- **图片修复队列现场：** 对一部已有 Poster、缺 Fanart 的影片提交单项图片修复 #13185，API 当即返回 Pending；同一时刻已有约 53 项 Pending Sync，新任务未能及时开始。为避免额外压队列，已通过仅针对该任务的取消入口取消，并确认终态 Cancelled；本次没有图片写入，不能据此判断下载来源是否可用。旧版离线修复 #13183 有 2092 个未匹配资源位点，Poster/Fanart 安全候选均为 0；健康盘点的未登记 Poster 21、Fanart 19 只说明文件存在，不证明可安全归属。
- **后续来源结论修正：** 源码继续将“所有请求都正常完成且无字段贡献”标为 `NoResult`；若有任一来源请求、配置或图片下载失败且最终无贡献，改为 `Failed` 并给出原因，不再称全部来源无可用结果。新增网络失败与路径映射缺失的状态断言，未运行。NAS 现有 2.0.3 样本 #13130–13149 的创建到开始排队 P50/P95 为 41.08/42.58 分钟，执行 P50/P95 为 9/11 秒；20 项均完成。期间健康不完整 1342→1316，缺图保持 1207。来源面板当前 MDC-NG ConfigurationError、Amane/JavBus Offline、MetaTube Available；这是旧版运行时现场快照，需结合后续来源探针判断实时可用性。

## 2026-10-25 - IMAGE-REPAIR-NO-ADDRESS-DIAGNOSTIC

- **授权/范围：** 用户要求验证图片异常修复为何长期无效果，并让来源问题明确说明；只补图片专用修复任务的来源日志及无图片地址/下载关闭的结果说明。保留来源顺序、现有图片、用户锁定资源、影片和手动数据；不调整 SQLite、任务并发或 NAS 配置。源码回退仅移除本次日志与说明。按要求暂不构建、部署。
- **现场复现/根因：** NAS 2.0.3 原有 53 项待执行 Sync 逐步排空；对一部已有 Poster、缺 Fanart 影片提交图片专用修复 #13186，创建至开始约 1 秒，约 4 秒后 Failed，仍缺 Fanart，全库缺图数仍 1207。任务日志只出现“检查并恢复已有图片”“仅请求缺失图片”“下载缺失图片”“仍缺少 Fanart”，未提供来源或地址缺失原因。旧版在详情匹配但目标图片列表为空时没有追加原因，只有 `matches.Count==0` 才说明无结果；图片下载按来源被关闭也会静默跳过。
- **处理：** 图片专用修复复用普通同步的 ProviderLog/ProviderFailure/ProviderSuccess 回调；目标图片地址为空、某来源图片下载关闭、或已匹配但仍无可下载图片时填入明确原因。成功取得图片时仍以现有安全关联规则写入，不改变图片保护与任务执行顺序。新增隔离用例核验“匹配到影片但缺 Fanart 地址”的结果和既有图片/刮削状态保留。
- **验证与限制：** NAS 测试证明旧 2.0.3 的错误回执不充分，不证明新源码已生效。新增用例未运行、源码未构建；必须在下一候选包中做隔离测试与实际安装版重测，不能以旧版 Failed 宣称所有来源均无图。`git diff --check` 仅作静态空白检查。
- **队列排空后只读复核：** 原批次待执行 Sync 为 0、执行中为 0；元数据健康真实不完整 1342→1286、完整 1143→1199，图片异常仍 1207，缺 Poster 1120、缺 Fanart 1207。旧智能整理资料卡仍为 1528，与真实不完整 1286 不一致；统计修正依然仅在未构建源码中。
- **同番号来源核对：** 对 #13186 的番号调用旧 NAS 的 Provider Playground 预览接口，源码确认 Writer 阶段跳过、不会修改影片。MetaTube 搜索空结果（约 1041ms），JavBus 对该番号空结果（约 0ms），Amane 返回 8 项资料与 Poster/Thumb/Thumb 图片类型（约 2146ms），没有 Fanart；MDC-NG 的媒体路径映射仍缺失，未能纳入本次可用来源验证。不能把 Thumb 未经人工核对改存 Fanart，也不能声称所有来源均无图。预览会写入进程内来源测试历史/缓存，不更改正式影片、图片或原媒体。
- **MDC-NG 配置核验：** NAS 2.0.3 设置显示 MDC-NG 已启用，但 `pathMappings` 数为 0；插件状态为 `NotInstalled`，服务与 API 均不可达，配置地址指向容器回环接口。当前无法证明 MDC-NG 可见原媒体，更不能仅靠增加映射宣布该来源可用。源码提示由“配置映射后可重试”收紧为“先核对服务可用性及路径映射”；未改 NAS 配置、容器、媒体路径或来源启用状态。

## 2026-10-25 - DESKTOP-REMOTE-PLAYER-LOCAL-ORIGIN-ARGUMENTS

- **授权/范围：** 用户要求继续排查桌面端播放器只打开而未播放的问题，并明确先不构建。只调整 Windows Desktop 对系统关联播放器的远程 URL 启动参数；本地文件参数保持原状。不改 NAS、数据库、原始影片、用户手动数据或播放器设置。回退仅移除本次远程参数过滤。
- **现场证据/根因判断：** NAS 2.0.3 为测试影片签发的短时播放地址在同一 Windows 上无需跳过证书即可返回 HTTP 206，Range 读取 1024 字节 `video/mp4` 成功。Windows `.mp4` 默认关联迅雷影音，系统打开命令含 `/sopenfrom WndExplr /sstartfrom LocalFile`；现有 Tauri 实现把这套本地文件标记用于 HTTPS 视频 URL。迅雷影音 UI 确有独立“打开 URL”入口。通过该入口输入本机 3 秒合成视频后出现加载画面，之后窗口呈黑屏，未能据此证明播放器可正常播放；Shell 启动测试被自动执行策略拒绝，未尝试绕过。
- **处理：** 仅远程 URL 路径在展开系统关联命令后移除上述两个完整的本地来源参数对，保留 `/play`、URL 和其他参数；本地文件路径完整保留原关联命令。扩充 Windows 参数单元断言覆盖两种路径。
- **验证/限制：** `git diff --check` 静态检查；按用户要求不构建、不运行 Rust 测试、不安装新桌面端，因此该改动仍待安装版真实播放验收，不能宣称故障已解决。临时合成视频服务已停止，测试未访问或修改用户影片。后续需核对外部播放器是否支持带短时 Ticket 的 HTTPS Range 视频，并观察真实 UI 播放，而不能仅凭进程成功启动。
- **后续播放器实测：** 将本机合成测试视频延长至 15 秒，用仅绑定 `127.0.0.1` 的临时 HTTP 服务提供；迅雷影音“打开 URL”入口发出 `GET /probe-long.mp4`，UI 显示连续彩色测试画面。由此排除该播放器完全不支持 HTTP 视频的假设；此前 3 秒片段黑屏发生在播放结束后，不能作为不兼容证据。本次仍未运行改动后的 Desktop，也未验证 NAS HTTPS Ticket 在播放器内的实际消费。临时服务及播放器窗口均已关闭。
- **2026-10-25 真实 NAS 播放补证与根因修正：** 现有 Windows Desktop 2.0.3（已安装 `local-media-manager.exe`）点击 NAS 影片 #2249 的“播放影片”后，迅雷影音停留在首页；主播放器进程的实际命令行仅有已脱敏的 HTTPS Ticket URL，没有 `/play`，也没有 `/sopenfrom`、`/sstartfrom`。Windows 当前 `.mp4` 关联命令明确为 `Xmp.exe /play "%1" /sopenfrom WndExplr /sstartfrom LocalFile`；`git diff` 证实已安装版本对应旧 `open_media` 只传 `.arg(&source)`，候选源码才新增 `default_player_arguments`。因此现场故障的已证实差异是**旧桌面端遗漏关联命令的 `/play`**，不能把已安装版故障归因于本地来源标记；移除来源标记只是候选版远程 URL 参数保护。对同一影片重新取得短时 Ticket，NAS Range 请求返回 HTTP 206；把同一 HTTPS 地址手动填入迅雷影音“打开 URL”后出现真实播放画面，证明播放器能消费该 NAS 流，证书或网络并未阻止这次手动播放。仅查询了进程参数与短时 Ticket，未记录或保存 Ticket、媒体内容、原片及用户字段；测试后暂停播放器。候选 `/play` 参数逻辑尚未构建和安装，仍须在候选桌面端点击“播放影片”实测后才能宣称修复。

## 2026-10-25 - DESKTOP-REMOTE-PLAYBACK-FALSE-HISTORY

- **范围/状态：** 继续核对 Windows Desktop 2.0.3 远程播放的用户状态影响；本项仅真实复现和源码分析，没有构建、部署或修改播放记录。此前两次正常“播放影片”操作均未实际开始播放，原始影片、收藏和评分保持不变。
- **真实证据：** 两次从桌面端点击同一 NAS 影片后，迅雷影音仍停在首页；只读影片 API 返回该片 `PlayCount=2`，`LastPlayedAt` 对应第二次点击时间。之后手动经迅雷影音“打开 URL”播放同一 NAS 流，再次只读核对 `PlayCount` 仍为 2，证明手动播放不会调用 LMM 的记录接口。`src/services/desktopPlayback.ts` 在 `bridge.openMedia` 返回后立即调用 `bridge.recordPlayback`；`open_media` 的成功条件只有子进程 `spawn()` 成功；Server 的 `RecordPlaybackAsync` 每次都将 `PlayCount` 加一并插入 `PlayHistory`，且把 `Completed` 写为 1。现有链路没有确认播放器是否消费流，因此会把空播放器窗口记成一次已完成播放。
- **处理边界/后续：** 不自动回退这两条已写入的正式用户历史，也不以简单删除远程播放记录来掩盖问题。候选版本需要在不改变已确认的收藏、评分和正常播放历史语义下，以真实流消费或播放器确认作为记账依据；同时验证 Web、桌面本地文件、远程单文件及多文件播放不重复计数。用户当前要求先不构建，故正式安装版仍未修复、未验收；不得仅凭 `openMedia` 成功宣称播放成功。
- **候选源码处理：** `ResourceAccessTicketService` 为每个短时流 Ticket 记录是否收到过同资源的有效流请求；两个视频流入口仅在 `GET` 即将返回 HTTP 200/206 时标记，`HEAD`、图片 Ticket、错资源和失败响应均不计。新增认证后的只读 Ticket 状态接口；Windows Desktop 成功启动外部播放器后在票据有效期内最多轮询 30 秒，只有状态确认后才调用原 `recordPlayback` 一次。Web 的 `onPlay` 记账和桌面本地文件路径均未改；轮询不在视频响应上做数据库写入，不影响首字节返回。若桌面窗口在确认前关闭、状态接口持续不可达或播放器超过 30 秒才请求流，本次不会自动记录，属于需真机评估的漏记边界；不再以仅成功启动进程写入假记录。
- **验证/发布门槛：** 仅完成源码与 `git diff --check` 静态核对，配套补充 Ticket 作用域用例；按用户要求未构建、未运行测试、未部署。候选 Windows 与 NAS Bridge 必须版本匹配；需分别在播放器停留首页、实际请求流、重复 Range、多文件分段和 Web `onPlay` 场景实测播放次数、历史、首帧及 SQLite 前台耗时。候选通过前不得声称正式数据问题已修复。

## 2026-10-25 - MANUAL-METADATA-FULL-SCOPE-COVERAGE-GAP

- **授权/范围：** 用户要求只有所有同步来源确无可用结果时才称“无法补全”，并可导出番号/缺失项、人工填写后导入。本次只读核对当前候选源码与 NAS 2.0.3 的实际覆盖面；不构建、不执行批量补全、不写入影片或图片。
- **证据：** NAS 当前补全 Dry Run #13187 读取 2485 部 Standard，其中 1286 部不完整、398 部符合自动尝试条件、864 部文件名番号低可信、22 部番号冲突、2 部多番号；每批计划最多 20 部，Dry Run 不调用 Provider。现有候选 `ExportManualTemplateAsync` 只导出单次已执行任务中的 `NoResult`/`Partial` 项；`PreviewManualImportAsync` 也只接受该任务的这些 MovieId/番号。因此 888 部被排除项和未被 20 部样本选中的其余合格影片，不在该人工回填闭环中。
- **根因与处理边界：** “不符合自动尝试条件”不等于“已查完所有来源且无结果”；缺少独立的全库缺项/排除原因清单及相应安全回填会话。不得把随机批次的乐观预计完整数当实际补齐数，也不得简单扩大 20 部 Provider 批次或放宽番号保护来覆盖全库。后续实现应区分待自动查询、来源失败、来源正常但无结果、番号待人工核对，再将可回填项与当前 MovieId/番号绑定并执行空字段预检；无番号影片须先独立核对身份。
- **验证/状态：** 本轮仅 NAS 真实 Dry Run 与源码静态核对；无新全库导出/导入实现，不能称该用户需求已完成。现有人工会话导入本身也尚未构建或真机验证。
- **后续源码处理：** 复用现有缺项状态读取和人工回填服务，新增全库 Standard 不完整影片的 CSV 下载与独立预检/执行入口。清单按当前 MovieId、番号和缺失字段生成，区分“待来源补全”“番号待核对/冲突/多番号”，不把未查询的影片写成“无法补全”；无有效番号项目保留在清单中但跳过导入，须先在详情核对。导入复查当前 MovieId/番号/完整度，只填空白文本字段、保留 `IsScraped` 和用户数据，继续拒绝图片 URL；单次实际写入上限 100，预检令牌绑定 CSV。新增隔离用例覆盖未查询项目的清单/文本导入与无番号跳过。
- **新增实现的验证限制：** 仅完成源码和静态差异检查，遵照用户要求尚未构建、运行测试或安装验证；因此不能把全库导出/导入称为已可用。图片/NFO 网址或文件的人工导入仍未实现，批量人工回填的真实耗时与异常恢复待隔离及安装版验收。

## 2026-10-25 - PROVIDER-HTTP-CLIENT-REUSE-AFTER-START

- **授权/范围：** 用户要求核查首页修复长期无效及来源备用查询。只调整非 System 代理下 Provider 的 HTTP 客户端复用边界，保持已有代理、来源顺序、图片落盘及用户数据规则；按用户要求不构建、不部署。回退限 `ProviderHttpClients` 本次变更。
- **真实证据：** NAS 2.0.3 对确实缺 Poster/Fanart 的单部影片做只读来源预览，MetaTube 返回 Poster/Fanart/Preview 地址，但 JavBus 报“请求已开始后不能修改属性”的 `HttpClient` 异常。源码中 `ProviderHttpClients` 按代理配置缓存并返回同一个 `HttpClient`，JavBus、MetaTube 和网页来源调用者每次都修改其 `Timeout`/默认请求头；第二次请求会抛异常，且不同来源的默认头可能互相影响。
- **处理：** 仅共用连接处理器，每次创建独立 `HttpClient` 供来源设置超时和请求头；Cookie 不再进入处理器池键，Cookie 仍仅由来源调用者添加到客户端头。新增隔离用例断言同代理下客户端对象、超时和 Cookie 彼此隔离。处理器仍承担连接复用；未改系统代理路径。
- **图片修复真机小批结果：** NAS 2.0.3 图片任务 #13188 仅处理该部影片，创建到开始约 1.0 秒，约 4 秒后 Failed，返回 Poster/Fanart 均 `HttpRequestException`；原有 24 张正常截图保持，Poster/Fanart 仍为 0，全库图片异常仍 1207。MetaTube 的 Poster 指向内部图片服务，Fanart 指向外部图片主机；地址存在不代表下载成功。旧版任务摘要没有具体来源/HTTP 状态，不能据此断言均为 403；新源码已有来源/主机/状态摘要但尚未构建验证。
- **统计缺陷再确认：** 真机图片修复失败后旧智能整理“资料不完整”卡片 1528→1529，而健康统计真实不完整仍为 1286；这是旧部署版混入历史失败任务的已知口径问题。源码已拆分影片与任务统计，但未部署。离线资源关联只能恢复可证明归属的现有图片，定向补全受番号置信度、来源可用性和单批 20 部限制；重复点“修复”无法凭空补图。
- **验证/待办：** `git diff --check` 通过；未按用户要求运行构建或测试。后续需先运行隔离回归，再安装候选版单部重试并核对各来源失败证据及缺图数，确认代理出口/上游图片地址是否可下载；不得批量重试 1207 部或宣称修复已在 NAS 生效。
- **后续诊断补充：** 飞牛 CLI 当前 profile 无已保存会话，未取得 Docker 容器日志；不启动新 OAuth 登录或猜测图片失败 HTTP 状态。图片修复共用的 `ImageFailureSummary` 对无 HTTP 状态的 `HttpRequestException` 现记录 .NET 网络错误类别，并继续只显示来源/主机，不暴露完整图片 URL 或凭据。此补充仍未构建、未在 NAS 验证。
- **网络模式交叉核对：** NAS 设置接口显示全局 `providerNetwork.proxyMode=System`，但三份正式 Compose 均设置专用 `LMM_JAVBUS_PROXY_URL`，`JavBusProvider.EffectiveNetwork` 会优先把它变为 Manual，从而进入上述共享客户端池。故全局设置为 System 不能排除此根因；当前未取得运行容器环境变量，仍需安装版核验。
- **真机来源对照：** 强制刷新 NAS 2.0.3 来源连通探针，Amane、MetaTube、JavBus 均 Available，JavBus 约 486ms；随后对同一缺图番号绕过 Playground 缓存执行 JavBus 实际查询，0ms 就复现“请求已开始后不能修改属性”，失败类别为运行异常。说明连通探针通过不代表查询路径可用，当前旧版不能证明“JavBus 查无结果”。MDC-NG 为 ConfigurationError，亦不能计入已成功查询来源。
- **四来源逐项预览：** 对相同番号绕过缓存后，Amane 约 2.6s 返回空搜索结果；MetaTube 约 2.0s HTTP 200，提供 Poster、Fanart、Preview 地址；JavBus 如上在请求前异常；MDC-NG 0ms 无可用搜索结果且诊断为配置错误。Playground Writer 阶段跳过，没有写入影片。由此该影片不是“所有同步来源正常查询后仍无图”，主要待查 MetaTube 图片下载错误与 JavBus 查询修复后的实际结果。
- **运行环境补充：** 经已登录飞牛 Docker 页面只读检查，实际 Server 容器运行 `2.0.3`，且专用外部图片代理、JavBus 代理和内部 MetaTube 服务环境变量均存在。此前“尚未取得运行容器环境变量”只代表当时证据不足，现以此为准；未显示代理凭据或改变容器。
- **同屏统计复核：** 现有 NAS 2.0.3 首页显示 Standard 2485、已同步 1199、缺少信息 184、未同步 1102；因此影片本身不完整为 1286。紧接着打开智能整理显示资料不完整 1529、图片异常 1207，差额为 243；旧部署 revision 的 `AddMetadataAsync` 明确额外累计失败/阻塞/无结果 Sync 任务行。页面另列失败任务 246，说明重复修复失败还可能使资料卡继续上升。当前源码已移除该混计，仍待构建及安装版同屏验收。

## 2026-10-25 - METATUBE-PRIMARY-IMAGE-404-FALLBACK

- **授权/范围：** 用户要求调查“图片异常”长期不下降并尽量使用其他已配置来源。只在主 Poster 下载失败后补充 MetaTube 详情提供的直链封面候选；正常主图优先级、已有图片保护、来源配置、数据库和媒体文件规则不变。回退限本次 `FallbackImages` 候选处理，按要求不构建、不部署。
- **真实证据：** NAS 2.0.3 单部图片修复任务 #13188 的 Poster/Fanart 均失败；同一时间段 MetaTube Docker 日志记录 `GET /v1/images/primary/JAV321/ph-00120` 返回 HTTP 404，约 953 ms。该路径正是当前 MetaTube Provider 生成的 Poster 候选。详情响应另有外部 `cover_url`，而原源码因内部路径非空从不把它作为 Poster 备用候选。Fanart 外部下载的确切 HTTP 状态仍未核实，不能归因于同一 404。
- **处理：** `ProviderMetadata` 区分常规 `Images` 与失败后才使用的 `FallbackImages`；MetaTube 内部主图仍是默认 Poster，直链封面仅进入备用集合。公共图片失败后查询会枚举同番号的常规与备用图片，仍按类型与已尝试 URL 去重。新增隔离断言覆盖正常主图优先及 404 后直链候选可被发现。
- **验证/限制：** 仅静态检查本次文件的 `git diff --check`；用户要求不构建，隔离用例尚未运行，候选版未安装，不能宣称 404 已在 NAS 修复。直链图片实际能否经代理下载也尚未证明；安装版须先单部重试并核对任务日志、Poster/Fanart 文件与健康计数。

## 2026-10-25 - JAVBUS-REFERER-CROSS-SOURCE-SCOPE

- **授权/范围：** 用户要求排查外部图片下载和凭据作用域，只收紧普通同步与图片修复共用的 JavBus 图片请求头配置；保持来源优先级、Cookie 主机限制、图片覆盖规则及全部正式数据不变。回退限 `JavBusImageOptions` 的主机/已知来源 Referer 选项，不构建、不部署。
- **源码证据/根因：** 普通同步一次批量下载可能包含不同 Provider 的图片，但旧 `JavBusImageOptions` 设置了 JavBus Referer 却未设置 `RestrictedHost`。`ImageDownloadService.RefererFor` 对无限定主机的显式 Referer 应用于任何图片 URL，故 MetaTube 等外部图片也可能收到 JavBus Referer；这属于请求头作用域错误。当前没有外部 Fanart 的实际 HTTP 状态，不能据此断定它导致 #13188 的 Fanart 失败。
- **处理：** 将显式 JavBus Referer 限定在 JavBus 主机及子域；对已知的 JavBus/JavDB 图片主机使用各自来源 Referer，其他图片主机不附带 JavBus Referer。Cookie 继续限制在原 JavBus 主机。新增隔离断言覆盖 JavBus、JavDB 与无关外部主机。
- **验证/待办：** 已静态核对修改行；`MetadataSyncWorkflow.cs` 既有工作树为整文件 CRLF 差异，`git diff --check` 对其大量行报告换行导致的尾随空白，不能作为通过证明。隔离用例未运行，NAS 2.0.3 仍沿用旧行为。后续需在隔离测试和候选版单部实际图片下载中核对请求头、HTTP 错误、已有资源保护与成功率。

## 2026-10-25 - REPAIR-ENTRY-CURRENT-YIELD-AUDIT

- **范围与数据保护：** 响应用户对“资料不完整/图片异常”和两个修复入口长期不下降的疑问，只在 NAS 2.0.3 对正式数据执行两项 Dry Run 预检及只读结果核对；未点击执行、未联网请求 Provider、未改影片元数据、图片、媒体文件或手动数据。遵照用户要求不构建、不部署。回退仅取消本次未执行的预检任务记录，无正式数据恢复需求。
- **真实预检：** 离线元数据修复 #13189 扫描 2485 部 Standard、1594 部符合安全范围，未登记 Poster/Fanart/Preview/Screenshot/NFO 均为 0，可安全修复 0，预计完整影片 1199→1199、Poster 1365→1365、Fanart 1278→1278；871 部因番号低置信度、20 部因重识别不一致被排除。另有 1896 个资源位点无法匹配和 485 个未登记资源，不能据此认定可安全归属。上次 #13183 唯一 70 张可安全关联 Screenshot 已全部应用，故重复运行离线入口不再减少缺图数。
- **联网补全的计划边界：** 定向元数据补全 Dry Run #13190 扫描同一批 2485 部，真实不完整 1286，自动尝试合格池 398，固定只挑 20 部；1199→1219 是能力路由的乐观上限，不是实际修复。旧版真实执行 #13184 的 20 部仅 1 Completed、5 Partial、14 NoResult（详见 SMART-REPAIR-COUNTS-AND-IMAGE-FALLBACK），因此不能把 398 称为已证实可补齐；余下 888 部需先处理番号可信度、冲突或多番号，不应无依据强行同步。
- **根因与处置：** 离线入口只关联已有、可证明归属的文件，无法生成或下载 Poster/Fanart；当前已无安全候选。定向入口每批只试 20 部，外部来源故障和图片下载失败使结果可能为 Partial/NoResult。已在候选源码修正智能整理把失败任务混入“资料不完整”的统计及来源/图片回退链，但尚未安装，所以 NAS 旧卡片仍显示 1529，对照首页真实不完整 1286；“图片异常”1207 指缺可访问 Poster/Fanart 的影片数。此轮没有新的源码修复。
- **验证与防复发：** 两项预检均到达“等待确认/计划已生成”，未执行写入。后续验收应分别记录离线安全候选数、联网合格池、实际 Completed/Partial/NoResult、真实健康统计和图片实体数量；不要用任务创建数或乐观预计数冒充修复成功。新源码仍未构建、测试或部署。

## 2026-10-25 - COMPLETION-SAME-PROVIDER-IMAGE-FALLBACK

- **授权/范围：** 用户要求尽可能使用已配置来源补齐缺失图片，并核查长期无效的修复入口。本次只补“定向元数据补全”下载主图片失败后的同来源备用 URL 尝试；不修改 Provider 顺序、20 部批次上限、SQL Schema、已有图片覆盖、原始影片或用户手动字段。源码回退限本次 `MetadataCompletionWorkflow` 备用候选循环及配套用例，正式数据无需迁移。按用户此前要求不构建、不部署。
- **源码证据/根因：** MetaTube 详情已有主图和直链备用 `FallbackImages`，普通同步与单项图片修复已枚举备用候选；定向补全原实现仅对 `metadata.Images` 下载一次，主图片端点 404 后直接进入下一个 Provider，未尝试同一详情中的直链。NAS 2.0.3 曾实测 MetaTube 主 Poster 404，故此路径有现实触发条件；不能由此证明直链一定可下载。
- **处理：** 定向补全仅对主图未落盘的目标类型逐个尝试同 Provider 的 `FallbackImages`，按类型与 URL 去重；备用成功即停止该类型继续下载，仍使用 `overwriteExisting=false`，并在日志记录主图失败、备用成功或具体来源/HTTP 失败。新增隔离用例覆盖主图 403、同来源备用成功、后续 JavBus 不再请求、已有标题不覆盖。
- **验证/限制：** 两个修改文件的 `git diff --check` 无空白错误；用户要求暂不构建，因此用例未运行，源码未在 Windows/NAS 安装版验收。需在候选版对单部有该 MetaTube 地址的影片复测实际 Poster 文件、任务日志和健康计数，再决定是否批量补图。
- **同类请求头核对：** 定向补全原有 `JavBusImageOptions` 也把显式 JavBus Referer 应用于任意图片主机，虽 Cookie 已限 JavBus 主机，但与普通同步刚修正的 Referer 作用域不一致。现将定向补全的显式 Referer 限于 JavBus 主机，对已知 JavBus/JavDB 图片主机使用各自来源 Referer；其他外部域不携带 JavBus Referer。新增隔离用例检查无关图片主机收到请求但不收到 JavBus Referer。此为源码横向修正，实际图片服务器是否要求其他 Referer 仍须安装版单部验证。

## 2026-10-25 - COMPOSITE-MIXED-SOURCE-FAILURE-NOT-NORESULT

- **授权/范围：** 用户要求只有全部同步来源正常查询且无可用结果时才保留“无法补全”结论。本次只修正普通同步组合来源在混合“无结果/请求失败”时的终态判断；不改变 Provider 顺序、来源启用状态、数据库写入、图片覆盖或用户数据。回退限 `CompositeAsync` 的失败计数及最终异常条件，正式数据无需迁移。按要求不构建、不部署。
- **源码证据/根因：** `CompositeAsync` 原条件仅在所有来源的搜索均抛异常时才将无匹配标为失败；只要有一个来源正常搜索但返回空，另一来源请求失败，`merged=null` 仍返回给同步任务并落为 `NoResult`。详情阶段抛异常也没有增加失败计数。该判定把未完成来源核查误写成全部无结果，和已修正的定向补全状态不一致。
- **处理：** 组合来源只要没有有效元数据且任一来源搜索或详情失败，就抛带明确说明的网络异常；普通同步候选循环也把这种异常保留为 Failed，而非再次包成 NoResult。所有已尝试来源均正常返回空/无可用详情时仍保持 NoResult。某来源失败但其他来源提供有效元数据时继续合并，不改变成功写入路径。新增隔离用例覆盖搜索空+另一来源失败、详情失败+另一来源无匹配，以及真实同步任务终态/原有影片状态保护。
- **验证/待办：** 当前仅源码静态核对；隔离用例未运行、NAS 2.0.3 未安装该修正。候选版需分别验证普通同步 `NoResult` 与 `Failed` 的真实任务日志和状态，确保失败项可重试，避免错误声称所有来源都查无结果。
- **预检跳过的同类修正：** `ProviderDiagnosticsService.FilterMovieProvidersAsync` 可在执行前因健康缓存或 MDC-NG 路径映射禁用已配置来源；若剩余来源正常返回空，旧普通同步仍会误给 `NoResult`。当前源码记录本次被跳过的已配置来源，在无元数据贡献时改为 `Blocked` 并说明来源未完成核查；如果另有真实详情请求失败则优先记 `Failed`。显式选择单一来源时仅检查该来源，不把其他配置来源算进来。新增隔离用例模拟 JavBus 健康缓存不可达、MetaTube 查空，断言任务为 Blocked、JavBus 未请求、影片未写入。网络/预检暂时故障继续不计入“稳定资源失败”连续次数。仍需在安装版观察自动任务再次扫描时的重试节奏与任务中心数量。

## 2026-10-25 - MIXED-PROVIDER-IMAGE-HEADERS-CORRECTION

- **授权/范围：** 延续用户要求排查图片来源和跨来源回退，仅纠正候选源码的图片请求头作用域及对应断言；不改来源顺序、图片覆盖规则、正式数据或 NAS 配置。按用户要求不构建、不部署；回退仅涉及本次 per-image options 传递与 JavBus Referer 配置。
- **证据/根因：** 上文 `JAVBUS-REFERER-CROSS-SOURCE-SCOPE` 误把“所有外部域名均不带 JavBus Referer”作为正确行为，与项目既有 `JAVBUS-REFERER-CREDENTIAL-SCOPE-20261024` 现场结论冲突：JavBus 外部 CDN 图片需要 JavBus 来源页 Referer，但 Cookie 只准发送到 JavBus 主机。真正的作用域问题在普通同步把混合 Provider 的图片放进同批下载，却给整批使用同一个 JavBus options。该上文处理结论已被本条更正。
- **处理：** 普通同步按每张图片的 Provider 选取 Referer/Cookie/Bearer 配置；JavBus 来源图片跨 CDN 保留 JavBus Referer、Cookie 限制到 JavBus 主机，MetaTube 图片不继承 JavBus 请求头；定向补全的 JavBus 来源图片也恢复该规则。隔离断言新增混合来源批次与跨 CDN Referer/凭据作用域。
- **验证/限制：** 当前仅静态核对源码与断言，尚未运行隔离用例或在安装版验证外部图片 HTTP 结果。此前 #13188 的主 Poster 404 已有 NAS 日志，Fanart 的真实响应码仍未知；不能凭此次请求头调整声称缺图已修复。

## 2026-10-25 - ACTOR-AVATAR-SOURCE-FALLBACK-AND-REDIRECT

- **授权/范围：** 延续用户对演员头像补全、图片来源与同类缺陷的排查，只修改演员头像候选下载的失败回退和已有图片下载器的受控跳转复用。保留演员资料合并顺序、已有头像 `overwrite=false`、原始影片、手动资料、数据库及 NAS 配置。源码回退限 `ActorProfileProviders.CompleteMissingAsync` 的头像循环与 `MovieImageImporter` 请求路径；按要求不构建、不部署。
- **源码证据/根因：** `CompleteMissingAsync` 原先只取第一个可信且有头像 URL 的候选，即使导入返回下载错误也直接给该演员计一次跳过，不尝试后续已查到的头像来源或 JavBus 兜底。`MetadataImages` 的 HttpClient 禁止自动跳转，但演员头像使用单次 `GetAsync`，来源发生 302 时不能到达 CDN；原实现还把 Cookie/Bearer 加到客户端默认请求头，而电影图片下载器已采用逐跳按目标主机限制凭据的逻辑。
- **处理：** 对已启用图片下载的可信头像候选按原来源顺序、同来源 URL 去重逐一尝试，失败继续下一来源，全部失败后再试 JavBus；JavBus 兜底的首个关联番号头像下载失败时继续查后续关联番号，而不提前返回 0。成功或导入器确认已有有效头像时立即停止，跳过计数每个演员最多加一次。演员头像改用公共图片下载器的最多五次受控跳转，JavBus 来源页 Referer 可到 CDN，Cookie/Bearer 每一跳仅发送到配置主机。
- **验证/限制：** 新增受控 302 跳转的隔离断言，检查 JavBus Referer 继续到 CDN 而 Cookie 不跟随、Amane Bearer 不跟随；本轮只完成静态检查，断言与真实 NAS 头像来源尚未重跑。现有 2.0.3 未包含修改，不能据此报告新增头像数或下载成功率；候选版需先对少量缺头像演员核对来源日志、图片实体和原头像保护，再扩大范围。

## 2026-10-25 - SYNC-RECOVERED-CORE-IMAGE-STATUS

- **授权/范围：** 延续用户对“部分图片写入失败”和修复后仍显示部分完成的排查，仅调整普通同步在下载结束后的 Poster/Fanart 失败汇总。每次来源失败的任务日志、其他图片类型的失败提示、下载顺序、已有图片保护和正式数据均不变；源码回退限本次 `unresolved` 判定。按要求不构建、不部署。
- **源码证据/根因：** 普通同步将主来源失败和备用来源成功一并保留在 `allFailures`/`allSaved`。旧 `unresolved` 仅用 `recoveredTypes` 和同类型原失败次数判断；两个 Poster URL 失败而后续某个 Poster 成功时，仍可能把已解决的 Poster 计入部分失败。主批次内一个同类型图片成功、另一个失败时也没有按最终实体判断核心图片是否已补齐。
- **处理：** Poster/Fanart 若本次下载结果已有可用实体，则来源失败仍逐条记入日志，但不再作为“核心图片未完成”的终态依据；仍缺实体时继续报告失败。Preview/Thumbnail 等非核心图片仍保留原有逐项告警判定。
- **验证/限制：** 当前仅静态核对，未运行用例或候选版实际同步；NAS 2.0.3 的任务状态与两类统计尚不会改变。安装后需以“主地址失败、备用地址成功”和“所有地址失败”两类单部样本核对日志、任务终态及实际图片文件。

## 2026-10-25 - HOME-HEALTH-FILTER-WALL-CONSISTENCY

- **授权/范围：** 延续用户对首页缺少信息/未同步卡片、筛选同步数量一致性的要求，只调整影片墙接收首页健康状态时的前端初始状态和当前条件构造；不改变 Dashboard/搜索 SQL、入队资格规则、影片元数据或正式数据。回退限 `MovieWall` 的状态初始值/条件优先级与 `MediaPage` 路由键、标签展示。遵照要求不构建、不部署。
- **源码证据/根因：** 首页导航传入 `health=incomplete|unscraped`，`MediaPage` 将其作为 `defaults.metadataStatus`。原 `MovieWall` 下拉状态却始终初始为 `all`，实际请求又优先使用 `defaults.metadataStatus`，因此页面显示“全部数据”但请求仍按健康状态筛选；用户在页面改下拉值也会被旧默认值覆盖。相同健康路由可重用 sessionStorage 中的旧搜索/评分/库条件，使首页卡片数与目标列表数不同。
- **处理：** 显式健康状态成为进入影片墙的初始下拉值，后续请求使用当前下拉状态；健康入口不恢复旧 sessionStorage 附加筛选，同一路由参数变化时重新初始化；健康筛选值显示对应中文名称，避免旧健康标签在用户切换后继续显示。列表与筛选同步仍共用 `BuildAdvancedSearchPlanAsync`，候选数与新建任务数的区别仍由入队结果中的新建/复用/跳过/失败说明。
- **验证/限制：** 前端 `pnpm exec tsc --noEmit` 最终通过，未生成 Web/桌面构建产物，NAS 2.0.3 页面未更新。候选版需在相同 NAS 数据上核对首页卡片数、进入影片墙总数、修改资料状态后列表和筛选同步预览数，并记录已有任务复用及跳过数；不能把筛选匹配数直接宣称为新建任务数。
- **同次检查发现：** 首次 `tsc --noEmit` 在未构建的人工补录预检页面报 `Typography` 不支持 `display="block"` 属性（TS2769）；仅将该样式移入 `sx.display` 后复查通过。此为类型修正，未改变补录数据规则或执行入口，仍需候选版实机验收。

## 2026-10-25 - FILTER-SYNC-SUBMISSION-COUNT-EXPLANATION

- **授权/范围：** 延续用户对筛选结果与实际入队数不一致的排查，仅改影片墙筛选同步确认与提交后结果呈现；不改变匹配 SQL、任务创建/查重规则、任务中心全局计数或正式数据。源码回退限 `MediaPage` 本次结果对话框与确认文案，按要求不构建、不部署。
- **源码证据/根因：** `/filter-sync/preview` 返回当前筛选匹配影片数；提交端 `EnqueueManyAsync` 将这些 ID 分为新建、复用、无番号跳过和验证未通过四类，四类总和才是提交时匹配数。任务中心“任务总数”通过 `Tasks` 全部可见历史记录按类型/终态分组，绝非本次批次大小。旧页面仅在 3.5 秒 Snackbar 显示后端说明，确认框则把匹配影片数简称“将同步”，容易被理解为等量新建任务。
- **处理：** 确认框明确为匹配数及复用/跳过规则；提交后保留可关闭的结果对话框，显示提交时四类计数、预览与提交间筛选变化、前十条跳过/未创建原因，并说明任务中心总数口径。未在预览后承诺精确新建数，因为两次请求间任务/资料可变化。
- **验证/限制：** `pnpm exec tsc --noEmit` 通过，未生成构建产物或修改 NAS 2.0.3。候选版需实际在同一筛选条件下核对预览数、结果四类总和、任务 ID 数与任务中心对应任务记录；历史任务总数不能作为本批验收值。

## 2026-10-25 - METATUBE-IMAGE-QUERY-PRESERVATION

- **授权/范围：** 延续用户对图片 403、来源回退及演员头像补全的排查，仅调整 MetaTube 返回的 HTTP(S) 图片 URL 解析与下载后来源地址保存。图片落盘位置、覆盖保护、Provider 顺序、媒体和用户手动数据不变；源码回退限 MetaTube URL 处理、公共 `SavedImage.SourceUrl` 脱敏及演员头像来源地址保存。按要求不构建、不部署。
- **源码证据/根因：** `MetaTubeProvider` 对主封面、备用封面、Fanart、Preview 和演员头像统一调用 `StripQuery`，无条件删除 `?` 后参数；需要签名或变体参数的地址将以错误 URL 下载。当前尚无 NAS #13188 外部 Fanart 原始响应码/查询参数证据，不能认定这一点就是该次失败的实测根因。
- **处理：** Provider 下载候选仅去除 URL fragment，保留查询参数供实际 HTTP 请求；图片成功或复用后写入 Images.SourceUrl 前统一剥除查询/fragment，避免将可能的签名参数保存到数据库。图片失败证据与演员头像导入警告改用错误类型、HTTP 状态或网络类别，不再拼接可能含完整 URL 的异常原文。补充假签名参数的隔离断言覆盖 Poster 备用地址、Fanart、Preview、演员头像、来源地址脱敏和失败日志脱敏。
- **验证/限制：** 目前仅静态核对，隔离断言未运行，新候选源码未安装。真实图片主机是否需要参数、URL 是否会过期及新路径是否能下载，必须在候选版单部同步/补图中用响应状态和最终图片文件验证；现有 NAS 2.0.3 行为未改变。

## 2026-10-25 - SERVER-HEALTH-INFO-LOG-FLOOD

- **授权/范围：** 延续用户对 NAS 资源稳定性及超大日志的排查，仅收紧 Server 内 ASP.NET Core 成功请求的框架 Info 日志；保留应用任务日志、Warning/Error、健康检查频率、接口与全部正式数据。源码回退限 `Program.cs` 两条日志过滤器。按用户当前要求不构建、不部署。
- **真实证据/根因：** NAS 2.0.3 Server 容器运行日志在健康探测期间反复出现 `Executing endpoint HTTP: GET /health`、`Setting HTTP status code 200`、`Writing value ... as Json` 和 `Executed endpoint`；Compose 每 15 秒探测一次。源码原本只将 `Microsoft.AspNetCore.Hosting.Diagnostics` 限到 Warning，未限制产生日志的 `Microsoft.AspNetCore.Routing.EndpointMiddleware` 与 `Microsoft.AspNetCore.Http.Result`。这证明健康探测产生冗余日志；尚不能仅凭该样本断定历史 2.6 GB 日志全部由此造成。
- **处理/防复发：** 将上述两个框架类别的最小级别设为 Warning，保留业务级任务和故障证据；后续候选版验收对比同样 15 秒健康探测窗口内的容器日志条数、日志增长速率及 Warning/Error 可见性，不以关掉健康检查掩盖问题。
- **验证/限制：** 已核对过滤类别与真实日志类别一致，`git diff --check` 通过；用户要求暂不构建，因此没有候选运行态前后数据，NAS 2.0.3 日志行为未改变。

## 2026-10-25 - MANUAL-CATALOG-NUMBER-REVIEW-GATE

- **授权/范围：** 延续用户要求全库缺项导出、人工查证后填写导入，仅收紧候选全库 CSV 的番号待核对行预检和执行保护。可信番号、单会话补录、已有字段保护、评分/收藏/媒体及 NAS 正式数据不变；回退限 `MetadataCompletionManualImport` 的 Result 核对条件及专项用例。按要求不构建、不部署。
- **源码证据/根因：** 全库导出将文件名低置信度、番号冲突、多番号标为待核对，但导入只检查数据库 `HasNumber` 和 MovieId/Code 相同；若数据库已有非空番号，用户未核对就填写字段仍可写入，和导出的待核对提示不一致。另有 PosterUrl/FanartUrl 列目前仍拒绝回导，不能宣称图片人工导入已完成。
- **处理/防复发：** 导出提示待核对行先在影片详情确认，确认现有番号正确后将本行 Result 改为“番号已人工核对”；全库预检与实际逐部写入前均复算当前文件名/番号状态，待核对且无该标记的行跳过。无数据库番号的行继续跳过，番号在导出后变化仍冲突；普通可信番号和已执行单会话导入不受此门槛影响。新增隔离断言覆盖低可信文件名未确认跳过、确认后填入原空字段。
- **验证/限制：** 当前仅源码静态核对，专项用例未运行，候选版未安装；用户必须亲自核对番号后填写确认标记。仍需在候选版实际导出、修改、预检、执行及刷新健康统计，验证已有用户资料保护。

## 2026-10-25 - MANUAL-IMAGE-URL-IMPORT-GAP

- **范围/证据：** 继续核对全库缺项 CSV 的图片回填能力；仅做源码只读审查，未访问填写的网址或修改正式数据。CSV 具有 PosterUrl/FanartUrl 两列，但 `PreviewManualImportAsync` 遇到非空即返回 Conflict；页面明确说明图片 URL 暂不回导。
- **原因/当前边界：** 现有图片下载器用于已配置 Provider 返回的 URL，`SendWithRedirectsAsync` 不校验任意手填地址及每次跳转是否指向内网；`PublicResourceProxy.IsBypassed` 只是代理路由判断，不是阻止请求的安全门。直接把任意 CSV URL 接入下载器可能请求 NAS 内部地址，且现有详情上传接口是用户逐部替换图片，不符合批量只补缺失的保护规则。
- **处理/待验证：** 保持图片 URL 列拒绝回导和现有正常图片不覆盖。真正支持该能力时需先实现每跳外部地址校验、内容和大小验证、仅缺失图片落盘及逐项失败/来源记录，再做隔离和安装版小批验收；不能仅因 CSV 有列就宣称人工图片导入可用。按用户要求不构建、不部署。

## 2026-10-25 - SMART-ORG-COMPLETENESS-SOURCE-FLAG

- **授权/范围：** 用户要求查明“资料不完整”长期不下降及修复入口作用；仅修正智能整理统计条件，保留现有完整度规则、未刮削原因标签和正式数据。按要求不构建、不部署。
- **源码证据/根因：** `AddMetadataAsync` 原先把所有 `IsScraped=0` 且没有 NFO 导入记录的标准影片列为“未刮削”，即使它们已经具备完整度规则要求的全部字段和实体文件；页面却将卡片解释为“缺少核心资料的影片计数”。因此修复资料后仅剩来源标志缺失时，卡片仍不下降，也可能与元数据健康统计不一致。历史失败任务混计问题已在此前源码移除，二者是独立原因；尚无正式库逐行统计证明本次截图 1382 中具体有多少属于此类。
- **处理/防复发：** “未刮削”类也必须满足 `NOT Complete`；有来源记录且缺字段的另一分支不变。增加隔离用例：已具备全部核心字段、Poster/Fanart/NFO 实体但 `IsScraped=0` 且无 NFO 导入记录的影片不计入资料异常。未更改影片的 `IsScraped`、元数据或图片，也不伪造成功同步记录。
- **验证/限制：** 静态核对条件与 `MetadataHealthDefinition.Complete` 一致；用户当前禁止构建，新增用例未运行，新条件未安装在 NAS 2.0.3。候选版需在相同正式库同屏对照完整度健康统计和智能整理资料卡，并逐部核实差异；不能把卡片预计下降量当作已测数据。
- **2026-10-25 11:10 JST 只读复核：** 当前 NAS `/health` 仍报 2.0.3；`/api/metadata/health` 返回 Standard 2485、Complete 1199、Incomplete 1286，`/api/smart-organization?category=metadata` 的资料卡也为 1286，首页 1199/184/1102。故本次源码修正对当前正式数据的预计下降量是 0，不能归因截图里的 1382→1286；截图是更早的状态，现时两处统计已一致。仍需候选版验证边界用例。

## 2026-10-25 - SMART-ORG-EXPLICIT-FILE-REFRESH

- **授权/范围：** 用户反馈“修复后数字总是不变”，继续排查智能整理缓存；仅让该页的显式“刷新”重新扫描，不改后台轮询频率、媒体文件、统计规则或已有成功图片。源码回退限 `SmartOrganizationReader`、对应 API、Bridge 调用与页面刷新入口。
- **源码证据/根因：** 图片异常依赖 `lmm_file_exists(Images.FilePath)` 检查磁盘，智能整理缓存却只用 SQLite 主库/WAL/SHM 修改时间作戳。外部恢复/删除已登记的图片文件、且没有数据库写入时，点击页面“刷新”仍直接返回旧报告；结果可能长期不变。该原因只影响此类文件变化，不能解释 Provider 查询无结果时数字不降。
- **处理/防复发：** API 接受单次显式刷新标志，跳过旧缓存但仍与当前全量扫描共享同一运行任务；智能整理页和首页手动“刷新统计”触发一次全扫描。问题汇总视图先完成一次刷新，再从新缓存分别取各类别。普通首页导航、数据变更和轮询仍按已有缓存策略，避免每次打开都扫描全库。202 待生成轮询在首个请求后移除刷新标志，防止每次轮询重新启动扫描。增加无 DB 写入时显式刷新只重建一次的隔离用例。
- **验证/限制：** 代码尚未构建或运行；需候选版实测在已登记图片文件的外部恢复场景下，普通读仍复用缓存、点击刷新更新类别数量，并观察扫描耗时和前台响应。NAS 2.0.3 尚不具备此行为。
- **同期图片只读复核：** 当前 NAS 2.0.3 智能整理图片卡为 1207，健康统计缺核心图片影片也为 1207；2485 部标准影片中 Poster 实体 1365、Fanart 实体 1278，故 1120 部同时缺 Poster/Fanart，另 87 部只缺 Fanart（按当前健康统计集合推得）。这次读数低于用户截图 1220，不证明图片来源链已修好，也未执行图片写入。
- **修复能力只读复核：** 现有离线 Dry Run #13189 为 `PreviewReady`，2485 部扫描、1594 部进入安全范围，但 `safeRepairs=0`，完整数投影 1199→1199；没有可关联的现有资源可让该入口继续下降。定向补全 Dry Run #13190 同为 `PreviewReady`，1286 部不完整中 398 部自动候选，每批只选 20 部；只是可尝试数量，不保证网站返回资料或图片。上述查询未执行正式修复任务。

## 2026-10-25 - IMAGE-REPAIR-NUMERIC-STUDIO-NUMBER

- **授权/范围：** 用户要求实际检查图片修复功能；在 NAS 2.0.3 对一部缺 Poster/Fanart 的现有影片执行单部图片修复，按已确认的现有图片保护规则。源码仅让图片修复复用主同步已经使用的番号提取器和 Provider 同号比较规则，不更改号码规则文件、Provider 启用状态、已有图片、媒体和用户手动数据。按当前要求不构建、不部署。
- **真实证据/根因：** NAS 影片 #538 数据库番号 `435MFCS-087`，原本仅有 Screenshot，无 Poster/Fanart。图片修复任务 #13191 从创建到开始排队等待 1091ms，随后直接 Failed，日志“仍缺少 Poster、Fanart。没有可用于图片刮削的番号。”；任务没有发起任何网站查询，前后图片异常均为 1207。源码图片修复只调用 `NormalizeSyncCode`，其 `MovieCodeNormalizer` 正则要求字母前缀，拒绝合法的数字片商前缀；而主同步已先调用规则驱动的 `IMovieNumberExtractor`，规则 `NumericStudioSeparated` 能识别这种番号。图片修复详情比较还只做字符串压缩相等，未复用主同步的 `AreEquivalent` 对 Provider 编号别名及 ExternalId 交叉验证。
- **处理/防复发：** 图片修复使用与主同步同一 `IMovieNumberExtractor` 规范化及低置信度门槛；未注入提取器的旧调用者仍走旧兼容分支。Provider 结果用同一 `AreEquivalent` 判定，数字片商前缀省略只有 ExternalId 精确佐证才允许。补充 `435MFCS-087` 规则、图片修复实际进入 Provider 查询、别名详情被接纳的隔离用例；有效现有图片不覆盖。
- **验证/限制：** NAS #13191 旧版真实失败已确认；候选修复尚未构建/运行，所以不能称该片图片已补齐，图片异常仍为 1207。需候选版对 #538 单部重试，核对请求来源、HTTP 错误、实际 Poster/Fanart 落盘及异常计数，随后横向检查其他数字片商前缀。旧 #13188 任务及日志已被任务清理，无法再读，保留先前记录的 404 证据但不重新推断其完整来源链。
- **同日对照任务：** 对普通番号 `PH-120`（影片 #1627，仅有 Screenshot）在现有 NAS 2.0.3 执行单部图片修复 #13192；创建至执行等待 1198ms，确实进入“仅请求缺失图片”和“下载缺失图片”，约 6.7 秒后 Failed，摘要只显示 Poster/Fanart 各一项 `HttpRequestException`，未列来源名、主机或 HTTP 状态；图片仍仅 Screenshot，图片异常 1207→1207。它与 #13191 的“番号门槛前失败”是不同层次的问题。候选源码已有 `ImageFailureSummary` 按来源/主机/状态记录并尝试备用来源，尚未安装，无法从 #13192 旧日志反推出全部来源是否尝试。
- **Provider 范围核对：** 同期只读读取当前 NAS `/api/settings/all` 并仅输出非敏感开关，MDC-NG、Amane、MetaTube、JavBus 均为启用且允许图片下载。因此 #13192 失败不是四个来源整体被设置关闭；但旧任务日志不证明它实际逐站查询，也未显示最终 HTTP 状态。候选源码的 `FindAlternateImagesAsync` 遍历已启用来源并去重 URL，待构建后必须用 #1627 的新任务日志核对实际来源顺序、返回状态和落盘结果。

## 2026-10-25 - PROVIDER-DETAIL-404-IS-ITEM-MISS

- **授权/范围：** 用户要求缺图时继续尝试所有可用来源，横向核对同类 Provider 失败处理；仅改 MetaTube/JavBus 单部详情 HTTP 404 的语义。搜索结果为零、连接失败、认证/403、限速和健康检测机制保持原规则。按要求不构建、不部署。
- **源码证据/根因：** MetaTube 搜索 404 已返回空候选，但详情 404 在 `GetJsonAsync` 内连续重试三次、做网络探测，再包装为 `ProviderNetworkException`；JavBus 搜索 404 已为空，但详情 404 抛 `InvalidOperationException`。`CompositeAsync` 将这些单部详情异常报告为 Provider 运行时失败，`ProviderDiagnosticsService` 会把整个来源标记不可达，后续影片的 `FilterMovieProvidersAsync` 因此跳过它。这把“这部没有详情”误当成“网站整体不可用”，与继续查询其他来源的目标冲突；#13192 的旧任务日志只暴露图片下载异常，不足以证明它当次触发了此分支。
- **处理/防复发：** MetaTube 详情 404 立即返回空详情标记，不重试也不伪造图片；JavBus 详情 404 返回空页并在详情入口转为 `null`。Composite 和普通同步已经会把 `null` 当成当前候选无详情并继续，不会调用 ProviderFailure；其它 HTTP 错误保持原处理。新增两来源详情 404 的隔离用例，保留 JavBus 403/429 异常用例。
- **验证/限制：** 仅静态核对；测试未运行、候选版未安装。后续需用候选版对可复现的详情 404 和下一部正常影片做连续运行，确认前者标记为单项无结果、后者来源仍可用，并检查任务日志和最终图片写入。

## 2026-10-25 - AMANE-MOVIE-HEALTH-FILTER

- **授权/范围：** 继续核对“启用全部来源”和实际任务调用范围，仅修正 Amane 影片元数据来源的健康探测、任务前过滤和可见日志。演员独立补全、令牌、远端任务续跑及媒体/用户数据不变；按要求不构建、不部署。
- **源码证据/根因：** `ProviderDiagnosticsService` 周期探测的 Amane 项使用演员资料接口；`FilterMovieProvidersAsync` 只过滤 MDC-NG、MetaTube、JavBus，不过滤 Amane。运行时 `ReportRuntimeFailureAsync("Amane")` 虽将其缓存状态置为不可达，后续影片任务仍继续调用它，可能反复等待较长的远端任务超时。任务开始时的 `skippedSources` 也未列 Amane；因此仅凭四个设置开关均为启用，不能认定四站在当次任务均被查询。
- **处理/防复发：** 正式 Bridge 已注册的 `AmaneProvider.TestConnectionAsync` 优先作为 Amane 影片资料健康探测；电影同步过滤 Amane 不可达状态并将其列入未完成核查来源。图片修复同样记录本次所选来源的健康/路径跳过，不再宣称“全部来源均无图”；各来源被暂时跳过时通过已有 `ProviderLog` 写入任务日志。仅在当前任务选择该来源时记录跳过，避免单来源任务误报其它来源。新增 Amane 运行时失败后跳过并记录原因的隔离用例。
- **验证/限制：** 源码改动与测试均未构建运行；NAS #13192 的旧任务没有来源日志，不能据此证明 Amane 当次被跳过或超时。候选版需在 Amane 正常及不可达两种实际状态下核对健康探测、任务日志、剩余来源继续执行与前台响应。

## 2026-10-25 - SMART-REPAIR-ACTIONABILITY-RECHECK

- **范围/数据保护：** 回应“资料不完整/图片异常修复后仍不下降”的功能质疑，仅只读复核 NAS 2.0.3 统计、两项既有 Dry Run 与失败任务；未再次执行大批补全、未改数据库/图片/原片/手动资料，仍不构建、不部署。此项无正式数据回退需求。
- **现场证据：** `/api/metadata/health` 为 2485 部 Standard、1199 部完整、1286 部不完整；Poster 缺 1120、Fanart 缺 1207，图片异常 1207。旧智能整理资料卡当前 1288，比健康统计多 2；任务异常列表正包含先前单部图片修复失败 #13191（MovieId 538）和 #13192（MovieId 1627），符合旧版把失败 Sync 任务混计的源码路径。截图 1382/1220 是更早的状态，不能与当前数字直接作本轮修复前后对照。
- **可修复范围：** 离线 Dry Run #13189 扫描 2485，安全关联项 0、`canExecute=false`，预计完整 1199→1199，故此入口当前不能降低这两类数字。定向补全 Dry Run #13190 检出 1286 不完整，398 部满足自动尝试条件，但仅选 20 部且尚未调用来源；另外 864 部低置信番号、2 部多番号、22 部番号冲突需先核对，不能强行写入。398 是可尝试数，不是必然补齐数。此前真实 20 部批次 #13184 仅 1 Completed、5 Partial、14 NoResult，完整数 1113→1117、图片异常 1211→1207；说明功能确实有少量效果，但远未覆盖缺项总量。可用网站结果及下载成功率仍需逐部实际验收。
- **结论/后续验收：** 两按钮作用不同：离线关联已存在且能证明归属的图片/NFO；定向补全联网查询且只填空字段。当前旧版图片修复 #13191 在番号识别前失败，#13192 进入下载后失败，候选源码有对应号码识别、来源回退和错误说明修正但尚未运行。候选版应先单部重试这两类样本，验证来源、HTTP 状态、实体落盘及计数，再决定扩大批次；若仍有来源未查，不能标成“全部来源无结果”。

## 2026-10-25 - COMPLETION-IMAGE-DOWNLOAD-DISABLED-AND-FALLBACK-ONLY

- **授权/范围：** 继续检查“定向元数据补全”是否会误报所有来源无结果；仅修正图片地址存在但下载开关关闭、以及来源只返回备用图片地址的处理。现有字段只填空、图片不覆盖、20 部批次、Provider 顺序与正式数据均不改；候选源码回退限 `MetadataCompletionWorkflow` 本次分支与两项隔离用例。按用户要求不构建、不部署。
- **源码证据/根因：** 原 `HasValue` 只检查 `Images`，遗漏 `FallbackImages` 中独有的 Poster/Fanart URL，导致该来源图片分支根本不运行；若 `Images` 有目标地址而 `DownloadImages(provider)=false`，流程静默跳过下载，其他来源也没有可写字段时返回 `NoResult`，文字称“所有已尝试来源均未返回可写入字段”，混淆配置阻止与网站无图。
- **处理/防复发：** Poster/Fanart 可用地址判断合并主/备用 URL；备用地址仍按现有下载、校验和已有图片保护路径执行。下载关闭时写入项目日志和 `ImageDownloadDisabled` 错误，若本项最终无写入则明确标为 `Failed` 并提示检查来源设置，不认定所有来源无图。新增备用地址独有时落盘、两个来源图片下载关闭时不误判无结果的隔离断言。
- **验证/限制：** 仅静态复核代码路径与用例，遵照用户“先不要构建”，未运行测试或真实候选版；当前 NAS 四个来源的图片下载开关此前实测均开启，因此本缺陷不能被当作当前 1207 部缺图的已证实主因。后续候选运行需核对任务日志、实际图片实体和计数。
- **现网来源只读检查：** 2026-10-25 11:32 JST 对 NAS 2.0.3 执行 Provider 健康探测，只记录状态与耗时：Amane Available 71ms、MDC-NG ConfigurationError 4ms、MetaTube Available 2ms、JavBus Available 549ms。旧版 Amane 状态只探演员接口，不证明影片元数据接口或每张图片可下载；MetaTube/JavBus 可达也不证明目标番号有结果。MDC-NG 的旧版状态标签不能单独证明配置错误，原始提示经脱敏分类为服务不可达并建议检查 URL；该来源不能计为已完成影片来源核查。未运行任何影片同步或下载。

## 2026-10-25 - COMPLETION-RUNTIME-SOURCE-AVAILABILITY

- **授权/范围：** 继续核对定向补全是否无效重试明确不可用的站点；仅让逐部执行阶段复用既有来源健康/媒体路径检查，并记录跳过与未完成核查。Dry Run 候选总数、20 部批次、来源顺序、元数据 Merge、图片/原片/用户资料保护不变；回退限 `MetadataCompletionWorkflow` 注入与执行分支、Program DI 和专项用例。按用户要求不构建、不部署。
- **现网与源码证据：** NAS 2.0.3 来源健康检查 MDC-NG 返回 `ConfigurationError` 标签，仅耗 4ms；原始提示为服务不可达并附 URL 检查建议，旧版分类器因包含 `URL` 字样误标配置错误，真正是配置还是服务/网络状态尚未证明。此前 20 部真实补全批次 #13184 仍记录了 57 次 MDC-NG 请求。源码 `BuildPlanAsync` 只看来源 Enabled，`ProcessItemAsync` 原先直接遍历计划并调用 `FetchWithRetryAsync`，未调用现有 `ProviderDiagnosticsService.FilterMovieProvidersAsync`；对明确不可用的站点反复等待，且不能证明该来源已完成该片核查。
- **处理/防复发：** 正式服务注入诊断组件，逐部执行前以当前影片路径过滤健康/配置/路径不可用来源；其他可用来源照原计划继续。跳过项写项目日志和 `SourceUnavailable`，全部无贡献时标为 Failed 并说明不能认定所有来源无结果。即使 Dry Run 后用户关闭来源，也不再调用它。新增“预检后关闭来源，执行不调用 Provider、且不误报无结果”的隔离断言。
- **验证/限制：** 静态核对 DI、分支与 `git diff --check`（忽略 CRLF）通过；测试未运行、候选版未安装。当前正式 NAS 仍为 2.0.3，健康探测状态不是电影级结果。候选运行验收需记录相同配置下 MDC-NG 的实际请求次数、每片跳过说明、其他来源请求和完成率，不能仅凭减少请求宣称补全成功。

## 2026-10-25 - PROVIDER-HEALTH-URL-ADVICE-MISCLASSIFICATION

- **授权/范围：** 继续核准来源状态标签，避免把服务不可达误报成配置错误；仅收紧诊断分类器的无效 URL 条件及专项断言。不修改探测请求、来源开关、任务队列、正式数据或 NAS 配置；回退限本次状态分类与测试文件，按用户要求不构建、不部署。
- **真实证据/根因：** NAS 2.0.3 MDC-NG 健康结果标签 `ConfigurationError`，原始提示经敏感内容屏蔽后确认为 `MDC-NG is not reachable. Check service URL...`；它没有宣告 URL 格式无效。旧 `ReadinessStatus` 只要消息包含 `URL` 就归为 `ConfigurationError`，把操作建议误当成已确定的根因。
- **处理/防复发：** 仅显式 `invalid URL/URI`、`URL 无效/未配置`、`配置错误` 归配置错误；“服务不可达，检查 URL”归 `Unavailable`，依然过滤当前不可用来源。增加不可达建议与真无效 URL 两种分类断言。
- **验证/限制：** 尚未构建或运行新测试。正式 NAS 标签仍来自旧 2.0.3；新分类只提高诊断准确性，不能恢复 MDC-NG 服务，也不能据此确认是 Docker、网络还是配置导致其不可达。

## 2026-10-25 - PROVIDER-ITEM-FAILURE-DOES-NOT-QUARANTINE-SITE

- **授权/范围：** 延续用户“只有全部来源无可用结果才下结论”的要求，横向核对运行时来源健康缓存；仅收紧单部异常与整站故障的分界。原任务错误、来源顺序、健康探测间隔、图片/媒体/用户数据均不变；回退限 `ProviderDiagnosticsService` 判断及诊断断言，按要求不构建、不部署。
- **源码证据/根因：** `CompositeMetadataProvider.CompositeAsync` 对任何搜索或详情异常都调用 `ProviderFailure`；原 `ReportRuntimeFailureAsync` 除路径映射/媒体文件文字外，一律把整个来源标记 `Reachable=false`。因此某一部返回坏 JSON、番号不匹配或 Amane 单部远端任务超时，都可能让后续影片在健康过滤时跳过该站，尚未真正逐站核查却被误认为来源不可用。这是源码路径确认的风险，旧版任务日志不足以量化发生次数。
- **处理/防复发：** 只有传输异常对应的网络失败、认证、限速、Cloudflare、明确 URL 配置故障，以及网络请求级超时，才暂时隔离整站；单部 Parser/NotFound/Unknown、Amane 远端任务级 `TimeoutException`、普通参数异常保留为本片失败，不污染整站缓存。路径映射和媒体文件错误仍不隔离站点。增加内容解析/番号/远端任务超时/非传输错误不隔离、连接拒绝/429 继续隔离的断言。
- **验证/限制：** 已静态核对分类来源及回调路径，未运行新测试或安装版。候选运行需用连续两部影片验证第一部单项错误后第二部仍调用该站；对于真实整站断连则仍应跳过后续请求并在任务日志可见。

## 2026-10-25 - SMART-METADATA-MISSING-FIELDS-VISIBILITY

- **授权/范围：** 用户要求查明长期不下降的“资料不完整/图片异常”及修复按钮是否有功能问题；仅改智能整理中“资料不完整”的只读逐片说明。完整度判定、统计范围、任务创建、图片修复、原始影片和所有用户资料不变；可单独回退 `SmartOrganizationReader.AddMetadataAsync` 的展示查询。按要求不构建、不部署。
- **真实证据/根因：** 现网 NAS 2.0.3 `/api/metadata/health` 为 Standard 2485、完整 1199、不完整 1286，缺 Poster 1120、Fanart 1207，图片异常 1207；`/api/smart-organization` 即使强制刷新仍报资料 1288、图片 1207。当前已知的两项失败 Sync 图片修复任务正好解释旧版多计的 2 项。逐片元数据列表只显示“未刮削”，没有番号或具体缺项，无法指导用户选择修复方式。
- **处理/防复发：** 候选 `AddMetadataAsync` 使用同一 `MetadataHealthDefinition` 字段谓词，在一次只读查询中列出影片番号和缺少的核心字段，并区分是否已有同步/NFO 记录；保留已修正的“不把失败任务计入影片缺项”口径。无番号显示“未识别番号”，不推断网站已查空。
- **验证/限制：** 只完成源码静态核对及 `git diff --check`，尚未构建、运行候选版或改变 NAS 现网。真正降低卡片数还需要字段、Poster/Fanart 和 NFO 达到完整度规则；单纯改变提示不会使数字下降。候选部署后应核对清单与健康统计一致，并抽查影片显示的缺项是否与详情相符。

## 2026-10-25 - SYNC-ADDRESSLESS-IMAGE-FALLBACK

- **授权/范围：** 用户要求缺图时尽量查询其他已启用网站；仅补普通 Metadata Sync 的“主合并结果没有图片地址”分支。已有有效图片不覆盖，指定单一来源时不越权查询其它站，定向字段、Provider 顺序、影片及用户资料规则不变。按要求不构建、不部署；回退限 `MetadataSyncWorkflow` 的图片回退触发及其诊断文字。
- **源码证据/根因：** 普通同步仅在 `ImageDownloadBatchResult.Failures` 或下载被关闭时调用 `TryAlternateImagesAsync`。当合并结果没有 Poster/Fanart URL 时，下载批次空且失败列表空，虽本地实体缺图也不会向其它已启用来源索图；这和图片修复已有的“无地址也回退”路径不一致。该路径由源码确认，现网 #13192 的旧日志不足以证明其当次正好走了此分支。
- **处理/防复发：** 对本次目标 Poster/Fanart，在首轮未保存、没有已有下载失败且实体确实缺失时生成明确的“当前来源未提供图片地址”回退条件；复用既有备用来源查询、下载和空字段合并。无地址诊断不伪装成 HTTP 下载异常。指定单一来源时只记录未补齐，不跨站；备用来源发现有效的已有图片文件时同样视作可用，避免继续无效候选请求。增加自动跨来源补齐及指定单一来源保持范围、已有 Poster 不覆盖的隔离用例。
- **验证/限制：** 仅静态核对并检查 diff，隔离用例尚未运行，NAS 仍是 2.0.3。候选版需要用真实缺图影片核对备用来源查询日志、Poster/Fanart 文件、任务结果及图片异常计数；其他来源也无地址时应明确保留缺项，不宣称已修复。

## 2026-10-25 - IMAGE-REPAIR-BIGPIC-FANART-PARITY

- **授权/范围：** 横向核对图片异常与修复入口，只统一已有 `BigPic` 与 Fanart 的判定；不修改图片实体、用户锁定规则或完整度规则。按要求不构建、不部署；回退限图片修复的记录读取和锁定类型规范化。
- **源码证据/根因：** 健康统计 `ImagePhysical(...,"Fanart")` 接受 `Fanart` 或 `BigPic`，但 `ImageRepairAssets.RepairRowsAsync` 只读 `Fanart`，图片修复可能把有效 BigPic 误判为缺图并再次访问来源。对于锁定但失效的 BigPic，修复入口的保护类型集合也未规范化为 Fanart，可能发起注定无法关联的下载。
- **处理/防复发：** 修复记录读取同时纳入 BigPic 并在修复判断中映射为 Fanart；锁定类型使用同一 `NormalizeResourceType`。新增有效锁定 BigPic 无需网络请求、无需新增 Fanart 记录的隔离用例。
- **验证/限制：** 新测试未运行、候选未安装；不能据此宣称现网 1207 已下降。候选运行后用含 BigPic 的样本确认统计与修复结果一致。

## 2026-10-25 - MANUAL-CATALOG-PHYSICAL-FIELD-LIMITS

- **授权/范围：** 继续核对用户要求的“导出缺项、人工填写、导回补全”闭环；仅让候选页面及 CSV 逐行说明实际支持范围，避免文字导入成功被误认为已消除全部缺项。人工图片 URL 仍拒绝，NFO 仍使用影片详情现有预览/导出确认流程；原片、图片、评分、收藏及正式数据不变。按要求不构建、不部署。
- **源码证据/根因：** 当前人工 CSV 只回填标题、简介、日期、厂商、演员、标签、导演、系列；`PosterUrl`/`FanartUrl` 填值会在预检中被拒绝，NFO 也不在写入字段中。完整度规则同时要求实体 Poster、Fanart、NFO，因此文字回填成功后“资料不完整”仍可能不降。现有影片详情具备图片上传与 NFO 预览/导出入口。
- **处理/防复发：** 全库导出若缺实体图片或 NFO，在 Notes 列明确后续入口；补全页面也提示 CSV 只补文字及计数可能不变。未扩大 CSV 的网络访问或写文件权限，避免无校验的任意 URL 下载。
- **验证/限制：** 静态核对路由和页面，尚未构建及实机验证。图片 URL/NFO 的批量人工回导依然是未完成能力；只能通过当前逐片入口或已有 Provider 补全，不能宣称全库人工闭环已覆盖所有字段。

## 2026-10-25 - IMAGE-REPAIR-ENQUEUE-TASK-IDENTITY

- **授权/范围：** 响应用户对“修复按钮有无作用”的质疑，收紧智能整理图片修复批量入队后的任务号回查；任务创建条件、并发上限、原始影片及既有资料不变。按要求不构建、不部署；回退限 `EnqueueImageRepairAsync` 的反查 SQL。
- **源码证据/根因：** 创建图片修复后，反查按同影片最新 `Sync` 任务和创建时间/活跃状态选取，但子查询未限定 `PayloadJson.Trigger='ImageRepair'`。同影片有更新的其它 Sync 任务时，反查会选错任务号；随后读取状态接口只接受图片修复任务，使前端显示“失败/未创建”，尽管真正的图片修复任务仍在排队。当前 NAS 旧版的 1207 缺图数据不能单独证明已出现该竞态。
- **处理/防复发：** 反查子查询限定图片修复 Trigger，继续复用活跃旧图片修复或本次新建任务；混合任务隔离用例在同片较新的普通 Sync 存在时验证返回原图片修复 TaskId，不额外创建任务。
- **验证/限制：** 已静态检查 SQL 和用例，未运行测试或安装版。候选部署后需在实际批量操作中核对返回任务数、任务中心同号状态和完成计数，不能仅凭按钮返回值认定资源已补齐。

## 2026-10-25 - CURRENT-NAS-IMAGE-TICKET-WARM-BASELINE

- **范围/数据保护：** 对当前 NAS 2.0.3 的现有影片 #2249 做 12 次顺序只读 Ticket 与缩略海报请求，作为后续候选版对照；没有压力测试、任务创建、下载到磁盘、数据写入或 NAS 部署。
- **实测：** Windows 端访问 `https://192.168.3.17:47931`，Ticket P50 13.5ms、P95 30.8ms；同一影片缩略图内容 P50 20.4ms、P95 32.7ms，12/12 HTTP 200。此前单次缩略图 200694 字节、首字节约 93.8ms、总耗时约 96.6ms，反映首次连接/缓存与热请求可能不同。
- **限制/后续：** 这是单影片、顺序、已热身的网络侧样本，只能说明当前 Ticket/传输在此条件下没有 4–7 秒慢请求；不能代表 48 张海报首屏、WebView2 解码渲染、冷启动或后台任务竞争。候选版仍需同一 NAS 数据下在实际桌面端与浏览器分别采集 P50/P95、首屏与翻页，并做真实任务并发验收。

## 2026-10-25 - IMAGE-TICKET-CACHE-RESOURCE-PATH-IDENTITY

- **授权/范围：** 持续核对 Windows/NAS 图片显示链，只调整前端资源 Ticket URL 的缓存身份；不修改 Bridge、SQLite、图片并发、已有图片或用户数据。按用户要求暂不构建、不安装；回退限 `src/services/imageResources.ts` 本次缓存键修改。
- **真实证据/根因：** NAS 2.0.3 同一影片 #2627 的墙卡返回 `/api/images/2627/primary?variant=thumbnail&source=poster&v=wall-thumbnail-v4`，详情返回 `/api/images/2627/primary?source=fanart`。原 `resolveImageResource` 以 `movie:2627:image` 缓存整条带 Ticket URL，因此前者缓存未过期时详情可误用墙卡的缩略 Poster，反向访问也会串图；同一资源不同变体的并行请求还会共用错误的 in-flight URL。
- **处理/防复发：** Ticket URL 缓存及 in-flight 键纳入当前 Bridge Origin 和去除 Ticket 参数后的资源路径，失效处理使用同一键；演员“无头像”负缓存也改按同一服务与路径隔离。相同 URL 仍可复用已有 Ticket 缓存，不同 `variant/source/v` 或不同 Bridge 的同号资源不再串用。未触碰图片实体和媒体文件。
- **验证/限制：** 已从现网只读获取 48 部页面（2485 总数）及同片详情 URL 并静态核对前端路径；尚未构建或运行新前端，不能称桌面端显示已修好。后续需在候选桌面端先打开影片墙再进入同片详情，并反向访问，核对实际图片、Ticket 次数及加载耗时。
- **同页网络基线：** 在现有 Windows 电脑上，对同一 NAS 2.0.3 影片墙第一页 48 部逐张顺序只读请求，48/48 海报内容 HTTP 200；已认证 Ticket 耗时 P50 13.3ms、P95 24.2ms，缩略图内容 P50 23.6ms、P95 55.3ms，共传输 6,092,725 字节。该数据是 curl 网络侧耗时，不包含 WebView2 解码/渲染、图片请求排队或后台任务竞争，也不代表修复前后对照；候选前端尚未运行。

## 2026-10-25 - ACTOR-MISSING-IMAGE-NEGATIVE-CACHE-EXPIRY

- **授权/范围：** 横向检查同一前端图片资源缓存对演员头像补全的影响，只调整“无头像”负缓存寿命；不修改头像来源、下载、已有图片、任务、NAS 数据或用户资料。回退限 `src/services/imageResources.ts` 的负缓存分支，按用户要求暂不构建、不安装。
- **源码证据/根因：** `ImageTicketHttp` 对无头像演员返回 `hasImage=false`，前端原先把演员 ID 永久放进进程内 `noImageActors` 集合；后台头像补全任务完成后没有通用的失效通知，重新打开演员详情也会在请求 Bridge 前直接报“没有图片”。数据中心手动补录会明确失效，但全量演员补全没有逐人失效动作。
- **处理/防复发：** 负缓存按当前 Bridge 与头像路径隔离，并在 30 秒后允许下一次页面加载重新查询；明确失效仍立即删除缓存，短期重复无图请求仍被抑制。
- **验证/限制：** 仅完成源码静态核对；候选前端尚未运行。这个改动保证过期后的新请求能查询头像，不会主动刷新仍挂载的头像组件；候选版需用真实后台补全后重新进入演员详情/列表核对图片出现及 Ticket 请求次数。

## 2026-10-25 - RESOURCE-TICKET-EXPIRY-SWEEP

- **授权/范围：** 持续排查 NAS Bridge 运行稳定性与桌面播放 Ticket，只处理短时资源令牌的内存生命周期；不修改认证规则、有效期、资源范围、图片或影片文件、数据库、任务并发与用户资料。回退限 `ResourceAccessTicketService` 的后台清理及 `Program` 注册；按用户要求暂不构建、部署。
- **源码证据/根因：** `ResourceAccessTicketService` 是 Bridge 单例，`Issue` 将每张图片/每次视频流 Ticket 放入 `ConcurrentDictionary`，原实现仅在后续 `Validate` 收到**同一已过期令牌**时删除它。正常浏览后不会再次使用旧 Ticket，因此持续签发会让过期项长期留存；影片墙首屏实测单次 48 张图片会签发 48 个 Ticket。该缺陷由源码和调用链确认，现网内存占用及历史条目数量未直接测得，不能据此量化已发生的泄漏大小。
- **处理/防复发：** 将同一单例注册为托管后台服务，使用一个 `PeriodicTimer` 每分钟移除已过期条目；当前请求的 Ticket 签发/校验路径不做全表扫描，避免把清理耗时加到海报请求上。正常服务停止时取消循环并释放定时器，单次清理异常只记错误类型并继续下一轮。新增隔离断言覆盖过期移除、有效图片/视频 Ticket 保留与服务停止。
- **验证/限制：** 仅静态检查，专项用例未运行、候选 NAS 未安装。候选版需在真实浏览/播放后观察 Bridge 工作集与 Ticket 请求耗时，并确认有效播放令牌在有效期内仍能确认流请求。现网 2.0.3 仍保留旧行为。

## 2026-10-25 - CURRENT-NAS-WALL-QUERY-NETWORK-BASELINE

- **范围：** 同一 Windows 电脑对当前 NAS 2.0.3 的影片墙第一页（`limit=48,offset=0`，默认筛选）执行 12 次顺序只读请求；不创建任务、诊断会话、导出包或修改媒体和业务数据。
- **实测：** 12/12 HTTP 200，48 部查询网络侧 P50 184.0ms、P95 203.6ms、最大 203.6ms。此前同页 48 张缩略图逐张只读 P50 23.6ms、P95 55.3ms，48/48 HTTP 200；Ticket P50 13.3ms、P95 24.2ms。现网性能诊断会话仍显示 97 操作、361 慢操作、0 错误且已关闭，但 `status` 只暴露已生成摘要的容器内路径，不返回阶段数据；fnOS CLI 无已授权会话，未绕过登录或重新导出。
- **结论/限制：** 在这组顺序热请求条件下，列表 API 本身不是 3–4 秒级；这不是桌面/WebView2 实际首屏时间，也不能与先前另一时段 NAS Web 的 3.4–4.1 秒 UI 观察直接作同条件前后对照。仍需从同一会话获取客户端 `FIRST_MOVIE_CARD`、图片解码/显示及资源竞争阶段，候选版安装后做桌面与浏览器同页对照。
- **浏览器对照入口：** Remote Edge 根地址不是 Web 页面；同机独立浏览器打开 fnOS `/app/localmediamanager/` 返回 `invalid token`，因为该浏览器没有 fnOS 页面会话。没有尝试绕过登录或复用隐私凭据。本轮不能给出同条件浏览器端首屏/P50/P95；已安装桌面端和原有 fnOS 浏览器会话的真实 UI 仍需后续对照。

## 2026-10-25 - INSTALLED-DESKTOP-WALL-REAL-UI-SAMPLE

- **范围/环境：** 只读操作现有 Windows Desktop 2.0.3，连接同一 NAS Bridge 2.0.3；不构建候选、不执行同步/截图/播放、不写入原片及用户数据。测试完清除番号搜索并回到开始时第 39/311 页。
- **页面口径校准：** 此窗口自适应每页 8 部，原现场为第 39 页（offset 304），NAS 同筛选、排序、`limit=8` 返回的 8 个番号与桌面页完全一致。此前 `limit=48,offset=0` 的网络基线是服务端默认分页样本，不等同于当前桌面画面，不能直接拿它算桌面端同页 API/渲染差值。
- **真实 UI 观察：** 从第 40→41 页，自动化可访问树首次发现目标卡片约 739ms，约 810ms 截图时 8 张封面已可见；第 41→42 页目标卡片及图像约 677ms、约 746ms 截图时 8 张封面可见。一次已知番号 `ABF-112` 搜索约 402ms 显示唯一结果和海报，NAS 同查询也返回总数 1、同番号。真实任务页只读状态为 2 项失败 Sync、5 项 PreviewReady，无 Running/Pending，故这些数据只代表无后台执行负载。未在这两个样本上发现数秒卡顿；两次不足以报告稳定 P50/P95。
- **限制/下一步：** UI 自动化轮询约 75–100ms，时间是操作到可访问树出现目标卡片的近似值；截图确认封面显示，但并非精确首像素计时。浏览器同页对照与大量后台任务运行时的 UI 表现仍未验收；候选前端修复也未构建运行。需要同一 NAS/同一 8 部页面继续采集页面性能事件与浏览器端样本，才能定位残余前端或 WebView2 长尾。

## 2026-10-25 - DESKTOP-SMART-REPAIR-AND-ACTIVE-COUNT-RECHECK

- **范围/真实操作：** 在现有 Windows 桌面端 2.0.3 只读打开设置、任务中心、首页与智能整理；未保存设置、创建修复任务、构建或部署。设置显示“已保存”，桌面端与服务均显示 2.0.3。智能整理当前显示资料不完整 1288、图片异常 1207；用户截图中的 1382/1220 为更早读数，不能作为本次修复前后对照。
- **可修复性：** 延续已执行的 NAS Dry Run #13189/#13190：离线安全关联项 0；1286 部健康口径不完整中 398 部具备联网自动尝试资格，每次只选 20 部；864 部低置信番号、22 部冲突、2 部多番号需先核对。图片异常为缺可访问 Poster/Fanart，不是截图缺失；安装版智能整理前 500 项中抽查项同时缺 Poster/Fanart。先前单部图片修复 #13191/#13192 均失败且异常数不变，说明按钮发起任务不等于图片已修复。
- **新发现/修正：** 同一桌面会话任务中心显示 0 活动任务、5 项 PreviewReady、2 项失败 Sync，首页却显示 5 活动任务。`ProductReader.ReadDashboardAsync` 用“非终态”计数，把等待用户决定的 Dry Run 预演也算成活动任务。改成与任务中心一致的明确活动状态集合，并排除已隐藏任务记录；预期当前环境首页应从 5 变为 0。未运行候选版，故尚未实测修正结果。
- **限制：** 当前首页最后统计时间未随一次手动点击立即变化，仍显示旧快照 1199/184/1102；健康口径不完整为 1286，而旧智能整理多 2，已知来自失败图片修复 Sync 混计，候选源码已修正但未安装。其余图片能否从启用来源下载，仍需候选版逐部查看来源/HTTP 失败证据；不得对 1207 部盲目重复入队。

## 2026-10-25 - MDC-NG-SETTINGS-VISIBILITY-CONSISTENCY

- **真实 UI/源码证据：** 当前 Windows 桌面端 2.0.3 连接 NAS 2.0.3 的插件中心显示 Amane“已连接并认证”、MetaTube/JavBus“已连接”，且三项开关均启用；MetaTube 的“测试同步”只做连接测试，不能证明某部影片的图片下载成功。页面同时声称“当前版本不依赖 MDC-NG”，并且不显示 MDC-NG 开关或状态；但 Bridge 的普通同步、图片修复和定向补全仍会在 `MdcNg.Enabled` 时使用它，现网任务 #13184 曾记录 57 次 MDC-NG 请求。页面文案与真实调用链不一致，会掩盖一个可能需要路径映射或健康排查的来源。
- **处理：** 候选插件中心显示已有 MDC-NG 配置的启停、连接检测与服务/API 地址，沿用现有统一设置保存和测试端点；路径映射说明改为按来源启用情况提示。Windows 桌面端连接远程 Bridge 时，映射改为输入 Bridge 视频路径与 MDC-NG 可访问路径，不再诱导选择无法命中 NAS 影片的 Windows 本机文件夹；测试路径也可输入 Bridge 路径。后端 MDC-NG 路径诊断中的“Windows”改为“Bridge”。外部来源说明明确“连接成功”不等于图片可下载。没有更改默认启用状态、Provider 优先级、请求、凭据、媒体或用户数据。
- **验证/限制：** 静态核对现有 DTO、`testMdcNg` API、`currentClientRuntime()` 和 `PluginsSection` 接线；`pnpm exec tsc --noEmit` 通过，后端文字修改仅做 diff 检查。按用户要求未构建、安装或操作 NAS 配置；实机只做 MetaTube 无写入连接测试，随后将桌面端恢复到原第 39/311 页。候选界面、路径映射及切换保存仍需实际安装版验收；不能把来源绿色连接状态当作 1207 部缺图已可修复的证明。

## 2026-10-25 - INSTALLED-DESKTOP-SETTINGS-PERSISTENCE-CHECK

- **真实操作/范围：** 在现有 Windows 桌面端 2.0.3 连接 NAS 2.0.3 时，将“应用语言”由原“跟随系统”改为“简体中文”；观察即时“有未保存更改”，约 1.1 秒后显示“已保存”。切到影片墙再打开设置，仍为“简体中文”，证明这项设置的自动保存及重新读取生效。
- **恢复：** 重新选“跟随系统”，再次观察“已保存”；离开设置并重新打开，原值仍被选中。最后返回原影片墙第 39/311 页，影片总数 2485，首项 PRST-025。没有修改影片、图片、收藏、评分、媒体路径、Provider 开关或自动化计划。
- **边界：** 这是一项低负载、单字段的真机持久化检查；不能推出全部设置、后台高并发期间设置保存或未安装候选版均正常。按用户要求未构建、安装或部署。

## 2026-10-25 - NFO-XML-CONTROL-CHARACTER-CANDIDATE-AUDIT

- **授权/范围：** 用户此前报告真实同步任务的 NFO 写入失败，错误指出 XML 字符 `0x03` 无效，并要求继续排查、暂不构建。本次只核对已有候选源码并补记维护证据；不触碰正式 NFO、影片、数据库、收藏、评分或播放历史。若记录有误，只撤回本条文档，不改变产品代码或正式数据。
- **证据/根因：** 用户截图中的同步任务返回 `NFO 写入失败: '\u0003', hexadecimal value 0x03, is an invalid character.`。当前 `NfoService.BuildDocument` 的未提交差异在 XML 序列化前逐个过滤文本节点和属性值，只保留 XML 1.0 允许的 Unicode 标量；按该条件 `U+0003` 会被去除。旧 NAS 2.0.3 尚未运行这段候选代码，不能由源码推断真机已恢复写入。没有取得该片后续成功写入 NFO 的证据。
- **处理/验证/防复发：** 本轮没有新增产品修改。候选版发布门槛应以包含控制字符的隔离 NFO 输入验证序列化及重新解析，再在授权的真实单部同步中确认 NFO 落盘、任务终态和既有用户文件保护；同时核对图片部分失败仍能明确呈现。当前遵照“先不要构建”未运行编译、测试、安装或 NAS 部署。不得把这项静态审计写成实机修复完成。
- **不构建的组件验证：** 在本机系统 .NET `System.Xml.Linq` 中分别构造含 `U+0003` 的文本节点和属性，二者均可先构造；在保存前移除该字符后，序列化与重新解析成功，得到 `AB` 和 `CD`。这排除了“构造节点时已先于过滤抛错”的具体疑点，但不是产品 `NfoService` 的端到端测试，也不证明 NAS 写入成功。

## 2026-10-25 - ACTOR-SINGLE-PROFILE-ENTRY-REACHABILITY

- **授权/范围：** 按用户持续要求验收演员资料与头像补全，给现有演员详情页增加单人补全入口，复用数据中心已有的预览、唯一候选自动应用、头像缓存失效和已有字段保护；不改演员来源/匹配算法、批量补全、数据库结构、NAS 配置、媒体或用户手动资料。前端回退只需移除此页入口和状态，不迁移正式数据。按最新要求暂不构建、安装或部署。
- **源码与运行证据/根因：** 现有 Desktop 2.0.3 演员列表有 726 人，演员 #155 的详情可打开但头像及档案缺失。`ActorDetailPage` 原先只有展示，没有单人补全按钮；数据中心虽有单人动作，问题页请求 `maintenanceReport(500,0)` 被 API 硬限制到前 200 条，`MaintenanceReader` 又先追加大量影片缺项、最后才追加最多 200 位演员缺项，再统一 `Skip/Take`。在当前大量影片缺项下，“演员资料缺失”筛选对后端未返回的演员无效。这是页面入口可达性问题，不能据此判断来源没有该演员资料。
- **处理/防复发：** 详情页增加“补全缺失资料与头像”，只在预览恰好一个候选时调用已有应用 API；零个或多个候选只显示原因，不写入。应用后读取同一演员详情、失效并重新挂载头像，分别提示成功、需人工核对或请求错误；防止同页重复点击。仍由后端保护已有资料及头像，不更改姓名匹配安全规则。
- **同类入口处理：** 数据中心“演员资料缺失”筛选改为读取独立只读接口，绕过通用维护报告的 200 条截断；诊断 SQL 复用演员批量补全的同一缺项条件，涵盖缺生日、身高、罩杯、简介或可访问头像，不再对演员清单单独限制 200 人。普通维护报告仍保持原分页上限，避免一次返回全库影片问题。没有改动演员记录或图片实体。
- **验证/限制：** 最终前端改动的 `pnpm exec tsc --noEmit` 与目标文件 diff 检查通过；本机内存 SQLite 用完整共享谓词验证缺头像、缺简介进入列表，资料和头像完整者不进入。候选页面/API 尚未构建或在桌面端运行，未对演员 #155 执行来源查询或写入。数据中心其他影片问题类型仍按通用报告前 200 条取数，本次只修演员筛选；其通用分页与服务端筛选仍是独立待办，不能称所有问题类型已完整展示。

## 2026-10-25 - DATA-CENTER-MOVIE-ISSUE-LIST-TRUNCATION

- **范围/根因：** 数据中心问题页原请求 `maintenanceReport(500,0)`，Bridge 实际将 `limit` 限为 200，再由前端按类型和搜索词筛选；全库问题多于 200 时，会出现统计非零但列表为空或结果不全。前端还把“缺演员/缺标签”等已有类别统一改判为“关联缺失”，并把带视频路径的“视频文件不存在”按关键字错误判成“图片文件不存在”。这影响诊断可见性，不代表对应资源已完成修复。
- **处理：** 新增只读 `/api/maintenance/movie-issues`，对标准媒体库影片使用与 `MetadataOverview` 相同的 `MetadataHealthDefinition` 条件，列出番号、标题、发行日期、厂商、演员、Provider 标签、Poster、Fanart、NFO、Preview、Screenshot、GIF、导演、简介和系列的实际缺项，并列出活跃图片记录有路径但文件不存在的明细，排除不再用于运行时的历史 Jvedio 路径。图片/NFO 按可访问文件判定，避免数据库仅有失效路径时误称完整；单次请求内复用文件存在性结果，请求取消时终止遍历。问题页独立读取完整影片问题及已有演员问题接口，再于前端筛选；保留“缺演员/缺标签”等原类别，不再把视频文件问题错标为图片文件问题。原维护报告 200 条分页与其它调用保持原状；不更改修复任务、原始影片、数据库或人工数据。
- **验证/限制：** `pnpm exec tsc --noEmit` 与目标文件 diff 检查通过；补接前端 AbortSignal，使刷新或离开问题页时中止旧请求，后端收到取消后停止遍历。按用户要求未构建、安装或运行候选 Bridge/桌面端。新只读查询会在打开数据中心问题页时检查标准媒体库的资源实体并返回全量问题，尚需在候选版真机测量查询耗时、返回量以及逐字段数量与健康统计的一致性。统计若使用旧快照或后台任务同时改变数据，页面数字仍可能短暂不同。现网 2.0.3 仍是旧行为。

## 2026-10-25 - MIXED-LIBRARY-IMAGE-REPAIR-ELIGIBILITY

- **范围/根因：** 图片修复原逻辑只要同一 Movie 的任意 MediaFile 来自 Local 普通媒体库，就把影片视为普通库，停止联网索图；Movie 可聚合标准库与普通库多个文件，因此一个 Local 副本会错误阻断其标准库影片的 Poster/Fanart 修复。该问题由源码路径确认，尚无 NAS 上特定混合库影片的真机样本，不解释全部 1207 部缺图。
- **处理：** 只有影片存在 Local 主视频文件且不存在活动 Standard 主视频文件时才采用普通库“不按番号刮削”规则；标准库主文件仍可按既有安全检查、Provider 设置和图片覆盖保护继续修复。Local 库即使被停用，其主文件仍受原有不刮削保护。隔离用例分别覆盖标准库主文件带 Local 副本可请求来源、仅 Local 主文件不请求来源。未修改原始影片、数据库、Provider 优先级、图片覆盖规则或普通库的既有保护。
- **验证/限制：** 仅做源码与 SQL 口径核对；遵照“先不要构建”，新增用例未运行，候选 Bridge 未安装。后续须在隔离测试通过后找一部真实混合库缺图影片验证任务状态和实体文件，再判断实际受影响数量。

## 2026-10-25 - SMART-IMAGE-COUNT-AND-REPAIR-ALL-SCOPE

- **范围/根因：** 智能整理“图片异常”前两条缺 Poster/Fanart 查询与“修复全部”均只取活动影片，但第三条“图片文件丢失”说明查询没有活动影片条件。仅有失效图片记录、视频已离线的影片会被额外算进卡片，却不会进入“修复全部”入队集合，造成计数与操作对象不一致。此为源码可证明的边界缺陷，未确认当前 NAS 1207 部中有多少触发。
- **处理：** 第三条说明查询复用同一个 `ActiveMovie` 条件；活动影片仍按 Poster/Fanart 实体缺失去重计数，离线影片不误入可修复列表。新增隔离用例：视频标为 Missing 且图片记录失效时，图片卡片和全部修复 ID 集都为空。批量图片修复提交后，前端明确显示检查影片数、已创建或复用任务数、因无番号或冲突而未入队数；逐部返回原因继续保留。未执行删除、移动、覆盖或重命名。
- **验证/限制：** 仅检查源码和 diff；按用户要求未构建、未运行新增用例、未部署，现网 2.0.3 仍是旧行为。候选版需核对图片异常计数、全量 ID 数与被跳过原因；不宜对现网 1207 部盲目入队。

## 2026-10-25 - DESKTOP-EXPLICIT-DEFAULT-PLAYER-ARGUMENTS

- **范围/证据：** 现网 Windows Desktop 2.0.3 的迅雷影音播放已证实：NAS HTTPS Ticket 地址手动“打开 URL”可播放，而旧桌面端只传 URL 给系统默认程序，未包含注册的 `/play`。候选版此前仅在设置为“系统默认播放器”时展开关联命令；手动指定同一个迅雷影音可执行文件仍只传 URL，存在同类启动路径缺口。本项是候选源码横向修正，未证明用户当前采用手动指定路径。
- **处理：** 自定义播放器路径若与当前扩展名的 Windows 关联程序路径相同，复用已有关联命令展开与远程本地来源标记过滤；其它自定义播放器继续接收原来的单个文件或 URL 参数。未修改 Ticket、播放记录、媒体文件、用户设置或播放器关联。
- **验证/限制：** 只做源码静态与 diff 检查；按用户“先不要构建”，未运行 Rust 测试或新桌面端。候选版须以系统默认和手动指定相同程序两种配置实际点击播放，确认播放器首帧、HTTP 206、单次播放记录；目前不能宣布桌面播放已修好。

## 2026-10-25 - DASHBOARD-PENDING-FILTER-LIVE-CHECK

- **范围/实测：** 在现有 Windows Desktop 2.0.3 连接 NAS 2.0.3 时，只读查看首页资料状态：Standard 2485、已同步 1199、缺少信息 184、未同步 1102。打开首页“缺少信息”后，影片墙显示“共 184 部影片”。没有创建任务、保存设置或修改用户数据。
- **源码核对：** 首页的 `health=incomplete` 与影片墙后端 `AddMetadataStatusCondition` 都限定“已有同步或 NFO 来源证据且未达到完整规则”；“未同步”由 `health=unscraped` 单独筛选。此次真实点击结果与 184 部卡片数一致，不能把 1286 部总体不完整数误判为该入口应显示的数量。此项无需修改业务代码。
- **限制：** 只核对了“缺少信息”入口，未对另两个首页状态入口做同样的真实点击验收。旧智能整理的资料卡混入失败任务仍为独立已确认缺陷，候选修正未构建/部署。本次无构建、安装或 NAS 部署。

## 2026-10-25 - IMAGE-REPAIR-PROVIDER-READ-ONLY-SAMPLE

- **范围/实测：** 现有 Windows Desktop 2.0.3 连接 NAS 2.0.3，在“日志与诊断 → Provider Playground”对先前图片修复任务 #13192 的同一番号分别做 MetaTube、Amane 和 JavBus 只读来源查询。Playground 仅保留进程内结果/缓存，不写入影片数据库；没有再次发起图片修复、下载实体图片或修改用户资料。MDC-NG 本次未查。
- **结果：** MetaTube 约 2.7 秒返回可解析记录及 Poster/Fanart URL，但旧版 #13192 实际下载两类图片均失败，说明“有 URL”不能算可补齐。Amane 约 3.8 秒返回 `NoMatch`，不是该片的可用备用来源。JavBus 则返回 `HttpClient` 已开始请求后不能修改属性的异常，属于来源调用故障，不能记作网站无图；当前未构建源码中的 `ProviderHttpClients` 已改为仅共享 Handler、每次新建 Client，正针对这一类故障，仍须安装版验证。
- **限制/下一步：** Playground 未下载图片、未核对 MetaTube 返回的资料与影片现有身份，也未遍历全部候选来源和地址；不能从单片推广到全库 1207 部。候选版应先对此样本核对 JavBus 请求恢复、图片 HTTP 状态/备用 URL、实体落盘和异常计数，然后才考虑扩大批次。用户要求暂不构建/部署，现网版本未改变。

## 2026-10-25 — LMM-2.0.4-WINDOWS-CANDIDATE

- **范围与证据：** 用户解除暂缓构建要求并请求安装包。候选源码版本为 2.0.4，NAS 实际 `/health` 仍为 2.0.3。修正候选源码中的 C# 变量重名和测试构造参数；同步、迁移、仪表盘及扫描测试夹具按现有业务与 Schema 32 更新，未修改正式数据库、原始影片或用户手动数据。
- **验证：** Web 生产构建通过；Bridge Release 测试 918/918 通过；Windows Bridge、Migration、Tauri/NSIS 均按 2.0.4 构建。独立验证目录的桌面 EXE、Bridge、Migration 文件版本均为 2.0.4；实际桌面连接 NAS 2.0.3，首页、影片墙 2485 部、海报和第二页显示正常。2.0.3 与 2.0.4 同机同 NAS 的可见影片墙均流畅；此次未取得可信的首屏 P50/P95，因此不宣称量化提速。
- **产物与限制（本节当时状态）：** Windows 安装包 `src-tauri/target/release/bundle/nsis/Local Media Manager_2.0.4_x64-setup.exe`，SHA-256 `FF57B18E3A4D3F97D9FF19AE0F10F468841DB884C9BF4B942D901A33C5A38EB6`。为保护 2.0.3 已安装程序，使用同批 Release 文件的独立目录作运行 Smoke，NSIS 升级仍由用户上机验证。NAS 构建后续进展见下一节；未部署 NAS。

## 2026-10-25 — LMM-2.0.4-FNOS-CANDIDATE

- **构建：** 绕开独立 BuildKit builder 的 session key 报错，以默认 Docker builder 构建 Server 与 Remote Edge linux/amd64 镜像；两者 OCI revision 均为 `32292189e41e4edd42b876acb62077f43848ab7b`。`pnpm build:web:fnos`、官方 fnpack 打包及 FPK 权限/内容检查通过，FPK 未嵌入镜像。
- **产物：** `artifacts/fnos-release/localmediamanager-images-2.0.4.tar`，267362304 bytes，SHA-256 `D889EACEF68F4522A8857ACD4D2FD8AD0D4B04A726FEA15AAD253AD4C5309580`，恰含 Server 与 Remote Edge 两张镜像；`artifacts/fnos-release/localmediamanager-2.0.4.fpk`，433311 bytes，SHA-256 `7338536C2EA7AD2CEAA6B86012421C10F761DCE7664F3DDF89A45456E9B5D276`。
- **验证/阻塞：** 独立 fnOS 原生媒体授权回归通过 46 项 Controller 用例及 9 个 Docker 场景。发布预检的重复回归业务断言亦通过，但 Docker Desktop 因临时容器清理遇到 fstrim 等待而未成功退出；随后启动失败，日志报 `sailor-ingest.sock` 旧 socket 无法 rename。尝试删除两个确切的本机 Docker socket 被自动审批策略拒绝，未进行绕过、Factory Reset 或卷清理。因此最终发布门禁尚未通过，文件仅为候选，不宣称 fnOS 真机验收。NAS 保持 2.0.3，未部署。

## 2026-10-25 — PREVIEW-READY-DISCARD-AND-EMPTY-COUNT

- **范围/证据/根因：** 用户要求丢弃 `PreviewReady` 元数据补全、修复预检并正确解释 `0/0 · 100%`。现有 `TaskCommandService.DeleteAsync` 只特别处理 MetadataRepair；MetadataCompletion 和 Organizer 进入仅允许终态的清理路径而被拒绝，任务页也只给修复预检显示删除按钮。预检阶段的 100% 是计划生成完成，并非实际修复完成。
- **处理/防复发：** 三类尚未执行的预检可丢弃；Organizer 仅删除全为 `Planned` 的 journal，已执行或需要恢复的记录及 DeleteProtections 继续阻止删除。任务中心把空计划显示为“无可处理项目 · 预检完成”，其余预检标为待确认，避免把分析进度误写成修复进度。
- **验证/限制：** 隔离库实际创建 0 项 MetadataCompletion 预检并丢弃，删除后读取为 404；对 70 项 MetadataRepair 预检也执行丢弃，删除后读取为 404。实际任务中心页面显示“无可处理项目 · 预检完成”“预检完成 · 70 项待确认”和对应丢弃按钮。`LegacyCompletionPart2Tests` 隔离 13/13，联合测试见后续条目。未触及正式 NAS 任务或媒体数据。

## 2026-10-25 — MOVIE-DETAIL-ASSOCIATED-FILES-PLACEMENT

- **范围/证据/根因：** 用户要求把详情页底部关联文件移到右侧播放按钮下；原布局把选择文件与播放操作分开，窗口窄时难以对应。
- **处理/防复发：** 关联文件置于右侧播放区下方，原底部区域删除；保留版本、分段、文件选择与播放事件。容器网格依可用宽度收缩，最多七列，长文件名省略显示；未修改多文件身份或影片数据。
- **验证/限制：** `tsc --noEmit` 与 Web 生产构建通过；隔离真实数据的 SAVR-1066 有 7 个文件，在 1920 像素视口实测全部位于右侧播放区下方同一排，最右按钮右边缘 1841 像素，页面宽 1920 无水平溢出；424 像素窄视口自动换为单列且页面宽仍为 424。文件按钮及版本标签在实际页面可见，未触发播放或修改影片。正式安装版未更新。

## 2026-10-25 — MDC-NG-RETIRED-RUNTIME

- **范围/证据/根因：** 用户明确要求移除已弃用 MDC-NG 设置及失效入口。仅删除 UI 会让旧 `metadata.mdcNg.enabled=true` 继续调用该来源；隔离 Bridge 启动时还观察到后台诊断请求 `127.0.0.1:5800/9207`。
- **处理/防复发：** 删除设置页 MDC-NG 操作、路径映射、前端死工具与旧测试/状态 API 入口；保留旧配置字段而运行态强制禁用，Provider 排序及旧专用同步均不得调用。后台诊断不再探测 MDC-NG；Amane、MetaTube、JavBus 继续保留。保留旧配置数据以便回退，不迁移或清理数据库。
- **验证/限制：** 隔离页面的插件中心实际仅显示三个有效来源，Bridge 重新启动后无 MDC-NG 启动探测；联合回归待完成。NAS 正式服务尚未更新。

## 2026-10-25 — MANUAL-METADATA-RESEARCH-ROUNDTRIP

- **范围/证据/根因：** 全库缺项 CSV 与预检/只填空字段导入已存在，但导出资料列全空，交给 ChatGPT 联网核查时缺少已有上下文；加入已知文字后隔离库 2563 行清单达 1,957,055 字节，原 2 MB 导入限制几乎耗尽。
- **处理/防复发：** 全库与单会话模板导出已有标题、日期、简介和演员/标签/厂商/导演/系列名称；元数据补全页增加明确的下载、复制联网核查要求和预检回导说明。未知仍留空，MovieId/番号及旧字段保持；导入仍按当前数据库只填空字段、`ManualImport` 来源和 `markScraped=false` 写入，不碰收藏、评分、手工标签。CSV 字节上限提高到 16 MB，实际写入上限仍为每次 100 部；图片 URL 仍拒绝，图片与 NFO 走既有确认入口。
- **验证/限制：** 隔离库实际页面显示入口并成功下载全库 CSV，已知资料列非空。对隔离副本 MovieId 116/ABP-583 预览为只填 Description，执行后番号与原标题保持，收藏 true、用户 4 星、手工标签“四星/无码”、`scraped=false` 和 `scrapeStatus=pending` 均保持；再次导入不同简介时预览为 Skipped，不覆盖。联合测试 182/182 通过。全量 2563 行原样导回的首次预检暴露 194 条番号占位标题被误判为待写入；全库及单任务模板现将占位标题留空，复测为 Ready 0、Skipped 2561、Conflict 2，用时 269ms，新增往返用例通过。未把用户媒体清单发送给 ChatGPT 或其他第三方，未修改 NAS 正式数据。

## 2026-10-25 — METADATA-COMPLETION-NAVIGATION-AND-PLUS-LABEL

- **范围/证据：** 用户截图证实左侧菜单没有“数据中心”；现有入口只能经首页“重复影片”卡片到数据中心再进入“定向元数据补全”。重命名文件常以 `+` 分隔番号与自定义标签，标签里的另一段番号会被误判成多个候选。
- **处理：** 左侧菜单增加“数据中心”入口，保留原有页面和路由；番号提取只分析首个 `+` 前的部分，不改原文件名。保留 `ABF-089H` 未识别状态，现有规则不含 `H` 后缀且尚无可靠依据将其自动等同于 `ABF-089`。
- **验证/限制：** 番号提取隔离用例 45/45 通过；元数据补全、修复、同步及番号提取联合测试 182/182 通过。菜单改动后 Web 构建通过，隔离浏览器实际从左侧“数据中心”进入“定向元数据补全”，可见 CSV 下载、复制查询要求与预检回填。正式 NAS 页面仍为已安装版本，菜单改动尚未部署。

## 2026-10-25 — DATA-CENTER-QUICK-ISSUES

- **范围/证据：** 用户要求在数据中心三个页签右侧集中展示原“智能整理”的缺失文件、资料不完整、图片异常，并加入孤立资源。原页面这些计数只在另外的页面可见，入口分散。
- **处理：** 顶部栏新增四个紧凑快捷入口；前三项复用同一 `smart-organization` 报告计数，孤立资源复用原摘要并标明旧扫描“待更新”。点击前三项直接打开对应筛选与原有修复操作，点击孤立资源进入原扫描/清理页；没有复制修复逻辑。URL 保存智能整理分类，浏览器返回/刷新保持筛选。窄屏自动换行。顺手清理数据中心建议卡片的嵌套按钮，以及详情页关联实体重复 ID 导致的重复显示和 React key 告警。
- **验证/限制：** 隔离副本数据中心显示缺失文件 0、资料不完整 2563、图片异常 1324、孤立资源 0（待更新）；点击“图片异常”直达分类筛选，显示 1324 和原有修复操作；孤立资源入口直达最近扫描详情。1920 与 875 像素视口均无水平溢出；`pnpm build:web` 通过。隔离副本数值与正式 NAS 当前数值不同，不能用它替代 NAS 验收；未部署 NAS。

## 2026-10-25 — UI-COMPLETION-INTEGRATION-ACCEPTANCE

- **回归结果：** Bridge 全量测试 924/924 通过；后续占位标题导出修正的元数据补全专项测试 35/35 通过；Web 生产构建与相关文件 `git diff --check` 通过。全量测试首次暴露 5 项旧 MDC-NG 服务预期，改为检验停用行为并保留旧响应的导入/图片持久化测试后复跑全绿。
- **运行验收：** 使用 2026-10-23 的真实媒体库快照副本连接本机隔离 Bridge/前端，实际操作任务预检丢弃、全库 CSV 导出/预览及一条人工资料写入、七文件详情页、设置有效来源和数据中心四个快捷入口。没有修改 NAS 正式数据库、原始影片、收藏、评分或手工标签；没有向第三方发送影片清单，未安装或部署更新包。
- **待确认/发布边界：** `ABF-089H` 后缀与 `ABF-089` 的等价性缺少可核对依据，维持待人工确认以避免误匹配。当前正式 NAS/Windows 安装版仍未包含此轮源码改动；正式发布需另行构建、版本递增并按部署规则验收。

## 2026-10-25 — MANUAL-CATALOG-KNOWN-FIELDS-AND-ROW-ISOLATION

- **授权/证据/根因：** 用户要求用导出的缺项 CSV 补演员、规范番号、导演、系列及其他非图片资料，并明确图片暂不回导。原 CSV 虽有已有资料列，但未单列已有字段；旧格式无法直接表达 NFO 生成意图。执行入口遇任一冲突即阻止所有可写行，逐行保护锁获取失败也可能中断整批。
- **处理/防复发：** 全库和任务模板新增 `ExistingFields` 与显式 `NfoAction`；旧 15 列与过渡 16 列 CSV 仍可解析。导入前核对 MovieId、当前番号、已有文字与关联、人工番号确认、规范化结果和重复番号；番号空白时仅在文件名匹配或 Notes 给出 HTTPS 核查来源后允许写入。演员、导演、系列和 Provider 标签沿用现有关系写入器，只填缺项并保持 `markScraped=false`。冲突逐行隔离，预检显示匹配、待写值和风险，结果按成功、部分成功、跳过、冲突、失败统计并可下载完整结果 CSV。PosterUrl/FanartUrl 保持拒绝。
- **验证/限制：** Bridge 全量测试 927/927、`pnpm build:web` 与相关文件 `git diff --check` 通过；真实库 2563 行的隔离副本新导出为 17 列，抽取 2 行：预检 1 Ready/1 Conflict，执行 1 Imported/1 Conflict。重新导出显示已补资料，冲突行未写；原评分、收藏、刮削状态及 MediaFile 记录与副本基线一致。浏览器实际上传隔离 CSV 后，预检框显示 MovieId、番号、标题、匹配结果、待写演员与来源风险。测试文字为明确的隔离标记，不是真实影片资料。用户提及的 `(2).csv` 未在已检索目录找到，因此未声称直接验收该文件；兼容其原 15 列格式的测试已通过。正式 NAS 未部署。

## 2026-10-25 — MANUAL-NFO-RESOURCE-PATH

- **授权/证据/根因：** 用户要求非图片实体可补 NFO。首次隔离执行复用了“影片旁导出”方法，真实数据库副本中的 NAS 媒体路径在 Windows 上被错误解析，造成 NFO 部分失败，并在本机非测试目录生成一份副本；原始影片未改。按文件时间、数据库关联及本轮测试演员标记确认后，仅删除那一份误生成的 NFO 和隔离数据库对应记录，没有递归清理目录。
- **处理/防复发：** 仅人工 CSV 的 `NfoAction=Generate` 走应用 MediaStorage 路径，复用 NFO 安全写入和 XML 校验；已有用户 NFO 不覆盖。旧 `Movies.NfoPath` 不可访问时，将其指向新生成且已验证存在的资源文件；并发路径变化时不强行覆盖。普通“影片旁导出”规则保持原样。
- **验证/限制：** 全新真实数据库隔离副本复测 1 Imported（演员、导演、系列、NFO）/1 Conflict。NFO 是有效 XML，路径位于隔离 MediaStorage，数据库正确关联；重新导出后该影片不再列为缺项，`PRAGMA quick_check=ok`。未触碰 NAS 正式库和影片；正式安装版尚未验收。

## 2026-10-25 — PLAYBACK-TICKET-KEYBOARD-AND-LOG-RETENTION

- **范围/真实证据：** NAS 2.0.4 已安装版的影片流 Ticket 首次 Range 为 206，签发 128 秒后同 URL 返回 401；配置仍存 `autoPlayNext=true`，故接近片尾会出现已移除功能的失败提示。真实浏览器同一 NAS、同一播放页按右/左键分别移动约 69.7/74.8 秒，而设置为 30/5 秒，影片墙还从第 1 页跳到第 2 页。NAS 影片墙 API 20 次采样在错误播放时 P50/P95 为 172.1/916.8ms，在正常播放时为 169.9/1175.1ms，未证明 Bridge 查询随播放明显变慢。飞牛旧升级诊断日志曾达 2,597,584,165 字节；编排仅 Amane 配有 Docker 日志轮转。
- **修复：** 成功打开的视频流 Ticket 从初始 2 分钟转为活动状态 12 小时滑动有效期，未打开的 Ticket 仍按 2 分钟失效；移除前端自动连播调用，旧持久化开关在读写时强制关闭。播放器在捕获阶段处理快捷键，阻止浏览器原生跳转与影片墙方向键重复响应，设置保存后立即更新快捷键参数。七个 NAS 容器均设 json-file 10 MB × 3 轮转；fnOS 升级诊断日志设置 5 MB 当前文件及 5 MB 备份、单条 16 KB 上限，旧巨型日志下一次写入时仅保留有限尾部。应用日志清理目录改为实际数据根目录 `logs`，启动 10 分钟后每日按既有保留天数清理过期历史日志；同一次维护仅删除超过 24 小时、严格匹配应用命名的残留图片上传临时文件，保护当前活动日志、近期上传与其他文件，0 天永久保留日志设置仍生效。
- **验证/限制：** 同 NAS 真实浏览器源码预览中右键 +30 秒、左键 −5 秒，影片墙保持第 1 页；上下键音量各 5%，测试后音量恢复原值 0.05。Bridge 定向 31/31、播放源 8/8、fnOS Controller 47/47 通过，三份 Compose `config --quiet` 均通过，Web 生产构建通过。当前 NAS 仍运行 2.0.4，长时 Ticket 修复、日志轮转和每日清理尚未在正式服务运行；未构建或部署新 NAS 包，未修改原始影片文件。长期连续播放后的前端内存/滚动对照仍需安装新版后实测。

## 2026-10-26 — AUTOMATION-CLEANUP-RECOVERY-FENCE

- **范围/真实证据：** 用户要求长期运行时定期清理日志和垃圾文件。NAS 2.0.4 的自动清理计划关闭；2026-10-23 最近一次执行失败，错误为 `SQLite Error 19: 'Unfinished deletion: retain task and recovery evidence'`。当前源码已有应用日志每日清理、图片上传临时文件 24 小时清理、诊断文件容量限制及 Docker 日志轮转，但自动清理任务历史的 SQL 没有排除 `DeleteProtections`，且把 ISO 时间戳直接与 SQLite `datetime()` 文本比较。
- **处理/保护：** 自动清理只选择超过原有 24/48 小时门槛的终态任务；用 `julianday()` 计算真实时间；排除删除保护及文件恢复日志；每轮最多 250 项，并在同一事务中清理对应 TaskLogs。孤立资源扫描仅清空已移除任务的 `LastTaskId`，保留 `CompletedTaskId` 与资源快照。原始影片、图片、NFO、用户手动资料和正式数据库未触碰。NAS 现有计划保持关闭。
- **验证/限制：** 全新隔离数据库定向测试验证过期完成任务被清理、删除保护任务及未到期失败任务保留、日志与任务一致、孤立资源扫描快照保留，以及每次最多 250 项；自动化契约定向测试 5/5 通过。尚未在真实 NAS 启用或验证自动清理；此前已修改但未部署的日志轮转/每日清理也未在正式服务验证。只有完成正式发布与真机保护检查后才能宣称长期清理可靠。

## 2026-10-26 — MANUAL-CATALOG-ROW-ISOLATION-AND-REPORT-RETENTION

- **范围/证据：** 用户确认 AI 辅助补全只回导文字资料，并要求长期运行时定期清理该功能产生的垃圾文件与日志。已下载 NAS 2.0.4 原始缺项 CSV：1281 行、旧版 15 列；当前源码导出的全库清单为 2563 行、17 列，旧格式仍可导入。源码预检原先只将第二个重复 MovieId 标为冲突，第一行仍可能写入；无效 MovieId 或列数会使整份 CSV 失败。服务端主动导出的 `metadata-completion-*.md/.csv` 报告没有保留期限。
- **处理/保护：** 同一 CSV 的重复 MovieId 全部标冲突；无效 MovieId/列数只影响对应行，保留其他行的预检与回导。仅由应用生成、名称严格匹配且超过 90 天未修改的服务端补全报告由既有每日维护 Worker 每轮最多清理 250 份；不触碰用户下载的 CSV、其他报告、NFO、图片、原始影片或正式数据库。报告导出消息说明 90 天保留期。PosterUrl/FanartUrl 仍拒绝回导。
- **隔离真数据验收：** 从既有 NAS 快照生成独立 SQLite 副本，使用当日 NAS 原始 CSV 填写 1 条测试演员。当前源码预检结果 1 Ready、1279 Skipped、1 Conflict；回导 1 Imported、0 Failed，冲突行未阻断。第二次在同一隔离副本补发行日期、厂商、导演、系列，预检仍为 1 Ready、1279 Skipped、1 Conflict，回导 1 Imported、0 Failed。重新导出后演员、导演、系列、厂商和日期均与写入值一致，演员不再列为缺失；数据库中 MovieActors、MovieDirectors、MovieSeries、MovieStudios 各有 1 条关联，演员来源为 ManualImport。除预期新增发行日期外，原影片资料、`IsScraped`、收藏评分、标签、媒体路径和图片保持原样；`PRAGMA quick_check=ok`，无生成图片。隔离 Bridge 已停止，NAS 未写入或部署。
- **验证/限制：** 人工目录与报告保留定向测试 5/5 通过，覆盖重复行、损坏行隔离及报告文件名/年龄保护；尚未安装新版本，90 天报告清理未在正式 NAS 运行。正式安装版仍为 2.0.4，已下载到用户电脑的 CSV 由用户自行保管。

## 2026-10-26 — PREVIEW-NO-ACTION-TERMINAL-AND-BULK-DISCARD

- **范围/真实证据：** 用户要求元数据修复、补全等预演不再长期占据任务中心。NAS 2.0.4 只读任务清单有 5 条 `PreviewReady`，其中两条元数据修复记录均为 0/0、`CanExecute=false`，另外两条修复计划各有 70 项、一条补全计划有 20 项，仍待用户确认。源码扫描无安全项时仍置 `PreviewReady`，Organizer 的零项预演也允许进入确认路径；既有批量清理只处理终态任务。
- **处理/保护：** MetadataRepair、MetadataCompletion、Organizer 没有可执行项时转为 `NoResult`，保留结果和零项报告；有可执行项的计划仍保持待确认。Organizer 零项不得确认执行。任务中心增加待确认预演筛选及显式批量丢弃，每轮最多 250 项；仅限三类尚未执行的预演，跳过删除保护、执行中及含非 Planned 或恢复状态 journal 的任务。仅清除可丢弃预演对应的任务日志与纯 Planned journal，不触碰影片、元数据或媒体文件。
- **真实记录验收：** 在读取详情、日志和保护状态并保存只读备份后，用已安装 2.0.4 的现有单项丢弃 API 清除两条 0/0 旧预演；NAS `PreviewReady` 5→3、活动任务保持 0、两条详情变 404，三条有待确认计划仍在。影片健康统计 Standard 2487、Complete 1206 前后不变。没有部署 NAS 或修改影片资料。
- **验证/限制：** 元数据修复、补全、文件整理、旧任务契约及来源回归合并专项 180/180 通过；TypeScript 检查通过。新终态及批量丢弃源码尚未安装 NAS，真实运行仅验证了 2.0.4 已有单项丢弃能力；安装后仍须验证新建零项预演自动终态及批量入口。保留有真实计划的预演，禁止按年龄自动丢弃。

## 2026-10-26 — METADATA-PROVIDER-SPARSE-FIELDS-AND-IDENTITY

- **范围/证据：** 用户要求持续提高缺项同步率且来源不确定不得猜写。源码中 MetaTube 的有效详情判定仅看标题、简介和图片，网页来源判定仅看标题、演员、标签和图片；仅有导演、厂商、系列或日期的有效详情会在合并前丢失。MetaTube 搜索条目无来源番号时曾用查询番号填充，详情也无番号时仍可能通过身份匹配。当前 NAS 2.0.4 缺项 CSV 1281 行中 865 行无持久番号；与 2026-10-23 隔离快照交集 864 行，宽松文件名前缀筛查仅 16 行具唯一候选，合并标题文本也仅 18 行，该数是人工核对上界，不是可自动写入数。
- **处理/保护：** 统一按可写字段判断详情是否有用，涵盖导演、厂商、系列、日期等文字字段；MetaTube 搜索与详情均无来源番号时拒绝将查询号当作来源证明，详情提供匹配番号时仍可接受。同步写入继续只补缺失字段并保留手动标题、评分、收藏。无可信番号记录仍走现有人工核对，不批量猜号；不新增 Provider 或改变已有正确资料。
- **验证/限制：** 稀疏 JavBus 详情解析后在隔离 SQLite 实际写入导演、厂商、系列和日期；MetaTube 双无号被拒绝、有号详情被接受。来源专项 99/99，和预演合并专项 180/180 通过。现有 60 部真实缺项样本的历史来源结果仅存已经通过旧判定的详情，无法证明其中有多少被本修复挽回；NAS 2.0.4 未安装新源码，真实同步增量和字段完整率变化尚未取得，不得把测试样本计作实测收益。
- **同批补充复查：** 对旧 60 样本中 11 条未命中项做当前 NAS 2.0.4 只读来源复查：MetaTube 旧 NoMatch 5 条的搜索和详情均有号码，但全部与目标不符；旧 EmptyResult 抽 3 条搜索仍为空；另 3 条在 Amane 也无可用详情。11 条里可安全新增文字字段的影片为 0，不能外推其余 49 条，也不能据此宣称源码修复已有线上收益。MetaTube 内部服务端口本机不可直连，尚无法让新源码对同一 NAS 来源做完整端到端前后对照。

## 2026-10-26 — METADATA-OPEN-SOURCE-COVERAGE-RECHECK

- **范围/证据：** 复用 2026-10-25 同批 60 部真实高可信缺项样本的只读来源记录；现有 MetaTube 精确命中 22、JavBus 19、并集 23，对当时已有缺项只有 3 项导演文字可新增，五字段完整影片理论上 0→1。这是来源覆盖推算，不是数据库写入或新源码效果。
- **隔离对照：** 从官方 release 下载并按官方 checksums.txt 验证 Javinizer-Go v1.6.5 CLI，仅在 Temp 目录运行独立来源。R18.dev 对 45 个普通番号精确命中 19、404 25、编号不符 1；LibreDMM 对 15 个 FC2 精确命中 0、无结果 14、编号不符 1。全部拒绝不符番号；所有有效结果与现有来源重叠，针对同批已缺字段的独有增益均为 0。因此不接入新的 Provider。
- **其他来源/限制：** OpenAver 当前仓库仍维护，但独立 JavDB app 通道依赖非公开 app 签名及可轮换常量，不能作为长期可靠开放接口；未对剩余 37 个未命中番号发送签名请求，覆盖率记为未测而非 0。MDCx 仓库已归档。现有样本并非全库随机抽样，不能把 0 独有增益外推为所有影片。研究未写 NAS、数据库、媒体或项目产品代码；今后若有可合法稳定使用的独立来源，应先对相同未命中样本核对番号和新增字段。

## 2026-10-26 — PREVIEW-CANCEL-STATE-GUARD

- **范围/证据/根因：** 用户要求预演任务的取消、清理、状态统计和历史展示一致。当前源码的通用单项取消把 MetadataRepair/MetadataCompletion 交给仅识别 Scan 的 LibraryWorkflowService，运行中的元数据任务会报不存在；批量取消原按非终态选择，连尚待确认的 `PreviewReady` 也可能改成 `Cancelled`；Completion Worker 取消异常后可能把已取消任务回写为 `Paused`。Organizer 的零项确认及暂停/继续也缺少对应状态门禁。
- **处理/保护：** 单项取消路由到各自元数据工作流；批量取消只接收实际活动状态，不动待确认预演。待执行和运行中的元数据任务可以取消，待确认计划必须用显式丢弃；Worker 更新状态时检查仍在允许的活动状态，不能覆盖 `Cancelled` 等终态。Organizer 零项和非对应状态拒绝执行、暂停或继续。保护已写入结果、文件恢复 journal、影片和手动数据。
- **隔离真记录验收：** 在独立 NAS 快照副本中直接调用当前 TaskCommandService：两条有计划的 PreviewReady 批量取消返回 0，预演历史 2→2；显式丢弃返回 2，历史 2→0，影片 2588→2588、图片记录 44503→44503、对应任务日志随任务清理。没有取消正式 NAS 仍待确认的三条计划。合并元数据来源、预演、历史及批量取消专项 186/186、TypeScript 检查与 Web 生产构建通过；测试覆盖单项路由、Worker 取消后不回写、零项预演和恢复保护。新源码未部署 NAS，正式运行的取消闭环仍待新版验收。

## 2026-10-26 — JAVBUS-MISSING-NUMBER-IDENTITY-GUARD

- **范围/源码证据：** 横向复核 MetaTube 番号保护时发现 JavBus 搜索页缺 `識別碼` 会以查询番号替代页面番号，详情页缺同字段也会继续用查询番号解析；仅凭查询 URL 不能证明该页面是目标影片。该路径是源码确认的身份风险，本轮未取得真实错误写入案例。
- **处理/保护：** JavBus 搜索必须从页面取得可匹配番号才返回候选；详情须再次核对页面番号与目标番号，不存在或不符则不写入。页面有正确番号时仍保留原解析和填空式写入。没有更改来源顺序、已有资料、图片下载或 NAS 正式配置。
- **验证/限制：** 无番号及错误番号 HTML 均在搜索和详情阶段被拒绝；正常编号和稀疏字段用例仍通过。相关来源专项 101/101 通过。当前 NAS 2.0.4 尚未安装该保护，真实 JavBus 页面缺番号的发生频率未知。

## 2026-10-26 — REAL-JAVBUS-REPLAY-AND-SINGLE-SYNC

- **同源前后对照：** 对旧 60 部高可信缺项样本分层选 20 部，在 NAS 2.0.4 的现有 Playground 逐条读取 JavBus 原始响应并保存于本机 Temp；10 条有匹配原始 HTML、10 条无可重放页面。新源码在本机隔离重放这 10 份 HTML，旧版与新版均精确接受 10 条、新增命中 0；当日 NAS 资料对这 10 部的六项文字覆盖（演员、导演、厂商、系列、日期、简介）为 40/60，新来源字段仅可填 1 项导演，理论上 41/60，没有一部变成六项全齐。该对照只代表分层样本，不能外推全库或宣称本轮解析器已在 NAS 提升成功率。
- **隔离真实数据库写入：** 将 2026-10-23 的 NAS 数据库快照 SQLite backup 到独立 Temp，使用上述 10 份真实 HTML 经当前来源解析和 MetadataWriteService 非覆盖写入，10/10 成功、6/10 至少新增一项。该旧快照六项字段覆盖 14/60→35/60（新增 21 项）；影片总数 2588、图片 44503、媒体文件 2776、用户状态、媒体路径和 `IsScraped` 均不变，`quick_check=ok`、外键错误 0。快照比现网旧三天，这 21 项不能当成当前 NAS 可补数量或新源码相对旧源码的增益。
- **NAS 单片验收：** 当日同批一部来源编号精确匹配、当前仍缺导演的影片，经已部署 2.0.4 的非覆盖 JavBus 单项同步任务 #13880 实际补入导演、时长和 2 个 Provider 类型；标题、番号、收藏、评分、播放次数、手动标签、海报与媒体文件保持不变。任务为 `CompletedWithWarnings`，日志明确为 JavBus 未提供 Fanart 地址；简介、系列、Fanart 仍缺，不宣称完整补齐。该任务运行的是旧版，不能证明本轮身份/稀疏字段修复的线上效果。Windows 直连 JavBus 真实详情收到 verification 页面，故停止重复直连；未部署 NAS 新代码。

## 2026-10-26 — REAL-AMANE-UNMATCHED-COVERAGE-AND-SINGLE-SYNC

- **批量来源对照：** 对旧 60 部真实高可信缺项样本中 MetaTube/JavBus 都未精确命中的 37 部，在 NAS 2.0.4 使用现有 Playground 顺序执行 Amane 只读预览，逐条严格核对来源番号：12 部 FC2 精确命中，24 部无结果，1 部来源返回 Unknown 错误且复查仍失败。三站精确命中并集至少由 23/60 增至 35/60；不能把来源错误项计为无结果。12 部当前 NAS 的六项文字覆盖中，仅 1 部可新增演员、简介、日期共 3 项；其余虽命中但这些字段已存在或来源未提供，不应重复入队。
- **NAS 单片验收：** 将上述有明确增益的单部 FC2 通过已部署 2.0.4 的非覆盖 Amane 同步任务 #13881 实际写入：演员关联 0→1、简介由空变有、发行日期由空变有；标题、番号、收藏、评分、手动标签及媒体文件不变。任务为 `CompletedWithWarnings`，日志明确 Amane 无 Fanart 地址。与 JavBus #13880 合计真实新增 4 项目标文字资料；NAS 健康统计仍为 Standard 2487、Complete 1206、Incomplete 1281，因为核心图片等必需项仍缺。新源码未部署；这两项旧版同步验收不能冒充本轮源码修复的增益。
## 2026-10-26 - AUTOMATION-CLEANUP-REPORT-UNIFICATION

- **证据与根因：** 现有 `ApplicationLogRetentionWorker` 每日独立清理 90 天前的服务端元数据补全报告，未受内置 Cleanup 计划开关控制；Cleanup 处理器仅清理任务历史。配置弹窗只提供周期和时间，没有逐项真实执行结果。旧任务规则为完成态 24 小时、失败/阻塞/取消态 48 小时、合计单次最多 250 条，保留删除保护与文件操作恢复依赖。
- **处理：** 将报告清理从独立 worker 移入 Cleanup 处理器，保留严格的生成文件名、90 天和单次 250 个文件约束；报告清理失败作为自动化运行失败记录。新增只读清理项目 API 和应用数据区原子保存的最近一次逐项结果；无记录保持空值，弹窗显示“尚未执行”。三项规则和独立状态不可编辑，既有总开关及周期/时间保存路径不变。应用日志与废弃图片上传暂存文件仍属于既有应用维护机制，此次未改其保留规则或设置。
- **隔离验证：** 临时数据库与临时报告目录的定向测试 8/8 通过：总计划关闭时调度不运行；开启并设置到期时间后，任务历史和过期生成报告清理、用户下载 CSV 保留、逐项计数持久化及重读均通过；锁定报告删除失败时保存失败原因且不抹去其他项目的结果。前端 `pnpm exec tsc --noEmit` 与 `pnpm build:web` 通过。未运行新源码的 NAS 安装版；未修改 NAS、正式影片、正式图片、NFO 或正式数据库。真实界面验收仍需候选版安装后复核。
- **本机进程验收：** 用临时空库启动真实 Bridge（loopback `127.0.0.1:48891`），通过 API 将 Cleanup 调度保存为每天 00:00；关闭计划时状态仍为未执行，开启后自动调度删除 1 个 91 天前的测试生成报告，逐项接口显示检查 1、清理 1、Completed，运行记录亦为 Completed。重启 Bridge 后总开关、00:00 时间和逐项结果均读回。测试进程已停止；未连接 NAS。

## 2026-10-26 - FNOS-WRITABLE-MEDIA-BOUNDARY-CONFIRMATION

- **授权与范围：** 用户为下一版 NAS 安装包明确选择保留现行可写媒体挂载，并限定其只服务于用户主动确认的重命名、整理和删除；自动扫描、同步、截图不得改动原始影片。仅核对代码边界并修正当前发布规范，不扩展 Docker/socket/目录权限，不修改媒体或数据库。
- **证据与根因：** `media_auth_controller.py` 当前生成真实授权 Source 到 `/media` 且 `read_only: false`，对应 Controller 测试已有断言；`AutomationSchedulerCore` 仅注册扫描、元数据同步、备份、清理四类内置计划，不注册文件整理或媒体删除。整理须从 Dry Run 的 `PreviewReady` 带确认令牌进入 Pending，原始媒体删除须通过预览、确认令牌及额外原片确认；扫描服务无文件移动/删除路径，截图与元数据图片写入受控资源目录。旧 `SKILL.md`/`FNOS_RUNBOOK.md`/`BASELINE_LOCKS.md` 仍写 `/media:ro`，与现行已使用的文件管理功能冲突。
- **处理与防复发：** 只更新三份当前规范及 `CURRENT_STATE.md` 的 Source/Destination/ReadOnly 期望，明确可写挂载不等于授权后台任务改原片；历史事故及变更记录不改写。发布门禁保留授权生命周期和真实 Docker Mount/API 复核，并要求隔离核对自动任务与用户确认文件操作边界。源码业务权限未扩大。
- **验证边界：** 源码入口与既有 Controller 断言已核对；完整 fnOS 生命周期回归及新包真机运行态仍待本轮发布门禁。未操作 NAS 或原始影片。

## 2026-10-26 - LMM-2.0.5-NAS-PACKAGE-PREPARATION

- **授权与范围：** 用户请求新的 NAS 安装包，并明确授权“整合已核验改动并提交”；按项目版本规则由 `2.0.4` 递增一次到 `2.0.5`。交付目标为同版 Server/Remote Edge 镜像合并 tar 与 fnOS FPK，用户自行导入/上传，不自动部署 NAS。保留原片、数据库、图片、评分、收藏与现有配置。
- **版本与构建输入：** `VERSION`、Web/package、Tauri/Cargo、fnOS manifest、三份 Compose 的 Server/Edge tag 已对齐 `2.0.5`；`.dockerignore` 排除本机包管理缓存、旧检查输出、诊断结果及生成的 Web asset，防止 Docker 在 E 盘机械盘重复传输无关构建上下文。`fnos/app/docker/web` 的旧生成文件不作为本轮源码提交内容，FPK 脚本将从同一源码构建全新 Web staging。
- **验证：** Bridge Release 测试 949/949、Remote Edge Release 16/16、fnOS Controller 47/47、Web 构建、Cargo lock 元数据检查及主 Compose `config --quiet` 已通过；正式镜像构建、媒体授权原生 Docker 回归、完整 FPK 预检和真机验收仍待后续步骤。当前正式 NAS 仍是 2.0.4，不能把候选源码当作已安装版本。

## 2026-10-26 - LMM-2.0.5-NAS-PACKAGE-DELIVERY

- **源码与原因：** 发布预检在本机 Docker 机械盘较慢时暴露授权媒体目录变更的 Compose 35 秒超时，随后测试网关探针在重建瞬间因 Docker exec 暂时不可用而中断。仅将 Server/Gateway 重建上限改为 90 秒，并使测试探针把瞬时 Docker exec 错误交给既有网关恢复重试；没有修改媒体权限、数据或自动任务行为。发布源码提交 `2bfd28008b7ec4ddc95eea7ab028f088814740e4`。
- **构建与校验：** Server `sha256:f9bd335803b5ef035bc3be886d1d8607df2911255fb13cd47e9e1bc913e6a483`，Remote Edge `sha256:d1eb131b6e25ff8d97770234bc8c64f1393bad68d9fbef3ad6313258b24f121b`，均 linux/amd64、2.0.5、相同 OCI revision。合并 tar `artifacts/fnos-release-2.0.5-final/localmediamanager-images-2.0.5.tar` SHA-256 `A79CB5CF709364E1FF596F953050E20653E95B246D7A9FB8B8FDBC62DB58B8AD`；正式 fnpack FPK `artifacts/fnos-release-2.0.5-final/localmediamanager-2.0.5.fpk` SHA-256 `1CA4062D09CC593C122E5D3036BEE38D96F64A556012B83CF398D25801081394`。最终发布预检和原生 Docker 回归通过，日志为同目录 `preflight.log`。
- **边界：** 这是 Windows 本机 Docker 的包与模拟官方 API 验收；fnOS 平台升级、用户真实数据库和媒体库效果未测试。用户须先手动导入 tar，再手动上传 FPK；本轮未向 NAS 部署、未删除或修改原始影片。

## 2026-10-26 - LMM-DASHBOARD-CACHE-FILE-WAIT

- **授权/证据：** 用户要求 NAS 性能专项整改。2.0.5 真机 122.6 秒诊断中 `/api/dashboard` 22 次 P50/P95 326.07/4691.89ms、最慢 6391.41ms；该慢请求 `DASHBOARD_CACHE_FILES` 占 5809.18ms，其他 SQL 约 486ms、序列化约 1.34ms。入口每次强制刷新同步读取至多 1 万条缓存记录并逐个 `File.Exists`，使文件系统等待直接阻塞前台。
- **处理/防复发：** Dashboard 关键计数仍同步更新；仅非首页决策项 `CacheProblems` 改为最多单个、每 2 分钟一次的后台文件核查，分批让路前台，完成后原子更新和持久化快照。冷启动未知为 `null`，不伪造正常值；新版本快照产生后丢弃旧核查结果。直调 ProductReader 保留精确计数路径；未改 SQLite、Channels 或图片并发。
- **验证/遗留：** 定向 Release 测试 5/5、TypeScript 检查通过；按真机阶段分解，移出同步文件核查可去掉慢请求中的 5809.18ms，但这是阶段归因而非修复后真机 P95。未部署 NAS，需用户更新后同负载复测。

## 2026-10-26 - LMM-SCAN-PROGRESS-FOREGROUND-CONTENTION

- **授权/证据：** 用户要求扫描进度与后台争用专项。真实 NAS 一次 2512 项扫描总计 10791.48ms，11 次 `PROGRESS_UPDATE` 累计 8794.56ms；同一扫描中 4 次 `TASK_QUEUE_WAIT` 合计 4503.893ms，Library AutocommitCommand 21 次合计 4892.16ms、均成功。全场 435 次 `TASK_QUEUE_WAIT` 为有界后台主动让行 `Deferred`，未见 SQLite BUSY/LOCKED，不能作为锁冲突改全局策略。
- **处理/防复发：** 仅前台活跃时，扫描进度持久化从 256 项/5 秒合并为 512 项/10 秒；普通扫描和最终 100% 写入规则不变。进度写入的后台让行及 SQL 执行传递扫描取消令牌，避免取消后额外等满让行窗口。不改 SQLite 参数、全局优先级或后台并发上限。
- **验证/遗留：** 隔离专项 26/26 通过；513 文件复扫的进度写入由 3 次降为 2 次，最终计数准确。2500 文件无变化复扫 718ms，导入事务 0。新 NAS 同负载的写入次数和 P50/P95 尚未实测，不能把隔离模拟当真实前后对照。

## 2026-10-26 - LMM-PERMANENT-BATCH-DELETE-422

- **授权/证据：** 用户先要求排查 33 部批量删除预检 HTTP 422，随后明确要求单项/批量都快速永久删除原始视频和对应影片数据库记录，不使用回收站、不在删除过程逐项清理附属资源。真实 2.0.5 诊断唯一 HTTP 错误为 POST `/api/delete/preview` 422/17.505ms；`CollectionPage` 单项和批量原先提交 `mode=media`，Linux Server 按既有系统回收站不可用保护拒绝，与 SQLite 锁或 `/media` 可写性无关。fnOS 有回收站界面，但现有 LMM Docker 没有可证实的应用回收站删除协议，不能将 POSIX 删除称为可恢复删除。
- **处理/防复发：** `CollectionPage` 改调用已存在、需明确确认的 `mode=permanent`；`MediaPage`、详情页和删除弹窗统一明确“永久删除原始影片”。弹窗展示预检 Movie 数、去重现存 Video 文件数与后端警告，按钮明确实际视频文件数。生产删除服务未改：它在预检和最终提交阶段复核聚合视频及共享路径，部分失败保留 Movie/任务收据；最终事务仅将非视频资源路径及元数据登记到 `RetainedResources`，不扫描/删除物理海报、截图或 NFO。孤立资源扫描会把仍被其他影片引用的文件标为 Referenced，清理前再校验 Movie 与共享引用。
- **验证/遗留：** `D:\自用软件\测试目录` 隔离样本 33 部/34 个小视频预检 66ms、单任务入队 32ms、实际 worker 完成 1190ms，33 成功 0 失败；所选 Movie/MediaFile 和视频删除，未选视频、共享海报及 NFO 保留。后续孤立扫描将共享海报标 Referenced、NFO 标 Confirmed；共享视频在预检直接拒绝且不建任务。永久删除相关 7/7、孤立扫描相关 3/3、TypeScript 通过；既有部分失败/重试覆盖通过。修复后 NAS 真机 33 部吞吐、真实大文件及 fnOS 权限仍未验收；本轮未删除 NAS 原片、未部署。旧 422 耗时与新完整预检不属于同一操作，不能作为速度前后对照。独立“重复影片整理”入口仍固定 media 模式，在 Linux 会 422；它先独立提交用户状态合并、再异步提交删除，直接改 permanent 会产生合并成功而删除失败/部分失败的状态分裂，还缺永久删除确认字段。此入口需单独设计跨阶段保护或补偿并验证后才能调整，本轮未触碰。

## 2026-10-26 - LMM-DUPLICATE-PERMANENT-DELETE-ATOMIC-MERGE

- **授权/根因：** 用户随后明确要求继续改造重复整理并完成后交付候选包。原入口固定回收站 `media` 模式，在 NAS 预检 422；执行时还先在独立事务合并收藏、评分、标签和播放数据，再异步入队删除，入队拒绝或部分失败会留下已合并而未删除的候选，重试可重复累计播放次数。
- **处理/防复发：** 重复整理仅允许明确确认的永久视频删除；旧 `media`/`metadata` API 在合并前直接拒绝，避免旧客户端再触发状态分裂。一次性预览绑定分组、保留项和文件计划，界面展示候选影片及现存视频数量、提交时再次确认影片数量；评分/备注冲突和跨组重叠直接阻断。任务计划与保留项 `DeleteProtections` 在同一短事务写入；每个候选只有在文件成功处理后，才在现有最终事务中合并当时的收藏、评分、标签、播放次数、最后播放时间、无冲突备注和播放历史，随后删除候选记录并提交成功收据。失败/取消保留原任务、保留项保护和恢复证据，重试原任务成功项不再重复合并。任务已提交后日志写入失败仍返回已受理 TaskId，避免误报提交失败。未改旧 Migration SQL、没有新表、未对物理图片/NFO 逐项清理。
- **验证/遗留：** 新重复整理定向隔离 10/10 通过，删除相关回归 72/72、完整 Bridge Release 961/961、Remote Edge Release 16/16、fnOS Controller 47/47、TypeScript 与 Cargo lock 元数据检查通过；覆盖正常合并、共享视频/用户冲突阻断、确认不符拒绝、入队回滚、晚到评分冲突后的收据恢复、多候选部分失败、取消与重试幂等、保留项保护、提交后日志失败回执。取消或部分失败的保留项保持保护，直到原任务重试成功；目前没有安全放弃入口，任务中心提示恢复方法。隔离测试目录无残留；未对 NAS 原片或正式数据库执行删除，真机验收仍待新版手动安装。

## 2026-10-26 - LMM-2.0.6-NAS-PACKAGE-DELIVERY

- **授权与源码：** 用户授权在重复整理安全改造后，提交核验范围并制作下一合法版本镜像 tar 与 FPK。版本从 2.0.5 递增一次到 2.0.6；发布源码提交 `104fc25b45306df1bfa4ed327374114eeb27a766`。只提交 29 个相关源码、测试、记录和版本输入，原有未提交 Web 生成文件及其它临时文件未进入提交。
- **验证与产物：** 完整 Bridge Release 961/961、Remote Edge Release 16/16、fnOS Controller 47/47、TypeScript、Cargo lock 元数据及最终 `fnos-release-preflight.ps1` 通过。两个镜像均为 linux/amd64、相同 OCI revision；Server Image ID `sha256:b9ee11d8654bc82b035aa585b06e06daca3df1d90902fe5b0a9f8816f9bed461`，Remote Edge Image ID `sha256:f81c5d6cbe09d0859ab0445546fde05da32d39612cee869dfcda55d26ac166c5`。合并 tar `artifacts/fnos-release-2.0.6/localmediamanager-images-2.0.6.tar` SHA-256 `082975C9DCEBC35823D2A64FC5EEA61D1FA38372CE79DE4C6A9CD0B7023BAFC6`；正式 FPK `artifacts/fnos-release-2.0.6/localmediamanager-2.0.6.fpk` SHA-256 `A3F7E2754DFE9801EC99EFC1FDB50674E5F87B1B988FC1329E5EE12477F1F323`。预检日志为同目录 `preflight.log`，包含 tar 双镜像清单、FPK Web 与 Compose、Linux 原生权限、授权媒体挂载及 Docker 生命周期检查。
- **交付边界：** 仅为本机隔离包验收；未自动上传、部署 NAS，未操作真实原始影片或正式数据库。用户须先在 fnOS Docker 导入镜像 tar，再通过应用中心手动上传 FPK 原位升级。Dashboard、扫描、删除的新版真实 NAS 耗时及数据安全验收待用户安装后同负载复测，不能把本机结果写作真机改善。


## 2026-10-27 - LMM-2.0.7-NAS-WEB-PERFORMANCE-CANDIDATE

- **授权与范围：** 用户授权核验并提交本轮 NAS 网页性能改动，生成下一合法版本镜像 tar 与 FPK；不自动上传或部署 NAS。版本从 2.0.6 递增至 2.0.7。
- **本轮内容：** 网页端统一把容器回环图片地址改写到当前 Gateway，覆盖影片海报、详情图、演员头像和共享图片资源；首页首屏复用持久化 Dashboard 快照，显式刷新仍强制刷新；任务历史清理延迟执行，避免首屏资源竞争。桌面端 Bridge 地址、SQLite、Channels、图片并发及媒体挂载保持不变。
- **证据与验证：** 2.0.6 NAS 真实接口热态样本：视频列表 P50/P95 166.9/251.2ms、153.2/188.3ms，搜索 93.0/129.9ms，Dashboard 10.0/14.9ms，图片 Ticket 6.1/8.5ms，海报传输 11.1/13.5ms，全部 30/30 成功；首屏 48 条中 46 条回环图片地址为已确认根因。URL、图片缓存及性能诊断专项 9/9 通过。
- **限制：** 2.0.7 仅为候选包；必须由用户手动导入镜像 tar、上传 FPK 后，才能在同一 NAS 真实测量首屏、48 张海报、翻页、滚动、设置保存和后台负载表现。浏览器无有效 Gateway 会话时的计时不纳入结论。
- **候选产物与门禁：** 最终源码提交后重新构建；镜像 tar 和 FPK 均通过 `fnos-release-preflight.ps1`，含 47 项 Controller、原生 Docker 媒体授权回归、Web 单入口/任务分页、Compose、卷和权限检查。产物路径及 SHA-256 以本条目最终提交后的构建输出为准。

## 2026-10-27 - LMM-NAS-WEB-LOOPBACK-ASSET-AND-FIRST-PAINT

- **授权/证据：** 用户反馈同一电脑端操作很快而 NAS 网页端影片墙较慢。2.0.6 NAS 实测 /api/videos P50/P95 约 0.15/0.24 秒、图片 Ticket 约 7–9ms、图片传输约 16–20ms；但 API 返回 http://127.0.0.1:47831/api/images/...，网页浏览器会访问用户电脑自身回环地址并等待失败。首次进入还同时出现 /api/dashboard?refresh=true 约 5.2 秒和 /api/tasks/cleanup 约 4.18 秒。
- **处理/防复发：** Web 客户端统一将容器回环图片地址改写为当前 Gateway 前缀，覆盖 SmartImage、演员头像及共享图片资源解析；桌面端保持原有 Bridge 地址不变。首页首屏复用持久化 Dashboard 快照，显式刷新仍走强制刷新；任务历史清理延迟 1.5 秒执行，避免与首屏数据库/磁盘访问竞争。未改 SQLite、Channels、图片并发、Compose、媒体挂载或 Server 业务接口。
- **验证/遗留：** pnpm exec tsc --noEmit 通过，git diff --check 仅报告既有生成的 Web 文件尾随空格；未部署 NAS，未生成新版本包。待用户安装候选版本后，在同一 NAS 重新测量错误回环请求数、首屏时间、48 张海报完成时间和后台任务并发表现。
- **复测补充：** 当前 2.0.6 同机直连 Bridge 30 次热态样本：视频首/次页 P50/P95 为 166.9/251.2ms、153.2/188.3ms，搜索 93.0/129.9ms，缓存 Dashboard 10.0/14.9ms，图片 Ticket 6.1/8.5ms，海报传输 11.1/13.5ms，全部 30/30 HTTP 200。Gateway 无会话应用入口返回 invalid token，未获得有效 Gateway 页面耗时，相关请求已排除。新增回环 URL 专项回归 2/2 通过，并确认 Dashboard 非强制读取复用现有持久化快照。命令行没有 Gateway 浏览器会话，因此 Gateway API 对照及浏览器/桌面端同分页 UI 的解码、首屏、翻页、滚动、设置保存和后台负载测试尚未完成；无会话请求不纳入性能结论。NAS 未部署更新。
- **线上核实补充：** 当前 NAS 返回的首屏 48 条中有 46 条海报地址指向 127.0.0.1:47831，证实问题仍在当前已安装 2.0.6 中。本机未带浏览器会话访问 Gateway 时，应用入口/API 返回 13 字节 invalid token；此前记录的 Gateway HTML 2.6/7ms 属于无效会话响应，不能作为 Gateway 性能数据，已更正为排除。带真实会话的 Gateway 浏览器 UI 复测仍需通过安装候选版本后在用户浏览器验收。
- **后台负载复测：** 前后读取只读任务汇总均为 1,621 Pending、1 FetchingMetadata（可见任务总数 1,625）；其间 20 次采样的视频首/次页 P50/P95 为 175/196ms、156/200ms，Dashboard 10/16ms，搜索 95/130ms，海报传输 12/17ms，均 20/20 HTTP 200。该数据是旧版 NAS 在现存后台任务负载下的基线，不代表本次前端修复后的真机结果；没有启动/取消任务或清理历史。

## 2026-10-27 - LMM-2.0.8-NAS-WEB-CLEANUP-CONTENTION

- **真实证据：** 用户手动安装 2.0.7 后，fnOS 应用页显示版本 2.0.7、服务 2.0.7 已连接；网页端仍提示“自动整理任务历史失败：服务连接超时”。2.0.6/2.0.7 的任务历史约 1,621 条 Pending，启动时重复调用 `/api/tasks/cleanup`，该请求与已有自动清理计划重复并会在前台产生超时提示。
- **处理：** 移除 AppShell 启动时的终态任务清理和错误提示；任务历史清理统一由现有“自动清理”计划及任务中心的明确操作负责。健康检查、影片墙、图片和桌面端 Bridge 路径不改，避免启动时额外数据库写事务与前台资源竞争。
- **验证边界：** 当前源码 TypeScript 检查通过；2.0.7 NAS 实机健康检查在更新后返回 version=2.0.7、databaseAvailable=true。2.0.8 仍需重新构建候选包并手动安装后，复测首屏、48 张海报、翻页、滚动及后台负载。

## 2026-10-28 - LMM-FNOS-UPGRADE-DURATION-AND-RUNTIME-VERSION-MISMATCH

- **授权与范围：** 用户明确授权自动构建、安装和更新 NAS 正式版本，排查 2.0.8 更新耗时异常；不改变数据库、媒体文件、设置、权限或持久化数据卷。
- **真实证据：** fnOS 文件列表显示 2.0.8 FPK 与镜像 tar 创建于 23:55；应用中心在约 00:37 显示更新完成，实际更新约 42 分钟。期间应用中心显示“更新中”，资源监控有持续网络和磁盘写入，说明耗时主要发生在 fnOS 导入约 257.6 MB Docker 镜像 tar 及平台侧容器切换，不在项目 FPK 回调脚本；脚本仅执行授权控制器 refresh，Compose 健康检查上限约 170 秒。
- **发现问题：** 应用中心和 Web 页面显示 2.0.8，但同一页面显示“服务 2.0.7 已连接”，`https://192.168.3.17:47931/health` 也返回 version=2.0.7。根因为 2.0.8 候选镜像由 2.0.7 运行镜像重新打标签，程序集版本未更新。
- **处理：** 下一合法版本递增至 2.0.9；Server 与 Remote Edge Dockerfile 写入 `org.opencontainers.image.version`，发布预检强制校验镜像版本标签与 VERSION 一致，后续禁止旧运行镜像仅改标签交付。下一包将由当前源码真正构建两套镜像后再安装验收。
- **未完成项：** 2.0.9 尚未构建或安装；2.0.8 的实际网页性能只能作为 Web 已加载、Bridge 仍为 2.0.7 的混合状态记录，不能作为版本一致的验收结论。

## 2026-10-28 - LMM-2.0.9-FNOS-RECOVERY-AND-DEPENDENCY-IMPORT

- **真实安装证据：** 用户已通过 fnOS 应用中心上传并接受 2.0.9 FPK。应用中心在 0%→25%→35% 后报告 `manifest unknown`，日志显示平台 Compose 在拉取依赖镜像阶段失败；该阶段不是数据库迁移或 LMM 回调。应用中心随后记录了新版本，即使服务尚未启动，导致再次安装旧版本被判定为“相同或更高版本”。
- **恢复处理：** 已将包含 Server、Remote Edge 及现有 Compose 依赖镜像的 2.0.9 镜像 tar 导入 fnOS 本地 Docker；核对到 2.0.9 Server/Remote Edge、nginx、Amane、MetaTube、Squid、Xray 等镜像均在本地。保留 NAS 原有数据卷、数据库、媒体挂载和 TLS 配置；恢复 Compose 时保留三组现有媒体挂载及授权变量，不改原始媒体文件。
- **真实结果：** Compose 已成功创建并启动 Server、Remote Edge、Gateway、Amane、MetaTube 等核心容器；`https://192.168.3.17:47931/health` 返回 version=2.0.9、status=ok、databaseAvailable=true、configDatabaseAvailable=true。热态 10 次健康请求中首个约 146.8ms，后续 9 次约 5.1–8.4ms；fnOS Gateway 与应用入口返回 HTTP 200。
- **遗留问题：** `xray-egress` 因挂载目录缺少用户私有 `node.yaml`，日志明确为 `private-node-config-missing`，反复退出并使 `scraper-proxy` 未启动。未凭空生成或覆盖用户节点凭据；核心影片墙/图片服务已恢复，但依赖该出口的外部刮削/代理功能须在恢复原有私有节点配置后再验收。此次恢复未删除原始媒体或数据库数据。
- **耗时结论：** 2.0.8 约 42 分钟的主要耗时仍归因于 fnOS 平台导入镜像 tar、依赖拉取/重建和容器切换；2.0.9 的首次 FPK 更新因外部依赖 manifest 缺失中断。后续应继续采用完整依赖镜像预导入并避免平台重复拉取，正式包安装阶段耗时需在依赖齐全的同一设备上重新测量。
## 2026-10-28 - INCIDENT-2.0.8-2.0.9-MIXED-RUNTIME-DATA-LOSS-INVESTIGATION

- **用户现场纠正：** “2.0.7 候选包未部署”只是中间记录；随后确实安装了 2.0.8，并在依赖镜像失败后完成了 2.0.9 的恢复/启动。不能用中间记录否定后续安装事实。
- **当前实机证据：** fnOS 网页中的 LMM 前端显示 2.0.8，而同一页面显示已连接服务 2.0.9。该版本组合不一致，属于异常混合运行状态。当前服务返回的数据库影片数为 868；2026-10-26 的 2.0.5 只读诊断记录为 2512 部，用户确认当时收藏和标签也存在。
- **初步判断：** 版本不一致本身不能证明已删除收藏或标签，但将问题窗口锁定在 2.0.8 安装、2.0.9 依赖失败后的恢复/Compose 重建及数据卷或数据库选择；随后重新添加媒体文件夹只是对当前 868 部数据库重新扫描，不能恢复旧 MovieId 对应的收藏、标签和图片关联。
- **保护与待办：** 不继续用当前库做大批量扫描写入；先保留当前数据库/WAL/SHM，读取任务日志、升级/恢复记录和旧备份，找出仍有 2000+ 影片及用户状态的候选数据库，再用恢复计划验证后恢复。未确认前不覆盖当前库，不改原始影片文件。

- **2.1.0 修复：** 备份上传入口为 nginx 配置独立放宽至 2 GiB，并关闭请求缓冲；空的 `app_configs.sqlite` 不再写入备份或覆盖现有配置。恢复计划增加启动前执行器：校验 ZIP 数据库完整性，保存当前数据库/WAL/SHM 到 `pre-restore/`，原子替换主库，成功后标记计划已应用；版本不一致或错误数据挂载时拒绝重建 Server。
- **隔离真实恢复验收：** 使用桌面真实备份 `lmm-backup-20261027-100024.zip` 做上传→恢复预检→计划执行→重新打开数据库→模拟重启复核。结果 `UPLOAD_VALID=True`，恢复后 `Movies=2513 / Favorites=396 / Ratings=537 / MovieTags=1178`，重启复核完全一致；保全目录存在 1 份当前库副本。原始 ZIP 未修改。


## 2026-10-28 - LMM-2.1.1-IMAGE-SIZE-CANDIDATE-REJECTED

- **用户授权与范围：** 用户要求优化后续安装耗时，先做隔离镜像对比；不改变数据库、媒体、评分、收藏、标签、代理凭据或正式 NAS 数据。
- **实测：** Alpine 运行镜像可将基础层缩小，但 LMM Migration 使用的 SQLite 原生库是 glibc 构建，Alpine 启动时 `libe_sqlite3.so` 因 musl 缺少 `fcntl64` 符号退出 134，隔离健康检查失败。
- **结论：** Alpine 方案禁止进入发布包；2.1.1 必须继续使用已验证的 Debian/glibc 运行时。当前候选未部署、未生成安装包。
- **恢复现场：** 用户反馈恢复提示重启后标签仍少；需要确认实际重启的是 NAS Server 容器/服务，而不是浏览器或桌面前端。恢复执行器只在 Bridge 进程启动前消费 `restore-plan-*.json`。
## 2026-10-28 - LMM-FNOS-FIXED-FFMPEG-RUNTIME-LAYER-BASELINE

- **授权/范围：** 用户要求记录本次安装耗时实验结论，并要求后续版本按该规则制作安装包。本轮只更新项目维护规范和变更记录，不递增版本、不修改业务代码、不生成 FPK/镜像 tar、不部署 NAS。
- **隔离实测：** 首次构建 Debian/glibc＋FFmpeg 固定运行层耗时 637.7 秒，其中依赖安装步骤约 613.8 秒；复用该运行层构建第二个 Server 版本耗时约 50 秒。两个测试 Server 的运行层 RootFS digest 完全一致，应用启动 `/health` 返回 HTTP 200，数据库迁移成功，`ffmpeg -version` 正常。
- **体积与边界：** 2.1.0 合并镜像 tar 为 270,169,600 字节；固定运行层测试 Server tar 为 265,061,888 字节，不能据此宣称 fnOS 完整安装会显著缩短。当前手动交付仍使用包含 Server/Remote Edge 的完整 `docker save` tar，首次迁移到新运行层还可能产生一次大层导入成本。
- **规范变更：** 在 `SKILL.md` 和 `FNOS_RUNBOOK.md` 固定后续 Server 使用可追溯 Debian/glibc FFmpeg 运行层、连续双版本 digest 回归、health/migration/FFmpeg 验证和迁移成本披露；明确禁止 Alpine/musl 替代，并明确层复用不等于真正增量安装。只有另行设计并授权增量分发或注册表拉取后，才可改变完整 tar 手动导入基线。
- **未完成项：** 当前正式 Dockerfile、版本和 NAS 部署未因本记录改变；下一次正式版本任务需按新增规范实现固定运行层并重新完成发布门禁。

## 2026-10-28 - METADATA-NETWORK-MANUAL-CATALOG-ISOLATED

- **授权/范围：** 用户要求联网查询缺失文字资料并生成可人工回导 CSV；仅使用隔离导出文件和公开网页，不写入 NAS 正式数据库，不处理图片，不改变恢复现场。
- **输入与查询：** 1281 行导出中有 416 部带番号；本轮处理 396 部状态为“待来源补全”，跳过 20 部番号冲突、多番号或文件名番号待核对项目。尝试 JavDB、FANZA/DMM 和 JavBus；JavDB 前 16 部成功后返回 HTTP 429，JavBus返回年龄验证页，均未把阻断误报成无结果。
- **结果：** DMM/FANZA 396 部中 33 部取得精确商品品番和详情；合并后 21 部有可人工回导字段：发行日期 9、片商 7、演员 11、类型 2、导演 5、系列 5。另取得 42 部时长，但仅记录在 Notes，因为当前 CSV 导入格式不写 DurationSeconds；简介、NFO、图片均留空。两来源没有检测到字段冲突。
- **产物与预检：** `artifacts/metadata-enrichment-20261028/metadata-manual-catalog-network-ready.csv` 保持现有 15 列、21 行、无重复 MovieId、日期均为 `YYYY-MM-DD`、无图片链接；完整 396 行结果、来源日志、统计 JSON 和说明在同一目录。未执行导入。
- **遗留限制：** 325 部 JavDB 请求因 429 未完成，363 部 DMM/FANZA 未命中；375 部不能解释为所有来源都无结果。后续需在限流解除或现有 Provider 可用时继续补查。

## 2026-10-28 - LMM-FNOS-REGISTRY-UPDATE-CANDIDATE-ISOLATED

- **授权/范围：** 用户要求继续验证 Docker Registry 分层更新；本轮仅修改本地候选工具并在隔离 Docker Registry 测试，未接入 fnOS 生命周期，未安装、升级或修改正式 NAS。
- **候选实现：** 新增 `tools/fnos-registry-update-candidate.ps1`。它校验 linux/amd64 和可选完整 revision，自动区分无本地镜像、已有本地版本、Registry 分层源和离线 `docker save` tar；Registry 不可用时仅在离线 tar 严格包含目标 Server/Edge 两个 tag 的情况下回退。工具不运行 Compose、不修改 Docker 全局代理、不触碰卷、数据库或媒体。
- **隔离验证：** 本机 `registry:2` 仅绑定 `127.0.0.1`。首次缺少目标 tag 时选择 `registry-layered`，Server/Edge 两个镜像均拉取并完成 revision/platform 验证；Registry 停止后选择 `offline-tar`，270,169,600 字节离线 tar 加载后两个镜像校验通过；Registry 和离线源同时不可用时明确失败。OCI index 通过 `docker buildx imagetools inspect` 识别。
- **Registry 拉取失败回退补测：** 确认此前只验证 Registry 不可用时的离线回退，未覆盖“manifest 可读但 layer 下载或拉取后校验失败”。候选工具现将实际 `docker pull` 与拉取后镜像校验统一纳入回退路径；在仅绑定本机的隔离 Registry 中保留 manifest、移除测试 Server 镜像的精确 layer blob，触发实际 pull 失败。脚本识别 `RegistryAvailable=true`、`RegistryPullStatus=failed`，加载离线 tar 中 Server/Edge 两个 tag 并完成平台/镜像校验，最终 `SelectedSource=offline-tar`，耗时 6.014 秒，结果 `PASS`。未连接或修改正式 NAS；临时 Registry 容器和测试镜像已移除。
- **层差异实测：** 本地 Registry manifest 显示 Server 2.1.0→2.1.1 可复用 90,396,364 字节、新增 174,632,889 字节；同 Debian/glibc 基线的 Edge 2.1.0→2.1.2 可复用 90,396,244 字节、新增 5,088,204 字节。合计由约 360.5 MB 降至约 179.7 MB；该数值为本机隔离 Registry 层传输估算，不代表 NAS 真机结果。
- **状态识别补充：** 候选工具可从现有 Compose 或显式当前 Server/Edge tag 识别已有安装，因此目标新 tag 缺失时不会误报为首次安装。
- **升级路径复测：** 保留 Compose 中本地 2.1.0 镜像、移除目标 2.1.1/2.1.2 tag 后，隔离 Registry 可用时计划为 `FirstInstall=false`、`ExistingRelease=true`、`SelectedSource=registry-layered`；pull 后两个目标镜像校验通过，Server/Edge 本次本机 pull 分别 2.806 秒/10.660 秒。
- **数据与回退复测：** 新增 `tools/fnos-registry-upgrade-simulation.ps1`。隔离 LMM Server 2.1.0 启动 4.260 秒、2.1.1 启动 4.723 秒，两个版本 `/health` 均 200，数据库与配置库路径保持 `/data/data/LocalMediaManager.db`、`/data/config/app_configs.sqlite`；升级后数据库/配置文件存在且非空，数据标记保持。故意注入不健康镜像后检测失败，恢复上一份已知良好 Compose，回退启动 3.732 秒并再次健康；项目和临时绑定目录均已清理。结果 `PASS`，仅为本地隔离证据。

## 2026-10-28 - LMM-FIXED-RUNTIME-DOCKERFILE-ISOLATED

- **实现范围：** 新增 `docker/runtime.Dockerfile`、`docker/runtime.lock.json` 和 `tools/build-lmm-runtime.ps1`；Server `docker/Dockerfile` 改为使用固定 `lmm-server-runtime:ffmpeg-current`，删除应用层重复的 FFmpeg/字体/curl apt 安装。`tools/lmm-docker-test.ps1` 在本地构建 Server 前先确保运行层存在。Remote Edge 未改为 Alpine。
- **迁移成本：** 首次构建固定 Debian/glibc＋FFmpeg 运行层的 apt 步骤实际耗时 584.5 秒，属于一次性运行层迁移成本；后续应用层构建分别约 35.4 秒和 4.0 秒。
- **连续版本验证：** `lmm-fixed-server:2.1.2` 与 `lmm-fixed-server:2.1.3` 均 linux/amd64，两个 RootFS 共 12 层全部一致，镜像均带 `org.opencontainers.image.base.version=debian-bookworm-ffmpeg-20261028`；固定镜像中的 `ffmpeg -version` 返回 5.1.9-0+deb12u1。此前固定运行层 LMM 隔离升级回归已通过 `/health`、SQLite migration、数据库/配置路径保持、失败回退和数据标记保护。
- **边界：** 运行层目前是本地构建并由 lock 文件记录，尚未发布到 Registry，也未接入正式 fnOS FPK/lifecycle；本轮未生成包或操作 NAS。
- **边界/未完成：** 当前正式 fnOS controller 仍使用 `--pull never`，正式 Compose/FPK 仍要求用户预导入完整镜像 tar；GHCR 的 LMM 2.1.0 manifest 当前不可用。正式生命周期接入 Registry、认证、回退和失败回滚仍需单独设计、授权并完成隔离生命周期回归后才能进入候选包。

## 2026-10-28 - LMM-FIXED-RUNTIME-BUILDER-REGRESSION

- **授权/范围：** 延续固定 FFmpeg 运行层本地隔离验证；不操作正式 NAS，不生成 FPK/镜像 tar，不修改数据库、媒体或配置。
- **当前证据：** 已有 `lmm-test-builder` 原先缺少维护所有权记录，按项目提供的 `RegisterBuilder` 流程登记后仍在 Docker Desktop BuildKit 会话阶段失败，错误为 `x-docker-expose-session-sharedkey` 含不可打印字符；停止并重新启动该已登记 builder 后错误仍可复现。未删除、重建或清理其缓存。
- **替代验证：** 使用现有 `default` Docker context 完成等价 Server 构建并启动隔离 Compose。`lmm-local-test:current` 为 linux/amd64，固定运行层 lock 为 `debian-bookworm-ffmpeg-20261028`，Server RootFS 前 7 层与 `docker/runtime.lock.json` 完全一致；容器健康检查 HTTP 200，数据库初始化日志指向 `/data/data/LocalMediaManager.db`，配置库为 `/data/config/app_configs.sqlite`，两者均为非空隔离数据；容器内 `ffmpeg -version` 返回 `5.1.9-0+deb12u1`。隔离 Compose、网络和卷已清理。
- **结论：** 固定运行层接入、迁移初始化和运行时依赖已通过替代隔离路径；专用 `lmm-docker-test.ps1 -Action build` 仍受本机 Docker Desktop/旧 builder 通信阻断，不能宣称该脚本路径通过。后续应在 Docker Desktop 修复或新建经登记的专用 builder 后重跑脚本门禁。
- **追加核对：** 新建的临时 `docker-container` builder 也在首次构建时收到同样的 `x-docker-expose-session-sharedkey` 错误，随后已删除该临时 builder；因此根因范围扩大到当前 Docker Desktop 的 docker-container 会话通道，而非原 builder 缓存或所有权记录。原 `lmm-test-builder` 未删除、未重建。

## 2026-10-28 - LMM-FNOS-GHCR-TAG-AND-NAS-READONLY-CHECK

- **授权/范围：** 用户要求先只读核验 NAS 到 GHCR 的实际连接和镜像拉取条件；未执行任何 NAS Docker 写操作、安装、更新、卸载、配置变更或数据访问。
- **NAS 连通性：** 从 Windows 对 NAS 管理端口 5667 和 LMM Bridge 47931 的 TCP 连接成功；`https://192.168.3.17:47931/health` 返回 HTTP 200、version 2.1.0、status ok，数据库和配置库可用。此接口不提供 buildRevision。
- **GHCR 可见性：** 开发机访问 GHCR v2 认证挑战成功；匿名 pull token 读取 Server 与 Remote Edge 仓库 tag 列表均为 HTTP 200，但两个仓库都没有源码当前版本 2.1.0。Server 可见旧 tag 到 `2.0.0-authfix-20261024`，Edge 到 `1.1.9`。开发机 Registry 访问成立，但 2.1.0 缺少可拉取的公开 tag；本结果不代表 NAS 出口状态。
- **未完成项/根因边界：** `trim-cli` 独立 profile 未建立登录，当前 Docker context 仅指向本机 Docker Desktop；因此尚未读取 NAS Docker 镜像、daemon pull 代理或 Registry 请求结果，不能判断 NAS 是否能访问 GHCR。fnOS OAuth 由用户亲自授权；当前 CLI 的 Docker scope 同时涵盖写权限，已向用户确认是否接受只读使用方式。
- **后续：** 需先取得真实 2.1.1+ Server/Edge manifest，再从用户授权的 NAS只读会话验证 Docker registry pull 条件；在此之前不把网络失败或 tag 缺失混为一谈。

## 2026-10-28 - LMM-REGISTRY-UPGRADE-SIMULATION-ROLLBACK-FIX

- **问题标识与根因：** `LMM-REGISTRY-UPGRADE-SIMULATION-ROLLBACK-FIX`。复核 `tools/results/registry-compose-simulation.json` 发现旧模拟器在启动候选版本后才捕获“known-good” Compose；先前记录的失败回退实际又启动了候选 2.1.1，未验证恢复到原 2.1.0。此前约 3.7 秒的回退计时因此不能作为旧版恢复证据。这是隔离测试脚本缺陷，不是正式产品或 NAS 故障。
- **处理：** 将回退基线捕获移到候选升级前，并增加强制断言：回退 `/health` 版本必须与升级前版本相同。未改应用业务逻辑、正式 Compose/lifecycle、镜像、NAS、数据库或 Docker 全局代理。
- **验证：** 使用本机已存在的 2.1.0、2.1.1 镜像及隔离数据卷重跑。2.1.0 启动并健康 3.758 秒；升级至 2.1.1 并健康 4.700 秒；故障镜像 `alpine:3.21` 确认实际启动后以 exit code 127 退出并被检测，恢复至 2.1.0 并健康 3.866 秒。升级前后数据库路径 `/data/data/LocalMediaManager.db` 与配置库路径 `/data/config/app_configs.sqlite` 保持；回退后数据标记及数据库存在，结果 `PASS`。
- **边界：** 这是本机 Docker Compose 隔离验证，不代表 fnOS App Center 真机升级、GHCR/NAS 拉取或安装耗时。Registry 候选工具仍未接入正式生命周期；正式包仍依赖用户预导入镜像 tar。

## 2026-10-28 - LMM-REGISTRY-COMPOSE-FALLBACK-SIMULATION-PARSE-FIX

- **问题标识与根因：** `LMM-REGISTRY-COMPOSE-FALLBACK-SIMULATION-PARSE-FIX`。离线回退隔离模拟报“旧容器未保留”时，`docker inspect` 的单元素 JSON 数组经 PowerShell 管道枚举后成为单个 `OrderedHashtable`，脚本却继续按数组访问 `$state[0]`，因此误判并生成空诊断；该失败不能证明 Compose 移除了旧容器。
- **处理：** 仅修正 `tools/fnos-registry-compose-fallback-simulation.ps1` 的容器状态读取，改用 `docker inspect --format` 明确比较运行状态与镜像引用；不改产品代码、正式 Compose/lifecycle、Registry 配置、Docker 全局代理或 NAS。
- **验证：** 回环 Registry 端口无服务时 pull 按预期失败；旧容器仍运行且镜像标识正确，数据标记保持。将 3,734,016 字节测试镜像归档导入后，离线 Compose 重试成功启动候选容器，数据标记仍保持。结果 `PASS`；无遗留测试容器、镜像 tag 或临时目录。fnOS controller 定向单测 48/48 通过。
- **边界：** 仅为本机 Docker Compose 隔离模拟，不证明 NAS 的 GHCR 可达性、正式升级行为或安装耗时；没有连接或修改正式 NAS。

## 2026-10-28 - LMM-FNOS-REGISTRY-COMPLETE-OFFLINE-BUNDLE-7-IMAGES

- **授权/范围：** 延续 Registry 分层更新与完整离线备用方案的本地实现和隔离验证；不操作正式 NAS，不改数据库、媒体、配置、Docker 全局代理，不构建 FPK 或正式安装包。
- **问题标识与根因：** `LMM-FNOS-REGISTRY-COMPLETE-OFFLINE-BUNDLE-7-IMAGES`。旧打包/离线回退只覆盖 Server 与 Remote Edge，不能独立恢复 Compose 的其他五个服务；Xray 又仅使用 digest 引用，无法满足离线 tar 的精确可加载 tag 校验。
- **处理：** 三份生产 Compose 的全部七个运行服务增加 `pull_policy: missing`；Xray 改为同一镜像内容的固定 tag `teddysun/xray:26.9.9`。镜像 tar builder、release preflight 与候选更新工具动态读取 Compose 中全部唯一镜像，离线检查拒绝漏项、额外项、无 tag 镜像和错误平台；Server/Remote Edge 继续校验版本与完整 revision。候选工具仍不执行 Compose，正式生命周期未接入 Registry。
- **全量离线包验证：** 7 个 Compose 镜像 tag 与归档完全匹配，无 untagged image；tar 大小 553,703,424 字节，完整 revision 为 `5b1c5af43379bfe36a1e1e12f7a9f114b78eb1e3`。release preflight 与 `docker load` 后 7/7 平台/tag/revision 复核通过；本机 `docker load` 耗时 74.495 秒。
- **Registry 路径验证：** 回环 `registry:2` 仅绑定 `127.0.0.1:59321`。隔离 Compose 中故意缺失全部七个本地 tag；候选计划判定 `FirstInstall=false`、`ExistingRelease=true`、`RequiredImageCount=7`、`SelectedSource=registry-layered`。Apply 实际拉取七个镜像并通过 7/7 校验，耗时分别为 Amane 1.395s、Gateway proxy 1.175s、Remote Edge 17.752s、Server 5.317s、MetaTube 0.913s、Squid 1.185s、Xray 1.075s，合计 28.812 秒。该值为开发机回环 Registry 数据，不代表 NAS 下载或安装时间。
- **验证与边界：** 三份 Compose 配置校验、候选脚本及预检脚本 PowerShell 语法检查、Controller 定向 3/3 测试已通过；此前 Registry 失败/不可用时的完整离线回退与旧容器保留隔离回归也已通过。未读取授权码；用户需亲自将 OAuth code 粘贴到 trim-cli 提示后，才能执行获准的 NAS 只读查询。当前正式手动 tar＋FPK 基线保持，尚无 NAS Registry 可达性证据，也未声称真机更新提速。

## 2026-10-28 - LMM-REGISTRY-LATEST-TAG-PULL-POLICY

- **授权/范围：** 延续 Registry 分层更新与 7 镜像离线备用本地开发/隔离验证；只固定 MetaTube、Squid tag 并加强发布门禁，不操作 NAS，不改数据库、媒体、代理规则或 Docker 全局代理，不构建 FPK/正式安装包。
- **问题标识与证据：** `LMM-REGISTRY-LATEST-TAG-PULL-POLICY`。三份 Compose 对 MetaTube、Squid 使用 `latest` 且设置 `pull_policy: missing`。Registry manifest 核验显示原 MetaTube `latest` 与 `1.4.0` digest 完全相同；原 Squid `latest` 与 `6.6-24.04_beta` digest 完全相同，二者均为 linux/amd64。直接 pull 固定 tag 后，本机 Image ID 与原镜像 ID 一致。
- **根因与处理：** `latest` 在 Docker Compose 的 `missing` 策略下具有特殊拉取行为，削弱本地精确 tag 复用。三份 Compose 均改用 MetaTube `1.4.0` 和 Squid `6.6-24.04_beta`；candidate 与 release preflight 新增拒绝 `latest` 的保护门禁。所有修改可通过恢复上述两组 Compose 引用和移除对应门禁恢复；不涉及用户数据。
- **验证：** 三份 Compose 均 `docker compose config` 通过；候选计划解析全部 7 个镜像、7/7 本地 tag 有效、0 缺失并选择 `local-complete`；两份脚本 PowerShell parser 检查通过。上游 digest：MetaTube `sha256:04d58879b76624e180cfdb24cde042b657189eabd3bd4cba851f1d56f7a5be82`，Squid `sha256:6a097f68bae708cedbabd6188d68c7e2e7a38cedd05a176e1cc0ba29e3bbe029`。
- **未完成与边界：** 当前工作树为脏状态且含其他未核验更改；本轮未提交、未构建正式 tar/FPK、未发布镜像、未登录或写入 NAS。现有临时 QA tar 仍包含 MetaTube/Squid 的旧 `latest` tag，不能匹配当前 Compose，不作为交付物。`latest` 门禁的临时 Compose 负例运行测试因执行环境拦截测试命令未完成；正常候选计划和脚本语法检查通过。NAS Registry 到 GHCR/Docker Hub 的实际可达性、认证和现场安装耗时仍待用户亲自完成 OAuth 后进行只读查询及后续授权验收。Registry 本机结果不能替代真机结果。

## 2026-10-28 - LMM-REGISTRY-CURRENT-SEVEN-IMAGE-QA-TAR

- **授权/范围：** 按用户确认的离线备用范围，重新生成仅供本机隔离验证的完整七镜像 tar；未生成 FPK、未提交代码、未连接或修改 NAS。
- **处理：** 用当前 Compose 固定标签重建 `tmp/lmm-offline-bundle-qa3-20261028/localmediamanager-images-2.1.0.tar`，旧 QA2 归档继续保留且不再使用。
- **验证：** 归档 553,703,936 字节，SHA-256 `1EB62B9775D488973BD756D5FBB2B6E3CDAA1224419931D9BCD6B37DFE2F29D6`；包含当前 Compose 精确七标签，7/7 为 linux/amd64，Server/Remote Edge 版本及 revision 与本地 2.1.0 / `5b1c5af43379bfe36a1e1e12f7a9f114b78eb1e3` 一致。候选器 Plan 返回 `Offline.Valid=true`、`OfflineAvailable=true`；实际 `docker load` 7/7 成功，用时 68.111 秒，导入前后 Image ID 一致。
- **边界：** 这是 2.1.0 QA 归档，不是可安装的下一版本或 FPK；本次 Compose 计划同时显示 `local-complete`，因此不能把 Plan 或同 ID 重载当成 Registry 失败后实际触发的离线回退。NAS GHCR 连通性与当前 NAS Compose 行为仍待授权会话完成只读核验。

## 2026-10-28 - LMM-DOCKER-REGISTRY-PROXY-SCOPE

- **问题标识与证据：** `LMM-DOCKER-REGISTRY-PROXY-SCOPE`。项目规则分别定义了容器内 `scraper-proxy` 业务链路与 Registry 候选流程，但未明确声明二者隔离；用户特别要求不得假设 LMM 内置代理可用于镜像拉取。
- **处理：** 在项目 Skill 与 fnOS Runbook 明确：Docker daemon/Compose 拉取由 NAS 主机发起，LMM `scraper-proxy` 仅用于容器业务请求；NAS Registry 验证须只读检查主机 DNS、路由、TLS/认证及 Docker/Compose 版本；不得修改 NAS 全局 Docker 代理。替代 Registry 需核验可信来源、digest/platform、认证和层复用。
- **验证与边界：** 文档变更已检查格式与 diff；未访问 NAS、修改代理、发布镜像或变更代码/FPK。NAS 真实拉取链路仍待用户在 trim-cli 交互提示完成 OAuth 后只读核验。

## 2026-10-28 - LMM-REGISTRY-FULL-SEVEN-OFFLINE-APPLY

- **问题标识与范围：** `LMM-REGISTRY-FULL-SEVEN-OFFLINE-APPLY`。此前全量七镜像 tar 已经过构建和 `docker load` 检查，但还没有在七个目标 tag 全缺失、Registry 不可达时通过候选器实际执行完整离线回退。
- **处理：** 新增 `tools/fnos-registry-full-offline-fallback-simulation.ps1`。脚本用唯一 `127.0.0.1:1` 标签映射当前 Compose 七镜像，生成隔离 tar，移除仅本次测试标签，再实际运行候选器 Apply；不启动 Compose 服务、不改卷或 Docker daemon 设置。项目 Runbook 增加此专项回归步骤。
- **验证：** 7/7 本地 tag 缺失，Registry 7/7 不可达，候选器选择 `offline-tar`，完整归档 `553,703,936` 字节；`docker load` 用时 `82.399` 秒，7/7 linux/amd64 与 Server/Edge revision 通过。原七个镜像 ID 与运行容器集合前后不变；临时标签与目录清理完成，结果 `PASS`。另以无 CurrentImage 参数运行 Plan，确认 `FirstInstall=true`、`ExistingRelease=false`，七个本地镜像完整时选择 `local-complete`。
- **构建门禁：** 专用 `lmm-test-builder` 再次在 BuildKit gRPC 握手时报 `x-docker-expose-session-sharedkey` 非可打印字符；固定 FFmpeg 运行层按 lock 命中缓存并完成构建（1.6 秒），Server 应用镜像构建未完成。未改用默认 builder 绕过门禁，未生成 FPK/新版本 tar，未连接或修改 NAS。
- **遗留：** NAS GHCR 实际连通性、宿主机 Registry 认证/路由与 fnOS Compose 更新行为仍待只读 OAuth 会话；开发机数据不能替代 NAS 实测。


## 2026-10-28 — LMM 2.1.1 离线包规范与发布门禁复核

- **授权/范围：** 按用户对本轮安装包、隔离验收及开发规范更新的授权，核验 2.1.1 tar/FPK；不上传、不安装、不部署 NAS，不接触正式数据库或媒体。
- **安装包规则：** `SKILL.md` 已规定离线 tar 精确包含 Compose 全部七个镜像，FPK 不内嵌镜像、用户先导入 tar 再上传 FPK；本次在 `FNOS_RUNBOOK.md` 补录固定 FFmpeg 运行层实测：首次层构建 638 秒（依赖安装约 614 秒），缓存复用构建约 50 秒，并明确此结果不代表 NAS 增量安装提速。
- **产物：** 版本 2.1.1，对应源码 release commit `0820dff9f7d12608ca901b8914ae0eebea63b8b7`；tar `artifacts/fnos-release-2.1.1/localmediamanager-images-2.1.1.tar`，SHA-256 `4478DFC0D404DDA634D1A1BCABA63E17E9A3BEA4F845E95FE904646F8076A3FD`；FPK `artifacts/fnos-release-2.1.1/localmediamanager-2.1.1.fpk`，SHA-256 `CFF8946BFFCE6957CAAB254B0D653264FFAA40B5D7547AC5A9A556E5362498CA`。
- **已通过：** FPK/Web/Compose/tar 标签与版本预检、Controller 49/49、隔离原地升级和失败回退；升级健康启动 6.915/7.229 秒，失败回退 4.478 秒，数据标记保留。真实 NAS 未操作。
- **发布门禁发现：** 原生媒体授权回归首次在后台轮询用例失败。根因定位为测试夹具只在 fork 子进程设置 `LMM_CONTROL_DIR`，父进程启动轮询 worker 时仍使用默认控制目录；已在回归夹具导入控制器前统一设置隔离目录。修复后的重跑停在测试容器的 Alpine `apk add` 阶段，未到业务断言，因此原生回归仍未取得成功退出码，不能判定 2.1.1 已通过完整发布门禁或建议安装。
- **数据保护/遗留：** 测试容器与卷不得按失败清理；本次没有删除或改动 Docker 数据卷。待 Docker 测试容器成功装入 Python/Docker CLI 依赖后重跑完整原生媒体授权回归，再更新候选状态。

## 2026-10-28 — LMM-REGISTRY-LIFECYCLE-AUTO-SELECT

- **授权/范围：** 按当前“fnOS 安装与增量升级优化”目标，仅修改本地 lifecycle、隔离测试和开发规范；不连接、上传、安装或修改正式 NAS。
- **实现：** 新增 `fnos/cmd/image_update_controller.py`。root `main status` 先从已安装 Compose 动态读取全部镜像；本地精确 tag、平台和 pull policy 均有效时直接复用；缺失时逐项 Registry pull；Registry 失败时仅从配置的 `${TRIM_PKGVAR}/updates/localmediamanager-images.tar` 执行完整离线 load；校验全部通过后才继续既有媒体授权/容器重建流程。
- **安全边界：** 控制器只补齐镜像层，不执行 Compose 重建、不修改 Docker 全局代理、不触碰 `/data`、`/media`、数据库、图片或用户数据。任一来源失败写入 `run/image-update/state.json` 并终止后续状态处理，旧容器和数据卷保持不变。
- **验证：** 新增四个隔离场景：本地完整跳过、只拉取缺失镜像、Registry 失败转离线 TAR、无离线源终止；4/4 通过。既有 Controller 49/49 通过，Python/脚本语法和 `git diff --check` 通过。
- **边界：** 本轮还未重新构建 FPK/完整七镜像 tar，也未做 NAS 真机 Registry 连通性验证；目标环境仍需在下一候选包中完成 root lifecycle、完整 tar 回退和数据保全回归。

## 2026-10-29 - LMM Registry lifecycle auto-select and upgrade packaging rule

- **范围：** 仅本机隔离开发与发布规范；未连接、上传或部署 NAS。
- **实现：** root `cmd/main status` 调用受限 `cmd/image_update_controller.py`。控制器动态读取 Compose 的七个固定 tag，先复用本地完整镜像；缺失时逐层 Registry pull；Registry 失败时仅从配置的完整离线 tar 回退；两个来源都不可用则失败并保留现有服务。状态写入 `image-update/state.json`，并用锁文件防止并发 pull/load。
- **验证：** 镜像控制器 4/4、fnOS Controller 49/49、Shell 语法及 diff 检查通过。已有 2.1.1 隔离升级与离线回退记录继续有效；下一包需重新构建以包含本控制器。
- **长期安装规则：** 首次安装或离线回退需要完整镜像 tar；已有安装的普通升级优先复用本地层或拉取缺失层，通常只上传 FPK，不要求每次重新上传完整镜像。完整 tar 仍随版本生成作为离线兜底。

## 2026-10-29 - LMM 2.1.2 Registry lifecycle candidate

- **源码提交：** `928386a78309473f6f3088a3aad2cb90f9f0c354`。
- **镜像：** Server `sha256:b9dc849de92b387d8d056b93dc7d61fac59761901d3e97916098ce98be11617f`；Remote Edge `sha256:3cf7adde8d760ff458f0481763f07c3cd63a7ca24c6292a3060fcc4c6f7170a9`；均为 linux/amd64，版本 2.1.2，revision 与源码一致。
- **产物：** `artifacts/fnos-release-2.1.2/localmediamanager-images-2.1.2.tar`，656,541,184 字节，SHA-256 `2323C5B27CA39FFD4CA20BA6D06D8CA9DC39D130B832BA17DDD7E670B52B71F9`；`artifacts/fnos-release-2.1.2/localmediamanager-2.1.2.fpk`，437,097 字节，SHA-256 `198767BF191C433D748C429478EA11C81345009417BB03AF7B92D8FB5F25BB00`。
- **门禁：** 七镜像 tar 内容/平台检查、FPK 原生权限/Web/Compose 检查、镜像实际 `docker load` 后 7/7 tag 验证通过；镜像控制器 4/4、fnOS Controller 49/49、原生媒体授权回归 PASS（平台事件未测试）。
- **构建修正：** Dockerfile 现在真正使用锁定的 `lmm-server-runtime:ffmpeg-current`，不再在每个版本重复执行 207 个 Debian/FFmpeg 包安装；本地 host publish 构建用于本轮因 BuildKit NuGet 恢复阻塞，产物内容已做同等镜像/FPK 门禁。
- **边界：** 未连接、上传或部署 NAS；2.1.2 需要手动安装验证。

## 2026-10-29 - LMM 2.1.2 镜像已发布 Registry

- 用户明确授权后，已将 2.1.2 Server 与 Remote Edge 推送到既有 GHCR 仓库。
- Server tag `ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:2.1.2` 远端 digest：`sha256:b9dc849de92b387d8d056b93dc7d61fac59761901d3e97916098ce98be11617f`。
- Remote Edge tag `ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:2.1.2` 远端 digest：`sha256:3cf7adde8d760ff458f0481763f07c3cd63a7ca24c6292a3060fcc4c6f7170a9`。
- 两个 Registry manifest 均包含 linux/amd64；后续已有安装升级可只上传 FPK，lifecycle 会拉取缺失的 2.1.2 层。完整 tar 仍保留作离线回退。

## 2026-10-29 - 后续部署待修正：fnOS 预拉取晚于增量控制器

- **现象：** 2.1.2 升级页面显示 7 个 Compose 服务同时 `Pulling`，80% 阶段持续较久；实际网络和磁盘仍有活动。
- **根因：** fnOS 应用中心在 FPK lifecycle 的 root `main status` 之前执行了 Compose 预拉取，当前镜像控制器介入过晚，无法阻止平台先拉取全部服务。
- **下一次部署必须处理：** 将镜像预取/缺层校验前置到 Compose 启动前的受控生命周期，确保已有 tag 完全跳过、只拉缺失层；Registry 不可用时再走完整 tar 回退。完成真实升级回归前，不得再次宣称“只上传 FPK 即可快速升级”。

## 2026-10-29 - LMM-REGISTRY-PRE_PULL-ORDER-FIX

- **授权/范围：** 用户要求先修复当前升级长期停留 80% 的问题；不打断正在进行的 NAS 升级，不上传、不安装、不部署新包。
- **问题与根因：** 2.1.2 升级期间 fnOS 应用中心在 root lifecycle 镜像控制器之前对 Compose 的 7 个服务统一执行预拉取，导致本地已有层也进入 `Pulling`，增量控制器无法提前复用本地层；网络和磁盘持续活动与 80% 长等待相符。
- **处理：** 正式 Compose（主模板、媒体模板、media-auth 模板）统一改为 `pull_policy: never`，将镜像准备顺序交给受限 root lifecycle 控制器；控制器兼容旧 candidate fixture 的 `missing`，并增加文件锁避免并发 pull/load；release preflight 与媒体控制器回归断言同步更新。开发/历史 fixture 保留原策略，不改变其模拟语义。
- **验证：** `docker compose config --quiet` 三份正式 Compose 通过；镜像控制器 4/4、fnOS Controller 49/49、Shell 语法检查及 `git diff --check` 通过。未触碰正式数据库、媒体、Docker 全局代理或当前 NAS 服务。
- **未完成/边界：** 本修复需随下一合法版本重新构建并手动安装后才会进入 fnOS；当前正在安装的旧 2.1.2 包仍可能按旧顺序继续等待。尚未生成新 FPK/tar，也没有宣称真实 NAS 已提速。

## 2026-10-29 - LMM-FOLDER-LIBRARY-HIERARCHICAL-VIEW

- **授权/范围：** 用户要求修复文件夹类媒体库展示；仅修改目录导航、页面状态保存和文件夹查询路径边界，不改普通影片墙、数据库结构、原始媒体或用户数据。
- **处理：** 文件夹媒体库增加可点击的根目录/子目录 Breadcrumbs，进入和返回时保留当前目录状态；目录路径加入页面状态签名，刷新/重新打开页面可恢复浏览位置。后端拒绝 `.`、`..` 和 NUL 路径片段，并对 LIKE 路径参数进行转义，避免目录名造成错误匹配。
- **验证：** `pnpm build:web` 通过；Bridge 项目无警告构建通过；文件夹迁移回归测试 2/2 通过；`git diff --check` 通过。
- **未完成/边界：** 尚未制作新的 NAS FPK/tar，也未部署或改动真实媒体库；实际安装版需随下一版本构建后验收。

## 2026-10-29 - LMM-NONSTANDARD-LIBRARY-SYNC-SCOPE

- **授权/范围：** 用户明确要求非标准媒体库和文件夹媒体库不参加元数据同步、资源问题统计/补全，只保留截图能力。
- **处理：** 单项同步、批量同步、全部同步和筛选同步现在只接受启用的 Standard 媒体库主视频；Local、Folder 及其他非标准库会被跳过并返回明确原因。截图入口未加此限制，仍可对这些影片生成截图。
- **现状核对：** MetadataHealth 统计与 MetadataRepair 原已有 Standard 范围条件，保留不改；本次补齐同步入口的遗漏。
- **验证：** Bridge 构建通过（0 错误，既有 TagCatalog nullable 警告）；文件夹库元数据范围测试 1/1 通过。组合 MetadataSync 测试在测试宿主初始化阶段无输出后停止，未将其结果作为通过依据。
- **未完成/边界：** 尚未构建或部署新 NAS/桌面包；未修改真实数据库、媒体文件或图片资源。

## 2026-10-29 - LMM-COMPOSE-STALE-NETWORK-RECOVERY

- **现场证据：** fnOS Docker 的 `localmediamanager` Compose 项目仅剩 1 个已停止 Server 容器；手动启动明确返回 `failed to set up container networking: network localmediamanager_default not found`。应用中心因此报告 Docker Compose 项目异常，镜像列表中的 2.1.3 镜像仍存在。
- **根因：** 生命周期控制器把“已有但已停止的当前版本 Server 容器”一律标记为 `staged-awaiting-platform-start`，依赖平台再次启动；旧 Compose 网络已被删除时，平台 `start` 只启动旧容器，不会重建网络，形成永久失败。
- **处理：** 2.1.4 在 root 受限生命周期路径检测该状态，先保护现有 `/data` bind 挂载，再用固定 Compose、`--force-recreate --no-build --pull never` 重建项目网络和容器，完成 Server 健康检查后才写入同步状态；不删除卷、数据库、WAL/SHM、媒体或 TLS。
- **验证范围：** 已在真实 fnOS 只读/受控操作中复现原始错误；本地控制器语法和隔离回归待 2.1.4 构建完成后执行。未自动清理或覆盖用户数据。
# 2026-10-29 - LMM-INCREMENTAL-IMAGE-PREP-2.1.5

- **现象：** fnOS 升级创建 Compose 项目时提示 `No such image: ghcr.io/metatube-community/metatube-server:1.4.0`；2.1.4 的正式 Compose 使用 `pull_policy: never`，本地缺少任一依赖镜像时直接失败。
- **根因：** 镜像准备阶段与 Compose 切换阶段之间没有对缺失依赖给出可恢复的 Registry/离线路径；完整七镜像 tar 每次上传也会造成不必要的长等待。
- **处理：** 2.1.5 三份正式 Compose 统一使用 `pull_policy: missing`。生命周期控制器先动态读取七个唯一镜像，复用本地且平台/标签正确的镜像，仅对缺失镜像执行 Registry 拉取，失败后才尝试完整离线 tar；全部镜像核验通过后才进入 Compose reconcile。状态文件现在记录准备、拉取、离线加载、校验及总耗时，并在失败时记录 `failedReference`、原因和剩余镜像后终止，不无反馈等待。
- **保护：** 不删除或覆盖数据库、WAL/SHM、媒体、图片、配置、TLS 或 Docker 卷；本轮只改镜像准备策略与可观测性。
- **验证：** 本地 Compose 配置、2.1.5 Server/Remote Edge 构建与版本同步正在执行；目标验收为本地完整镜像时零拉取，缺失单镜像时仅补该镜像，失败状态可读且不会切换应用。

## 2026-10-29 - LMM-IMAGE-PREP-BEFORE-COMPOSE-2.1.6

- **现场证据：** 2.1.5 更新页面在 80% 停留；此前 2.1.4 已出现 `manifest unknown`。检查发现镜像控制器只挂在 root `status`，fnOS 应用中心在其之前已执行 Compose 预拉取。
- **处理：** 安装和升级回调现在先同步执行 `image_update_controller.py`，只有七个 Compose 镜像全部通过本地/Registry/离线核验后才进入媒体控制器和 Compose 切换。镜像失败立即返回 `IMAGE_PREPARE` 阶段，保留失败镜像和原因，避免无反馈等待。
- **保护：** 未改变数据库迁移、备份、媒体挂载、图片、配置或 Docker 卷；已有镜像直接复用，缺失镜像才拉取。
- **验证：** Python 语法检查、镜像控制器 4/4 隔离测试通过；待 2.1.6 FPK 在真实 fnOS 安装中验证更新阶段耗时和错误反馈。

# 2026-10-29 - LMM-LIFECYCLE-TIMING-JOURNAL

- **授权/范围：** 用户要求持续优化 fnOS 安装/升级耗时与可观测性；仅修改 lifecycle 回调的计时记录与 FPK 原生打包校验，不改数据库、媒体、Compose 挂载或服务功能。
- **问题与根因：** 镜像控制器虽记录单次阶段耗时，但安装/升级回调没有保留跨轮历史，也没有把镜像准备与容器协调的重试/失败状态汇总到稳定路径；真实 NAS 因无 OAuth session 尚未操作。
- **处理：** 新增 root-owned `cmd/lifecycle_timing.py`，在 `${TRIM_PKGVAR}/run/lifecycle-timing.json` 保留最近 20 轮 install/upgrade 的阶段耗时、总耗时、状态和失败信息；install/upgrade callback 记录 IMAGE_PREPARE、CONTAINER_RECONCILE 和 TOTAL，并在镜像准备失败时立即终止。原生 Linux FPK 打包脚本同步校验并保留该控制器。
- **数据保护：** 未触碰正式 `/data`、数据库、WAL/SHM、媒体、图片、配置、TLS 或 Docker 卷；已有迁移器的“有 pending migration 才备份、备份后 integrity/FK/关键表计数校验、失败不覆盖正式库”保持不变。
- **验证：** `bash -n` 两个 callback、`git diff --check` 通过；Python/FPK 与真实 fnOS 计时仍待可用的 OAuth 会话和下一合法包真机验收，不能把本地静态检查当作 NAS 性能达标。
- **补充：** Server 容器入口现在将数据库初始化/迁移阶段及退出码追加到持久 `data/reports/lifecycle-timing.log`，迁移失败会在启动 Bridge 前返回原退出码。
- **安全修正：** Server 启动保护现在递归识别正式迁移备份 `data/backups/database/*/LocalMediaManager.db`，正式库缺失且存在任一数据库备份时拒绝初始化；计时日志目录不可写时仅跳过日志，不阻断数据库安全流程。
- **升级备份修正：** `upgrade --confirm` 现在在读取 pending migrations 前创建并验证唯一备份；即使没有待迁移项也返回该备份路径，备份失败直接终止升级。
# 2026-10-29 - LMM-FNOS-OAUTH-READONLY-STATE-2.1.1

- **现场证据：** OAuth 恢复后只读核验显示 fnOS 应用中心的 LMM 为 2.1.1、状态 `start`；Compose 项目存在但没有 LMM 容器，Docker 仅有历史 Server 镜像和 Remote Edge 2.1.5，缺少匹配 Server 镜像。
- **处理：** 暂停任何安装/升级/启动动作，避免在正式数据库挂载尚未确认时初始化空库或重建容器。后续先定位 `/data`、数据库、备份和 Compose bind mounts，再核对完整七镜像集合。
- **耗时：** 本轮未执行安装或升级，因此无计时数据。
- **遗留：** `file search` 两次请求遇到 fnOS HTTP proxy 临时失败；需要重试只读查询或通过已授权的文件 API 读取 Compose 与数据目录。

# 2026-10-29 - LMM-WINDOWS-PREPARE-ALL-SEVEN-BEFORE-FPK

- **用户新流程：** 安装前在 Windows 核验全部七个镜像的精确标签和 linux/amd64 架构；缺失镜像在 Windows 准备后经局域网导入 NAS；七个镜像齐全后才上传 FPK；启动阶段禁止公网拉取；后续升级只更新变化镜像。
- **本轮结果：** 2.1.6 Server/Remote Edge 与五个固定依赖共 7/7 通过本地 tag、平台、digest 和 revision 校验。完整 tar 已生成：`artifacts/fnos-release-2.1.6/localmediamanager-images-2.1.6.tar`，SHA-256 `99F14C5E1AFB2FD802C3C11B8158B915C8CDE66F88EF08AA4572FAE86F15B1`，并已上传 NAS run 目录。
- **安全状态：** NAS 仍未导入 tar，FPK 尚未上传，LMM 容器仍为 0；未启动或重建 Compose。fnOS `imageLoad` 未公开参数返回错误，暂不猜测写请求。
# 2026-10-29 — LMM-IMAGE-IMPORT-SECURITY-GATE

- 修复 `image_update_controller.py`：生命周期默认只验证本地七镜像或加载离线 tar；缺失镜像且没有离线包时立即失败，不再自动访问 GHCR。GHCR 仅在显式设置 `LMM_ALLOW_REGISTRY_PULL=1` 的维护操作中启用。
- 新增测试覆盖离线优先、无离线包快速失败和显式 registry 行为；WSL Python 6/6 通过。

# 2026-10-29 — LMM-LOCAL-DELIVERY-ONLY

- 用户改为自行上传 NAS 文件。已删除本轮临时上传的镜像 tar、FPK 及离线副本；NAS 搜索确认三处均不存在，数据库、备份和应用目录未触碰。
- 交付仅保留 Windows 本地产物：`artifacts/fnos-release-2.1.6/localmediamanager-images-2.1.6.tar` 与 `artifacts/fnos-release-2.1.6/localmediamanager-2.1.6.fpk`。

# 2026-10-29 — LMM-NAS-IMAGE-IMPORT-VERIFIED

- 用户手动导入七镜像后，NAS `docker image inspect` 逐项确认准确标签和 `linux/amd64` 架构；无缺失镜像。
- 未发现 2.1.6 FPK，故未升级；正式数据库、WAL/SHM 和备份未修改。

# 2026-10-29 — LMM-NAS-UPGRADE-GATE-10236

- NAS 七镜像已导入并逐项核验准确标签、`linux/amd64` 架构。
- 升级前快照已创建并核对：`/vol1/@appdata/localmediamanager/data/data/backups/pre-2.1.6-20261029-2350`，包含正式 DB、WAL、SHM，大小分别为 88010752、4445512、32768 字节。
- FPK 已位于用户目录 `/vol1/1000/1/localmediamanager-2.1.6.fpk`。CLI 原地 install/task 连续返回 fnOS `10236`，均在约 1.2 秒内拒绝，未开始安装；临时 0 字节 `.tpk` 占位已清理。需走 App Center 的“更新/手动 FPK 更新”入口，禁止卸载重装。

# 2026-10-30 — LMM-FNOS-COMPOSE-RECOVERY

- 用户授权 Codex 直接控制 NAS。七镜像和升级前 DB/WAL/SHM 快照均已保留。
- FPK 更新已将 2.1.6 Compose 文件写入应用目录，但 fnOS App Center 对已安装手动应用的 `install/task` 返回 `10236`；Docker Compose `composeBuild` 在该固件返回未实现/参数错误，`composeStart` 只能启动已有容器。
- 已删除并重新登记 Compose 项目元数据多次，未删除卷或数据库；当前项目登记存在但容器未创建，禁止继续盲目重试或卸载重装。根因是 fnOS 固件/App Center 生命周期兼容性，不是镜像或数据库异常。

# 2026-10-30 — LMM-FNOS-AMANE-IMAGE-MISSING

- **现场证据：** fnOS App Center 更新弹窗在创建 `localmediamanager-amane-1` 时报告 `No such image: ghcr.io/sqzw-x/amane:0.22.0`；NAS 仅有 `amane:0.22.1`，而正式 Compose 固定要求 `0.22.0`。
- **根因：** 先前导入的离线镜像集合未在 NAS Docker 层留下 `amane:0.22.0` 标签，导致 Compose 在创建依赖服务时中止。
- **处理：** 使用本地已核验的 `ghcr.io/sqzw-x/amane:0.22.0` 镜像制作的离线 tar，通过 fnOS `imageLoad` 导入；NAS `docker image ls` 已确认 `0.22.0` 与原 digest 标签存在。未修改数据库、媒体或数据卷。
- **遗留：** 失败的 Compose 项目登记仍阻止命令行 `composeCreate/composeStart`，App Center `install/task` 仍返回 `10236`；需在 App Center 原生更新界面重试一次以重新协调完整 Compose。

# 2026-10-30 — LMM-FNOS-IMAGE-SET-AND-COMPOSE-STATE

- **现场证据：** NAS 完整离线 tar 文件存在，但 Docker 层实际只有 Amane；Server 2.1.6、Remote Edge 2.1.6、MetaTube 1.4.0、Squid 6.6 和 Xray 26.9.9 均缺失。补齐镜像后，`docker image ls` 已确认六个固定标签全部存在。
- **处理：** 将五个缺失镜像分别导出、上传并通过 `appcgi.dockermgr.imageLoad` 导入；未清空镜像缓存，未触碰正式数据卷或数据库。
- **新增根因：** 现有 Compose 项目引用已不存在的 `localmediamanager_default`/`localmediamanager_scraper-proxy-net` 网络；清理孤立的 created Server 容器后，项目登记仍存在但没有 Amane 等服务容器，命令行 `composeDelete/composeCreate` 受固件错误码阻止。
- **遗留：** 需要 App Center 原生更新操作重新创建网络和全部 Compose 服务；完成后才能进行健康检查、迁移计时和数据验收。

# 2026-10-30 — LMM-FNOS-OFFLINE-TAR-STAGING

- **根因确认：** lifecycle `image_update_controller.py` 只读取 `${TRIM_PKGVAR}/updates/localmediamanager-images.tar` 并执行 `docker load`；用户目录中的 `/vol1/1000/1/localmediamanager-images-2.1.6.tar` 不会被生命周期自动发现。
- **处理：** 将同一份完整 Docker 镜像归档（645,724,672 字节，包含当前 Compose 固定镜像集合）复制到 `/vol1/@appdata/localmediamanager/updates/localmediamanager-images.tar`，并核对远端文件属性。未重建镜像、未修改数据库或数据卷。
- **下一步：** 重新提交 App Center FPK 更新，由 root lifecycle 从应用私有路径加载并逐项校验镜像，再创建 Compose 服务。

# 2026-10-30 — LMM-FNOS-UPGRADE-CALLBACK-BYPASS-AUDIT

- **核对结果：** 2.1.6 FPK 中的 `cmd/upgrade_callback`、`install_callback`、`image_update_controller.py`、`main`、计时器、媒体控制器及 `config/*` 与当前源码逐项 SHA-256 一致；FPK 版本为 2.1.6。
- **执行证据：** 这些回调若执行，`image_update_controller.py` 必须在 `${TRIM_PKGVAR}/run/image-update/state.json` 写入状态；实际失败轮次只有 fnOS EventLogger 的“Failed to update app … Failed to initialize Docker Compose project”，没有 `IMAGE_PREPARE`/`LMM-UPGRADE-START` 状态文件或阶段记录。截图显示 App Center 直接创建 Compose 网络和容器后报缺镜像，证明当前更新路径绕过了包内镜像准备回调（或在其之前执行平台 Compose 初始化）。
- **清理归因：** 项目源码及回调不包含 `docker image rm/prune`；此前直接调用 Compose 接口失败不会清掉镜像，而 App Center 更新失败后 2.1.6 标签成批消失。现有证据将清理归因于 fnOS App Center 的更新回滚/Compose 失败清理；EventLogger 未提供具体清理 API，需把下一版预检放到 App Center 实际执行的入口并记录唯一标记后再修复。
- **结论：** 继续手动导入再点更新会形成循环。下一步应先修正/验证 fnOS 更新前置钩子或使用 App Center 支持的镜像预检入口，确认 `IMAGE_PREPARE` 成功后才允许 Compose 创建；在此之前禁止再次触发正式升级。


## 2026-10-30 — FNOS-PRECOMPOSE-IMAGE-GATE

- **根因确认：** fnOS 定义 `upgrade_init` 为升级前、`upgrade_callback` 为升级后；当前包的 `upgrade_init` 为空，而镜像控制器在 `upgrade_callback` 和 root `main status` 中执行。真实失败截图及 EventLogger 只出现 Compose 网络/容器创建和 `No such image`，没有 `IMAGE_PREPARE` 或 `image-update/state.json`，证明更新路径在回调前已进入 Compose 初始化。
- **修复：** `install_init`/`upgrade_init` 现在先执行 `lifecycle_preflight.py prepare`，由现有 `image_update_controller.py` 检查 Compose 全部精确 tag、linux/amd64，并只复用本地镜像或从配置的离线 tar 补齐；失败立即返回，阻止 Compose。`install_callback`/`upgrade_callback` 只消费一次性 preflight 标记后执行容器协调，缺失或重复消费直接失败，避免绕过前置门形成循环。
- **保护：** preflight 标记和镜像状态均位于应用私有 run 目录；没有 `docker compose down --volumes`、镜像 prune、数据库/媒体/配置删除操作。失败重试必须重新经过 init。
- **本地验证：** shell `bash -n` PASS；镜像控制器 6/6；生命周期前置门 2/2；Python 编译 PASS。尚未重新打包或触发 NAS 更新；待生成新 FPK 后先做安装/升级顺序预检，再安排一次受控 NAS 验收。

## 2026-10-30 — FNOS-PRECOMPOSE-PRIVILEGE-GATE

- **安全修正：** fnOS 只确认 `upgrade_init` 的时间点，未确认其 Docker 权限；历史真机证据显示生命周期脚本实际可为 package UID，即使 `config/privilege` 写 root。`lifecycle_preflight.py` 现在先检查 euid，非 root 返回 `77 pre-compose-image-preflight-requires-root`，不调用 Docker、不写成功标记，避免把未经验证的权限假设打进正式升级包。
- **当前边界：** 只有在真实 fnOS 证明 init 运行于 root 且能访问 Docker 后，才允许启用镜像准备；否则升级会在 Compose 前安全停止。2.1.7 候选包不可直接部署，需按该权限门重新构建并完成真机前置钩子证据。

## 2026-10-30 — FNOS-PRECOMPOSE-CANDIDATE-2.1.6

- **候选包：** `artifacts/fnos-release-2.1.6-precomposefix/localmediamanager-2.1.6.fpk`，442,933 bytes，SHA-256 `B397965CA5C0E08A0F64ED92B00D11B4D8FBDF128468EECD74CAF1660E6726AF`。
- **门禁：** FPK Compose、Linux 原生权限、最终原生内容和 Web revision 全部 PASS；包内 init/callback/preflight 与源码逐项匹配。
- **NAS dry-run：** 已上传至 `/vol1/1000/1/localmediamanager-2.1.6.fpk`，`app install-fpk --dry-run` 返回 `canUpgrade=true`，未启动安装任务；NAS 仍为 2.1.1，应用状态未改变。
- **发布限制：** 尚未上传镜像 tar、尚未正式升级。`upgrade_init` 的 root/Docker 能力仍缺少 fnOS 真机证据，候选包的非 root 门禁会在 Compose 前安全阻止升级，不能宣称已完成真机生命周期验收。

## 2026-10-30 — FNOS-PRECOMPOSE-BACKUP-VERIFIED

- **NAS 受控升级前备份：** 当前 DB/WAL/SHM 已原样复制到 `/vol1/@appdata/localmediamanager/data/data/backups/pre-lifecycle-fix-20261030/`。
- **大小核对：** `LocalMediaManager.db` 88,010,752；`LocalMediaManager.db-wal` 4,445,512；`LocalMediaManager.db-shm` 32,768；三项均与源文件大小一致。应用当前没有 LMM 容器运行，复制时没有活动容器写入。
- **限制：** 由于 CLI 不暴露下载内容，尚未在本地执行 SQLite `integrity_check`；恢复点完整性目前由三文件原样复制和既有迁移备份证据支持，正式升级前仍应由 NAS 上的应用迁移/恢复流程完成最终校验。

## 2026-10-30 — FNOS-CONTROLLED-ATTEMPT-STOPPED

- **前置准备：** 完整 7 镜像 tar 已放入 `/vol1/@appdata/localmediamanager/updates/localmediamanager-images.tar`，大小 645,724,672 字节；候选 FPK dry-run 已通过。
- **受控尝试：** 使用 `app install-fpk --remote-path` 触发一次安装入口，fnOS 在任务创建前返回业务码 `10236`，EventLogger 明确为“应用已存在”，没有进入 lifecycle、Compose 或镜像操作。这证明该 CLI 入口是 install 而不是 update，未继续重试，也未调用 raw update API。
- **状态核对：** 应用仍为 2.1.1、状态 `start`；LMM 没有运行容器；没有新增 Compose/network/image 变化。正式升级仍待 App Center 真正 update 入口和 `upgrade_init` root 能力证据。

## 2026-10-30 — FNOS-CONTROLLED-APP-CENTER-UPDATE-STOPPED

- **真实入口：** 通过 fnOS 应用中心“手动安装 → 从 NAS 添加”选取 `/vol1/1000/1/localmediamanager-2.1.6.fpk`，确认一次“同意”后进入真正的“更新中”流程；没有再次使用 install CLI，也没有盲目重试。
- **结果：** fnOS EventLogger 记录“应用 本地媒体管理器 更新失败。原因：执行更新初始化脚本失败。”；App Center 没有进入新版 Compose 启动。
- **证据：** 最新 `${TRIM_PKGVAR}/run/lifecycle-timing.json` 仅有失败运行；`${TRIM_PKGVAR}/run/image-update/state.json` 不存在，只有 `image-update/update.lock`。这与 `upgrade_init` 在非 root 身份被安全门拒绝一致，证明当前真机的 Compose 前置权限链仍未打通。
- **恢复：** LMM 创建的 stopped/created 容器 `localmediamanager-localmediamanager-server-1` 已按容器 ID 单独移除；没有删除镜像、网络、数据库、媒体、配置或持久化卷。当前应用仍为 2.1.1，LMM 无运行容器，Hermes 容器保持运行。
- **后续候选：** 已重新构建包含可见权限诊断的 2.1.7 FPK：`artifacts/fnos-release-2.1.7-precomposefix/localmediamanager-2.1.7.fpk`，443,248 bytes，SHA-256 `8108FF07E664564A3B5622763B93BFDD15B985FC71EA19840D32FAF068118871`。在确认 fnOS 为前置钩子提供 root Docker 能力或提供官方 root 预检入口前，不部署此包。

## 2026-10-30 — FNOS-RELEASE-GATE-STALE-SERVER-TEST

- **证据：** 2.1.7 release preflight 的 fnOS media authorization regression 为 49 项中 1 项失败，失败项是 `test_stopped_or_disabled_never_starts_server`，实际控制器已按已确认的 stale release Server 恢复逻辑执行项目 bootstrap。
- **处理：** 将旧测试拆分为“非当前 Release 镜像的 stopped Server 不启动”和“当前 Release 镜像的 stale Server 可恢复”，新增断言确保 `/data` 挂载保持不变、最终状态为 `synchronized`；没有放宽数据挂载保护。
- **验证：** fnOS media authorization regression 50/50 PASS；shell 行尾检查 PASS。2.1.7 产物需以新的完整 revision 重新构建。

## 2026-10-30 — FNOS-STATUS-NONROOT-UI-2.1.8

- **证据：** 2.1.7 安装后 Server、Remote Edge 和其余 Compose 容器持续 healthy，但 fnOS App Center 在启用后把应用状态变为 `start` 并隐藏入口；普通包用户执行 `cmd/main status` 时无法访问 Docker，旧逻辑将容器查询失败当作退出。
- **处理：** 非 root `status` 改为读取同一生命周期 `enabled/stopped` 标记并保持只读；root `status` 继续执行 Docker 核验和 staged 消费。这样包用户轮询不会误报退出，root 仍负责真实容器状态。
- **验证：** 目标逻辑已静态核对；2.1.8 需完成 Linux 容器专项回归、FPK/tar 门禁及 fnOS 真机复验。

## 2026-10-31 — FNOS-STATUS-PACKAGE-DIRECTORY-2.2.1

- **证据：** 真机 2.1.9 的七个 Compose 容器均为 running/healthy，但 fnOS 连续记录“启用成功”后“异常退出”；包用户 status 与 root status 使用不同受保护运行目录，无法读取 root 启用标记，返回码 3 被 fnOS 判定为退出。
- **处理：** 包用户 status 保持只读并直接返回成功；root status 继续执行 Docker-backed 容器核验，并消费受限 staged 授权交接。未修改数据库、媒体挂载、容器配置或生命周期重建逻辑。
- **验证：** 需以 2.2.1 完整 Server/Remote Edge 镜像、FPK、镜像 tar 和 fnOS 真机回归确认。

## 2026-10-31 — FNOS-FAST-UPGRADE-PATH-2.2.2

- **处理：** 恢复 install_init/upgrade_init 的轻量成功返回；镜像由用户导入 Docker，升级回到原有 callback refresh 路径，避免前置镜像门禁在 fnOS 初始化阶段阻断更新。
- **范围：** 保留 2.2.x 状态误报修复和 staged root 消费；不修改数据库、媒体挂载或容器数据。
- **验证：** 需完成 2.2.2 FPK/tar 门禁和真机原地升级确认。

## 2026-10-31 — NAS 2.2.2 启动恢复到数据库异常门禁

- **现场根因：** fnOS CLI 只读核对显示 `localmediamanager` Compose 的 `remote-edge` 与 `xray-egress` 持续重启；`remote-edge` 配置要求 `/certs/edge.crt` 与 `/certs/edge.key`，而 `/vol1/@appdata/localmediamanager/tls` 当时为空。Server、Gateway、Amane 和 MetaTube 均运行，Server health 正常。
- **受控修复：** 按现有 Compose 路径生成带 NAS IP SAN 的自签 `edge.crt`/`edge.key`，仅上传到 `/vol1/@appdata/localmediamanager/tls`，随后重启 `remote-edge` 并启动 fnOS 应用。未删除、覆盖或重建数据库、WAL/SHM、媒体、收藏、评分或标签。
- **验证：** `remote-edge` 已 `running (healthy)`，`https://192.168.3.17:47931/health` 返回 200，版本 2.2.2，数据库可用；Compose 状态为 6 running、1 restarting（仅 `xray-egress`）。
- **数据库门禁：** 只读 API 当前返回 `videoCount=0`、`libraries=[]`；NAS 主库 `LocalMediaManager.db` 为 737280 字节，设置库 `app_configs.sqlite` 为 0 字节，`MediaStorage` 为空。项目既有现场记录在故障前为 2485 部影片并含收藏/播放数据。该差异表示当前安装可能未挂载/未使用原有数据库，不能继续回滚、覆盖或初始化；恢复目标在数据库来源核对前保持未完成。
- **安全边界：** 未保留或记录任何 API token、证书私钥内容或用户媒体数据；代理容器 `xray-egress` 的重启原因尚未处理，核心服务不依赖代理时保持运行。

## 2026-10-31 — NAS 数据路径只读复核

- fnOS `file search LocalMediaManager.db /vol1` 仅发现当前 737280 字节主库及同尺寸升级备份；未发现此前 `pre-2.1.6` / `pre-2.0.3` 备份目录或另一份正式库。测试 Docker volume 中的数据库已识别为隔离测试数据，未触碰。
- 当前 Server bind 为 `/vol1/@appdata/localmediamanager/data:/data:rw`，`LMM_DATABASE_PATH=/data/data/LocalMediaManager.db`，`LMM_IMAGE_ROOT=/data/MediaStorage`，`LMM_FNOS_MEDIA_MOUNTS` 为空；该路径与 API 的 0 部影片结果一致。
- 本轮只读核对，没有复制、替换、删除或初始化任何数据库/媒体文件；正式恢复仍受数据库来源门禁阻塞。

## 2026-10-31 — fnOS 启用后自动退出专项修复

- **根因：** 真实 NAS 的 2.2.2 FPK 将 live package root 直接挂载为 `/vol1/@appcenter/localmediamanager`，Compose 实际位于 `$TRIM_APPDEST/docker/docker-compose.yaml`；`image_update_controller.py` 却只读取 `$TRIM_APPDEST/app/docker/docker-compose.yaml`。root lifecycle `main status` 在 media controller 前执行该脚本，`compose-missing` 触发 `set -e`，fnOS 约 7 秒后记录“异常退出”，即使 Server/Gateway/Remote Edge healthy。
- **代理证据：** `xray-egress` 因 `/vol1/@appdata/localmediamanager/scraper/egress` 缺少 `node.yaml` 退出码 1 并持续重启；该服务没有被 Server/Gateway/Remote Edge 的 `depends_on` 依赖。核心路径在 Xray 不可用时仍可独立运行。
- **修复：** 源码 `image_update_controller.py` 支持真实 root 与旧 `app/` 两种 Compose 布局，并尊重显式 `LMM_COMPOSE_FILE`。为当前 NAS 2.2.2 不升级、不重装地补建了可逆路径副本 `/vol1/@appcenter/localmediamanager/app/docker/docker-compose.yaml`，使现有 lifecycle status 能完成镜像检查。
- **真机验收：** 修复后 fnOS 启用事件 99858 在 10 秒后仍为 running；随后受控应用重启产生“停用成功”99859 和“启用成功”99860，等待约 27 秒后仍为 running，未新增异常退出。应用中心“打开”进入真实 iframe，服务显示 2.2.2 已连接；首页、影片墙、任务中心、设置页面均实际加载。当前库显示 0 部影片，属于现有数据库状态，本轮未改库/媒体。
- **范围：** 未升级、卸载、重装、扫描、恢复或重建数据库；未修改原始媒体、收藏、评分、标签或备份。Xray 仍为附属代理故障，核心功能不依赖它可启动。

## 2026-10-31 — NAS Docker 重启后 scraper-proxy 137 与核心服务恢复

- **根因确认：** `scraper-proxy` 的退出码 137 为 Docker/Compose 重启期间被强制终止，容器检查显示 `OOMKilled=false`；真正阻断应用重启的是 `xray-egress` 缺少 `node.yaml` 持续 unhealthy，旧 Compose 让 scraper-proxy 等待该代理健康。
- **受控修复：** 在 NAS live Compose 中解除 scraper-proxy 对 xray-egress 健康状态的硬依赖，保留代理不可用时核心服务可启动；未修改数据库、WAL/SHM、媒体、收藏、评分、标签或原始影片。
- **验证：** 受控重启后应用状态 `running`，Server/Gateway/Remote Edge/Amane/MetaTube healthy 或 running，scraper-proxy running；重新打开 NAS iframe，服务显示 2.2.2 已连接，首页、媒体库、任务中心、设置页面真实加载。
- **附属状态：** xray-egress 仍因缺少代理节点配置重启；外部代理/联网抓取暂不可用。fnOS 已显示新增授权目录，但当前 2.2.2 安装的媒体授权同步仍未把目录注入 Server（`LMM_MEDIA_AUTHORIZED=0`），因此新目录尚未可用于扫描；未以空库替换任何用户数据。

## 2026-10-31 — NAS 代理节点接入核对

- 已从既有用户配置恢复节点信息：`199.30.91.236:443`、Shadowsocks `aes-128-gcm`，密码仅写入 NAS 私有 `node.yaml`，未输出到日志或交付文本。
- 2.2.2 的原 Xray entrypoint 只支持 VLESS Reality；现场已增加 Shadowsocks 解析兼容并完成配置识别，但该镜像运行阶段仍退出（容器退出码 23），为避免代理重启风暴已停止 `xray-egress`。核心服务不依赖该代理，LMM 保持 running。
- 未修改数据库、媒体文件、收藏、评分、标签或原始影片。

## 2026-10-31 - FNOS-COMPOSE-MANUAL-SERVER-TAKEOVER

- **当前证据：** fnOS 现场存在名为 `localmediamanager-server` 的手工 Server 容器，但没有 Compose project/service 标签；App Center 依赖图因此报告缺少 `localmediamanager-server`，入口出现 Not Found。
- **根因与处理：** media authorization reconcile 仅按 Compose 标签查找服务，无法接管该短名容器。新增受限接管路径：只识别精确短名，核对当前 Release 镜像、`/data` 到应用私有 data 的 bind，以及所有非媒体挂载与可信 Compose 一致；核对通过后 stop/rm 该容器（不使用 `-v`/volumes），再仅通过 Compose 重建 Server 服务，使 fnOS 能重新登记服务。任何镜像、持久数据或其他挂载不一致均拒绝操作。
- **验证状态：** 已完成源码静态审阅与受控单元测试用例编写；尚未构建 FPK 或操作 NAS。部署前需完成 Linux Python 测试、FPK 原生权限/内容门禁及真机入口与数据验收。

# 2026-11-01 — NAS Xray Shadowsocks 兼容修复

- **根因：** NAS 私有 `node.yaml` 为 Shadowsocks 节点，旧入口脚本只生成 VLESS Reality 配置，导致 `xray-egress` 退出码 23 并持续重启。
- **修复：** 入口脚本增加受控 Shadowsocks 节点解析与 Xray JSON 生成，凭据仍只从 NAS 私有 egress 配置读取，不写入源码日志；保留原入口脚本副本后上传修复脚本并重启 Xray，再启动已有 `scraper-proxy` 容器。
- **验证：** Xray 使用 `teddysun/xray:26.9.9` 已运行并健康，scraper-proxy 已运行；Server、Gateway、Remote Edge、Amane、MetaTube 保持运行/健康。未修改数据库、WAL/SHM、媒体、收藏、评分或标签。

## 2026-11-01 — 桌面 10 月 27 日备份只读核验

- 在桌面发现 `lmm-backup-20261027-100024.zip`，只读解包核验；备份版本 2.0.6，SchemaVersion 32，数据库 87,453,696 字节。
- 备份内容核对为 2513 部影片、1 个媒体库、2 个目录、396 个收藏、604 个评分状态、155 个播放状态、35 个标签和 1178 条影片标签关联。未上传、覆盖或恢复 NAS 数据。

## 2026-11-01 — 恢复数据库后的真机重启核验

- 用户已恢复桌面备份；原主库保留为 `LocalMediaManager.db.before-restore`，当前主库 87,453,696 字节，Server 继续使用应用 `/data` 挂载。
- 网页真实显示影片 2512 部、收藏 537 部、播放记录 155 部；详情页和播放入口可见，任务中心、设置页和服务连接正常。受控应用重启后七个 Compose 容器运行，Xray healthy 且无重启。
- 三个授权目录重启后仍出现在选择器中；未执行同步、截图、扫描或目录修改。当前备份媒体库定义显示离线，留待用户更换存储目录后处理。

## 2026-11-01 — 媒体库旧根修复核对与取消扫描事件

- 媒体库 1 已指向 `/media-roots/3ed0fb153c36/data` 与 `/media-roots/089f6619d387/电影`，当前 API 状态 Online。
- 旧根 `/media-roots/5da85c9b25dd/ca-ES/data` 仍存在于历史媒体文件记录；需要先完整备份，再做事务内精确路径迁移并校验，不能用重新导入代替。
- 任务 19216 曾被误启动并取消，处理 2388 项 Relink，`autoSync=false`；之后核对收藏 537、播放 155、标签 35、仪表盘影片 2512、缺失文件 0。禁止继续扫描、同步或截图，直到用户明确改变要求。
- 数据库备份 `/data/data/backups/lmm-backup-20261031-181114.zip` 已创建并通过验证，旧数据未删除。

## 2026-11-01 — 2.3.0 发行预检暂停

- 版本标识统一为 2.3.0；FPK 与七镜像 tar 已生成并校验，未上传或安装 NAS。
- 完整发行预检在 `PRIVILEGED_STATUS_DEFERRED_WITHOUT_SERVER` 失败，未绕过门禁；2.3.0 安装和数据目录切换因此暂停。
## 2026-11-01 — 增量路径 Relink 完成但保留 6 条旧主媒体

- 任务 19217 以 `autoSync=false` 完成 2657 项，影片 2513、收藏 537、播放 155、标签 35、缺失 0。
- 6 部影片的旧根媒体记录仍为主媒体并导致播放失败；未进入新版安装，等待受控数据库路径/主媒体修复。

### 2026-11-01 03:52 — Final old-primary playback repair
- After the controlled scan, six movies still had old primary media rows. Five were switched to existing readable duplicates; movie 25 had a stale duplicate under the third mount, so its primary row was transactionally updated to the verified existing path under `/media-roots/3ed0fb153c36/data/已命名电影/...`.
- SQLite integrity check passed. Counts remain 2513 movies, 537 rated/favorite records, 155 played records, and 35 tags. All six movie-level play-source endpoints and stream HEAD checks returned 200 OK.
- Runtime remains 2.2.2. The independent persistence copy is staged at `/vol1/1000/LocalMediaManagerData/data/` and has not replaced the live mount. Version 2.3.0 remains blocked by native preflight failure `PRIVILEGED_STATUS_DEFERRED_WITHOUT_SERVER`; no upgrade was attempted.

## 2026-11-01 — NAS 2.2.2 现场恢复（2.3.0 更新失败后的受控启动）

- **现场证据：** 2.3.0 更新失败后，`localmediamanager` Compose 的 7 个容器均停在 created；应用中心仍登记 2.2.2。未删除或重建数据库、WAL/SHM、媒体、收藏、评分、标签或原始影片。
- **受控处理：** 仅按依赖顺序启动现有 Server、Gateway、Amane、MetaTube、scraper-proxy 和 Xray 容器，并执行一次应用重启；没有重新安装 FPK、切换数据目录或清空卷。Server 使用现有 `/data` 挂载并报告 healthy。
- **真机验收：** fnOS 应用中心显示 `running`、版本 2.2.2；真实 iframe 打开，服务显示 2.3.0 已连接；首页显示 2513 部影片、537 收藏、155 播放记录；媒体库、任务中心、设置页面均可进入。受控应用重启后核心页面仍可用。
- **附属限制：** 2.3.0 远端边缘容器仍反复重启；scraper-proxy 曾以 137 退出；Xray Shadowsocks 入口仍反复重启，已停止该容器以消除重启风暴。核心 Server/Gateway 不依赖代理即可启动；外部代理抓取和 Remote Edge 的独立健康状态尚未恢复，不能宣称七容器全健康。
- **数据保护：** 未执行扫描、同步、截图、重命名、删除、数据库迁移或媒体路径修改。下一步应单独处理 Remote Edge/Xray 的镜像与配置兼容性，禁止借此替换正式数据库或媒体目录。

## 2026-11-01 — FNOS-INSTALL-UPGRADE-SOURCE-FIX（2.3.1 源码修复，未构建）

- **授权与范围：** 用户明确授权按 2026-11-01 审计 M1–M5 修改正式源码与开发配置；Claude 只改源码，构建、打包、安装与真机验收由 Codex 执行。未构建、未打包、未提交、未连接或改动 NAS、数据库与持久目录。
- **保存点：** `D:\自用软件\备份目录\本地媒体管理器\fnos-install-fix-pre-20261101\`（`working-tree.patch` 为修改前相对 HEAD `1574ed7` 的完整补丁，`files.tar` 为相关目录原样副本，`git-state.txt` 为分支/状态）。
- **问题标识与根因：**
  - `FNOS-LIFECYCLE-DUAL-OWNERSHIP`：控制器在回调/status 中执行全项目 `compose up --force-recreate`、接管短名容器、删除 created 容器，与 fnOS 应用中心争夺项目；可选 Xray 不健康即导致升级失败（NAS 诊断日志 2.2.2/2.2.9）。
  - `FNOS-COMPOSE-TEMPLATE-DRIFT`：app Compose、media-template、`cmd/media-auth.compose.yaml` 三份分别修改，修复未进入控制器实际执行路径。
  - `FNOS-PERSIST-ROOT-FALLBACK-MISMOUNT`：`${LMM_PERSIST_ROOT:-/var/packages/localmediamanager}` 在平台运行时落到默认路径，`/data` 被切换（2.3.0 `persistent-data-mount-mismatch`）。
  - `FNOS-INIT-IMAGE-GATE-OSCILLATION` / `FNOS-OFFLINE-TAR-SCAN`：init 镜像门禁反复加入/撤销；镜像控制器扫描用户目录并逐个加载全部镜像包。
  - `FNOS-RELEASE-VERSION-DECOUPLING`：同版本重复打包、`-ImageVersion` 让 FPK 与镜像版本分离、2.2.3–2.3.0 未提交即安装、运行层配方 `docker/runtime.Dockerfile` 未入库且 `build-lmm-runtime.ps1` 自引用 `runtime` 阶段。
- **处理（M1 生命周期）：** `install_init`/`upgrade_init` 只运行新增只读 `cmd/data_source_guard.py`（现有 Server `/data` 与 `${TRIM_PKGVAR}/data` 物理路径不同则退出 65，Docker 不可达则跳过）；`main` 不再调用镜像控制器；install/upgrade/config callback 仅 refresh 媒体授权，只有数据安全错误（65）失败，其余 deferred；控制器删除 `DOCKER_PROJECT_BOOTSTRAP`、stale 项目恢复、短名接管、`LMM_PERSIST_ROOT`/`persist-root`，`/data` 与非媒体挂载按物理路径比对；status 返回值仅取决于 Server 是否运行，staged 消费异常不影响返回值。删除 `cmd/image_update_controller.py`、`cmd/lifecycle_preflight.py` 及其测试。
- **处理（M2 Compose）：** 只保留 Server、Gateway、Remote Edge；移除 Amane/MetaTube/scraper-proxy/xray-egress 服务、`scraper-proxy-net`、`LMM_DOCKER_PROVIDER_*`、`LMM_JAVBUS_PROXY_URL`、`LMM_EXTERNAL_IMAGE_PROXY` 与未提交的 Gateway 47832 宿主端口（会让局域网绕过 fnOS 认证直接使用注入会话的 API）；持久路径统一 `${TRIM_PKGVAR:?}`/`${TRIM_APPDEST:?}`；TLS 路径由写死 `/vol1/@appdata/...` 改为 `${TRIM_PKGVAR:?}/tls`；`cmd/media-auth.compose.yaml` 与 app Compose 字节一致，删除 `docker-compose.media-template.yaml`、`scraper-proxy/`、`xray-egress/`（未提交的 Shadowsocks 入口修改保存在保存点中）。Remote Edge 的 `192.168.3.17:47931` 绑定保持原状，待用户决定。
- **处理（M3 数据身份）：** `fnos/app/docker/server-entrypoint.sh` 写入并核对 `/data/.lmm-data-identity` 与 `${TRIM_PKGVAR}/run/data-identity`；已安装实例遇到空 `/data`、他库或未标记库时退出 78，不初始化空库；首次升级到本版本时无标记的现有库被采纳。
- **处理（M4/M5 构建发布）：** `VERSION` 及 manifest/package/Tauri/Compose tag 统一为 2.3.1；`sync-version.ps1` 拒绝 `LMM_IMAGE_VERSION` 并复制模板；新增 `tools/fnos-release-guard.ps1`（干净工作树、revision=HEAD、版本大于 `tools/fnos-released-versions.txt`、Compose 单一来源/三核心服务/禁用引用、Server 前层等于锁定运行层）接入 `build-fnos-fpk.ps1`、`build-fnos-image-tar.ps1`、`fnos-release-preflight.ps1`；`fnos-linux-package.sh` 改为校验新文件集合；`build-lmm-runtime.ps1` 使用 `docker/runtime.Dockerfile`，默认复用与 lock 一致的运行层，`-Rebuild` 才重新下载；`.gitattributes` 固定 fnOS Compose/模板/Python 为 LF。
- **验证：** Linux Python `tools.test_fnos_media_controller` 57/57、`tools.test_fnos_data_source_guard` 8/8（含 server-entrypoint 真实脚本身份场景）、`tools.test_fnos_shell_line_endings` PASS；`bash -n`/`sh -n` 通过；渲染后的 Compose YAML 可解析。PowerShell 脚本未执行（沙箱无 pwsh），Docker 原生回归、镜像/FPK 构建与 fnOS 真机均未执行。
- **防复发：** 规范 SKILL/FNOS_RUNBOOK/BASELINE_LOCKS/INCIDENTS/CURRENT_STATE 已同步；发布门禁无绕过开关。
- **未完成：** 见 CURRENT_STATE 同日条目与交付报告中的 Codex 事项；外部图片代理是否改为跟随 `metadata.network` 设置待用户决定。
# 2026-11-01 — FNOS-IMAGE-PREFLIGHT-BEFORE-COMPOSE-2.3.4

- **问题与证据：** 用户确认三镜像在升级前已导入，但 App Center 创建 Gateway 时报告 `No such image: nginx:1.27-alpine`。源码及生命周期脚本无 `docker image rm/prune`；现有 init 只做 `/data` 守卫，镜像失败发生在 Compose 部分创建之后。
- **修复范围：** 新增只读 `image_preflight.py`，由 install/upgrade init 在 App Center 停止旧项目前核验可信 Compose 的全部精确 tag、linux/amd64 和 RepoTags；成功写 0600 一次性 marker，callback 必须消费；缺失返回 79，禁止任何 pull/load/tag/remove、容器创建或全项目接管。
- **验证与边界：** 镜像门禁专项、Controller、数据守卫、Shell 行尾及语法检查通过；发布门禁已校验新 FPK native 文件。仍需真机确认 fnOS 固件确实执行 init hook 并在其之后创建 Compose，不能把本地门禁当作平台行为证明。

## 2026-11-01 — FNOS-IMAGE-PREFLIGHT-TARGET-COMPOSE-2.3.4-FOLLOWUP

- **授权与范围：** 用户明确同意修正 2.3.4 升级前置检查；仅修改 `image_preflight.py` 的升级目标镜像来源及其专项测试，不修改数据库、媒体、Compose 服务运行逻辑或 NAS 部署。
- **证据与根因：** 现场升级提示缺少 `localmediamanager-server:2.3.2` 与 `localmediamanager-remote-edge:2.3.2`。上一版修复仍把 `app/docker/docker-compose.yaml` 作为隐式来源；升级初始化阶段该文件仍可能是已安装版本的 live Compose。
- **处理方式：** `upgrade` 现在只读取随 FPK 更新的 `cmd/media-auth.compose.yaml`（或显式 `LMM_EXPECTED_IMAGES` 契约），不读取 live `app/docker` 或 `LMM_COMPOSE_FILE`；`install` 保留显式 Compose 测试/契约路径。缺少目标 tag 仍返回 79 并保持旧服务不受触碰。
- **回归验证：** `wsl python3 -m unittest tools/test_fnos_image_preflight.py` 4/4 PASS；`wsl bash -n` 生命周期脚本 PASS；`git diff --check` PASS。
- **未完成与边界：** 尚未重新构建 FPK、导入镜像或在 fnOS 真机执行升级；需要后续按手动发布流程生成新包并在设备上确认目标 tag 检查结果。

## 2026-11-01 — FNOS-IMAGE-PREFLIGHT-2.3.6-PACKAGE

- **授权与范围：** 用户要求生成可供 fnOS 手动试装的 2.3.6 安装包；仅包含核心 Server、Gateway nginx 与 Remote Edge，未上传、未连接 NAS、未操作正式数据。
- **处理方式：** VERSION 按项目规则从 2.3.5 递增到 2.3.6，统一同步 FPK manifest、Compose、Web、Server/Remote Edge 与桌面版本字段；升级前置检查随包读取 `cmd/media-auth.compose.yaml`，不读取旧 live Compose。
- **构建与验证：** Server/Remote Edge 使用最终提交完整 revision、linux/amd64 与锁定 FFmpeg 运行层；合并 tar 精确包含 3 个 Compose 镜像；FPK 使用官方 Linux fnpack 从干净 staging 构建。最终 release preflight、FPK payload、Compose、镜像 tar 内容、原生权限及真实 Docker 媒体授权回归全部通过；fnOS 平台真机事件仍未验证。
- **产物：** `artifacts/fnos-release-2.3.6/localmediamanager-images-2.3.6.tar` 与 `artifacts/fnos-release-2.3.6/localmediamanager-2.3.6.fpk` 的最终 SHA-256、Image ID 和完整 revision 以本条目对应的最终提交和预检日志为准。

## 2026-11-02 — FNOS-GATEWAY-IMAGE-INCOMPLETE-INDEX（2.3.7）

- **授权与范围：** 用户同意按方案修改（“那你改吧，先试试再说”）。只改网关镜像来源、版本同步、控制器对网关镜像名的判断、镜像包完整性门禁、测试与文档；未改数据库、媒体授权逻辑、Server/Edge 程序，未构建、未提交、未碰 NAS。保存点为修改前的提交 `3d036986041aee1cbc0b35003dc4df3b377647f8`（工作树当时干净）。
- **现场证据：** 用户多次导入 2.3.x 镜像包后，fnOS Docker 本地镜像只显示 Server、Remote Edge 两个，`nginx:1.27-alpine` 从未出现；2.3.6 安装被 `LMM-IMAGE-PREFLIGHT refused action=install missing=nginx:1.27-alpine` 拦截。
- **已确认根因：** 解包 `artifacts/fnos-release-2.3.6/localmediamanager-images-2.3.6.tar`：Server/Edge 的 OCI index 各 2 个清单且全部在包内；nginx 的 index（`sha256:65645c7b…`）声明 16 个平台/证明清单，包内只有 linux/amd64 及其证明 2 个，其余 14 个 blob 缺失。这是 Docker Desktop containerd 镜像存储对官方多平台镜像 `docker save` 的结果；fnOS 导入时整条跳过且不报错。原包检查只核对 `manifest.json` 的标签和平台，未检查 index 完整性。历史上 Amane/MetaTube/Squid/Xray “导入后缺失” 很可能是同一原因（未逐一复核）。此前“应用中心清理旧版本删除共享 nginx”的推测已被该证据否定。
- **处理：** 新增 `docker/gateway.Dockerfile`（`FROM nginx:1.27-alpine@sha256:65645c7b…`，仅加版本/revision 标签）与 `tools/build-lmm-gateway.ps1`，构建单平台、带版本号的 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-gateway:<VERSION>`；Compose 与可信模板改用该镜像，`sync-version.ps1` 同步其 tag；控制器从模板读取网关镜像名（兼容旧包创建的 `nginx:1.27-alpine` 网关）；`fnos-release-guard.ps1` 新增 `Assert-LmmImageTarComplete`（递归核对 index.json 与 manifest.json 引用的全部 blob），并在 `build-fnos-image-tar.ps1` 生成后、`fnos-release-preflight.ps1` 审核 tar 时强制执行；三个镜像都按 Release 镜像核对 revision/version 标签；Compose 禁止再出现 `image: nginx`。`VERSION`=2.3.7，`tools/fnos-released-versions.txt` 补记 2.3.1–2.3.6。
- **验证：** Linux Python `test_fnos_media_controller`、`test_fnos_image_preflight` 共 63/63 PASS；PowerShell 解析、Shell 语法和旧 2.3.6 tar 拒绝检查通过。2.3.7 Gateway/Server/Edge 均为 linux/amd64、同一完整 revision；`IMAGE_TAR_COMPLETE=PASS`，FPK 与 release preflight 通过；本机 `docker load` 后三个精确 tag 全部出现。fnOS 平台真机仍待用户试装。
- **产物：** `artifacts/fnos-release-2.3.7/localmediamanager-images-2.3.7.tar` 和 `artifacts/fnos-release-2.3.7/localmediamanager-2.3.7.fpk`；最终 SHA-256 以对应预检日志为准。

## 2026-11-02 — FNOS-INSTALL-UPGRADE-SOURCE-FIX-2.3.7-FOLLOWUP

- **授权与范围：** 用户授权重建 fnOS 安装/升级机制并修复镜像重复拉取/导入；仅修改生命周期镜像预检与对应专项测试，未修改数据库、媒体授权、Compose 服务定义或 NAS 数据。
- **历史根因：** 2.1.6–2.2.x 的增量镜像控制器、错误 Compose 来源和一次性 marker 与 fnOS App Center 的原生 Compose 初始化顺序不一致，导致 marker 缺失、旧镜像前置检查和回调重复闸门阻断安装；可靠路径是由 App Center 统一管理 Compose，FPK hooks 只做轻量只读检查。
- **处理：** `image_preflight.py` 仅读取随包的升级 Compose 契约（install 保留显式契约），检查目标版本精确 tag、linux/amd64 与 RepoTags；移除 marker 写入/消费及 callback 二次检查。缺少目标镜像返回明确 `missing-target-images` 并在旧服务未触及时拒绝；不执行 pull/load/tag/remove 或 Compose 操作。旧 live Compose、历史离线镜像不再作为升级条件。
- **验证：** `wsl python3 -m unittest tools/test_fnos_image_preflight.py` 4/4 PASS；`wsl python3 -m unittest tools/test_fnos_media_controller.py` 59/59 PASS；生命周期脚本 `bash -n` 与 `git diff --check` PASS；独立审查确认 Compose/FPK 仍仅包含 Server、Gateway、Remote Edge 且均为固定版本 `pull_policy: never`。
- **边界与待验：** 按项目基线，lifecycle 不得扫描或删除镜像，升级后旧 LMM 镜像保留/清理由 fnOS App Center 原生策略或受控维护流程负责；本次未在 NAS 真机验证该策略，未构建或上传正式 FPK。

## 2026-11-02 — FNOS-INSTALL-UPGRADE-SOURCE-FIX-2.3.8-RELEASE

- **授权与范围：** 按本任务完成源码整合后生成正式手动导入产物；未上传或安装 NAS，未迁移、删除或覆盖用户数据。
- **版本与提交：** VERSION 自动按项目规则从 2.3.7 递增到 2.3.8；发布提交 revision 为 `e66ec81463897a8753644505a3966d2892c657d3`，三镜像均使用该完整 revision。
- **产物：** `artifacts/fnos-release-2.3.8/localmediamanager-images-2.3.8.tar` 与 `artifacts/fnos-release-2.3.8/localmediamanager-2.3.8.fpk`；合并 tar 只包含 Server、Gateway、Remote Edge 三个精确版本 tag，FPK 不内置镜像。
- **验证：** Server/Edge/Gateway 构建均为 linux/amd64；`IMAGE_TAR_COMPLETE=PASS`；发布预检退出码 0，Compose/FPK 核心服务、固定 tag、`pull_policy: never`、FPK 不含镜像、媒体授权隔离回归全部通过；媒体授权回归报告 `FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- **限制：** GHCR 未推送，NAS 真机安装/升级、App Center 原生旧镜像保留策略及真实平台事件仍待用户手动确认。

## 2026-11-02 — FNOS-INSTALL-UPGRADE-IMAGE-RETENTION-2.3.9-RELEASE

- **授权与范围：** 按本任务补充实现升级成功后的 LMM 专属镜像保留清理并重新构建正式手动导入产物；未上传或安装 NAS，未迁移、删除或覆盖用户数据。
- **处理：** 新增 `cmd/image_retention.py`，仅匹配固定 LMM 三个仓库的单数字三段版本 tag。升级 callback 在媒体授权阶段成功完成后 best-effort 调用；保留当前版本及最新两个发现版本，运行中/已停止容器引用的镜像、当前 Compose 镜像和非 LMM/共享镜像均跳过；任一 Docker 查询或删除失败均跳过且不改变升级结果，升级失败不会调用清理。
- **版本与提交：** VERSION 按规则从 2.3.8 递增到 2.3.9；源码发布 revision `c9a716878caf9937f9937a24756331f8beeb9e14`；实现提交 `4c717ff`，版本提交 `c9a7168`。
- **产物：** `artifacts/fnos-release-2.3.9/localmediamanager-images-2.3.9.tar` 与 `artifacts/fnos-release-2.3.9/localmediamanager-2.3.9.fpk`；FPK 不内置镜像，Compose 仍仅包含 Server、Gateway、Remote Edge。
- **验证：** 镜像 tar 完整性、FPK/Compose 发布预检退出码 0；镜像保留专项 4/4，安装预检/媒体控制器专项共 67/67，生命周期 Shell 语法通过；媒体授权回归 `PASS`，`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- **限制：** GHCR 未推送，NAS 真机安装/升级、App Center 原生事件和真实平台清理结果仍待用户手动确认。

## 2026-11-02 — AMANE-CONNECTION-DOCS-PATH-2.4.0

- **授权与范围：** 按用户报告的 NAS Amane 0.24.x 连接失败问题，仅修复连接检测的 OpenAPI 文档路径兼容，并补充专项回归；未修改 Docker 网络、Amane 部署、fnOS 安装机制、MetaTube 或核心数据。
- **证据与根因：** 当前源码 HEAD `976e0ef`（VERSION `2.4.0`）已包含此前 0.24.x `/api/openapi.json` 兼容提交，但检测仍先访问 `/openapi.json`，再访问 `/api/openapi.json`；用户实测有效 Bearer Token 下成功路径为 `/api/docs/openapi.json`，因此身份核对在文档阶段失败。`AmaneApiClient.SendAsync` 对所有检测请求统一发送 `Authorization: Bearer <token>`，健康检查、文档、schema 均要求成功 HTTP 状态并校验 JSON 契约。
- **处理：** 在 `/openapi.json` 返回 404 后先尝试 `/api/docs/openapi.json`，再回退 `/api/openapi.json`；保留 `/api/health`、Amane API 标题、任务 schema 和演员 schema 的成功判断。
- **JavBus 配置核对：** 旧版配置数据库及当前部署数据库均未将 JavBus 设置写入源码；当前部署 `LocalMediaManager.db` 已存在 JavBus 启用状态、主地址、超时、重试、图片下载与 Cookie（仅核对长度，未输出凭据），因此无需把敏感 Cookie 复制进源码或日志。
- **验证：** `dotnet test backend/LocalMediaManager.Bridge.Tests/LocalMediaManager.Bridge.Tests.csproj --filter FullyQualifiedName~AmaneApiClientTests --no-restore`：28/28 PASS；包含 `/api/docs/openapi.json`、Bearer 头和 schema 校验回归。未连接或修改 NAS。

## 2026-11-02 — AMANE-CONNECTION-DOCS-PATH-2.4.1-RELEASE

- **授权与范围：** 用户要求提交 Amane 修复并按现有规则生成安装包；保持已成功的 fnOS 快速安装与手动导入机制，未上传或安装 NAS，未修改 Docker 网络、外部独立服务或用户数据。
- **版本与提交：** VERSION 从 2.4.0 按规则递增为 2.4.1；发布提交及三镜像完整 revision 以本条对应的最终 Git 提交为准。
- **产物：** `artifacts/fnos-release-2.4.1/localmediamanager-images-2.4.1.tar` 与 `artifacts/fnos-release-2.4.1/localmediamanager-2.4.1.fpk`；FPK 不内置镜像，Compose 仍只包含 Server、Gateway、Remote Edge。
- **验证：** Amane 专项测试 28/28 PASS；镜像 tar 完整性、Compose 单一来源、FPK 内容/权限、fnOS 发布预检与媒体授权回归通过；FNOS_PLATFORM_EVENTS=NOT_TESTED。

## 2026-11-03 — JAVBUS-TIMEOUT-MEDIA-STRUCTURE-BACKUP-PATH

- **授权与范围：** 用户要求先修复 JavBus 连接超时、资源目录结构页面和备份目录乱码；明确本轮不构建、不部署、不触碰正式数据库、媒体和备份文件。
- **证据与根因：** JavBus 连接检测将探测超时硬限制为最多 10 秒，慢速 NAS/代理会在用户配置的超时尚未耗尽时误报失败；检测只尝试主地址。资源目录页面仍暴露旧的八个可编辑目录字段，与当前统一的 MediaStorage/<影片编号>/ 结构不一致。备份目录字段直接显示 /media-roots/<stable-id> 或 /backup-storage 内部容器路径。
- **处理：** JavBus 检测改用设置中的完整超时并按主地址及镜像地址顺序尝试，成功即返回；资源目录页改为统一结构的只读说明，后端旧字段保留兼容；Web/fnOS 备份目录显示复用用户可见目录描述，应用备份挂载显示为“应用备份目录”语义路径，不再展示稳定挂载标识。
- **验证：** pnpm exec tsc --noEmit 通过；JavBus 专项 Bridge 测试 74/74 通过；git diff --check 通过。未构建安装包、未上传或安装 NAS。
- **防复发：** 连接检测不得再使用低于用户配置的固定短超时；前台不得直接展示稳定挂载哈希或容器实现路径；资源目录 UI 与实际写入格式保持单一来源。
## 2026-11-03 — SYNC-PARALLEL-SCALING-CONTROLLED-BENCHMARK

- **授权与范围：** 用户授权由助手控制并行档位测试；使用隔离 Performance Harness，不访问正式媒体库、NAS、数据库或网络 Provider，不构建安装包。
- **测试协议：** 1、2 路各 3 次；4、6、8、10、15 路各 1 次；每次 256 部 synthetic fixture、独立进程、独立数据库与资源目录，启用正确性、错误、SQLite Busy/Locked、超时和取消门禁。
- **结果：** C1 吞吐约 375.5–376.9 部/分钟、影片 p95 约 169 ms；C2 约 668.7–700.2 部/分钟、p95 199–211 ms；C4 1016.95 部/分钟、p95 320 ms；C6 1149.14 部/分钟、p95 582 ms；C8 1085.32 部/分钟、p95 941 ms；C10 1124.13 部/分钟、p95 1050 ms；C15 1048.65 部/分钟、p95 1267 ms。全部完成 256/256，错误、Busy、Locked、Timeout、Cancelled 均为 0，正确性门禁通过。
- **处理与结论：** 当前开发机 synthetic 结果显示 C6 吞吐峰值，但 C4 的延迟/吞吐平衡更稳；C8 以上延迟明显放大且收益平台化。生产同步默认仍保持现有 C1，建议下一步 NAS 小批量验收优先测试 C4，必要时再验证 C6；本轮不直接提高生产默认并发。
- **测试辅助：** Performance Harness 的 ProviderDiagnostics 构造调用已按当前 Bridge API 对齐，仅用于恢复隔离测试编译，不改变产品运行时并发。
- **限制：** 本机 synthetic 结果不能替代 NAS 实测，未生成安装包。
## 2026-11-03 — SYNC-DEFAULT-CONCURRENCY-C4

- **授权与范围：** 用户确认采用测试结论，由助手将同步默认并发调整为 4 路；不构建安装包、不部署 NAS。
- **处理：** MetadataSyncWorkflow 生产默认 MaxConcurrentSyncTasks 从 1 调整为 4；保留 Harness 可覆盖测试并发和后续 NAS 验收入口。未修改任务恢复、取消、数据库结构、原始视频或资源文件逻辑。
- **验证：** Bridge MetadataSync 专项测试 110/110 通过；Performance Harness 构建通过；前一轮 1/2/4/6/8/10/15 路隔离压测全部正确性通过。安装包未生成。
- **回退：** 如 NAS 小批量验收出现前台延迟、锁等待或错误，可将该常量恢复为 1；当前未触碰正式 NAS 数据。

## 2026-11-03 — LIBRARY-COUNTS-FOLDER-PICKER-PERSON-MODEL

- **授权与范围：** 用户要求修复媒体库统计数字不一致、文件夹媒体库无法选择目录、人物检测模型不存在；未构建、未部署、未操作正式 NAS 或用户媒体数据。
- **根因：** 媒体库页面把每个库的关联影片数相加，重复归属会放大总数；媒体库列表文案只区分“标准/其他”，把已经保存的 `Folder` 类型误显示为“普通媒体库”；旧版后端只认 `IsFolder=1`，旧数据的 `LibraryType='Folder'` 标记也可能被 folder-page 拒绝；Docker 构建阶段删除了随应用发布的人物检测 ONNX 文件，而运行时 `/models` 挂载为空时没有回退到应用内副本。目录选择按钮本身保持原有授权浏览流程，未改动。
- **处理：** API 增加启用媒体库范围的去重影片总数，页面改显示“去重影片”；列表明确显示“文件夹媒体库”，folder-page 同时兼容旧 `LibraryType='Folder'`；保留人物模型到 Server 镜像，并在 `/models` 缺失时回退到镜像内 `models/` 副本。按用户反馈撤回目录选择器和禁用筛选项相关改动。
- **验证：** `FaceDetectionResultTests` 12/12 PASS；`pnpm exec tsc --noEmit` PASS；`git diff --check` PASS。未构建安装包，未进行 fnOS 真机验收。
- **数据保护：** 未删除、迁移、覆盖数据库、图片、NFO、备份或原始影片；模型回退只读。
## 2026-11-03 — MEDIA-FILE-DISPLAY-RESOLUTION-SIZE

- **授权与范围：** 用户确认在关联文件列表中加入分辨率和文件大小，便于区分及删除；仅修改详情接口字段和播放文件选择弹窗显示，不改变删除、播放、媒体文件、数据库结构或任务流程。
- **处理：** 复用 `MediaFiles.ResolutionWidth/ResolutionHeight` 与 `FileSize` 返回值；旧数据库缺少分辨率列时回退为“未知”，文件大小按 KB/MB/GB 紧凑显示。
- **验证：** Bridge 项目构建通过（0 错误，保留既有 3 个 nullable 警告）；`pnpm exec tsc --noEmit` 通过；`git diff --check` 通过。未构建安装包、未部署 NAS。
- **数据保护：** 未修改或删除数据库、媒体文件、图片、NFO、设置和任务数据。
## 2026-11-03 — EXTERNAL-IMAGE-PROXY-FOLLOW-METADATA-NETWORK

- **授权与范围：** 用户选择推荐方案，确认让 LMM 图片下载复用 `metadata.network` 代理；仅修改图片 HTTP 客户端的代理来源和同步/图片修复调用传递，不修改外部服务容器、图片目录、数据库内容或任务调度。
- **处理：** 图片下载在运行时接收当前 `ProviderNetworkSettingsDto`；Manual 使用同一代理地址和凭据，Direct 关闭代理，System 保留系统代理行为；公网图片走代理，MetaTube/局域网地址继续直连。旧环境变量客户端保留兼容路径，未再作为同步流程的主配置来源。
- **验证：** Bridge 构建通过（0 错误，保留既有 3 个 nullable 警告）；新增 Manual/Direct 图片代理专项测试；未构建安装包、未部署 NAS。
- **数据保护：** 未修改或删除数据库、媒体文件、图片、NFO、设置和任务数据。

## 2026-11-03 — FOLDER-LIBRARY-FILTER-ESCAPE

- **授权与范围：** 用户报告影片墙选择“视频合集”失败；仅修复文件夹媒体库分页查询的 SQLite 转义字符，并增加隔离回归测试。不修改数据库、媒体文件、图片、NFO、任务或媒体库目录。
- **证据与根因：** NAS 2.4.7 实测 `/api/libraries/4/folder-page?path=&sort=newest&limit=36&offset=0` 返回 500；代码中的 raw SQL 使用 `ESCAPE '\\'`，SQLite 将其解析为两个字符并报 `ESCAPE expression must be a single character`，前端因此显示通用失败提示。
- **处理：** 将文件夹分页子目录查询改为 SQLite 要求的单字符 `ESCAPE '\'`；增加“视频合集”夹具分页测试，覆盖带子目录和影片返回。
- **验证：** 文件夹分页专项测试 1/1 通过；ProductReaderSmartSearchTests 75/76 通过，另 1 个既有 `ReadMovieAsync` 分辨率字段索引失败与本次修改无关；未构建、未部署 NAS。
- **数据保护：** 未修改或删除正式数据库、媒体、图片、NFO、设置和任务数据。

## 2026-11-03 — MOVIE-DETAIL-MEDIA-FILE-ORDINAL

- **授权与范围：** 用户报告影片详细信息页面打不开；仅修复详情页媒体文件字段读取序号，不修改数据库结构、媒体文件、图片、NFO、任务或播放流程。
- **证据与根因：** NAS 页面返回 `ArgumentOutOfRangeException`，参数 `ordinal` 实际值为 17；详情查询已在 `FileSize` 后插入分辨率两列，但映射仍读取旧的第 17、18 列，导致越界。
- **处理：** 将 `ResolutionWidth`、`ResolutionHeight` 映射到查询结果的第 5、6 列；保留旧数据库缺少分辨率列时的 0/未知回退。
- **验证：** 详情/媒体数据相关测试 14/14 通过；未构建、未部署 NAS。
- **数据保护：** 未修改或删除正式数据库、媒体、图片、NFO、设置和任务数据。

## 2026-11-03 — 关联文件单项右键删除

- 用户授权：在影片详情页为关联视频文件增加右键“删除此文件”。
- 变更范围：复用现有安全删除预览、确认和任务队列，新增 `MediaFileIds` 范围约束；只预览和处理指定 MediaFile，影片身份、评分、收藏、标签、元数据及其他媒体文件保留。
- 数据保护：后端校验 MediaFile 必须属于当前影片且为视频；文件删除沿用系统回收站，文件删除失败时保留数据库记录；单文件删除使用保留影片模式，不删除 Movie。
- 验证：Bridge 项目 `dotnet build --no-restore` 通过；`git diff --check` 通过。尚未构建安装包或部署 NAS。
- 规则补充：影片只剩一个视频文件时拒绝单文件删除，继续使用影片墙/详情页既有单影片删除流程。

## 2026-11-03 — 图片下载瞬时网络失败重试

- 用户授权：检查同步任务中多个图片源 `SecureConnectionError/ConnectionError`。
- 根因：图片 HTTP 下载对无 HTTP 状态码的连接/TLS 异常使用 `Retry=0`，瞬时代理或出口抖动会直接放弃；元数据和数据库流程本身成功。
- 处理：图片下载对无状态码的 `HttpRequestException` 和非用户取消的超时增加最多 2 次、250/500ms 有界重试；HTTP 状态错误不重试；失败日志记录实际 Retry 次数。
- 验证：Bridge 构建通过；新增瞬时连接失败重试测试通过；既有图片失败证据测试 10/10 通过；未构建安装包或部署 NAS。

## 2026-11-03 — 任务中心直接清理范围按钮

- 用户授权：在任务中心工具栏直接提供终态、未开始、全部任务清理入口，不要求先切换筛选页面。
- 处理：新增“清除终态任务”“清除未开始任务”“清除所有任务”；清理请求忽略当前状态/类型筛选，按按钮语义处理全局任务。
- 边界：终态包含完成、部分错误、失败、无结果、阻塞和已取消；未开始包含 Pending、Retrying、PreviewReady；正在执行/暂停中或存在文件恢复、资源保护依赖的任务保留。清除所有为两类并集，不遗留已取消记录。
- 验证：Bridge 构建、Web 构建通过；新增清除所有任务回归测试通过；未构建安装包或部署 NAS。

## 2026-11-03 — 一键暂停排队任务

- 用户授权：任务中心增加“暂停排队任务”按钮。
- 处理：仅将可暂停类型的 Pending/Retrying 任务改为 Paused；已执行中的任务不打断，预演任务不处理。
- 验证：前端和 Bridge 构建通过；未构建安装包或部署 NAS。

## 2026-11-03 — 同步完成后复用已有截图封面

- **用户授权与范围：** 用户明确要求将封面生成设置放到 FFmpeg 截图工具下方；同步扫描结束后不自动创建截图或备用封面任务，只在没有正式海报时查询已有截图并选择一张；没有截图则跳过。
- **处理：** 新增已有截图选择流程，按主图优先、最新记录优先并跳过不存在的文件，复用现有展示图生成逻辑；移除同步兜底的 Screenshot 入队；关闭 GeneratedCover 后台自动入队、恢复和领取，旧排队任务不会在服务启动后自行执行；设置页移除后台自动生成、检查范围和后台并发数，只保留“同步后复用已有截图”开关并兼容旧设置字段。
- **数据保护：** 不删除原始截图、正式 Poster、视频、NFO 或数据库历史记录；展示图仍写入既有 GeneratedCard/Preview 资源路径。
- **验证：** Bridge 构建通过；Web 构建通过；新增已有截图选择（存在/不存在）回归测试，图片及兜底策略专项 52/52 通过；未构建安装包、未部署 NAS。

## 2026-11-03 — 图片超时不再中断同步

- **用户授权与范围：** 用户提供 IPTD-999 日志并授权修复同步中断；仅处理图片下载超时与同步任务状态，不修改媒体库数据、数据库结构或 Provider 业务流程。
- **根因：** 2.4.8 新增图片瞬时网络重试后，最终的 `TaskCanceledException` 没有转换为图片级失败；同步流程把它误判为任务取消，导致整项同步进入“同步中断，等待继续”。同时图片沿用了 Provider 的长超时，单张图片可能等待数分钟。
- **处理：** 图片请求和响应读取增加独立的单图超时上限（按设置取 5–30 秒）；超时记录为单张图片失败并继续剩余图片；用户取消、暂停或服务停止仍保持真正的同步中断语义。
- **验证：** Bridge 串行构建通过；图片、图片失败证据和同步专项测试 154/154 通过；`git diff --check` 通过。尚未部署在线安装版。
## 2026-11-03 - METADATA-PROVIDER-LANE-SEPARATION

- **授权与范围：** 用户确认按混合方案继续修改同步并发；本轮只改源码，不构建、不部署 NAS、不修改数据库、媒体、图片或 NFO。
- **问题与根因：** 生产执行器仍固定 4 个整部影片流程，且 Composite 外层 Provider gate 会让 JavBus 补全占住全局槽位，MetaTube 无法独立提升并发；此前自适应门控未接入生产。
- **处理：** 整部流程上限提升为 20；Amane 轮询、MetaTube 缺失字段补全、JavBus 缺失字段补全、图片下载使用独立自适应 lane，来源调用完成即释放各自 lane；Composite 不再用全局 gate 包住整段多来源流程，MetaTube/JavBus 各自按 6/4 起步并独立升降至 20，失败或限流降档；Amane 轮询接入独立 lane；取消等待者可安全退出队列。
- **验证状态：** `git diff --check` 通过；按用户要求未构建，未运行全量测试，未连接或修改 NAS。需后续编译和隔离并发回归确认。
- **防复发：** 不再用单一全局 Provider 并发数代表所有来源；补全来源的失败只影响对应 lane，不阻塞已有 Amane/MetaTube 结果。
## 2026-11-03 — 2.5.1：智能分来源并发安装包

- **源码 revision：** `2a75dc04c56cfd6b4b8f4c00a59a6eeba27a177d`。
- **产物：** `artifacts/fnos-release-2.5.1/localmediamanager-images-2.5.1.tar`、`artifacts/fnos-release-2.5.1/localmediamanager-2.5.1.fpk`。
- **验证：** Bridge 编译通过；MetadataSync 专项 110/110；调度器专项 3/3；镜像 tar、FPK、Compose、三核心镜像和最终 FPK payload 发布预检通过。全量 Bridge 测试曾因旧测试进程未正常回收而中止，不能记为全量通过。
- **边界：** 未连接、上传或安装 NAS；用户需先导入镜像 tar，再上传 FPK。

## 2026-11-03 — TASK-CONTROL-RESUME-CLEANUP-HOMEPAGE-LOADING

- **用户授权与范围：** 用户要求修复暂停/中断任务无法批量继续、暂停未开始任务无法清理，以及首页错误提示后回到加载转圈；本轮只修改任务控制和首页错误状态，不修改数据库结构、媒体文件、图片、NFO、设置数据或 NAS。
- **已确认根因：** 任务清理的未开始状态集合遗漏 `Paused`；任务中心没有批量恢复入口；首页 Dashboard 请求重试开始时清空错误，错误期间页面可能重新显示加载态，且首页错误入口没有明确的重新加载操作。
- **处理：** 新增批量恢复接口，支持 `Paused` 和 `Retrying`；任务中心增加“继续暂停/中断任务”并支持分批恢复；清除未开始任务包含 `Paused`；首页保留最近一次错误直到 Dashboard 成功，并提供“重新加载”按钮。
- **验证状态：** 待运行 Bridge/Web 最小专项验证；未构建安装包、未部署 NAS。
- **防复发：** Dashboard 加载失败不得通过清空错误状态伪装为加载中；任务状态集合变更需同时更新批量动作、单任务动作和清理范围。

## 2026-11-03 — 2.5.2：任务恢复与首页错误修复安装包

- **源码 revision：** `0f53a3ce6f41a22fa74954d0e8237a250bd9427c`。
- **产物：** `artifacts/fnos-release-2.5.2/localmediamanager-images-2.5.2.tar`、`artifacts/fnos-release-2.5.2/localmediamanager-2.5.2.fpk`。
- **校验：** 镜像 tar SHA-256 `62F5827FCD130383F129257EF4B530BBD0180D214B3F0FA77A6A93D6CF2A2A9E`；FPK SHA-256 `60CED379AB15CD643A27448A3F042A870E01774D2E72E6DD71E6188CC5F4F943`；发布预检和 fnOS 媒体授权隔离回归通过。
- **边界：** 未连接、上传或安装 NAS；用户需先导入镜像 tar，再上传 FPK。

## 2026-11-03 — IMAGE-DOWNLOAD-CONCURRENCY-12-25

- **用户授权与范围：** 用户确认图片下载并发改为 12 路起步、最高 25 路；只调整图片下载自适应档位，不修改 Provider 分开调度、数据库、媒体和资源格式。
- **处理：** 图片下载 lane 使用 12/15/20/25 档位，并保留失败、超时和资源压力自动降档机制。
- **验证状态：** 待编译和并发专项验证；未构建安装包、未部署 NAS。


## 2026-11-03 — AMANE-RESOURCE-CACHE-REUSE

- **用户授权与范围：** 用户要求复用 Amane 已缓存图片；本轮只改图片下载请求路径，不读取 NAS 宿主目录、不访问 Amane 数据库、不修改媒体库数据、数据库结构、资源格式或 Amane 配置。
- **根因：** Amane 的刮削流程会把图片保存到自己的 ResourceStore，但普通 `poster_urls`/`thumb_urls` 通常仍返回外部 URL；LMM 之前直接再次请求外部地址，未利用 `/api/resources/{hash}`。
- **处理：** Amane 图片下载先按 Amane ResourceStore 的 SHA-256 前 16 位规则请求 `/api/resources/{hash}`，携带已有 Amane Bearer Token；缓存未命中、失败或未配置时自动回退原始外部 URL；落盘来源仍记录原始图片 URL。
- **验证：** Bridge 编译通过；新增 Amane 缓存命中专项测试通过；`git diff --check` 通过。ImageAssetWorkflowTests 全组在本地运行超过 30 秒未完成，未将其记为通过；未构建安装包、未连接或修改 NAS。
- **防复发：** Amane 缓存复用必须保留原始 URL 回退路径，不能直接依赖共享宿主目录或 Amane 私有数据库。

## 2026-11-03 — 2.5.3：Amane 缓存复用与影片墙卡片尺寸修复

- **用户授权与范围：** 用户确认修复影片墙卡片大小并构建安装包；同时包含此前已授权的 Amane 图片缓存复用。未连接、上传或部署 NAS。
- **处理：** 统一影片墙卡片尺寸来源，调整小/中/大档位差异，并在设置保存后通知已打开的影片墙立即重新加载显示设置。Amane 图片优先读取本地资源 API，失败回退原始 URL。
- **验证：** Web TypeScript 检查与生产构建通过；Bridge/测试项目编译通过；Amane 缓存命中专项测试通过；`git diff --check` 通过。
- **未完成项：** 尚未进行真实 NAS 安装验收。
- **产物：** `artifacts/fnos-release/localmediamanager-images-2.5.3.tar`、`artifacts/fnos-release/localmediamanager-2.5.3.fpk`。
- **校验：** 镜像 tar SHA-256 `975D62C1BF4170D9A6B228D0BA8D0829A19D0CF6296377A8E6A6E3CE7BDFBAEA`；FPK SHA-256 `06A88FBCD987950152E2EB46DEEB5D1CD9E340B147FB1D74922AC0B57899E120`；最终 revision 重建完成；发布预检通过，fnOS 媒体授权隔离回归通过。

## 2026-11-03 — IMAGE-DOWNLOAD-STALLED-TOTAL-TIMEOUT-PROGRESS

- **用户授权与范围：** 用户确认修复同步任务下载图片长时间停滞，并检查 FFmpeg 并发能力；图片阶段只改请求时限、任务进度和诊断可见性，不改媒体数据、数据库结构、资源格式或部署。
- **根因：** 图片批次阶段固定停在 48%；同一图片的 Amane 缓存请求与原图回退共用不到同一个总时限，缓存未命中或网络慢时会层层累加等待；图片下载按影片串行处理。
- **处理：** 每张图片的缓存查询、重试、回退和响应读取共享一个有界总时限；批次逐步写回已完成数量和进度，保留现有自适应图片并发上限。
- **验证：** Bridge 构建通过（0 警告、0 错误）；图片/同步专项测试 156/156 通过，其中图片资源专项 48/48，新增批次进度回归 1 项；`git diff --check` 通过。FFmpeg 截图任务当前按插件 `ThreadCount` 传入每次抽帧，旧 GeneratedCover 辅助路径仍固定单线程；本轮未扩大截图并发范围。
- **未完成项：** 未构建安装包、未部署或修改 NAS；需后续安装包构建后再做真实 fnOS 任务验收。

## 2026-11-03 — 2.5.4：同步截图提速与首页统计修复

- **用户授权与范围：** 用户要求提高同步速度和截图速度、修复首页长期显示 0，并构建安装包；只调整同步/截图执行调度与首页快照刷新，不修改数据库结构、原始媒体、图片资源格式、NAS 部署或用户数据。
- **根因：** 首页可能先返回与当前数据库修订不一致的磁盘快照，旧快照中的 0 会持续显示到下一次轮询；截图候选生成按候选逐张串行执行，FFmpeg 抽帧和人物检测耗时累加。
- **处理：** 首页检测快照修订与数据库当前修订不一致时等待一次刷新；截图候选按 FFmpeg ThreadCount 受控并行生成与分析，完成后仍按候选序号顺序执行质量过滤、去重、推荐和数据库登记；保留既有同步图片批次进度与 4 路同步默认并发。
- **验证：** Bridge 构建通过（0 错误，保留既有 5 个警告）；首页/仪表盘、同步和图片专项 235/235 通过；Web TypeScript/生产构建与发布预检待完成；未连接或修改 NAS。
- **数据保护：** 不删除、迁移、覆盖数据库、WAL/SHM、媒体、评分、收藏、标签、NFO 或既有图片。

## 2026-11-03 — 2.5.5：同步截图提速与首页统计修复正式交付版本

- **用户授权与范围：** 按用户要求为已完成的同步/截图与首页修复构建安装包；仅递增正式版本并同步发布标记，不修改数据库、媒体、图片资源、NAS 或外部服务。
- **处理：** 将版本从已占用的 2.5.4 递增为 2.5.5，保持 Web、Server、Remote Edge、FPK manifest 与 Compose 镜像 tag 一致。
- **验证状态：** 代码专项测试与 Web 构建已通过；2.5.5 镜像 tar、FPK、最终发布预检待完成；未部署 NAS。

## 2026-11-03 — SCREENSHOT-TASK-CONCURRENCY-10

- **用户授权与范围：** 用户要求先将截图任务并发调整为 10 个观察效果；只调整截图任务队列 worker 数量，不修改 FFmpeg 参数、数据库结构、媒体文件、图片格式或 NAS 配置。
- **根因：** 截图队列原先只有一个后台 worker；此前候选截图并行只发生在单个影片内部，多个影片任务仍然串行。
- **处理：** 截图任务服务启动 10 个受控 worker，并用领取锁保证每个任务只被一个 worker 领取；保留同影片媒体写入保护和任务取消/恢复流程。
- **验证状态：** Bridge 编译与截图/同步专项测试待完成；未构建新安装包、未部署 NAS。

## 2026-11-03 — 2.5.6：修复 NAS 媒体路径首页已同步统计为 0

- **用户授权与范围：** 用户要求构建并修复首页“已同步”显示 0；只修正首页统计口径并保留截图任务 10 路并发，不修改数据库结构、媒体文件、图片格式或 NAS 数据。
- **根因：** 首页兼容统计强制使用本地文件存在性检查，NAS/网络媒体路径被判定为不存在，导致已同步数量显示 0。
- **处理：** 首页完成数改用同一份元数据健康分析快照，未刮削数继续由数据库来源证据统计，待处理数按 Standard 总数扣除两者计算。
- **验证：** Bridge 编译通过；首页、健康统计、图片和同步专项测试 190/190 通过；2.5.6 FPK、镜像 tar 和最终发布预检已通过；未部署 NAS。

## 2026-11-04 — SCREENSHOT-PARALLEL-SETTING-SAFE-DEFAULT

- **用户授权与范围：** 用户要求因飞牛卡死收敛截图资源占用；截图不接入同步智能调度，新增截图任务并行数量设置，默认 3，范围 1–5。只改 FFmpeg 截图插件设置、截图任务领取并发和前端设置展示，不修改数据库结构、媒体文件、图片资源或 NAS 数据。
- **证据/根因：** 现有截图服务固定启动 10 个 worker，且截图任务没有读取可调并发设置；用户现场 CPU 长时间满载并报告飞牛不可用。两份 WebView 诊断只显示 Server/Gateway 返回 502，无法证明后端失败原因，但与服务不可达现象一致。
- **处理：** worker 池上限收敛为 5，领取任务时读取 `ParallelCount` 并以设置值限制实际运行任务；缺失或旧设置自动归一为 3，越界值归一到 1–5；同步 `AdaptiveMetadataScheduler` 不参与截图任务。
- **验证：** 截图设置迁移专项 1/1 通过；Bridge 构建通过（保留既有警告）；Web 类型检查/生产构建待完成；未连接或操作 NAS。
- **数据保护/回退：** 不删除、覆盖或迁移用户数据；如需回退，只需恢复本次代码提交并重启服务，设置和媒体数据保持不变。

## 2026-11-04 — SCREENSHOT-RESOURCE-EXPLOSION-257

- **用户授权与范围：** 用户要求立即生成修复飞牛卡死风险的新版本；仅收敛截图资源占用，不修改数据库结构、媒体文件或正式 NAS 数据。
- **根因：** 截图任务外层并行与任务内部按 FFmpeg 线程数并行叠加，单次同步可启动大量 FFmpeg 进程，造成 CPU/内存耗尽。
- **处理：** 每个截图任务内部改为串行候选生成，任务池上限收敛为 2，设置默认并行任务数收敛为 1，允许范围 1–2；FFmpeg 自身线程参数保留。
- **验证状态：** 定向测试 146/146 通过；Web 生产构建、Server/Edge/Gateway 镜像、合并镜像 tar 和 FPK 构建通过；未连接或操作 NAS。

## 2026-11-04 — SCREENSHOT-SETTINGS-SIMPLIFY-258

- **用户授权与范围：** 用户要求移除独立“线程数”设置，只保留截图任务并行数量；范围为默认 1、可设置 1–5。
- **处理：** FFmpeg 线程改为内部自动值；旧 JSON 中的线程字段继续兼容读取但不再写入或展示；截图候选仍按单任务串行生成，任务并行上限恢复为设置允许的 5。
- **验证状态：** 定向测试、Web 构建和新版安装包待完成；未连接或操作 NAS。

- **完成结果：** 2.5.8 安装包与三镜像离线 tar 已构建，截图设置专项 48/48、Web、FPK 内容核验通过；未连接或操作 NAS。

## 2026-11-04 — DASHBOARD-DB-COMPLETENESS-259

- **用户授权与范围：** 用户提供 2026-10-27 备份，要求核对首页数字；仅修正首页元数据统计口径，不修改媒体、数据库内容或 NAS 数据。
- **证据：** 备份数据库共有 2513 部影片、2488 部 Standard；按数据库记录核对出 1209 部完整。当前首页显示已同步 0，不能解释为真实数据缺失。
- **根因：** 首页直接使用可能滞后的健康快照，影片墙点击筛选则使用实时 SQL 条件；两套口径导致首页 0/1370 与点击后的 569/826 不一致。
- **处理：** 首页“已同步/缺少信息/未同步”改用与影片墙完全相同的实时 SQL 条件，物理文件可访问性仍按同一筛选规则判断。
- **验证状态：** Dashboard/健康统计专项 44/44 通过；新版构建待完成；未连接或操作 NAS。

## 2026-11-04 — HEALTH-CHECK-CLOSURE-260

- **用户授权与范围：** 用户要求继续完成首页改版、统一数据问题处理、健康检查调度和最终联动，并在全部验证后构建安装包；只读检查媒体库与任务状态，不删除、覆盖或修复用户媒体、数据库业务数据。
- **处理：** 新增内置“媒体库健康检查”计划及 `HealthCheckSnapshots` 持久表，默认每日 01:30 增量、周日 01:30 全量；检查项目串行执行并用进程锁防止重叠，逐项保存结果，失败保留已完成结果。统一问题页增加一键扫描、最近扫描状态和孤立资源入口；首页问题与重复影片卡片改为直达统一问题处理页；健康检查复用 SmartOrganization 单次报告，避免五类问题重复探测。
- **检查项目：** 缺失文件、孤立资源、重复影片、资料不完整、图片异常、图片/NFO 关联、影片文件、NFO 内容、数据库关联、路径、预览资源、技术信息和任务状态。
- **验证状态：** Bridge 构建通过；前端 TypeScript 检查通过；自动化调度专项 7/7 通过；完整测试、生产 Web 构建、镜像与安装包待完成。未连接或操作 NAS。
- **数据保护/回退：** 新增表只保存检查快照；失败时保留旧快照，回退代码并重启服务即可，不触碰现有媒体和业务数据。

## 2026-11-04 — 2.6.0 发布构建

- **交付：** 完成首页双栏、统一数据问题处理入口、媒体库健康检查调度与逐项持久化、一键扫描、演员头像补全链路、媒体库实时探测及截图并发安全设置的合并发布构建。
- **产物：** Server、Gateway、Remote Edge 三个核心镜像；离线镜像 tar；fnOS FPK。所有镜像与 FPK Web 使用完整 revision `c49bc1fba92349091ff33c88b7ffeb5feb654200`。
- **验证：** Web 生产构建通过；Bridge 构建通过；自动化调度专项 7/7；发布预检通过；fnOS 媒体授权回归通过（本机 Docker 模拟，非真实 fnOS 平台验收）。
- **数据保护：** 未上传、未部署、未连接 NAS；安装包不包含用户数据库、媒体、令牌或凭据。
- **补充验证：** 完整 Bridge 回归首次发现迁移断言仍固定到旧 Schema 32；已将断言更新到当前 0034，未发现产品逻辑失败。
- **迁移回归修复：** 0034 负责健康检查表但不改旧 SchemaVersion；新增 0035 只更新 SchemaVersion 到 35，避免修改已发布迁移，迁移专项 11/11 通过。

## 2026-11-04 — DOCKER-NUGET-RESTORE-STABILITY-261

- **用户授权与范围：** 用户要求继续完成 2.6.2 NAS 镜像 tar；仅调整 Server 镜像构建阶段的 NuGet restore 稳定性，不改变业务代码、运行时依赖、数据库或 NAS 数据。
- **根因：** Docker 构建中的并行 NuGet 下载在 `SQLitePCLRaw.lib.e_sqlite3 2.1.6` 等包上出现连接 EOF，导致 Server 镜像无法完成。
- **处理：** Server `docker/Dockerfile` 的 restore 增加 `--disable-parallel`，并使用已缓存的官方 SDK 依赖完成正式 Dockerfile 构建；未修改包版本或运行时镜像。
- **验证状态：** 2.6.2 Server、Remote Edge、Gateway 均构建通过；合并 tar 和 FPK 均通过发布门禁，未部署 NAS。
- **数据保护/回退：** 仅影响构建命令；回退该 Dockerfile 单行参数即可，不触碰数据库、媒体、NFO、图片或 NAS。

## 2026-11-05 — RELEASE-ARTIFACTS-262

- **交付：** 2.6.2 Server、Remote Edge、Gateway 三张 linux/amd64 镜像、合并镜像 tar 与 fnOS FPK 已按完整源码 revision 生成并通过发布门禁；未自动部署 NAS。
- **校验：** 镜像 tar、FPK SHA-256 与完整 revision 以最终发布门禁输出为准。
- **待验收：** 真实 NAS 安装、首页/影片墙性能、断线恢复与跨文件系统回收站场景仍需用户手动导入后验收。

## 2026-11-06 — HOME-PENDING-HOST-BRIDGE-264

- **用户授权与范围：** 用户要求继续排查 NAS 首页无法打开、首页状态异常和宿主通信超时；本轮只修正前端状态展示、可选 fnOS 宿主桥超时隔离及相关测试，不修改数据库、媒体文件、任务业务数据或挂载语义。
- **真机证据：** NAS 2.6.3 首页返回 3211 部影片，影片墙入口可用；健康检查完成 13/13 项且未复现 `f.Path`；任务中心切换“执行中”后显示 0 项。首页仍把后端首次统计兼容值 `pending` 原样展示，宿主可选 iframe 桥 60 秒无响应时被诊断层当作致命错误。
- **根因：** Dashboard 在首次健康统计尚未发布时保留 `analyzedAt=pending`，页面格式化函数未提供用户可读的兼容文案；fnOS `TrimApp` 宿主桥属于可选能力，缺少有界等待和非致命错误分类。
- **处理：** 首页将 `pending` 显示为“统计进行中（当前数字为实时口径）”；fnOS 目录/设置调用增加 8 秒本地超时；WebView 诊断将明确的 60 秒可选宿主桥超时记录为 `OPTIONAL_HOST_BRIDGE_TIMEOUT`，不再遮挡已正常加载的页面。健康分析任务启动调用保留，避免扫描只显示 Running 而不执行。
- **验证：** Web TypeScript 检查通过；前端专项 11/11 通过；Bridge 健康/仪表盘专项 51/51 通过（保留既有 5 个编译警告）；真实 NAS 只读验收完成首页、影片墙、健康检查和任务状态筛选。
- **数据保护/回退：** 无数据库迁移；不触碰正式数据库、WAL/SHM、媒体、NFO、图片、收藏、评分或设置。回退仅需恢复本次代码提交并重启服务；如果宿主桥确有业务需要，超时只会提示重试，不改变媒体目录授权状态。

## 2026-11-07 — MEDIA-STORAGE-PATH-COMPAT-265

- **用户授权与范围：** 用户要求修复 NAS 演员头像缺失、补全无效及已同步数量下降，并交付下一版 NAS 包；本轮只增加资源路径的只读兼容解析和相关版本同步，不迁移、覆盖或删除数据库、WAL/SHM、媒体、图片、NFO、收藏、评分、标签或任务记录。
- **真机证据：** NAS 2.6.4 有 830 位演员均显示占位头像；容器实际媒体资源挂载为 `/media-storage`，其中存在 445 个 `Actresses` 头像文件，而数据库旧记录仍指向 `/data/MediaStorage/Actresses/...`。首页实时口径为 Standard 2448、已同步 988、缺少信息 409、未同步 1051。任务中心 997 条历史任务中，阻断任务明确提示 MetaTube/JavBus 尚未完成核查，不能认定全部来源无结果。
- **根因：** ImageAsset、ActorProfile 缺失判断、维护检查与元数据健康统计直接对数据库旧路径调用 `File.Exists`；存储挂载切换后已有文件被误判缺失，导致头像 404、补全重复排队并降低已同步统计。Provider 阻断属于外部来源核查状态，不能用空结果擅自写成无结果。
- **处理：** 新增 `MediaStoragePathCompatibility`，仅当原路径不存在且路径位于旧 `MediaStorage` 目录时，按当前 `LMM_IMAGE_ROOT`/运行时媒体根解析同一相对路径；所有命中路径仅用于读取和校验，不回写数据库、不移动文件。演员头像、影片图片服务、维护检查、健康统计和演员补全目标判断统一使用该兼容层。Provider 未核查的任务继续保留阻断语义和重试入口。
- **验证状态：** 新增路径兼容单元测试 2/2 通过；Bridge 测试项目构建通过；TypeScript 与生产 Web 构建通过；版本从 2.6.4 递增至 2.6.5 并同步 Web、Tauri、Compose 与 FPK manifest。Server、Gateway、Remote Edge、合并镜像 tar 与 FPK 均通过发布预检，真实 NAS 安装验收待用户手动导入后进行。
- **数据保护/回退：** 无数据库迁移；无正式 NAS 写入。回退为恢复本次代码提交并重启服务，旧数据库路径记录和当前媒体挂载均保留。

## 2026-11-07 — HOME-DATA-ISSUE-CARDS-PREVIEW

- **用户授权与范围：** 用户要求将数据问题处理页中的“缺失文件、资料不完整、图片异常、失败任务”四项加入首页下方空白区域，并启动本地预览；本轮仅修改首页展示和静态预览，不改变统计接口、任务语义、数据库或媒体文件。
- **处理：** `HomePage` 在现有“需要处理”总览下新增“数据问题处理”区块，四张卡片复用首页已有问题快照并分别跳转到对应筛选；新增 `preview/home-dashboard.html` 用于无后端数据时的静态布局确认。
- **验证：** `pnpm exec tsc --noEmit` 通过；Vite 本地预览服务已启动于 `http://localhost:1420/`，静态预览入口为 `/preview/home-dashboard.html`。本地首页真实 API 当前返回 502，因此静态预览使用示例数字，不代表 NAS 实时数据。
- **数据保护/回退：** 无数据库迁移、无媒体或图片写入、无 NAS 部署；回退仅需移除首页区块和预览文件。

## 2026-11-07 — HOME-RECOMMENDATION-SINGLE-ROW

- **用户授权与范围：** 用户要求首页“可能喜欢”只显示一排；本轮仅调整首页推荐墙布局，不改变推荐数据、排序、影片详情或播放行为。
- **处理：** `HomePage` 推荐区域改为单行横向滚动容器，卡片禁止换行；小屏幕保持可横向浏览，桌面端继续使用现有卡片内容和宽度约束。
- **验证：** `pnpm exec tsc --noEmit` 通过；源码实时预览 `http://127.0.0.1:1427/` 热更新后确认推荐容器为 `display:flex`、`flex-wrap:nowrap`、`overflow-x:auto`，当前快照渲染 12 张推荐卡片。
- **数据保护/回退：** 无数据库迁移、无媒体或图片写入、无 NAS 部署；回退仅需恢复首页推荐容器布局。

## 2026-11-07 — HOME-RECOMMENDATION-FIT-WITHOUT-SCROLL

- **用户授权与范围：** 用户要求去掉“可能喜欢”的横向滚动条，只显示当前宽度能放下的卡片；本轮仅调整首页展示，不改变推荐数据、排序、详情或播放行为。
- **处理：** 推荐区改为按实际容器宽度和卡片最小宽度计算可见数量，仅渲染当前一排能容纳的推荐项，其余不显示；容器使用隐藏溢出，不生成滑块。
- **验证：** `pnpm exec tsc --noEmit` 通过；实时预览中移动宽度容器计算为 1 张卡片，`overflow-x:hidden` 且 `scrollWidth === clientWidth`，确认无横向滚动。
- **数据保护/回退：** 无数据库迁移、无媒体或图片写入、无 NAS 部署；回退仅需恢复推荐区渲染逻辑。

## 2026-11-07 — HOME-RECOMMENDATION-FULL-WIDTH

- **用户授权与范围：** 用户要求利用“可能喜欢”右侧空白区域；本轮仅调整首页布局，不改变推荐数据、排序、详情或播放行为。
- **处理：** 将“可能喜欢”从左侧子栏移到双栏内容之后，作为横跨整行的区块；推荐卡片继续按实际容器宽度计算，仅显示当前一排能容纳的数量，不显示滚动条。
- **验证：** `pnpm exec tsc --noEmit` 通过；实时预览热更新后确认推荐区位于“需要处理/数据问题处理”两栏之后，容器保持隐藏溢出。
- **数据保护/回退：** 无数据库迁移、无媒体或图片写入、无 NAS 部署；回退仅需恢复推荐区在左侧子栏的位置。

## 2026-11-07 — HOME-LAYOUT-BALANCED-UTILITY

- **用户授权与范围：** 用户要求移除左侧“数据问题处理”导航，并将首页左右主栏调整为 50/50，第二行“资料状态 / 数据问题处理”保持等高；本轮仅修改导航和首页布局。
- **处理：** 从 `AppShell` 左侧 utility 导航移除入口，保留路由和首页卡片跳转；首页主内容改为两行两列网格，第一行“核心总览 / 需要处理”，第二行“资料状态 / 数据问题处理”，同一行区块由网格自动拉齐高度。
- **验证：** `pnpm exec tsc --noEmit` 通过；桌面宽度 1440 的实时预览确认两列各 568.5px，第二行两个区块高度均为 242.234px；左侧导航中“数据问题处理”按钮数量为 0。
- **数据保护/回退：** 无数据库迁移、无媒体或图片写入、无 NAS 部署；回退仅需恢复导航项和首页网格布局。



## 2026-11-07 — MOVIEWALL-ROUTE-PREFETCH-AND-SETTINGS-BOUNDED-WAIT

- **用户授权与范围：** 用户要求排查页面切换持续转圈并修复；本轮只处理 Web 路由切换与影片墙首屏等待，不改变查询参数、排序、分页语义、数据库、媒体文件、图片资源或任务数据。
- **当前证据：** 本地预览中 `/api/search/advanced` 连续请求约 183–303ms；影片墙第二次切换约 0.6s，首次切换更慢，表现符合路由懒加载和设置等待叠加。
- **处理：** 导航项获得焦点或鼠标经过时预加载对应懒加载路由代码，React.lazy 复用同一模块；影片墙显示偏好请求超过 1200ms 时使用默认布局继续查询，设置返回后仍可应用用户偏好。原有布局测量和请求取消保护保留。
- **验证：** `pnpm exec tsc --noEmit` 通过；`pnpm run build:web` 通过；`git diff --check` 通过。未连接 NAS、未部署、未触碰数据库或媒体数据。
- **未完成项：** NAS 真机切换耗时仍需在用户当前安装版本上复测；若仍有长转圈，应采集实际 Gateway/Server 请求阶段日志后再区分网络或后端锁等待。



## 2026-11-07 — HOME-REMOVE-REDUNDANT-PROBLEM-CARDS

- **用户授权与范围：** 用户要求首页移除上排“问题”汇总卡片和下方“失败任务”重复卡片；本轮只调整首页展示，不删除任务记录、不改变数据问题扫描或统计接口。
- **处理：** “需要处理”保留重复影片、失败任务、孤立资源三张卡；“数据问题处理”保留缺失文件、资料不完整、图片异常三张卡，并分别改为三列铺满。
- **验证：** `pnpm exec tsc --noEmit` 与 `git diff --check` 通过；数据库、媒体文件和任务历史未写入或删除。
- **回退：** 恢复 `src/pages/HomePage.tsx` 中两张卡片及原四列布局即可。

## 2026-11-07 — SMART-ORGANIZATION-INLINE-ORPHAN-RESOURCES

- **用户授权与范围：** 用户要求将“孤立资源”详情整合到“数据问题处理”页，移除该页的失败任务卡，并让首页失败任务直接进入任务中心；本轮只调整页面路由、分类展示和组件复用，不删除任务记录、孤立资源记录、数据库或媒体文件。
- **处理：** 抽出可复用的 `OrphanResourcePanel`，在数据问题处理页用“孤立资源”替换失败任务分类卡并以内嵌方式显示扫描、筛选、预检、清理和任务进度；旧 `/orphan-resources` 路由兼容重定向到 `smart-organization?category=orphans`；数据问题页隐藏失败任务分类和问题列表，首页失败任务保持直达 `/tasks?status=attention`。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 与 `git diff --check` 通过；无数据库迁移、无媒体或图片写入、未部署 NAS。需在真实环境复核内嵌页面的扫描与清理操作。
- **回退：** 恢复 `OrphanResourcesPage` 独立路由、数据问题页的 tasks 分类及原孤立资源跳转即可，数据接口和清理保护逻辑不变。

## 2026-11-07 — SMART-ORGANIZATION-REPAIR-ACTIONS

- **用户授权与范围：** 用户要求点击问题分类后提供修复能力，并复用已有功能；本轮仅补充分类页操作入口，不重写修复服务、不改变扫描统计和数据语义。
- **处理：** 重复影片接入现有重复整理预览/合并/安全删除页；缺失文件接入影片墙筛选和媒体库缺失记录清理；资料不完整接入定向元数据补全与影片墙批量同步；图片异常保留当前逐项/批量图片修复，并增加关联已有图片/NFO入口；孤立资源继续使用内嵌的扫描、预检、清理和任务控制。
- **验证：** `pnpm exec tsc --noEmit` 与 `pnpm run build:web` 通过；`git diff --check` 修正后通过；无数据库迁移、无媒体或图片写入、未部署 NAS。
- **回退：** 移除分类操作栏即可恢复原页面展示，所有既有修复页和服务接口保持不变。

## 2026-11-07 — SMART-ORGANIZATION-INLINE-DUPLICATE-ORGANIZER

- **用户授权与范围：** 用户确认取消“打开重复整理”的二次跳转；本轮仅调整重复影片分类的页面承载方式，继续复用现有重复整理逻辑。
- **处理：** `OrganizerPage` 的重复整理视图改为可复用导出组件；在“数据问题处理 → 重复影片”分类内直接渲染原有重复分组、保留项选择、预览、用户数据合并和 Safe Delete 流程；移除该分类的跳转按钮，旧数据中心重复整理路由保留兼容。
- **验证：** `pnpm run build:web` 与 `git diff --check` 通过；未修改数据库、媒体文件、任务数据或删除保护逻辑。
- **回退：** 恢复分类页的跳转按钮并改回问题列表渲染即可，重复整理服务和旧路由不受影响。

## 2026-11-07 — SMART-ORGANIZATION-CATEGORY-VISUAL-CONSISTENCY

- **用户授权与范围：** 用户反馈分类卡点击后界面和交互不一致；本轮仅修正重复影片分类的嵌套布局，不改变分类统计或修复业务流程。
- **处理：** 重复整理组件增加内嵌模式，在数据问题页使用统一区块承载筛选、统计、扫描、选择和 Safe Delete 操作，避免再次套用完整工作区标题和外层布局；独立重复整理页继续使用原工作区模式。分类卡改为稳定选择行为，重复点击当前卡不会意外清除筛选，只通过“查看全部”清除分类。
- **验证：** `pnpm exec tsc --noEmit`、`pnpm run build:web` 与 `git diff --check` 通过；无数据库迁移、无媒体文件写入、未部署 NAS。
- **回退：** 移除内嵌模式参数即可恢复原独立工作区嵌套显示，重复整理业务接口不变。

## 2026-11-07 — DESKTOP-RELEASE-2.6.6

- **用户授权与范围：** 用户要求生成新的安装包；本次按当前源码构建 Windows x64 NSIS 桌面安装包。
- **处理：** `VERSION` 从 2.6.5 递增到合法版本 2.6.6，并通过 `tools/sync-version.ps1` 同步 Desktop、Web、Server、Compose 和 fnOS manifest 版本标记。
- **产物：** `src-tauri/target/release/bundle/nsis/Local Media Manager_2.6.6_x64-setup.exe`；SHA-256 `A9095D946BE0964CF103515AC347A91CD48EC9864D5AFF0CC34E7A9C3390B8F6`；文件版本与产品版本均为 2.6.6。
- **验证：** `pnpm tauri:build` 完成，包含 Web TypeScript、Vite、Rust Release 和 NSIS 构建；未部署 NAS，未修改数据库、媒体文件或用户设置。

## 2026-11-09 — FNOS-REMOTE-EDGE-DYNAMIC-HOST-BINDING

- **用户授权与范围：** 用户授权修复 NAS 局域网 IP 变化适配；本轮只改 Remote Edge Compose、首次证书生成选项、桌面端地址提示和发布门禁，不部署 NAS，不修改数据库、媒体文件、Token、历史记录或用户配置。
- **根因与处理：** 两份受信 Compose 的 `192.168.3.17:47931` 固定宿主绑定改为 `0.0.0.0:47931:47931`，继续使用 HTTPS、`LMM_EDGE_LAN_ONLY=1` 和 Docker 服务名上游；门禁禁止固定宿主 IPv4。首次缺证书时，`LMM_EDGE_CERTIFICATE_HOSTNAMES` 可提供逗号分隔的 DNS/IP SAN（含 IPv6），已有持久证书不自动覆盖；设置页提示优先使用稳定主机名并支持地址变更后的测试重连。
- **验证与未完成：** 两份 Compose 解析、模板字节一致性、Remote Edge 16/16、Web TypeScript/Vite 构建、Shell 语法、发布门禁动态绑定检查和隔离证书 SAN（DNS、IPv4、IPv6）均通过；只读检查发现当前 NAS `192.168.10.21:47931` 尚未可连接，源码尚未部署到现场；真实 NAS 重建、fnOS 防火墙/WAN 入口及旧证书 SAN 仍需正式部署流程验收，不能用本地验证替代。
## 2026-11-10 - MOVIEWALL-COVER-FOCUS-PREFETCH

- **用户授权与范围：** 用户确认按“导入/刮削时预计算封面焦点；影片墙直接使用已保存焦点；缺失焦点后台补算”的方案修复影片墙重复读取与首屏等待。未修改数据库结构、影片文件、图片文件或其他页面。
- **处理：** 影片墙卡片查询追加已有 `MovieCoverCropSettings` 焦点数据；前端有焦点时首帧直接使用，缺失时保留居中首帧并继续沿用批量后台补算与去重；单影片元数据刮削完成后预计算并持久化封面焦点，失败保留原有兼容行为。
- **验证：** Web 生产构建通过；Bridge 编译通过（0 errors，5 个既有 warning）；影片墙/封面裁切专项 7/7 通过。未部署 NAS，未执行数据库迁移或媒体数据操作。
- **防复发：** 影片墙接口不再为已有焦点的每张卡片发起额外 `/cover-crops` 请求；没有焦点的影片只进入后台补算路径。
## 2026-11-10 - DESKTOP-BRIDGE-DATA-ROOT-AND-2.6.8

- **用户授权与范围：** 用户要求修复桌面端连接报错，并重新提供 NAS 与桌面端安装包。核对桌面 Bridge 日志确认首次启动在数据目录尚未存在时直接创建锁文件，导致 Bridge 崩溃；未修改数据库、媒体文件或 NAS 数据。
- **处理：** Tauri 启动本地 Bridge 前以及从 Remote 切回 Local 前，先原子准备 `data`、`config`、`logs` 目录，避免首次安装或目录缺失时 `DirectoryNotFoundException`。版本按项目规则递增至 2.6.8，并同步 Web、Server、Remote Edge、Gateway、FPK 和桌面版本标记。
- **验证：** 桌面 NSIS 构建通过；安装包 SHA-256 为 `01BBEBB1A04D5EE540D6073DD0CCABF06B676455412D31557C13387D96612C27`。Server、Remote Edge、Gateway 三镜像使用同一完整 revision `9506cbdb5991a130fdfd83619d59ae430f06eefc`；镜像 tar SHA-256 为 `02E682D779C2583CB685EED38B7F803CEFB54600EC88FBEC659E53CD9FA5EAAF`；FPK 构建及 `fnos-release-preflight.ps1` 通过，FPK SHA-256 为 `CDF99882E6B8BDEEA7DD076AB4B2CF71AEECB4DB1D4566132BDEEAD9C40D929B`。源码未部署 NAS，未修改正式数据；真机安装与验收仍待用户手动导入后进行。

## 2026-11-11 - AUTOMATION-RUN-DESCRIPTIVE-LABELS

- **用户授权与范围：** 用户要求自动化执行记录使用与自动化任务设置区域一致的中文描述；仅调整设置页显示层，不改变计划、状态、调度或历史数据。
- **处理：** 执行记录现在根据计划和子调度显示“媒体库自动扫描 · 增量扫描”“元数据自动同步”等可读名称，并复用 `automationStatusLabel` 显示中文状态；未知历史键保留兼容回退。
- **验证：** `pnpm exec tsc --noEmit` 与 `pnpm run build:web` 通过；未修改数据库、任务历史或调度配置。

## 2026-11-11 - ADAPTIVE-SYNC-CONTROL-PRODUCTION-WIRING

- **用户授权与范围：** 用户要求检查并接入同步智能并发控制；本轮只调整同步执行器的并发调度接线，不改变任务语义、数据库结构、媒体文件或元数据内容。
- **根因：** `AdaptiveMetadataScheduler` 已注册并有测试入口，但生产 `MetadataSyncExecutor` 的 `adaptiveEnabled` 默认关闭，实际仍可能按固定 20 个整任务工作流运行；阶段限流虽存在，未把 Provider 近期失败、后台结果缓冲和内存压力反馈给整任务调度器。
- **处理：** 正式执行器默认启用调度器；前台 SQLite 活跃、Provider 近期失败、BackgroundBuffer 堆积和 GC 内存压力会触发降档，稳定后按 1→2→4 逐级恢复；内存或缓冲达到严重阈值时进入单任务保护。修正了启动时误把“尚未发生失败”判为 Provider 压力的问题。
- **验证：** Bridge 全量测试 965/965 通过（此前完整回归）；本轮调度专项 3/3 通过；Bridge 构建 0 errors；既有编译警告保持不变。未部署 NAS，未修改数据库或媒体数据。

## 2026-11-11 - MOVIEWALL-IMAGE-CACHE-REVALIDATION

- **用户授权与范围：** 用户授权修复 NAS 影片墙加载性能；仅调整图片响应缓存策略与前端已解析图片的会话内复用，不修改数据库、媒体文件、图片源文件、Token 生命周期或页面业务语义。
- **根因：** 图片响应原先固定返回 `public, max-age=0, must-revalidate`，导致 NAS 网关在同一短期 ticket URL 下重复重新打开和校验缩略图；SmartImage 对带 ticket 的已解析 URL 也未建立会话内复用。
- **处理：** 图片响应改为 `private, max-age=60`，不允许共享代理缓存；SmartImage 对已解析 ticket URL 建立内存复用，减少组件重挂载时的重复图片请求。
- **验证：** 待执行 Web TypeScript/Vite 构建与 Bridge 专项测试；未部署 NAS，未执行数据库、媒体库或缓存重建。
- **防复发：** 保持 ticket 短期有效，图片缓存时间不超过 ticket 安全窗口；性能诊断继续区分 ticket、网络、文件打开和解码阶段。

## 2026-11-11 - MOVIEWALL-THUMBNAIL-ORIGINAL-FALLBACK

- **用户授权与范围：** 用户明确授权补充影片墙缩略图 404 回退原始海报；仅调整卡片图片显示回退，不修改数据库、媒体文件、图片缓存或用户数据。
- **处理：** 缩略图加载失败时，复用同一影片资源地址改请求 `variant=original&source=poster`；原始海报也失败后才显示“暂无海报”。ticket 仍由现有短期凭证流程签发，不绕过鉴权。
- **验证：** 待执行 Web 类型检查、构建及影片墙请求模型测试；未部署 NAS，未执行媒体扫描或缓存重建。
- **防复发：** 每张卡片最多执行一次缩略图到原图回退，避免失败重试循环。

## 2026-11-11 - DESKTOP-DATA-ROOT-AND-LOG-PATH-2.7.0

- **用户授权与范围：** 用户确认直接修复桌面端不可用问题并重新打包；仅调整 Windows Desktop 本地数据与日志目录定位，不修改数据库结构、媒体文件、NAS 配置或用户数据内容。
- **根因：** Desktop Bridge 原先把数据目录放在 Tauri resource 目录，并把日志默认写到开发机固定路径；安装目录或资源目录缺失/不可写时，Bridge 在创建数据库保护文件前崩溃，日志出现 `DirectoryNotFoundException`。
- **处理：** 默认改用 Tauri 用户可写的 `app_local_data_dir()/数据` 与 `app_local_data_dir()/logs`；保留 `LMM_DATA_ROOT`、`LMM_LOG_ROOT` 环境变量覆盖能力，测试和已有受控运行方式兼容。版本统一递增至 2.7.0。
- **验证：** 待执行 Desktop TypeScript、Rust Release、NSIS 构建及安装包内容核验；未连接或修改 NAS，未迁移、删除或覆盖正式数据库和媒体文件。

## 2026-11-11 - DESKTOP-REMOTE-ADDRESS-PERSISTENCE-2.7.1

- **用户授权与范围：** 用户反馈修改 NAS 地址后测试仍显示 `Failed to fetch` 且桌面端继续使用旧地址；仅修正 Remote 地址保存时机，不修改 NAS、数据库、媒体文件或认证语义。
- **根因：** 设置页在 `/health` 请求成功后才调用 `saveClientRuntime`；NAS 不可达时新地址未保存，下一次启动继续读取旧 IP。
- **处理：** 测试连接前先持久化规范化的 Remote 地址；连接失败时保留该地址供后续重试，连接成功后继续执行健康检查和 Server 信息读取。
- **验证：** 待执行 Desktop TypeScript、Rust Release、NSIS 构建；未连接或修改 NAS。

## 2026-11-12 - REMOTE-EDGE-CERTIFICATE-SAN-COMPATIBILITY-2.7.2

- **用户授权与范围：** 用户要求新版 NAS 安装包内置证书变量，并保留旧 IP 兼容；仅调整 Remote Edge Compose 的证书环境变量，不删除旧证书、不修改数据库、媒体文件或其他容器配置。
- **处理：** 默认新证书同时包含 `WN-sol.local`、`192.168.10.21` 与旧地址 `192.168.3.17`，并使用 `/certs/edge-2.crt`、`/certs/edge-2.key`，避免持久卷中的旧证书阻止新证书生成；环境变量仍可由部署现场覆盖。
- **验证：** 2.7.2 三镜像、合并镜像 tar 与 FPK 已生成；镜像 tar 完整性、FPK payload、Compose、PowerShell 7 发布预检及 fnOS 媒体授权隔离回归通过；未部署 NAS。

## 2026-11-15 - MOVIEWALL-NEWEST-PAGE-SQL-SPLIT

- **用户授权与范围：** 用户授权优化 NAS `/api/videos` 默认 `newest` 排序的后端 SQL；仅调整影片墙分页查询，不修改前端、数据库结构、媒体文件、图片读取链路或业务筛选规则。
- **根因：** NAS 9,646 部影片的 `newest` PAGE SQL 在排序前同时计算完整卡片字段、聚合和相关子查询，实测 PAGE SQL 约 576–983 ms；COUNT、连接、行读取和卡片映射不是主要瓶颈。`title` 对照约 46 ms。
- **处理：** `ReadVideosPageAsync` 仅对 `newest` 先按原文件存在优先规则和 `m.Id` 顺序取得当前页 MovieId，再按原条件查询完整卡片字段，并按 MovieId 顺序重排；其他排序和 AdvancedSearch 路径保持原查询。无 MovieId 时直接返回空页并保留总数。
- **验证：** Bridge Release 构建 0 errors（保留既有 5 warnings）；`ProductReaderMovieDataTests` 与 `ProductReaderSmartSearchTests` 定向回归 89/89 通过；`git diff --check` 无内容错误。已完成 2.7.3 正式 FPK/三镜像构建与发布预检；未部署 NAS，未修改数据库或媒体数据，因此 9,646 部影片的优化后实测、EXPLAIN 对照和真机前后耗时仍待用户安装后验证。
- **防复发：** 保持原 `FilePresenceOrderSql`、筛选、搜索、offset、总数和卡片字段；两阶段逻辑不扩展到 `title/code/size/release` 等其他排序。

## 2026-11-15 - FNOS-COMPOSE-DEPENDENCY-STARTUP-2.7.4

- **用户反馈与范围：** 用户安装 2.7.3 后发现 Gateway 与 Remote Edge 未自动启动；仅调整 Compose 启动依赖和版本标记，不修改数据库、媒体文件、认证、TLS 或 Server 健康检查。
- **证据：** WebView 诊断显示首页资源正常，但 `/health`、`/api/dashboard` 等请求连续返回 HTTP 502；fnOS Docker 只读核对显示 2.7.3 三个容器随后均可运行，手动启动依赖容器后首页恢复连接。
- **根因：** Gateway/Remote Edge 使用 `depends_on: service_healthy`，Server 首次启动/数据恢复较慢时，fnOS 应用中心创建依赖容器但未及时启动；Gateway 自身已有 Bridge Token 等待，Server 就绪后可恢复代理。
- **处理：** 移除 Gateway 和 Remote Edge 对 Server 健康状态的启动阻塞，保留 Server healthcheck、各服务 `restart: unless-stopped`、Gateway Token 等待和 Remote Edge TLS/LAN_ONLY；版本递增至 2.7.4。
- **验证：** 待完成 2.7.4 三镜像、FPK、Compose/发布门禁和隔离启动回归；未修改 NAS 数据。用户安装后需验证重启/升级时三个核心容器自动运行及首页连接。

## 2026-11-15 - DELETE-CLEANUP-SIMPLIFICATION-2.7.4

- **用户授权与范围：** 用户授权统一简化删除与清理流程；修改共用 Bridge、媒体库清理、重复整理和相关删除入口，不修改数据库结构、媒体文件、评分、收藏、标签或定期自动备份机制。
- **根因：** 缺失文件清理、媒体库定义删除、标签删除及直接影片记录删除在用户确认后仍复制完整数据库；重复整理前端把必要的后端确认预检展开成 Safe Delete 技术预览并要求额外勾选，造成等待和重复确认。
- **处理：** 缺失记录继续在单次 SQLite 事务中批量删除 MediaFiles 缺失关联；移除这些交互操作的强制完整数据库备份。重复整理保留后端范围校验、保留项保护、用户资料合并和任务队列，前端改为简洁一次确认并自动提交全部未保留影片；孤立资源清理改用既有保护行和逐项收据续作，不等待完整数据库复制。
- **验证：** Bridge Debug 构建成功（0 错误，保留既有 5 警告）；Web TypeScript 与 Vite 构建成功；`git diff --check` 通过。未连接或修改真实 NAS，未执行真实删除、清理或数据库迁移。
- **未完成：** 需在隔离数据库验证缺失记录仅删除 MediaFiles 关联、重复组绝不删除 KeepMovieId 且用户状态合并保持；需在用户安装最终包后验证 NAS 30 条缺失记录清理耗时和重复任务实际执行速度。

## 2026-11-16 - AMANE-IMAGE-UPDATE-TAG

- **用户授权与范围：** 用户确认将独立 Amane 部署改为官方可更新标签，以便 fnOS/Docker 识别新镜像；仅调整 `deploy/amane-fnos-test/docker-compose.yml`，不修改 LMM 核心 Compose、数据库、媒体文件或 Amane 数据卷。
- **根因：** 独立测试 Compose 固定了 `ghcr.io/sqzw-x/amane` 的旧 digest `0.22.0`，Docker 无法通过浮动标签发现官方新镜像。官方仓库当前存在 `latest` 多架构清单。
- **处理：** 镜像引用改为 `ghcr.io/sqzw-x/amane:latest`，保留现有独立 `/data` 持久目录和端口配置。
- **验证：** `docker manifest inspect ghcr.io/sqzw-x/amane:latest` 成功，确认 amd64/arm64 清单存在；未拉取、重建或升级用户 NAS 容器。

## 2026-11-16 - DELETE-SQLITE-ACTOR-SYNC-2.7.4

- **用户授权与范围：** 用户授权修复重复删除失败、NAS 间歇性卡顿和常规同步中的演员资料开销；仅修改共用 Bridge 的删除错误处理、SQLite 连接初始化、重复删除预检和常规元数据同步，不修改数据库结构、媒体文件或演员专项补全入口。
- **根因：** 删除失败被全局异常处理中间件统一隐藏为“数据库未提交更改”，而删除保护表对同一影片只允许一个保护记录，旧失败任务残留时新重复删除计划会在提交阶段失败。异常性能诊断显示只读影片墙连接的 `PRAGMA foreign_keys=ON` 在写事务竞争时阻塞 15.870–17.100 秒，正常会话同阶段为毫秒级。常规同步在成功写入影片演员关系后仍会进入演员头像导入分支。
- **处理：** 只读 SQLite 连接不再执行会等待 schema 写锁的 `foreign_keys` 设置，保留有限 busy timeout；重复删除预览提前报告已有删除保护及对应任务状态；API 错误响应保留脱敏后的实际 SQLite/操作错误；常规影片同步移除演员头像导入，演员详细资料和头像继续由演员专项补全流程处理。
- **验证：** Bridge 构建成功（0 错误，保留既有 5 警告）；Web 构建成功；删除、重复合并、影片墙和 Amane 定向测试 44/44 通过；诊断附件已完成正常/异常对比。当前尚未在用户真实 NAS 上取得修改后的前后性能采样，因此 NAS 实测收益待安装后验证。

## 2026-11-16 - DELETE-TERMINAL-PROTECTION-TAKEOVER-2.7.5

- **用户授权与范围：** 用户要求全面简化删除和清理操作并制作正式安装包；扩展共用删除工作流，保留正在执行任务的并发保护，允许新确认操作接管失败、取消和终态遗留保护。
- **处理：** 永久删除提交前自动释放目标影片上的终态 `DeleteProtections` 与关联路径记录；发现仍执行中的旧任务时直接报告任务状态并拒绝并发删除。移除永久删除的 500 项限制，预演计划清理改为一次处理全部可丢弃记录。重复影片仍只保留一次确认、保留项校验和必要事务合并。
- **验证：** 相关 Bridge 定向测试 55/55 通过，Bridge 构建和 `git diff --check` 通过。正式 Windows/NAS 构建待本条提交完成后执行。

## 2026-11-16 - 2.7.5-RELEASE

- **交付：** Windows NSIS 安装包、NAS 三镜像合并 tar 和 FPK 均从 revision `9235f32ffcc727b443deb4bcdea5c2a2a66edf76` 构建。
- **验证：** Windows Web/Bridge/Tauri 构建成功；NAS 镜像 tar 完整性、FPK 内容/权限、Compose、版本和 fnOS 媒体授权回归全部通过。未上传或安装 NAS，未修改数据库、配置和媒体文件。

## 2026-11-16 - SIX-FUNCTION-MEDIA-IMAGE-RATING-2.7.6

- **用户授权与范围：** 用户授权处理批量删除、番号后缀标签、评分同步、影片墙显示、Amane 图片映射与图片完整性判断，并在完成后统一构建安装包。保留演员专项头像流程和现有截图流程。
- **处理：** 影片墙隐藏“已刮削”角标并放大评分控件，修正评分保存时错误覆盖收藏状态并广播用户状态更新；Amane `thumb_urls`、`fanart_urls`、`preview_urls`、`extrafanart` 接入现有图片字段并去重，完整封面/缩略图可满足背景完整性判断；番号后缀规则扩展并在影片元数据写入事务中复用或创建用户标签及分类。批量删除现有单 worker 和文件删除保护未改并发数，避免没有真实耗时证据时引入 SQLite 锁竞争。
- **验证：** Bridge 构建成功，Web TypeScript 检查成功，定向 Bridge 测试 142/142 通过。批量删除和 Amane 端到端速度未在真实 NAS 上重新测量，正式产物待本条提交后构建。

## 2026-11-16 - OPERATION-EFFICIENCY-AUDIT-DELETE-LOG-QUEUE

- **用户授权与范围：** 用户要求全面审计操作流程并整改有实测证据的高耗时步骤；本次仅调整共用 Safe Delete 工作流的逐项任务日志等待方式，不修改删除范围、保护记录、数据库结构、媒体文件、任务开始/完成日志或其他已验收流程。
- **根因：** 隔离数据库中 100 部批量删除总耗时约 3408 ms，其中逐项 `TaskLogs` 持久化约 1115 ms；50 部约 1724 ms，其中逐项日志约 667 ms。文件检查、数据库写入和备份均为 0–38 ms，说明主要等待来自逐项日志提交而非删除本身。
- **处理：** 逐项结果日志改用现有有界 `TaskLogBatchWriter` 的 `EnqueueDetachedAsync`，保持序列号和有界背压；任务开始日志与完成摘要继续等待持久化，删除事务、文件顺序、失败收据和保护机制保持不变。
- **验证：** Safe Delete/重复整理/孤立资源定向回归 73/73 通过，Bridge Debug 构建 0 errors，`git diff --check` 通过。隔离 100 部批量删除复测总耗时约 3272 ms，逐项日志等待降至约 15 ms；真实 NAS 删除耗时和前台并发体验仍待用户安装后验收。
- **防复发：** 批量操作性能报告继续区分文件、数据库、日志和队列阶段；没有实测证据时不提高文件删除并发或改动 SQLite 写入边界。

## 2026-11-16 - FIVE-FIXES-IMAGE-STATISTICS-COMPLETION

- **用户授权与范围：** 用户授权修复批量删除、详情图片、缺失文件统计、图片异常统计及数据问题页内嵌定向补全，并完成 Windows/NAS 产物构建；不修改数据库结构、真实数据库、媒体文件或直接部署 NAS。
- **根因：** 详情页资源列表和单图解析沿用健康统计的历史资源过滤，合法旧图片记录被排除；图片完整性把 Thumbnail 排除在 Fanart/背景覆盖之外；缺失文件统计混入非主视频关联和文件夹库；定向补全入口只导航到独立页面。
- **处理：** 展示链路允许有效历史图片作为回退，但同类型存在当前 Provider 图片时继续隐藏重复 LegacyFile；健康统计把 Thumbnail 作为横版背景覆盖并保留独立 Fanart 缺失判断兼容；缺失文件与清理口径限定为主视频记录并排除 Folder 库；MetadataCompletionPage 增加 embedded 模式，在数据问题页内复用原 API、Dry Run、字段、并发、导出和执行流程。
- **验证：** Web TypeScript 通过；Bridge 构建 0 errors；图片、健康统计、影片墙、删除和重复整理定向测试 165/165 通过；未在真实 NAS 上执行删除或核对 119/8111 等现场数字，需安装后验收。
- **防复发：** 展示资源过滤与健康统计过滤保持分离；图片统计必须通过统一 `ImageTypePredicate`；缺失媒体统计只使用主视频关联，页面入口优先复用现有功能组件。

## 2026-11-16 - AUDIT-FOLLOWUP-INLINE-COMPLETION-READ-STALLS

- **用户授权与范围：** 用户要求继续 2.7.7 审计整改并允许本地 commit；本轮修复内嵌定向补全入口、Folder/缺失文件统计、Legacy 图片回退，以及健康分析双跑、Dashboard 阻塞刷新、智能整理缓存、schema 探测、影片墙两阶段分页、单任务查询、生产诊断日志和轮询可见性。未改数据库 Schema，未连接或部署 NAS，未修改真实数据。
- **处理：** 数据问题页的 embedded MetadataCompletionPage 恢复 Dry Run/导出/预检/刷新操作条；统一 `NonFolderLibrary` 谓词并用于 Dashboard、MetadataOverview、Diagnostics、SmartOrganization 与库清理守卫；Legacy 图片仅在当前 Provider 无可用文件时回退，CoverResolver 将 Legacy 排到当前 Provider 之后；删除健康分析重复 `Task.Run`；Dashboard 先返回旧快照并后台刷新；智能整理对 WAL 高频写入增加 60 秒重建下限但主库时间戳变化仍立即失效；缓存正向 schema 探测；高级搜索/收藏/历史启用两阶段分页；新增单任务查询 API 供任务结果轮询使用；生产 MovieWall 诊断日志受性能开关控制；`serialPoll` 在页面隐藏时跳过网络轮询；Gateway 增加 upstream keepalive 与代理 gzip。
- **验证：** Web TypeScript 通过；`pnpm run build:web` 通过；Bridge Release 构建 0 errors；图片专项 50/50 通过；相关定向测试 200/200 通过；全量 Bridge 968/970 通过，剩余 2 项为既有 `MovieNumberExtractor` 中 `EditionSuffix` 与 `SubtitleSuffix` 对裸 `C` 的规则期望冲突，本轮未改动该规则。NAS `https://192.168.10.21:47931/health` 只读返回 2.7.7、数据库可用。
- **未完成/边界：** 未生成 2.7.8 安装包，未部署 NAS；未在真实 fnOS 容器验证 nginx keepalive/gzip；未做真实 NAS 前后耗时和 119/8111 数字复核；工作区按当前分支已本地提交，未 push。

## 2026-11-16 - 2.7.8-RELEASE

- **用户授权与范围：** 用户要求完成剩余审计整改并交付 Windows/NAS 安装产物；本轮完成随机查询、只读超时、单任务查询和版本发布，不修改 Schema，不部署 NAS，不 push。
- **发布源码 revision：** `d7984e6894f88859130d3b74523a32b978dd45db`。
- **产物：** Windows `src-tauri/target/release/bundle/nsis/Local Media Manager_2.7.8_x64-setup.exe` SHA-256 `7090A3086DCC990E6649E44E210CACB4D624C7F0F13AF7FFD476B8957F806ABE`；镜像 tar `artifacts/fnos-release/localmediamanager-images-2.7.8.tar` SHA-256 `14FDCAC3287063AA38A83FA27A707FBBD9C7DE00583FD42AB418AD5F7506A24F`；FPK `artifacts/fnos-release/localmediamanager-2.7.8.fpk` SHA-256 `64301C47B1EAF6F933C69EE6E8264472ED6B2DAACF87222309F4F250D75777C1`。
- **验证：** TypeScript、Web build、Bridge Release 构建通过；Bridge 全量 970/970 通过；fnOS release preflight PASS；fnOS media authorization regression PASS；三镜像 linux/amd64、同一 revision、版本 2.7.8；本地 nginx 容器 gzip 代理实测 PASS。
- **边界：** 未连接、上传、安装或升级 NAS；真实 fnOS Smoke、119/8111 数字和删除耗时待用户验收；详情邻接、COUNT 缓存、FTS、虚拟化和完整按钮流程简化仍未完成。

## 2026-11-16 - 2.7.9-IMAGEPIPE-RELEASE

- **用户授权与范围：** 用户要求继续完成审计整改并交付安装产物；本轮基于 2.7.8 真机 performance diagnostics，只优化影片墙图片链路、批量凭证和卡图尺寸，不修改数据库结构，不部署 NAS，不 push。
- **真机证据：** 9,441 部影片会话 53.9 秒；Image.Load.IMAGE_TOTAL P50/P95 532.4/1284.0ms，IMAGE_TICKET_READY P50 72.7ms，图片请求 698、缓存命中 234；SQLite SLOW_OPERATION 主要是后台 TASK_QUEUE_WAIT，影片墙 API 本身 P50 44.4ms。
- **处理：** 卡图宽 720→400，缓存 `CardThumbnailV4`→`CardThumbnailV5`，前端卡图 URL 升 v5；新增批量 `/api/resources/movie/image-tickets`（最多 96 个）和前端 `prefetchMovieImageTickets`，每页一次批量凭证，失败回退单图凭证；保留 2.7.8 全部修复。
- **产物：** Windows `Local Media Manager_2.7.9_x64-setup.exe` SHA-256 `7BFD9F1C77DA5E73EE3B94798CC067441F889AD72C7BEF2358C6EFC39DA44EDB`；镜像 tar `localmediamanager-images-2.7.9.tar` SHA-256 `63C4193F332AA9635B5BB0A4C28B80396C042E73102742B5112613193E6A8EBB`；FPK `localmediamanager-2.7.9.fpk` SHA-256 `B5EC91EA31AF11F6F8D43DD07DC9121D8B11B86DA3ABCF285E67397933385871`。
- **验证：** TypeScript、Web build、Bridge Release 构建通过；Bridge 全量 970/970；fnOS release preflight PASS；fnOS media authorization regression PASS；三镜像 linux/amd64、同一 revision、版本 2.7.9。
- **边界：** 未连接、上传、安装或升级 NAS；需要安装后重新采集性能诊断对比图片加载；详情邻接、COUNT 缓存、FTS、虚拟化和完整按钮流程简化仍未完成。

## 2026-11-17 - METADATA-HEALTH-THUMBNAIL-KEY

- **用户授权与范围：** 用户授权继续 2.8.2 修复数据问题页与媒体目录问题；只修健康分析资源字典和页面入口，不改数据库结构、媒体文件或用户资料。
- **证据/根因：** 2.8.1 真机健康分析在“读取资源登记”阶段返回 `The given key 'Thumbnail' was not present in the dictionary.`；`MetadataHealthReader.ResourceDictionary()` 没有存储清单中可能出现的 `Thumbnail`/`GeneratedCard` 键，导致分析失败，首页完整度/已同步数字停在旧快照。
- **处理：** 补齐 `Thumbnail` 与 `GeneratedCard` 资源键，保持既有健康统计口径不变。
- **验证：** Bridge 构建 0 errors；全量 Bridge 970/970 PASS；TypeScript/Web 构建 PASS；真机健康分析待 2.8.2 安装后验证。
- **防复发：** 资源清单类型必须与资源字典键集合同步；新增存储资源类型时补回归。

## 2026-11-17 - DATA-PROBLEM-INLINE-IMAGE-REPAIR

- **用户授权与范围：** 用户要求数据问题处理页顶部卡片作为页内导航，关联图片/NFO 在下方显示，不跳转；统一 tab 语义和现有 MUI 组件。
- **处理：** 图片分类的“关联已有图片/NFO”改为页内展开面板，复用既有 Metadata Repair API；顶部分类网格增加 `tablist`/`tab` 语义。未改 Bridge API、数据库、媒体文件或原有独立页面。
- **验证：** TypeScript `tsc --noEmit` PASS；Web 构建 PASS；正式安装版 Smoke 待用户安装 2.8.2 后验收。
- **边界：** 预检/执行真实磁盘资源仍受媒体挂载和健康统计修复影响；安装后需复核。

## 2026-11-17 - FNOS-MEDIA-AUTH-LIVE-RECONCILE

- **用户授权与范围：** 用户报告 2.8.1 安装后 fnOS 访问权限路径仍在，但容器无媒体挂载，重新添加不生效；要求以后新增/删除目录自动生效，不卸载重装、不依赖人工。
- **现场证据：** 2.8.1 Server 环境为 `LMM_MEDIA_AUTHORIZED=0`、媒体挂载为空；媒体库 Offline；手工按原映射恢复 Server 后 4 个库 Online、图片接口恢复 200。真实根因尚未由 fnOS 平台事件日志确认。
- **处理：** 在 `install_callback`/`config_callback` 的 refresh 后启动既有原生查询 worker，交由既有 15 秒 worker/root status 对账路径应用授权；未新增第二套 resolver，未改 Compose 媒体语义。
- **验证：** 发布预检的 native controller 60/60 与 `FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS`（模拟官方 API + 真实 Docker）；`FNOS_PLATFORM_EVENTS=NOT_TESTED`。**2.8.2 真机目录增删自动生效尚未验收。**
- **风险：** 当前现场曾使用手工 Server 恢复；2.8.2 由应用中心接管后必须复核容器、数据与 Gateway 状态。

## 2026-11-17 - LMM-2.8.1-PERF-READ-STALL

- **用户授权与范围：** 用户授权针对 2.8.0 真实批量任务下的前台 5.88 秒阻塞做最小修复；不改媒体、数据库 schema 或业务数据。
- **证据/根因：** 2.8.0 诊断显示 `/api/videos` 单请求 5.88s，其中 `DB_CONNECTION_OPEN` 463ms、`DB_CONNECTION_PRAGMA` 5295.8ms，实际 SQL 17ms；判断为批量同步/截图并发下的连接/线程竞争。2.8.1 真机 198～1089 个 active 任务下 `/api/videos` 最大 101.5ms、search 最大 176ms、dashboard 17.3ms、libraries 74.3ms。
- **处理：** Bridge 启动设置 ThreadPool worker/IO 最小线程；`ProductReader` 只读连接 `Cache=Shared` 改为 `Private`；批量同步 Amane 远端预提交改为后台执行。
- **验证：** 2.8.1 真机压力复测通过；Bridge 970/970；TypeScript/Web/NSIS/FPK 预检 PASS。
- **待评审：** `ProductReader` 只读连接改 `Private` 与维护规则“只读连接保持 Shared”存在冲突；该例外已记录，后续不得在未复审情况下扩大改动。

## 2026-11-17 - LMM-2.8.2-RELEASE

- **用户授权与范围：** 用户要求继续修复健康分析、媒体授权实时生效、数据问题页内联操作，并按统一 UI 规范优化；不自动部署 NAS。
- **发布源码 revision：** `5682113797ab1bf3bcd8975e6dd25aebbcde7632`。
- **产物：** Windows `Local Media Manager_2.8.2_x64-setup.exe` SHA-256 `B09582CE32B1BE48FE2AB2641016D9030BFD505050A0C1A71F28A96B8D9ABE76`；镜像 tar `localmediamanager-images-2.8.2.tar` SHA-256 `24BEB8FB57A4AE0982CAAF53565CA5C8EE5D5C95C385F51477D31F936996159A`；FPK `localmediamanager-2.8.2.fpk` SHA-256 `BBBBD2DE690E3CF8B21F169916A78518F3A4404D18EF7F07CF1300FE521A939F`。
- **验证：** Bridge 970/970；TypeScript/Web build；三镜像 linux/amd64 同一 revision；fnOS release preflight PASS；`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- **边界：** 未安装 NAS、未升级、未 push；真实健康分析、媒体授权增删、数据问题页和图片详情仍需用户安装后验收。
## 2026-11-18 - LMM-2.8.4-WIP-DELETE-SYNC-SCREENSHOT-UI

- **用户授权与范围：** 用户要求继续优化首次审计问题，优先简化删除、同步、截图等过度防御/冗长流程，改善功能易用性；不改数据库结构、媒体文件或用户数据，不在用户睡眠期间安装正式 NAS。
- **DEL-REUSE-PREVIEW：** 非永久删除的 Execute 原先会重新执行一次完整 Preview（逐影片/文件检查）。现按确认令牌缓存 Preview，并校验 mode、movieIds、DeleteDatabaseInfo、PreserveMovies；永久删除仍使用原有一次性随机令牌与范围校验。安全语义不变。
- **SYNC-BATCH-FACTS：** 批量同步创建原先每部影片 5 次 SELECT；现用单次 `json_each` 查询预载存在性、非标准库、主视频、已有任务和番号，再在事务内插入。任务创建语义与跳过/复用原因保持。
- **SCREENSHOT-BATCH：** 筛选截图批量创建改为一次查询已有 Screenshot 任务；截图候选的逐条 Info/Warning 日志改用既有 `EnqueueDetachedAsync` 有界批量写入，最终完成日志仍等待。
- **UI-INLINE-COMPLETION：** 数据问题页的“定向元数据补全”改为当前页内嵌 `MetadataCompletionPage embedded`，不再跳转；图片关联内嵌与顶部 tab 语义保留。
- **MEDIA-ROOT-UI：** 设置页新增“媒体目录授权”状态，显示已挂载媒体根；`/vol1/1000`、`/vol3/1000` 显示为存储空间根目录。fnOS 不允许应用自行授予文件权限，根目录仍需用户一次性授权。
- **验证：** Bridge 全量 **970/970 PASS**；TypeScript `tsc --noEmit` PASS；定向删除/同步/截图/媒体库测试 190/190、43/43 等均 PASS。
- **未完成：** 冷搜索首请求与 Dashboard 后台快照仍待低风险优化；2.8.4 未打包/未安装；当前正式环境仍是 2.8.3，新增根授权尚未应用到容器，需 2.8.4 安装回调或重新挂载。
## 2026-11-18 - LMM-2.8.4-WIP-FOLLOWUP

- **DEL-METADATA-PREVIEW：** 仅删除资料库记录（metadata 模式）的预检不再查询/stat 媒体文件、图片和 NFO；该模式不会删除文件，确认摘要和数据库删除逻辑不变，预览与提交明显减少磁盘检查。
- **DASHBOARD-CACHE-FREQUENCY：** Dashboard 的缓存文件异常盘点从每 2 分钟调整为每 10 分钟一次。该值是后台维护统计，前台 Dashboard 仍走 stale-while-revalidate；降低后台文件检查对批量任务/诊断的干扰。
- **截图/同步批量：** 已在上一 WIP 条目中记录：截图批量已有任务单查询、逐候选日志批量写入；同步批量校验单查询。
- **验证：** 删除专项 86/86 PASS；本轮修改前的 Bridge 全量 970/970 PASS；TypeScript PASS。
- **边界：** 2.8.4 仍未打包/未安装；冷搜索首请求仍待评估；正式环境仍是 2.8.3，新增媒体根尚未应用。
## 2026-11-18 - METADATA-REPAIR-THUMBNAIL-INVENTORY

- **现象：** 2.8.3 MetadataRepair 预演失败，错误 `The given key 'Thumbnail' was not present in the dictionary.`；健康分析已修但 repair 的 StorageInventory 只构造了 Poster/Fanart/Preview/Screenshot/NFO 五个键。
- **处理：** MetadataRepair 的 health inventory 改为完整键集合（Poster、Fanart、Thumbnail、GeneratedCard、Preview、Screenshot、GIF、NFO），repair planner 仍只处理原五类；根目录扫描同时写入 health inventory 对应键。
- **验证：** Bridge 构建 0 errors；MetadataRepair/Health 定向测试通过；待 2.8.4 真机预演验证。

## 2026-11-18 - DELETE-EXECUTION-PARALLEL-REVERT

- **尝试：** 对 30 部永久删除做 2 路并发，期望并行视频 unlink。
- **结果：** `BatchDeletionKeepsUnrelatedWritesAndPagingAvailable` 出现 `SQLite Error 5: database is locked`，说明整部影片流程并发会把独立写入拖入 SQLite 锁竞争。
- **处理：** 撤回并发，保留串行执行；收据写入增加互斥，避免未来任何并发收据写入丢失；记录“文件级并行不能以整影片 SQLite 事务并发放开”。
- **验证：** 删除专项 86/86 PASS。

## 2026-11-18 - TASK-HISTORY-OBSERVATION

- **现象：** 用户记得曾看到 295 条 Sync 失败，但任务中心数量少很多。
- **当前证据：** `/api/tasks/page` 当前 total=7；不存在“隐藏 295 条”的 API 记录。历史任务可能已被任务中心“清除终态任务/清除所有任务”或自动清理计划移除；任务中心默认不是隐藏，而是按分页/状态/类型筛选。
- **结论：** 历史记录不是仍在数据库中但隐藏；如需保留，需调整清理/保留策略。
## 2026-11-18 - DELETE-FSYNC-FAST-PATH

- **现象：** 30 部永久删除日志耗时约 142 秒，任务创建后 1 秒即开始，说明不是队列等待；单部 2–26 秒。
- **根因：** `SafeLocalDelete.Delete` 对每个文件执行隔离 rename、收据落盘并多次强制 `fsync`（父目录、staging、收据）；NAS 磁盘同步写入串行放大了删除耗时。
- **处理：** 保留路径身份校验、隔离 rename、数据库删除保护与恢复收据；去掉用户可见删除路径上的强制 `fsync`/`Flush(true)`，收据仍写入但不再等待磁盘同步。删除仍串行，不以整影片 SQLite 事务并发换取速度。
- **验证：** 删除专项 86/86 PASS；全量 Bridge 待本轮后台回归确认；真机删除耗时待 2.8.4 安装后复测。
## 2026-11-18 - LMM-2.8.4-RELEASE

- **发布源码 revision：** `b66af339a60da4d0a13c10b898e0f61d79614006`。
- **产物：** 镜像 tar `artifacts/fnos-release/localmediamanager-images-2.8.4.tar` SHA-256 `4C86CBB82226F0D7923CB34C1F84BC32CDDB4F18CDAA61D32EE580472D2BCB36`；FPK `localmediamanager-2.8.4.fpk` SHA-256 `2C8C372A4DE4290A6BD60571C12B620EBC72883C41F55619C5E4DDC7C1DA18DB`。
- **验证：** Bridge 970/970；TypeScript PASS；三镜像 linux/amd64 同 revision；完整 fnOS release preflight PASS；原生 media authorization regression PASS（首次后台轮询一次时序失败，单独复跑与第二次完整预检 PASS）。
- **边界：** 未上传、未安装 NAS、未 push；当前正式环境仍 2.8.3，2.8.4 的删除耗时、媒体根挂载、MetadataRepair 预演待安装后验收。
## 2026-11-18 - MEDIA-RESOURCE-CLASSIFIER-CONSOLIDATION

- **根因：** Health 与 MetadataRepair 各自维护文件名->资源类型映射，导致 `Thumbnail/GIF/GeneratedCard` 两处漂移并连续触发字典崩溃。
- **处理：** 新增 `MediaResourceTypes` 单一分类器（Repair 五类、Health 八类、ClassifyFile）；`MetadataHealthReader` 和 `MetadataRepairWorkflow` 共用该分类器，不再各自维护字符串链。
- **验证：** Bridge 构建 0 errors；MetadataRepair/Health/SafeDelete 定向 135/135 PASS。该变更未进入已构建的 2.8.4 产物，后续版本再打包。
## 2026-11-18 - LMM-2.8.5-IMAGE-COMPAT

- **问题：** 2.8.4 详情页大量图片显示“图片损坏或不可用”。现场文件/`/media-storage/<番号>/<file>`，旧 DB 路径指向 `/data/MediaStorage/Posters|Previews/...`；现有兼容层只按旧目录后缀拼接，找不到按番号分目录的新布局。
- **处理：** `MediaStoragePathCompatibility` 新增只读 per-movie layout 兜底：从 `-poster/-fanart/-thumb/-wallcrop/-preview-N/-screenshot-N/.nfo` 文件名推导番号，再查 `<root>/<code>/<file>`；不写 DB、不移动文件。新增单测。
- **验证：** 143 项定向 PASS；全量 970/971，唯一失败为已知时序型 SmartOrganizationHttpTests，单独复跑 PASS。
- **2.8.4 实机：** 9 部删除约 19 秒（旧 30 部 142 秒）；媒体根和 `/截图` 可见；MetadataRepair dry-run 不再报 Thumbnail。
- **发布：** 版本 2.8.5；待构建/预检/安装。
## 2026-11-18 - LMM-2.8.5-RELEASE

- 产物：镜像 tar SHA-256 `3AEC6C18CE4794ACFA2F059B015EC9A25720AC21FF5AC5B5BE02518B7173A4C9`；FPK SHA-256 `B1681B04E674DEC33B00DC8B5BDAD15E6AA67F7A67D007EBCD1DC9FE1A7D9C0D`。
- 三镜像 revision `d004d2ed60c6fbb0093b0cd4c4341ea577ce981b`；完整 fnOS release preflight PASS。
- 修复旧图片路径按番号分目录解析；2.8.4 已验证媒体根/截图可见、MetadataRepair dry-run 无 Thumbnail、9 部永久删除约 19 秒。
- 未安装 2.8.5、未上传、未 push；待安装后验证详情页图片。
## 2026-11-18 - LMM-2.8.6-IMAGE-NUMERIC-AND-BACKUP-RETENTION

- **图片：** 真实旧路径是 `/data/MediaStorage/Previews/START-567/01.jpg`，新版为 `/media-storage/START-567/START-567-preview-01.jpg`；解析器支持从旧目录取番号并按 preview/screenshot/poster 规则匹配新文件名，旧的可用外路径仍作为最后兜底。只读，不删文件/不改 DB。
- **备份：** `ReadRetentionCountAsync` 原误读 config 库，设置值从未生效；改为主库 AppSettings。自动备份原硬编码 14，改为统一按设置裁剪总份数。新增测试。
- **验证：** 路径/ImageAsset 53/53；备份保留 PASS；全量 972 中 970 PASS，2 个已知时序失败单跑 PASS。
- **发布：** 2.8.6 待构建/预检；未执行清空图片记录。
## 2026-11-18 - LMM-2.8.6-RELEASE

- 镜像 tar SHA-256 `DCB8E6F1C43E56DE2200BF3BEB9C1D583482E4C9248E85763E8EE48382412A0D`；FPK SHA-256 `74A542B4372D773386802F276643E8DD68AE6514695D3D133DF1A113D13C6693`。
- revision `ab08a732e74925afe428135b0282ccc434fda5a5`；完整 preflight PASS。
- 未安装 2.8.6、未 push；未清空图片数据。
## 2026-11-18 - PRODUCTION-IMAGE-LEGACY-CLEANUP

- **授权：** 用户明确要求“清数据库旧登记”“图片自己删除”。
- **备份：** `/vol1/@appdata/localmediamanager/data/data/backups/LocalMediaManager-before-image-cleanup-20261118-124628.db`（239,996,928 bytes）。
- **执行：** 停止 Server 容器 → 一次性工具只删除 `Images` 中 `FilePath LIKE '/data/MediaStorage/%'` 的旧登记，以及对应 `ImageCacheEntries`；不删/new `/media-storage` 记录、不删实际图片文件、不改 schema。
- **结果：** images_total=125,318 → deleted_images=53,289，deleted_cache_rows=1,423，images_after=72,029；`PRAGMA integrity_check=ok`；Server 已恢复 healthy，2.8.6，9,411 部影片。
- **现场：** START-567 当前图片登记 19（Poster 1/Fanart 1/Preview 17），均为 `/media-storage/START-567`；实际图片文件已由用户删除，需重新同步/下载。
- **清理：** 临时 helper 容器与 `/vol1/1000/lmm-cleanup`、上传 FPK 已删除；保留数据库备份。
## 2026-11-18 - SYNC-IMAGE-DOWNLOAD-PARALLEL

- **现象：** 同步单部影片 16 张图耗时约 2 分 41 秒；任务日志显示图片逐张串行下载，单张 2–25 秒；1421 部 Pending 预估要数小时。
- **处理：** `ImageDownloadService.DownloadCoreAsync` 改为同部影片图片最多 4 路并行；Preview 序号预计算、进度/结果并发安全、临时文件与目标路径不变。诊断模式仍强制串行，避免全局诊断状态竞争。
- **验证：** 图片/同步定向 159/159 PASS；全量 972/972 PASS。
- **发布：** 2.8.7 待构建/预检/安装；2.8.6 当前仍串行，安装 2.8.7 后才生效。
## 2026-11-18 - LMM-2.8.7-RELEASE

- 产物：镜像 tar SHA-256 `A61845CB0D323261EB54B5B26181993FB09A8F1812D5B230CF8519D49619292E`；FPK SHA-256 `754DEF1DB238FA9BC88EC2A07A4A02AC3FB104B973B259C6D146C1BFD3874A05`。
- revision `76f2bb87996b764ee3c8a6b74d10e34e5ad1e5ad`；完整 preflight PASS。
- 图片下载并行 4 路；未安装、未 push。
## 2026-11-19 - AMANE-IMAGE-PROXY-CACHE

- **实测：** 同一张 DMM 封面，Amane `/api/resources/proxy?url=...` 返回 0.04 秒；直连上游 1.59 秒，约 39 倍差异。
- **处理：** `AmaneImageCandidates` 对非 `/api/resources/` 的外部图片 URL 优先走 Amane proxy/cache，失败再回退原 URL；Amane 自身缓存的 `/api/resources/{hash}` 直接使用。Authorization 仍只发给 Amane 主机。
- **验证：** 图片相关 50/50 PASS；全量 972/972 PASS。
- **发布：** 2.8.8 待构建/预检；2.8.7 未包含代理优先。
## 2026-11-19 - LMM-2.8.8-RELEASE

- 产物：镜像 tar SHA-256 `CFA8866AF7E126D865CE50DA6AD04F44F59426D22C2A494CCA1CC494719B64BF`；FPK SHA-256 `A47F1F43589C456DD1F38FB56DF2C277BF6625F4067B951B6A6EF2CD7B8316B1`。
- revision `871818b3097828b18c5393f2602592195ccbfdc5`；完整 preflight PASS。
- Amane 图片代理缓存优先；实测单图 0.04s vs 直连 1.59s；未安装、未 push。