## 2026-11-03 — 2.5.6：修复 NAS 媒体路径首页统计与截图任务并发（已构建、未部署）

- 源码提交：`804741c6daf05e4718711b0b52745b6aec2566cc`；正式产物绑定该完整 OCI revision。
- 变更：截图任务最多 10 路并行；首页已同步数使用健康分析快照，修复 NAS/网络媒体路径显示 0。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.5.6.tar` SHA-256 `B1C843343A60D36F4D7757FF481EB663130B3853CE79E0A8766B72B3D450EF92`；`artifacts/fnos-release/localmediamanager-2.5.6.fpk` SHA-256 `FF59A1352729CC804ACEB68E9F4E134318530BEDF4573F8358E4C0E44172C086`。
- 镜像：Gateway `sha256:a53e5cc2df9eb7f07f6177a4bbd86be3a5543b739d9d9a4702eb979796b237c1`；Server `sha256:be13ecaa88583ab1b6ff0e0991a98b4f9dc9237f30f36ec3b687174c31e211c7`；Remote Edge `sha256:187362c6531946b353ec4ecc7bfcf7030310411ded9dc67fbebf4495417ea83f`。
- 验证：Bridge 编译通过；首页、健康统计、图片和同步专项 190/190；Web 构建、FPK/Compose、镜像 tar 完整性及 PowerShell 7 发布预检通过；fnOS 媒体授权回归通过，`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- NAS：未连接、未上传、未安装、未升级，未迁移或修改数据。## 2026-11-03 — 2.5.5：同步截图提速与首页统计修复（已构建、未部署）

- 源码提交：功能修复 `4c7a197`，版本同步 `2e1603c`；正式产物绑定完整 OCI revision `2e1603c460ca2a7805b8eafb9bd70fbc561dad7b`；发布记录提交 `e4dd9f7`。
- 组件：FPK/Compose 仅包含 Server、Gateway、Remote Edge 三个核心服务；版本标记统一为 2.5.5，`pull_policy: never`；Amane、MetaTube、公共代理不在包内。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.5.5.tar` SHA-256 `86A663E0A13CCAEE23CF532BC5A62F1504D79A054DD0915E237B1E3056AA37E1`；`artifacts/fnos-release/localmediamanager-2.5.5.fpk` SHA-256 `B42E0685CEA9DAD1E7FE22C6C6587D33628EFE0C676FDFDF6E13A630351B1412`。
- 镜像：Gateway `sha256:b0b7630856bf08080bf28e97413a1df1eb0fcd898d0424acf77eca2d38526c36`；Server `sha256:c98b2eac42eef122e894858da3d09d634234e0aecb800881cb464a9f96c6c03c`；Remote Edge `sha256:5c7d5738f297ddbe8ffef91af70709512d422df9f8ef34d3b6bde5dbd9d862fb`。
- 本地证据：Bridge/同步/图片专项 235/235；Web TypeScript 与生产构建通过；镜像 tar 完整性、FPK/Compose 核验、PowerShell 7 发布预检及 fnOS 媒体授权回归通过。回归结果标记 `FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- NAS：未连接、未上传、未安装、未升级，未迁移或修改数据。用户需先导入合并镜像 tar，再手动上传 FPK；真实 fnOS 安装验收待用户确认完成安装后进行。## 2026-11-02 — 2.3.8：fnOS 安装/升级机制重建（已构建、未部署）

- 源码提交：安装预检修复 `29d84be`，版本同步提交 `e66ec81`；正式产物绑定完整 OCI revision `e66ec81463897a8753644505a3966d2892c657d3`。发布记录提交为 `2cba0d7`，仅追加版本/产物记录。
- 组件：FPK/Compose 仅包含 Server、Gateway、Remote Edge；固定 2.3.8 tag，`pull_policy: never`；MetaTube、Amane、Xray、Squid、scraper-proxy 不在包内。
- 产物：`artifacts/fnos-release-2.3.8/localmediamanager-images-2.3.8.tar` SHA-256 `E4CC6097F5C3703DDB7EC63CC5BE850E2C669DE77D4245011DA7F656A47E5493`；`artifacts/fnos-release-2.3.8/localmediamanager-2.3.8.fpk` SHA-256 `D6DB45F3B1F10450440C6B0F4DEDDD9B480F8CFDF31CA271C838D79499E36626`。
- 本地证据：三镜像 linux/amd64、同一 revision；镜像 tar 完整性、FPK/Compose 核验、63 项安装预检/媒体控制器专项回归及发布预检退出码 0。媒体授权回归标记 `FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- NAS：未连接、未上传、未安装、未升级，未迁移或修改数据。真实 App Center 旧镜像保留策略、平台事件和三容器启动仍待真机确认。## 2026-11-02 — 2.3.7：网关镜像导入丢失修复（已构建、未部署）

- NAS：用户确认 2.3.x 镜像包导入后只出现 Server/Edge，nginx 缺失，2.3.6 未能安装；数据未被改动（镜像预检在动旧服务前停止）。
- 根因已确认为离线包中 nginx 的多平台 index 缺 14 个 blob（见 CHANGE_LOG「FNOS-GATEWAY-IMAGE-INCOMPLETE-INDEX」）。源码已改用自建单平台 `localmediamanager-gateway:2.3.7` 并加完整性门禁；本机已构建、预检并实测 `docker load` 三个标签均出现，待用户在 fnOS 试装。
- 临时办法（NAS 可联网时）：在 fnOS Docker 镜像仓库下载 `nginx:1.27-alpine` 后再更新 2.3.6。

## 2026-11-01 — fnOS 安装/升级源码修复（2.3.1 源码，未构建、未部署）

- 源码：`VERSION=2.3.1`（2.3.0 已在 NAS 试装失败，不可复用）。基线 HEAD `1574ed7`（2.2.2），全部修改未提交；保存点 `D:\自用软件\备份目录\本地媒体管理器\fnos-install-fix-pre-20261101\`（patch + 文件包）。
- 已改：三核心服务 Compose（单一来源、`${TRIM_PKGVAR:?}`、`pull_policy: never`）；删除 `image_update_controller.py`、`lifecycle_preflight.py`、media-template、scraper-proxy/xray-egress 目录；新增只读 `data_source_guard.py`；控制器去掉全项目 bootstrap/接管/`LMM_PERSIST_ROOT`；server-entrypoint 数据身份保护；发布门禁 `tools/fnos-release-guard.ps1` 与 `tools/fnos-released-versions.txt`；`build-lmm-runtime.ps1` 改用 `docker/runtime.Dockerfile` 并默认复用锁定层。
- 本地验证：`tools.test_fnos_media_controller` 57/57、`tools.test_fnos_data_source_guard` 8/8、shell 行尾 15 文件 PASS。PowerShell 脚本未运行（沙箱无 pwsh），未构建镜像/FPK，未执行真实 Docker 原生回归。
- NAS 现场（用户提供）：应用中心登记 2.2.2，运行 2.3.0 容器，Server 挂载 `/var/packages/localmediamanager/data:/data`，其物理目录与 `${TRIM_PKGVAR}/data` 是否一致**未确认**。新包会把 `/data` 固定为 `${TRIM_PKGVAR}/data`；若两者不是同一物理目录，只有 upgrade_init 守卫（init 能访问 Docker 时）会在改动容器前阻止升级；Server 数据身份标记要在 2.3.1 首次启动后才生效，首次切换无法由它识别。因此安装前必须在现场确认 `realpath /var/packages/localmediamanager/data` 与 `${TRIM_PKGVAR}/data` 一致。

## 2026-10-25 — Provider Cookie 跨站跳转作用域

- 本机隔离 HTTP 探针证实 .NET 默认自动重定向会把全局默认 Cookie 从 `127.0.0.1` 带到 `localhost`。当前源码发现 JavBus、DMM/JavDB 与 Minnano 演员来源使用该模式；候选已改为逐跳请求并在来源主机范围内附 Cookie，相关 handler 关闭自动重定向。新增隔离回归但用户要求暂不构建，故未运行或在 NAS 验证，不能宣称真实来源下载已修复。

## 2026-10-25 — 有番号缺图样本来源实测

- NAS 2.0.3 对 VG-422 只读查询来源：MetaTube/Amane 均 NoMatch，JavBus 在发请求前因共享 HttpClient 事后改设置的异常失败，不能认定所有插件无结果。候选源码已将可变 HttpClient 与共享 handler 分离，本轮补充“首个请求发出后第二客户端仍可设置超时”的隔离回归，尚未构建/运行或部署。来源结果与图片落盘仍待新版实测。

## 2026-10-25 — 图片异常全量番号分组

- NAS 2.0.3 全部 1207 部缺 Fanart 影片经分页与逐部详情只读核对：865 部未保存番号、342 部保存番号、0 读取错误。图片异常总数同为 1207；无番号的 865 部会被当前图片修复入口跳过，有番号的 342 部仍须核验号码与来源/下载，不等于可修复数。列表卡片显示 code 会回退为标题，不可作为持久番号依据。
- 候选源码在智能整理报告中复用一次图片扫描提供四项拆分数量（缺 Poster/Fanart、有/无番号），页面直接展示，不再额外请求健康分析；无番号条目显示此入口会跳过。未构建或安装，仍按用户要求继续排查。

## 2026-10-25 — 图片修复无番号入口核查

- NAS 2.0.3 图片异常列表前 500 项逐部只读核验，500/500 没有保存番号；当前图片修复入队 SQL 会将其跳过。候选问题详情已标明该阻碍，但尚未构建/部署。不能仅凭卡片数字推断来源网络故障；需区分入队前跳过、真正查询来源和图片落盘失败。
- 纯本地资源恢复理论上不需番号，但当前图片修复入口对无番号影片先跳过。是否放宽到受限本地恢复，应先确认未关联资源中有多少确属这些影片，避免大批无效队列；不自动猜测用户影片番号。

## 2026-10-25 — 图片异常拆分及候选页面提示

- NAS 2.0.3 健康接口只读显示缺 Poster 1120、缺 Fanart 1207、缺任一核心图片 1207；两张都缺 1120、只缺 Fanart 87。健康接口真实不完整 1286，智能整理旧版卡片 1288，不能把两种统计直接等同。安装版 #13192 双图下载失败，#13191 无可用番号；继续排查各来源实际结果。
- 当前候选 `SmartOrganizationPage` 已复用健康接口显示两种缺图数量并明确“尝试修复”，但用户仍要求暂不构建；NAS 和 Windows 2.0.3 不具备该页面变化，效果未真机验证。

## 2026-10-25 — 智能修复计数只读复核

- 同一 NAS Remote Edge 当场只读 `GET /api/smart-organization?limit=1` 返回资料不完整 1288、图片异常 1207、失败任务 5；图片分类列表前 500 项均为缺 Poster，首项同时缺 Fanart。此值与用户截图 1382/1220、此前记录的 1529/1207 均属于不同时点，不能混用作同一轮修复前后对照。
- 计数按当前仍缺的影片/图片文件，任务结束或只补齐部分字段不保证计数下降。当前候选人工 CSV 仅导入文字，图片 URL 会被拒绝，详情页上传图片可用；没有执行批量修复、构建或部署。需核对现场版本与每项来源/下载错误后再做针对性真机复测。

## 2026-10-25 — 当前源码排查与构建暂停

- 用户截图中智能整理显示“资料不完整”1382、“图片异常”1220，属于较早时点的旧安装版值。随后同一已登录 NAS 2.0.3 页面实际只读对照：首页 Standard 2485、完整 1199、缺少信息 184、未同步 1102，即真实不完整 1286；智能整理同时显示资料不完整 1529、图片异常 1207，另列失败任务 246。已部署 revision 的 `SmartOrganizationReader.AddMetadataAsync` 会额外把 Failed/Blocked/NoResult Sync 任务行计入资料卡，因此相差 243 条；当前候选源码已移除此混计但尚未安装。图片卡按影片缺少可访问 Poster/Fanart 去重。既有真机小批：离线修复关联 70 张截图但两类计数不降，定向补全 20 部使真实完整影片 +4、缺图 1211→1207。不可从较早截图的 1382/1220 推断全部无法修复。
- 已登录飞牛 Docker 页面只读核对：Server 仍运行 2.0.3，实际有专用图片/JavBus 代理与 MetaTube 服务环境变量。MetaTube 容器日志在单部图片修复 #13188 同一时间段显示内部主图接口 `/v1/images/primary/JAV321/ph-00120` HTTP 404；详情另有外部封面直链，旧源码未在主图失败后将其用于 Poster 备用。候选源码现加入失败后备用候选与隔离断言，尚未构建/测试/安装；Fanart 下载原因未证实。
- 图片请求头进一步静态核对：普通同步对混合来源批次可能把 JavBus Referer 附给 MetaTube 图片。候选源码改为按每张图片的 Provider 施加请求头；JavBus 来源图片在外部 CDN 上仍带其来源页 Referer，但 Cookie 只发送到 JavBus 主机。此前“外部图片域一律去掉 JavBus Referer”的候选修改与已确认的跨 CDN 规则冲突，已在源码与 CHANGE_LOG 中更正。隔离断言未运行，Fanart 的真实 HTTP 状态未知。
- 演员头像补全静态排查另发现：第一个可信头像 URL 下载失败后不会尝试其他已查到的头像来源，且头像导入未使用现有的受控 HTTP 跳转，来源 302 会失败。候选源码已按来源顺序继续尝试并复用逐跳限制凭据的图片请求；未构建、未在 NAS 真机验证，不能宣称缺头像已修复。
- 普通同步的图片汇总静态排查发现：Poster/Fanart 多个原地址失败但后续已有可用图片时，旧失败次数仍可能使任务显示部分完成。候选源码保留各来源失败日志，终态按核心图片最终是否可用判断；Preview/Thumbnail 告警不变。尚未构建或真机复测。
- 首页健康状态导航的前端静态排查发现：`MovieWall` 原下拉显示“全部数据”却由 URL 的健康默认值覆盖实际请求，用户改资料状态仍无法改变请求；同一路由恢复旧搜索/评分条件也可使首页计数与列表不一致。候选源码已把首页状态作为初值并让用户后续筛选生效，健康入口不复用旧附加条件；尚未构建或在真实 NAS 页面复核。
- 筛选同步数量口径静态复核：预览数是影片墙匹配影片数，提交时分为新建/复用/跳过/未创建；任务中心顶部计数为全部可见历史任务。候选页面新增持久结果对话框显示四类数量及预览漂移，`tsc --noEmit` 通过；NAS 2.0.3 仍显示旧短时提示，候选版实际入队与显示一致性待验收。
- MetaTube 图片 URL 静态排查发现解析器原先无条件去掉查询参数，可能让带签名或变体参数的封面、剧照、预览和演员头像地址失效。候选源码保留参数用于下载，图片数据库来源地址仍去参数；新增断言未运行。没有 #13188 Fanart 原始 URL/响应证据，不能称此为实际 403 根因或已在线修复。
- 智能整理现场核对：NAS 2.0.3 的“资料不完整”卡片混入历史失败 Sync 任务，当前源码已改为仅计影片；“图片异常”表示缺少可访问 Poster/Fanart 的影片，不等于离线可修图片。真实只读预检 #13183 仅有 70 张截图可安全登记、涉及 5 部，预计两张卡片均不下降；定向补全预检 #13184 有 484 部候选，但每批固定 20 部且 Provider 命中未保证。图片专用修复的跨来源继续尝试和来源凭据作用域已有源码修改，未构建、未部署或真机执行；NAS 仍为 2.0.3。
- NAS 2.0.3 旧版离线修复任务 #13183 已按预检执行：70 张截图关联成功、0 失败，截图覆盖影片 769→774；完整资料、Poster/Fanart 和“图片异常”卡片未变。仅数据库资源关联变化，图片/原始媒体文件未移动或覆盖；该会话显示可回滚。
- NAS 2.0.3 定向补全 #13184 真实执行 20 部，1 完成、5 部分、14 无结果、0 失败；完整影片 1113→1117，图片异常 1211→1207。20 项报告 CSV/Markdown 位于 `/data/reports/metadata-completion-13184-20261025-000600.*`，当前版本尚不能导入人工补录。新源码跨来源下载、统计口径及补录导入均未构建/部署，不能用旧版真机结果证明新改动通过。2026-10-25 后续只读复查：健康统计不完整 1342，旧智能整理卡片 1583，缺图 1207；补录导入源码已加保护，保持原刮削状态，隔离用例尚未运行。
- 定向补全 #13184 进一步发现 MDC-NG 路径映射未配置却对同一影片重试 3 次，并把该配置错误混入 `NoData`；源码已改为单次 `PathMappingMissing` 与明确提示，未构建。单项图片修复 #13185 因现有约 53 项 Pending Sync 未及时开始，已取消且确认 Cancelled，未写入图片；不能据此宣称图片修复来源通过或失败。
- 后续真实队列样本 #13130–13149 的创建到开始排队 P50/P95 为 41.08/42.58 分钟，实际执行 P50/P95 为 9/11 秒；20 项完成期间健康不完整 1342→1316，缺图仍 1207。新源码把来源失败且无字段贡献标 `Failed`，全部正常查询但无字段才标 `NoResult`，新增用例尚未运行；NAS 2.0.3 当前未变。
- 旧版图片专用修复在原 Sync 队列排空后以单项 #13186 真机执行：约 1 秒开始、约 4 秒后 Failed，仍缺 Fanart，缺图总数 1207 未变；任务日志没有说明来源无地址或下载原因。源码已补图片来源日志及空目标/下载关闭提示，新增隔离用例未运行。NAS 仍为 2.0.3，不能宣称图片修复已恢复。
- 原待执行 Sync 批次排空后真机只读复核：待执行/执行中均为 0，健康完整 1143→1199、不完整 1342→1286，图片异常仍 1207；旧智能整理资料卡为 1528，仍混入历史任务。上述数字不代表新源码验收。
- #13186 同番号旧版来源预览：Amane 有 Poster 和 2 张 Thumb、无 Fanart；MetaTube/JavBus 搜索无结果，MDC-NG 因路径映射缺失未完成核查。该部 Fanart 缺失尚无可安全落盘的来源，不能把缩略图自动改类；NAS 2.0.3 图片修复结果仍为 Failed。
- MDC-NG 真机状态额外核验：虽然设置启用，路径映射 0 条，`/api/plugins/mdc-ng/status` 返回 NotInstalled，服务与 API 均不可达。没有证据证明外部服务共享媒体路径；未修改 NAS 设置或安装服务，新源码提示已避免只建议添加映射。
- 当前 2.0.4 源码已增加单个定向补全会话的可填写 CSV 导出、预检和填空式文本导入候选（图片 URL 仍拒绝回导），并新增隔离测试；按用户要求没有构建、运行或安装，因此 NAS/Windows 2.0.3 仍不能使用该入口。全库缺项导出及图片/NFO 人工导入继续待处理。
- NAS 2.0.3 当前 Dry Run #13187：2485 部 Standard、1286 部不完整、398 部自动候选，另有 864 部低可信番号、22 部番号冲突、2 部多番号；本次只生成 20 部预览，未调用来源或写入。候选源码的人工 CSV 仅覆盖某个已执行 20 部会话的 `NoResult`/`Partial` 项，尚不能提供全库缺项与排除原因的导出/导入闭环；未尝试来源的项目不得标为“全部来源无结果”。来源：真机补全预览和当前源码。
- 后续候选源码已新增全库 Standard 缺项 CSV 和独立文本回填预检/执行入口，未尝试来源的项目明确标为待补全或番号待核对；无有效番号先跳过，写入仍按 MovieId/当前番号及空字段保护，单次最多 100 部，图片 URL 拒绝。按用户要求没有构建、测试运行、安装或真机写入，2.0.3 上不可用，候选行为尚待验证。来源：当前工作树源码和静态检查。
- 用户反馈桌面播放只打开播放器、部分缩略图写入 403、NFO 写入遇到 U+0003；候选源码已针对关联播放器命令参数、Amane 外部图片 Referer 及 NFO XML 非法字符做局部调整，尚未通过新安装版或 NAS 真机验收。用户随后明确要求先不要构建、继续查找问题；2.0.4 仅为当前源码版本标记，没有生成或安装 2.0.4 包。
- 2026-10-25 桌面播放后续证据：NAS 短时视频 URL 在 Windows 返回 HTTP 206/Range 1 KB；`.mp4` 默认迅雷影音关联命令带本地来源标记，桌面代码此前也将其用于远程 HTTPS URL。源码现仅在远程 URL 启动时移除该标记，本地文件参数保留。迅雷影音 UI 合成视频试验出现加载后黑屏，未能证明实际播放；用户要求暂不构建，故源码修正和真实桌面播放均待验证。来源：当前 Windows 注册表、NAS 视频请求、播放器 UI 与源码静态核对。
- 后续使用 15 秒本机合成视频复测，迅雷影音“打开 URL”实际发起 HTTP GET 并显示连续画面；此前 3 秒片段的黑屏不能证明 HTTP 不兼容。已停用临时服务及播放器；仍未验证新桌面源码对 NAS HTTPS Ticket 的实际播放，继续遵守不构建要求。来源：本机 HTTP 服务请求记录及播放器 UI。
- 用户新增要求孤立资源一次选择当前筛选的全部已确认项。源码已加入跨页全选和服务端按快照选择，保留逐项清理保护；501 条隔离用例已写但未运行。NAS 上原清理任务 #13088 保持运行，未对其执行控制或删除操作。
- NAS 仍为 2.0.3；用户确认目前影片墙加载流畅。直接 NAS 图片 Ticket 的同机顺序采样：海报 40/40 HTTP 200，P50 12.89 ms、P95 32.90 ms；演员头像 30/30 HTTP 200，P50 13.76 ms、P95 16.11 ms。该值只代表当时的已认证温缓存直连接口，不代表桌面完整首屏或后台负载验收。

## 2026-10-25 — 2.0.3 fnOS 已原位升级，真实验收进行中

- 用户亲自在飞牛页面确认“未经验证应用”提示后，应用中心从 2.0.3 更新进度进入“启用中”，最终显示 2.0.3“打开”。Docker `localmediamanager` 项目运行 7 个容器，Server 镜像标签 2.0.3；Remote Edge `https://192.168.3.17:47931/health` 返回 HTTP 200、`version=2.0.3`、主库及设置库可用。
- fnOS 应用内 Web/服务均显示 2.0.3；真实库显示 2,485 部影片、491 收藏、99 已播放。影片墙、翻页、ABF-112 详情/演员头像/剧照、任务中心和设置页可打开。清除搜索后单次约 3.4 秒出现 2,485 部计数、约 4.1 秒出现 10 张海报；翻页单次约 3.0 秒出现至少 8 张海报。这些是应用 UI 观察值，不代表图片 Ticket P50/P95。
- Windows 隔离安装项 `D:\Local Media Manager Verify-2.0.0` 已从 2.0.2 静默原位升级到 2.0.3，退出码 0，注册版本及启动 UI 均为 2.0.3。实际桌面端连接服务 2.0.3，显示同一 2,485 部/491 收藏，48 张海报页已可见；未改旧 `Local Media Manager Next` 安装项。尚未完成同页浏览器/桌面定量对照、Ticket P50/P95、后台任务并发、批量入队、设置写入与播放验收，不能宣称全面达标。
- 诊断会话 `perf-20261024T231539Z-2ff17961c0db483c803d107276dead97` 在 fnOS 实际运行期间记录 97 操作、361 条慢操作、0 错误，已关闭诊断；摘要在服务端生成，但浏览器内嵌页面的下载文件尚未取得，分段统计待读取。任务中心有一项 `STRS-145` 备用封面任务失败，日志显示 FFmpeg 60 秒超时和 EBML 错误；未修改原始媒体。
- 需核对安全契约差异：历史项目规则和 2026-09-20 记录要求媒体 bind 只读，但当前 2.0.3 容器及 `fnos/cmd/media_auth_controller.py` 渲染为 `read_only: false`。未对此执行写入测试或擅自改挂载；在确认现行文件管理业务规则前，不得把旧只读文字当作运行事实。

## 2026-10-25 — 2.0.3 fnOS 候选（镜像已导入，FPK 待确认；历史升级前状态）

- 用户要求核查旧包并重新生成 2.0.3，NAS 自行重启中。2.0.2 FPK 结构与版本检查通过，但 NAS 当前缺少其 Compose 指定的 Amane 0.22.0（仅见 0.22.1）；没有平台拉取失败日志，80% 卡住根因仍未确认。
- 本地 2.0.3 候选已生成：`artifacts/fnpack-2.0.3-candidate/localmediamanager-2.0.3.fpk`、`artifacts/fnos-release-2.0.3-candidate/localmediamanager-images-2.0.3.tar`，另备独立 `artifacts/fnos-dependencies-2.0.3-candidate/amane-0.22.0-linux-amd64.tar`；路径及 SHA-256 见 `CHANGE_LOG.md`。Linux fnpack、最终 FPK 预检、controller 46/46、隔离 Docker 授权回归与 Server tmpfs `/health` 2.0.3 通过，fnOS 真机尚未验收。
- NAS 重启后旧更新状态已结束，应用中心仍显示 2.0.1 且应用未启用；Docker Compose 项目容器数 0。升级前数据库、WAL、SHM 和设置库已复制到 NAS 应用持久目录的 `data/data/backups/pre-2.0.3-20261025`，原文件未改。用户授权继续安装后，三个候选文件已上传 NAS；Docker 本地镜像清单已核验 Amane 0.22.0、Server 2.0.3、Remote Edge 2.0.3。应用中心选择 2.0.3 FPK 后弹出“未经验证应用”的责任确认，目前停在确认页，**尚未点击同意、尚未安装 FPK、尚无真机运行验收**。
- 源码工作树仍有未提交更改，镜像 OCI revision 仅是基线 HEAD，不能证明完整候选源码版本；暂不当作正式发布。旧“更新中”事务已结束；下一步取决于飞牛当前未验证应用的责任确认，随后仍须核验升级终态与持久数据。

## 2026-10-25 — NAS 2.0.2 手动升级卡在更新中（待诊断）

- 用户报告应用中心安装进度长期停在 80%，刷新后仍显示“更新中”。本机只读访问 NAS `192.168.3.17`：5667 可连，Remote Bridge 47931 不可连。
- 飞牛 UI 实见应用中心当前版本 2.0.1、状态“更新中”；Docker 服务健康，本地 Server/Remote Edge `2.0.2` 镜像均存在，`localmediamanager` Compose 项目为“未构建、容器 0”。系统日志尚无本次升级的成功/失败终态。不能把 Docker 服务健康误报为 LMM 已恢复，也不能断言 FPK 根因。
- `${TRIM_PKGVAR}/run/fnos-upgrade-diagnostic.log` 在飞牛文件管理器显示约 2.4 GB，修改时间 00:01。用户提供的 `fnos-media-sync-status.json` 内容为 23:25 的 `synchronized`，属于旧状态。诊断日志体量可能放大失败路径的扫描耗时，但未证明是 80% 停滞的唯一原因。
- 用户将原日志复制到电脑共享 `E:\完成\121\fnos-upgrade-diagnostic.log`（2,597,584,165 字节），已只读查末尾 16 MiB：最后一个非 `INIT` 阶段为 23:25:15 的旧 `GATEWAY_RECREATE`；之后每约 30 秒只有状态 `INIT`，最后 00:01:15，没有本次升级的回调后续阶段或失败回溯。由此可将停滞范围收窄到平台调用新升级回调之前或极早阶段，仍需平台任务日志确认。
- 2.0.2 FPK 内 Compose 要求 `ghcr.io/sqzw-x/amane:0.22.0`；NAS Docker 镜像列表当前仅见 Amane `0.22.1`，而 Server/Remote Edge `2.0.2` 已存在。缺少该依赖镜像可能使平台拉取或 Compose 启动等待，但尚无本次 Docker 拉取错误记录，不能认定为唯一根因。
- 暂不重装、卸载、删除日志、清理容器或覆盖持久数据。先取得本次诊断日志末尾和平台安装终态，再确定最小恢复措施。Windows 2.0.2 用户已安装；Windows 2.0.3 仅为本地候选，未安装。NAS 2.0.2 尚未验收。

## 2026-10-19 — 1.9.1 本地发布准备

- 当前开发基线为 1.9.0，用户已要求交付下一版本；目标版本 1.9.1，已同步 VERSION、Web/package、Tauri、fnOS manifest 与 Compose tags。NAS 不部署。
- 本轮增加受保护终态任务历史隐藏能力：列表隐藏受资源保护、孤立扫描快照或文件恢复记录引用的任务，底层任务、日志、保护票据与快照保留；普通可删除终态任务沿用原有物理删除。
- 专项回归 3/3、Web production build、diff check 通过。1.9.1 Server/Edge/Amane 离线包及 FPK 构建、升级模拟和最终预检待完成。NAS 正式数据库只读核对仍未获得授权访问，不能以本地测试代替。

## 2026-10-19 — 1.9.0 release candidate status

- NAS user reported installed version as 1.8.9; target release is 1.9.0. Working tree contains the Amane provider/settings/image-auth integration and the CoverResolver Private-cache change. 1.9.0 version markers are synchronized; local release build is pending.
- NAS read-only database verification is blocked: fnOS trim-cli is available but no authorized profile session exists. Existing performance ZIP path hash matches `/data/data/LocalMediaManager.db`; this does not expose or verify the NAS database contents. Do not mark formal upgrade safe until NAS database/backup comparison is completed.
- Local database and 12 available backups passed integrity/count consistency checks, but are not the NAS dataset. Performance baseline from the provided ZIP: first page 12,493.94 ms and total/API about 17.24 s; later pages 110–134 ms. Repeated local 50-reader plus writer synthetic A/B showed Shared/Pool P95 1.26–1.70 ms and Private/Pool P95 3.68–60.37 ms, so this is not evidence of end-to-end improvement; NAS after-install measurements remain required.

## 2026-10-18 - Amane 第一阶段本地适配（尚未切换产品来源）

- 正式源码仍为 1.8.8；新增未注册 Amane 公共 API 客户端及26项测试，相关Provider专项94/94，Web构建通过。MDC-NG、MetaTube、内置刮削和正式设置未改变，没有发布新包。
- 官方Amane 0.22.0本机独立容器实测25个真实番号，返回可用资料8个，含7个历史失败/无结果候选；原来源同条件对比、人工内容误配检查未完成，不报告命中率提升。
- NAS指定SSH用户非交互认证失败；原隔离项目只读核查，无NAS项目/数据改动。用户明确要求NAS验收暂记阻塞、继续本地工作；本机测试容器结束后停止并保留独立卷，不替代NAS验收。
- 后续阶段仍需统一Settings/原位卡片替换、Provider注册、锁定资料/演员/受认证图片与远端任务ID恢复集成。详情见 docs/audits/2026-10-18-amane-api-feasibility.md；不具备正式NAS部署条件。

## 2026-10-18 - 1.8.8 本地安装包与正式源码基线归并

- 用户明确要求交付安装包，并用新版本替换正式源码目录的 1.5.8，今后在该目录开发。已完成切换：D:/自用软件/源代码目录/本地媒体管理器，分支 development/current，VERSION=1.8.8。旧构建 worktree 不再作为日常开发入口。
- 发布代码 revision：c6a7b53f537052df2a522250998f082900164705；正式源码后续交付记录提交仅修改 Markdown，不改变本包业务代码。
- 旧现场恢复备份：D:/自用软件/备份目录/本地媒体管理器/source-pre-1.8.8-20261018-6d372886。18 个已修改文件和补丁已校验保存，61 个未跟踪根条目已完整移入备份；原 Git 分支和提交历史保留，未将旧性能脏改动混入新版。
- 本地交付目录：D:/自用软件/部署安装目录/本地媒体管理器/1.8.8。Windows NSIS、FPK 与 Server/Edge 合并镜像 tar 均生成并校验；完整 SHA-256、Image ID、OCI revision、安装顺序见 docs/releases/1.8.8-local-release.md 与交付目录 RELEASE-REPORT.md。
- 正式源码专项 58/58，Web/Windows Release、FPK/tar/Compose/版本门禁、Controller 44/44、真实 Docker 媒体授权/Gateway 重连及数据保留回归 PASS；隔离 /health 返回 1.8.8，数据库可用。
- 未推送 Git/镜像，未连接、上传或安装 NAS，未自动安装 Windows；FNOS_PLATFORM_EVENTS=NOT_TESTED。NAS 旧身份冲突依然保留必要恢复依据，不得将本地产物通过当作正式故障恢复验收。

## 2026-10-13 - 1.7.8 只读 busy_timeout 750 修复版（本地构建，待用户安装验收）

- 范围：仅 SQLite 只读连接 busy_timeout 1500→750（`PERF-178-READONLY-BUSY-TIMEOUT-WHOLE-SECOND`）及版本同步；源码分支 `release/1.7.8-readonly-busy-timeout`，基于 1.7.7 同等内容 `71ee383`。
- 本地证据：Linux 定向测试 9/9 PASS；隔离 Docker A/B 中 delete 模式 ≥900 ms 样本 29%→0.6%，WAL 模式无退化，HTTP 500/客户端失败均 0。
- 发布产物、完整 revision、Image ID 与 SHA-256 以交付目录 `RELEASE-REPORT.md` 为准；未上传、未安装、未连接 NAS，FNOS_PLATFORM_EVENTS=NOT_TESTED，真机 1 秒周期延迟是否消失待用户验收。

## 2026-10-11 - 1.7.1 fnOS WebView 启动故障修复版本地验证完成

- 修复提交：`7a02fd902ff0591e438c2032ecfb2de6b31c0135`。修复焦点为 fnOS WebView 稳定入口缓存策略、升级版本化启动 URL、缺失哈希资源返回 404，以及 FPK 内 Web manifest/动态资源完整性门禁。
- 诊断结论：1.7.0 现场服务端版本为 1.7.0，而 WebView 实际仍运行 1.6.9 旧 bundle；旧 LibrariesPage chunk 加载失败并导致 React 根节点未挂载。原始 ZIP 没有该请求的 HTTP status/response headers，无法进一步断定是 WebView 缓存还是安装静态目录残留。Dashboard 202 为首页快照未就绪，诊断窗 errorCount 为 0；原首页已有有限重试和失败提示，本轮未改 Dashboard 业务。
- 1.7.1 FPK：`D:\自用软件\构建目录\lmm-1.6.9-nas-performance-tail\artifacts\fnos-release\localmediamanager-1.7.1.fpk`，SHA-256 `222786E0BBFB1C3AF1C622F4A8F992462597B4F2CEA63F1C2D941FE8D121EE45`。镜像 tar：`D:\自用软件\构建目录\lmm-1.6.9-nas-performance-tail\artifacts\fnos-release\localmediamanager-images-1.7.1.tar`，SHA-256 `925DFA88A6B6F873ACF77CA7049E41F259458080F3AF59DFB9CE5316A25BFB7B`。
- Server Image ID `sha256:8cbbfb52a23af7742a04cd9937ebefbe422697b4aadabc9a2cfdd31e8c7d8dc9`，Remote Edge Image ID `sha256:c778e0dd446a426a345d0aa154eebdffab6c691a67103f37014c45026d4d0a24`；两者 OCI revision 与修复提交一致。FPK index revision、运行时 `/health` version 与 Performance Diagnostics `runtime-info.json` 的 version/buildRevision 均为 `1.7.1` / 修复提交 SHA。
- 发布预检、FPK 静态资源图（53 个 JS、无缺失相对导入）、Nginx 隔离 smoke（HTML/bootstrap no-store、hash 资源 immutable、旧 chunk 404）、fnOS media authorization regression 及 Server health/runtime revision smoke 均通过。生产 NAS 未连接；fnOS 真机图标启动、WebView 缓存清除及全部导航验收仍待用户手动原地升级后确认。
- 安装/恢复：先导入配套镜像 tar，再原地升级 FPK；关闭旧 WebView 并从更新后的 fnOS 图标重新打开。恢复时使用匹配版本的镜像 tar 与 FPK 原地回退；不卸载应用、不清理或重建 `/data`、数据库或用户资料。

## 2026-10-18 - 1.8.5 同步积压修复本地 fnOS 交付就绪

- 发布代码 revision：`c37ef1f4a12e77875979b7ed8f6571aa5c2e19c2`；此前同步任务修复提交为 `9fd2839b60513710f3bebdfe164ba6e5c9839e91`，随后只修复了最终 FPK 懒加载分页 bundle 的发布预检定位，并在新 SHA 下重建镜像和 FPK。
- Server 镜像 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:1.8.5`：Image ID `sha256:b0cc300f67237133ee7dd874c17ccdd38a0969ce38ef3ad88279225e83db9893`；Remote Edge 镜像 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:1.8.5`：Image ID `sha256:8918f4003d6408cc624148284c14effeafea7199bea7d7a29bfbeca0d06585f1`。二者均为 `linux/amd64`，OCI revision 均匹配发布代码 SHA。
- 合并镜像 tar：`artifacts/fnos-release-1.8.5/localmediamanager-images-1.8.5.tar`，267,129,344 bytes，SHA-256 `548AEC22BDD84D01FFCEDFB5476C043B78874164A99DEF16641A8A7E48B4212A`。FPK：`artifacts/fnos-release-1.8.5/localmediamanager-1.8.5.fpk`，407,532 bytes，SHA-256 `C2C0B4F75478AA4A4967ECD4AD2F85FA3DAF6C1B9FF4EF6DB788043C3F62C607`。两份文件已复制到用户桌面 `LMM-fnOS-1.8.5`，并核对 SHA-256 一致。
- 验证：Bridge 767/767、Web 17/17；fnOS 原生控制器 44/44；完整 release preflight PASS，包括最终 FPK Web 分页代码分包检查、原生文件权限、Compose、tar 内容及本地真实 Docker 授权挂载/API 生命周期回归。`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- NAS 状态：未连接、未上传、未安装。建议用户先在 fnOS Docker 导入镜像 tar，再在应用中心上传 FPK；正式任务记录和媒体数据未清理或批量改写。仅本地手动升级包已就绪，真机验收仍待用户执行。

## 2026-09-28 - 1.4.8 影片墙初始化死锁修复正式本地交付（待用户升级验收）

- 用户提供 1.4.7 真机证据确认初始测量未挂载；本轮按授权只修 loading/测量/查询循环依赖，不连接 NAS、不导入或安装。下方 1.4.7“根因未确认”是此前状态，已被本轮现场证据与旧构建复现取代。
- 最终 HEAD / RELEASE_GIT_SHA：4cd33b318d8791a48361fa8a26e157d5082b375a；全新 release worktree D:\自用软件\构建目录\lmm-release-1.4.8 干净。只改三处前端测量挂载代码，临时 MovieWallDiagnostic 已移除，API/Migration/SQLite/持久化挂载不变；主开发树既有修改保留。
- Server Image ID：sha256:05404c3824c0be92986be3f46108f2dbddd9b0512f0d89a252461f29e79118f0；Edge Image ID：sha256:5e5b82dbc0e2963d73e2c32ea53e833c703bbae3573fa0b906f63063112c71f2；均 :1.4.8、linux/amd64，OCI revision 同最终 SHA。
- 交付目录 D:\自用软件\部署安装目录\本地媒体管理器\1.4.8。localmediamanager-1.4.8.fpk：368285 bytes，SHA256 2C501C53DDCD1EE413E96709BF083D23C83D83095B1EC69004EF0C9510B2072F；localmediamanager-images-1.4.8.tar：269630976 bytes，SHA256 B38D9E7618A1C07A26CE8E393912298BF072BC79B1AB1363AB1928E01AFA41A0。完整报告在同目录 RELEASE-REPORT.md。
- 本地 Bridge 664/664、SQLite diagnostics 4/4、Web 30/30、Edge 7/7、Controller 44/44、Shell LF 17/17、TypeScript/双 Web build、Compose、/health 200/version=1.4.8、service_healthy、实际 Docker 挂载/API/代理重连及最终 FPK/tar preflight PASS。fnOS JS index-B3R2nuq2.js 与本轮构建一致、无旧 chunk/临时日志。
- 两分辨率 1600×900/2560×1440 使用不可变 2383 条内存 fixture，通过真实浏览器首屏、封面、各 5 次进出、刷新、搜索/排序/FilterBar/媒体库/详情返回；首测容量 14/48。先保留日志确认完整测量→查询链，再移除日志并重跑最终 bundle，错误与临时日志均 0。
- 用户先导入配套 tar，再原地升级 FPK，不卸载、不删除数据。按现有升级脚本和持久化挂载设计，不应覆盖用户数据。FNOS_PLATFORM_EVENTS=NOT_TESTED，真实 2383 部影片及用户资料升级保留尚待真机验收。date-format 8192、metadata rollback、Dashboard 慢问题本轮未处理。未 Push，旧正式包/镜像和 volumes 保留。

## 2026-09-28 - 1.4.7 影片墙临时诊断版本地文件已生成（待用户安装）

- 用户现场运行版本为 1.4.6，影片墙进入 #/media 后尚未发首次查询；本轮只生成临时诊断版，不修业务。未连接或操作 NAS，不能据此更新真机已安装版本。
- 诊断 HEAD / RELEASE_GIT_SHA：c7be3afe686e276fe220ed56e29b92f866901cd2；基线 52ea82fb691366db2407f100a72acbfaff522cc0。发布 worktree D:\自用软件\构建目录\lmm-1.4.7-moviewall-diagnostic 干净；主开发树既有修改保留。
- Server Image ID：sha256:2f9c3dd41ca96182df20e0d2667896377b19e363ec7a586132a88e9c7c046ae8；Remote Edge Image ID：sha256:45964cd10d151625609801026de3b45c8e28f50437621f2bdccb5eaf322422b9；均 linux/amd64、:1.4.7、OCI revision 与诊断 SHA 一致。
- FPK：D:\自用软件\部署安装目录\本地媒体管理器\1.4.7-MovieWall-Diagnostic\LocalMediaManager-1.4.7-MovieWall-Diagnostic.fpk，369136 bytes，SHA256 E7C7DE35638F6D566B209572D110258B50326C7794D08203C48D0BD83F1E4678。配套同目录 localmediamanager-images-1.4.7.tar，269645312 bytes，SHA256 7FCD0BDF27D85514A83A3B55C5F014073B9746EAA5B265D0CDD0D0EE87B26C56。
- 本地 Bridge 664/664、SQLite diagnostics 4/4、Web 29/29、Remote Edge 7/7、Controller 44/44、Shell LF 17/17、Build/TypeScript/Compose、/health 200/version=1.4.7、service_healthy、原生 Docker 集成和最终 FPK/tar preflight PASS。fnOS Web index-Bc78tw7R.js 包含 MovieWallDiagnostic，并与本轮构建一致。FNOS_PLATFORM_EVENTS=NOT_TESTED。
- 用户自行先导入配套 tar，再在应用中心原地升级 FPK；按现有升级脚本和持久化挂载设计，不应覆盖用户数据。Console Info + Preserve log 过滤 MovieWallDiagnostic，清空后点击一次影片墙，导出完整日志与关键对象。诊断不会自动进入性能 ZIP。
- 1.4.7 只用于本轮诊断；后续正式修复使用 1.4.8。NAS 安装和用户资料验收尚未执行，影片墙根因未最终确认；date-format 8192、metadata rollback 与 Dashboard 慢问题本轮未处理。

## 2026-09-25 - 1.4.6 SQLite 单变量修复候选（未交付）

- 用户提供的 1.4.5 真机分段摘要确认六个慢 `cover-resolver` ReadOnly 连接在同一时间窗恢复：五个阻塞在 `OpenAsync` 约 8.788～9.733 秒，一个阻塞在 PRAGMA 约 9.733 秒；这定位到连接/配置层，但未证明 Shared Cache 是唯一根因。浏览器同源排队仅作为现象记录，不改 HTTP/Gateway。
- 隔离 clean 候选 revision `7876e81402837db93ea02b989ceb406bf5917605`（`release/1.4.6-sqlite-candidate`）：CoverResolver 仅 Shared→Private，ReadOnly 与 Pooling=true 保持；Dashboard 连接增加分段诊断；诊断启动只读查询 journal_mode；Smart Organization 500 仅补异常类型/阶段记录，原 HTTP 行为不变。保留既有已确认修复。
- 本地 Bridge 663/663、Web 既有脚本 17/17、Remote Edge 7/7、TypeScript、Web/fnOS Web build、Compose、fnOS Controller 44/44、Shell LF 17/17、原生 Docker 授权/重连预检及 1.4.6 `/health` 200、service_healthy 通过。候选 Server/Edge 镜像均为 linux/amd64、相同完整 revision；候选 tar/FPK 已在隔离 worktree 生成并预检，**未复制到正式交付目录、未上传或安装 NAS**。
- **未满足交付门禁：** `SQLITE_WRITE_TX_BEGIN/END` 当前只覆盖既有 `SqliteLockDiagnostics.Begin` 作用域，未覆盖源码中全部明确 writer transaction。用户要求的“所有明确 writer transaction”尚未实现，因此 1.4.6 候选不可交付。1.4.5 原始事件未随本轮提供，NAS 实际 `journal_mode` 与那次 Smart Organization 500 的异常类型/根因均无法从摘要确认；不可用本地模式或猜测代替。下一步须补全事务阶段和回归，再从最终 clean revision 重建产物。

## 2026-09-24 - 1.4.5 真机回归诊断测试版已生成（待 NAS 采样）

- 本地发行源码为 `c13b8e445dd932cdca176f9253300c45d96192e5`，保存在 `release/1.4.5-regression-diagnostics`；正式源码工作树原有无关改动未覆盖。NAS 仍运行 1.4.4，未连接、上传或安装。
- 合并镜像 tar：`artifacts/fnos-release-1.4.5/localmediamanager-images-1.4.5.tar`，SHA-256 `2DFC4E338D88FC4BE697B088D3D8949A73C639B4F4642264AA84F58865D4E284`，266,859,520 bytes。FPK：`artifacts/fnos-release-1.4.5/localmediamanager-1.4.5.fpk`，SHA-256 `9C6BCC495B1CBB4F7AF41A600D98BCB4FD6EC872AB4C5DCF3F6FE2969510D0BB`，368,243 bytes。
- Server Image ID `sha256:05ecd929fa46e0177d311b8ee7a06a5bb8187f8bdbd53871f174332ae17842cc`，Remote Edge Image ID `sha256:3ced0abae1ee239062a3b890451fe9fa17850afb36f625fa472891372ba96282`；均为 linux/amd64、1.4.5 tag、同一完整 OCI revision。
- 本地隔离 `lmm-test`：`/health` HTTP 200，返回 1.4.5、databaseAvailable=true；Compose `service_healthy` 后 Gateway 启动。正式预检的镜像/tar/FPK payload、Compose、原生权限、44 项控制器及真实 Docker 媒体授权/重连回归通过；`FNOS_PLATFORM_EVENTS=NOT_TESTED`。Bridge 662/662、Web 29/29、Remote Edge 7/7、Shell LF 17/17 通过。测试 Compose 已停止，现有测试 volumes 保留。
- ReadOnly `IMAGE_DB_OPEN` 7–9 秒真机等待是已证实事实，但旧日志无法在驱动 open 与配置 PRAGMA 间唯一定位。1.4.5 仅增加分段诊断，未改 SQLite 连接策略或业务超时。用户手动导入 tar、上传 FPK 后须重新采集真机日志；本地通过不代表 NAS 性能问题已修复。

## 2026-09-24 - 1.4.5 真机回归诊断测试版此前准备状态

- NAS 当前正式运行版本仍为 `1.4.4`；源码 `VERSION` 已按用户要求递增一次为 `1.4.5` 测试版。Dashboard、Smart Organization 202 和 Actor 无图 404 的最小源码修复及隔离回归已完成，测试版尚未交付。
- ReadOnly `IMAGE_DB_OPEN` 真机 P95 7.83 秒的根因未确认。本地 50 并发 A/B 未复现；实际源码差异是 CoverResolver 从 `Shared/NoPool` 改为 `Shared/Pool`，本地后者更快。未修改连接策略。
- 本轮新增只读打开分段诊断；真机唯一根因待测试版采样。Bridge 全量 `662/662`、Web `29/29`、Controller `44/44`、Shell LF `17/17` PASS；旧演员头像导入测试先前在并行全量中偶发失败，仍需观察。clean release、FPK/tar、`/health` 与 `service_healthy` 尚未执行。用户要求不连接 NAS，未连接或改动正式数据。

## 2026-09-23 - 1.4.4 性能修复正式本地产物

- 当前正式源码 revision：`ebbf4b934cfecd21766fd94a70094fe1934aa011`；版本 `1.4.4` 已同步到 `VERSION`，Server/Remote Edge 本地镜像标签与 OCI revision 一致。
- 本轮范围：`PERFORMANCE-IMAGE-WALL-FILTER-SNAPSHOT` 修复后的正式资源构建；未连接 NAS，未修改正式数据库、媒体、图片、收藏、评分、设置或 NFO。
- 产物：`artifacts/fnos-release-1.4.4/localmediamanager-images-1.4.4.tar`，SHA-256 `06A308FABF2F9098A9D5E9F63346C794D3A9D740EDCC49B33B7ABB79C5E6CD77`，大小 `266,849,280` bytes；`artifacts/fnos-release-1.4.4/localmediamanager-1.4.4.fpk`，SHA-256 `0F646E4617B797DD7CC1BE11038E4B08F7DE1F2AB07F7BFFD1ADDEBF013B1C8E`，大小 `5,968,202` bytes。
- Server Image ID：`sha256:dd051697f63d6b335e4880718eb489824c5eded6028b07047b88af2ff9e0e0bd`；Remote Edge Image ID：`sha256:5f49cd5b65816a6e6b68ada761bc2ae0d52f5c0e253270ad1c413dbb7d208875`；均为 `linux/amd64`，OCI revision 与上述完整 SHA 一致。
- 本地验证：Bridge `657/657`、Web 回归 `29/29`、Web/fnOS Web build、fnOS Controller `44/44`、Shell LF `17/17`、主 Compose、FPK 原生权限/内容、tar 内容、真实 Docker 多根授权/重连回归全部通过；发布预检标记 `FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- 真机状态：未上传、未安装或操作 NAS；用户仍需先手动导入合并镜像 tar，再手动上传 FPK，并另行验收平台事件、重启/迁移、授权挂载、Web/Gateway 与刮削功能。# 当前状态

## 2026-09-22 - 1.4.0 scraper-proxy upstream 行尾修复正式本地产物

- 当前正式源码 revision：`a378e124aff74c343963b5e2c7827a4173517aaa`；版本 `1.4.0` 已同步到 `VERSION`、package/Tauri、fnOS manifest、三份 Compose 和可信模板。
- 本轮仅验证已授权的 `FNOS-SCRAPER-UPSTREAM-CRLF-RELEASE` 修复及正式发布资源；未修改代理规则、媒体授权、`/media`、数据库、性能诊断、播放、媒体数据或 NAS。
- 产物：`artifacts/fnos-release-1.4.0/localmediamanager-images-1.4.0.tar`，SHA-256 `84D5510F1469D5A0023A9303D8DD8C3777524A3C6A197F44A9E331B203931DA9`，大小 `266,841,088` bytes；`artifacts/fnos-release-1.4.0/localmediamanager-1.4.0.fpk`，SHA-256 `843C04FBC94D5175A08FCA21ABAD76B281763C46F4014A4023C748FEA479538D`，大小 `4,978,838` bytes。
- Server Image ID：`sha256:813c91e630b29c8924bd3f9ef421e433826d03cdd85d869c5646c0560649afe2`；Remote Edge Image ID：`sha256:fe2f8c21f2e2b084c47ccb4bcc4f8f2b8ff2391963079c3c3bfd94f863c05425`；均为 linux/amd64 且 OCI revision 与上述完整 SHA 一致。
- 本地验证：Web/fnOS Web build、TypeScript 26/26、原生 shell LF 17/17、Controller 44/44、真实 Docker 多根授权/重连回归、FPK 原生权限/内容、主 Compose、`upstream.conf` 无 CR、无内置镜像和 tar 内容门禁通过。刮削运行时专项未因缺少私有节点配置重跑；此前隔离 Xray/MetaTube 结果保留原日期。
- 真机状态：未上传、未安装或操作 NAS；用户仍需先手动导入合并镜像 tar，再上传 FPK，并另行验收平台事件、重启/迁移、授权挂载、Web/Gateway 和刮削功能。

## 2026-09-16 - 1.3.4 FNOS-SCRAPER-XRAY-EGRESS 正式发布准备

- 用户已确认进入正式验收阶段；版本按三段单数字规则由 `1.3.3` 递增为 `1.3.4`。
- 发布范围仅包含已通过 fnOS 隔离真机验证的 `MetaTube / Server → scraper-proxy → xray-egress → Japan-Tokyo` 私有刮削出口集成及其发布门禁；媒体授权、`/media`、数据库、用户数据、前端业务、播放器和影片墙保持不变。
- 本轮仅在本地生成、核验并交付同一 Git revision 的 Server/Remote Edge 合并镜像 tar 与 FPK；不上传、不安装或修改 NAS 正式项目。最终产物与门禁结果须在构建完成后补录。

## 2026-09-16 - FNOS-SCRAPER-XRAY-EGRESS-ADAPTER（源码集成完成，未发布）

- 用户批准停止 sing-box，改用私网 `xray-egress`；当前实现使用 Xray-core 26.9.9 镜像摘要 `sha256:0b86108225086a4bf831f6250c102c0d5ee162a5afa01417000c8b77d8e081d5`，不开放宿主机端口。
- 三份 Compose、Squid parent、Xray 入口脚本和专项测试使用 `xray-egress:18080`；`Japan-Tokyo` 的全部节点字段只从 `${TRIM_PKGVAR}/scraper/egress/node.yaml` 读取，敏感字段不进入源码、Git、FPK、镜像或日志。`scraper-proxy-net` 由 Compose 管理为普通 bridge，不开放 Xray/Squid/MetaTube 宿主端口。
- fnOS 隔离真机已通过：Xray Reality、Squid `FIRSTUP_PARENT` 且无 `HIER_DIRECT`、MetaTube 真实编号搜索和同链路图片请求；单一 Provider 的 HTTP 错误不影响整体成功。临时容器、网络和文件已清理。
- 本地已通过三份 Compose config、刮削 Compose 静态专项、媒体目录保护 4/4、Controller 42/42 与语法检查；媒体授权、`/media`、选择器、数据库、MainWriter/BackgroundBuffer、Remote Edge、播放器、影片墙和前端未改动。本轮不打包、不上传、不安装或重建 NAS 正式容器。

## 2026-09-11 - 1.3.1 SQLITE-FOREGROUND-PRIORITY 正式产物

- 最终发布版本为 `1.3.1`，代码、Web bundle、Server/Remote Edge 镜像和 FPK 使用同一最终提交构建；Codex 仅交付本地产物，不上传或安装 NAS。
- 合并镜像 tar 与 FPK 已完成 SHA-256、FPK 不含镜像、lifecycle 不执行 `docker load`、Compose/权限/媒体授权文件门禁；用户可手动导入镜像 tar 并上传 FPK 做真机体验验收。
- 最终提交与 OCI revision：`19972616f5ff84c2931837be2883dcd0f198ad3f`；tar：`artifacts/fnos-release-1.3.1/localmediamanager-images-1.3.1.tar`，SHA-256 `E82C2F3158D67F5CB01F2C2E4B2CB9B63A3A5D69FA633F70613FD4194CC753A7`；FPK：`artifacts/fnos-release-1.3.1/localmediamanager-1.3.1.fpk`，SHA-256 `81AEAF317B10D71BB399AAD3D8536044510972A458D49CA6F6464861321927FD`。
- 本地 Bridge 628/628、Web build 与 Web 回归 13/13 通过；Docker 原生 fnOS 集成脚本在本机隔离容器中受 Compose `/dev/null` env-file 兼容问题阻塞，不能替代真机验收。

## 2026-09-11 - 1.3.0 SQLITE-FOREGROUND-PRIORITY 正式发布准备

- 用户已要求基于已通过本地回归的 SQLite 前台优先修复生成正式安装产物；版本按规则由 `1.2.9` 递增为 `1.3.0`。
- 发布范围冻结为本次 SQLite 并发保护修复及其测试/文档；授权、`/media`、reconcile、前端、数据库结构和用户数据不变。
- Codex 仅构建、校验并交付合并镜像 tar 与 FPK，不上传、不安装 NAS；用户负责手动导入镜像与上传 FPK 后进行真机体验验收。

## 2026-09-11 - SQLITE-FOREGROUND-PRIORITY 本地修复完成，待真机验收

- 已针对 fnOS 1.2.9 真机报告的 SQLite 锁竞争加入统一前台活跃/后台让路机制、bounded busy retry/timeout、后台 claim 保护与元数据同步串行化；未修改授权、`/media`、reconcile、Remote Edge、数据库 schema 或用户数据。
- 本地 `LocalMediaManager.Bridge.Tests` 结果为 628/628 PASS，新增 SQLite 前台优先专项 2/2 PASS，`git diff --check` 通过。
- 当前不递增版本、不生成镜像/FPK、不上传或安装 NAS。真实 fnOS 全导航前台体验、后台任务并发期间的延迟及 `database is locked` 日志是否清零，待用户后续部署验收。

## 2026-09-11 - 1.2.9 FNOS-MEDIA-STAGED-PREMATURE-FAILURE 正式发布准备

- 用户已确认基于通过 42/42、A/B/C/D 时序回归的 staged privileged reconcile 临时未就绪修复生成正式产物；版本按三段单数字规则从 `1.2.8` 递增为 `1.2.9`。
- 本次发布不再修改授权解析、`/media:ro`、Compose 语义、staged/reconcile 状态机、前端、数据库、媒体或 Remote Edge 业务逻辑；仅同步版本发布资源并执行发布门禁。
- Codex 不上传、不安装 NAS；正式产物完成后由用户手动导入镜像 tar，再手动上传 FPK。

## 2026-09-11 - FNOS-MEDIA-STAGED-PREMATURE-FAILURE 本地修复通过，未出包

- 1.2.8 真机确认授权持久状态和最终 Compose 正确，root status 已消费 staged；首次消费时 Server 尚未由平台创建，控制器却将返回的 `staged-awaiting-platform-start` 转成 `privileged-reconcile-target-unavailable`，再覆盖为永久 failure。约 30 秒后 Server 已 healthy，但 failure 不再被 status 消费。
- 本轮仅修 staged 临时态与真实同步失败的分类：Docker/Server/平台暂未就绪保留 staged 供下次 root status 重试；实际 Compose、挂载保护、重建或健康检查异常仍写 `synchronization-failed-privileged-reconcile`。
- Controller 42/42 PASS；原生 Docker 时序 PASS：首次 root status 无 Server 时保持 staged，平台随后启动 Server，第二次 status 自动应用 `/media:ro`、刷新 Gateway并进入 synchronized；后续连续 status 不重建。真实 Docker Compose 非零错误写永久 failure 且不自动重试。
- 授权解析、授权持久文件、`/media:ro`、Compose 模板语义、前端、数据库、媒体和 Remote Edge 均冻结；本轮不改版本、不生成 FPK、不部署 NAS。

## 2026-09-10 - 1.2.8 FNOS-MEDIA-STAGED-NO-CONSUMER 发布准备

- 用户已授权基于 41/41 回归通过的 staged privileged reconcile 闭环生成正式产物；版本依单数字三段规则从 `1.2.7` 唯一递增为 `1.2.8`。
- 正确规则：`cmd/main status` 正常状态下只读；仅当 root 身份且状态精确为 `staged-docker-unavailable` 或 `staged-awaiting-platform-start` 时，允许消费 staged 并执行一次 privileged reconcile。
- Web、Tauri、fnOS manifest、正式 Compose 与可信模板已同步到 `1.2.8`；最终提交后须使用同一完整 Git SHA 构建 Server/Remote Edge、合并镜像 tar 与不含镜像的 FPK。
- Codex 不上传、不安装 NAS；本地发布门禁不替代用户安装后的真机验收。

## 2026-09-10 - FNOS-MEDIA-STAGED-NO-CONSUMER 本地闭环修复通过，未出包

- 1.2.7 真机证明 package 用户 upgrade callback 能生成正确 Compose 但无 Docker 权限；后续 root status 只检查 Running，导致 staged 永远无人消费。
- 本地实现已让 root `cmd/main status` 仅在精确 staged 状态下调用同一 Controller 的 privileged reconcile；正常/非 root status 保持只读。状态流转为 `staged → privileged-reconciling → synchronizing → synchronized`，Docker/权限失败改写明确失败状态。
- Controller 41/41 与真实 Docker 生命周期模拟 PASS；第二次 status 不重复重建，privileged 目标缺失/权限失败不会继续遗留 staged；原媒体授权、Gateway 顺序、Remote Edge、数据保护和 worker 回归保持 PASS。
- 当前仅为源码和测试完成；未生成新镜像/FPK，未上传或安装 NAS，真机闭环待下一正式版本验收。

## 2026-09-10 - 1.2.7 FNOS-MEDIA-AUTH-APPLY-RECONCILE 发布准备

- 已修复原生 reconcile 只生成正确 Compose、但未强制应用现有容器的问题：仅在 Server 实际 Mount/环境不一致时强制重建固定 Server；Server healthy 后，若 Gateway 原本运行，再强制重建固定 Gateway 并等待 socket/health 恢复；无变化不重建，Remote Edge、Volume、`/data`、数据库和媒体不触碰。
- controller 37/37 与真实 Docker `fnOS media authorization regression` PASS，覆盖授权、换目录、取消、重新授权、Gateway 顺序恢复、Edge/旁路容器保持、数据保护、无变化和 worker 停止。
- 用户已要求正式交付，版本从 `1.2.6` 自动递增为 `1.2.7`；授权解析语义保持不变。最终提交后须以同一完整 SHA 构建 Server/Edge、合并镜像 tar 与不含镜像的 FPK并通过发布门禁；不上传或安装 NAS。

## 2026-09-10 - 1.2.6 正式产物候选（待最终发布记录提交重建）

- 版本已为 `1.2.6`。授权单一真源修复与 37/37 回归通过；媒体选择器 4/4、Remote Edge 7/7、Bridge 626/626、Web/Cargo/FPK 门禁通过。
- 候选合并 tar：`artifacts/fnos-1.2.6-release/localmediamanager-images-1.2.6.tar`，SHA256 `FC2AA7C5C43455081E99F61D04AFF524A68E281530ED7CB6E1E03677C17ED78B`。
- 候选 Server/Edge Image ID：`sha256:8d09b31599ebfeff9b8cae6ef592ae8cc7ad01957ac3741c4bd33e48c5d86a32`（旧候选，发布记录提交后作废）与 `sha256:166f6cbac4f6e05ff1fdac991a46badcff3e1a4014801777319e9fa32b01afc6`；最终交付前必须以最终 Git SHA 重建并覆盖候选。
- FPK 候选已通过 payload/权限/Compose/无镜像检查；NAS 未上传或安装，真机授权路径、持久状态、`/media:ro` 和深色选择器仍待用户手动安装后验收。

## 2026-09-10 - 1.2.6 FNOS-MEDIA-AUTH-SINGLE-SOURCE 发布准备

- `VERSION` 已按单数字三段规则从 `1.2.5` 唯一递增为 `1.2.6`；Web、Tauri、fnOS manifest、正式 Compose 与可信模板已同步。
- 授权解析由 `media_auth_controller.py::query()` 唯一维护：官方成功结果原子写入 `${TRIM_PKGVAR}/run/fnos-authorized-media-path`；无 token 或临时 API/socket 失败沿用最后成功路径；仅官方成功空结果清除。重复 Shell resolver 已删除。
- 发布前源码门禁：controller 37/37、媒体选择器 4/4、Remote Edge 7/7、Bridge 626/626、fnOS Web build、Cargo check、Python/Shell 语法 PASS；Web payload 只保留当前入口引用的 JS/CSS。
- 正式镜像、合并 tar、FPK 与最终 payload/原生 Docker 门禁须在最终提交后执行；本条不表示 NAS 已升级或真机授权已恢复。Codex 不上传、不安装 NAS。

## 2026-09-09 - 1.2.5 正式本地产物已交付，NAS 待用户安装

- 发布 revision：cd036f05c1a781aa561825325d7b94ab30a01a87；Server/Edge OCI revision 一致。
- 产物目录：artifacts/fnos-1.2.5-release。合并 tar：localmediamanager-images-1.2.5.tar，SHA256 780EA5E9F95981F5895B44ACBF6A46A5713C998C8BC91DCF1CA7D22057317E9D；FPK：localmediamanager-1.2.5.fpk，SHA256 C3509BA8B352C3DBF02B961AAFB401FFF02FFEC0832D5F496A1BE8AF8E5018D4。
- Server Image ID：sha256:2faef29b20935a2f2220a9933eec468ac7ad01957ac3741c4bd33e48c5d86a32；Edge Image ID：sha256:5f4ca3c0f161111078ea5f0c38b1fc24e6f696e620c330c015c47e6a46aa84ee。
- 本轮最终测试：fnOS Web build、目录分流 4/4、Edge 7/7、Bridge 626/626、原生 27/27、真实 Docker 授权与代理重连全部 PASS。最终 FPK payload/权限、镜像 tar 内容、本机 docker load 后身份一致性 PASS。
- 用户先手动导入 tar，再上传 FPK 原地升级；NAS 未上传/安装，真机挂载与原生事件仍待验。未 Push Git/GHCR。同目录发布校验信息.md 含完整交付信息。

## 2026-09-09 - 实际 Linux fnpack 构建/解包门禁通过

- 已完成临时容器内实际 fnpack build，修复只读 /tmp 导致工具创建临时目录失败；最终归档解包实测原生程序 root:root 755、可信模板 644，文件内容与 staging 一致，主 Compose/模板完整。
- 下方“未运行 build / 最终权限待执行”属于此前状态；本地工具链门禁现已通过。验证产物仅在容器 tmpfs，退出后清理，不作为新正式版本发布，不交付已有 1.2.4 的不同内容包。
- NAS 未改动；正式版本递增、最终提交和同 revision 镜像/归档交付未执行。真机平台事务、启停/重启/迁移和安装后权限仍需用户安装新正式包后另验，不以此临时验证替代。

## 2026-09-09 - Edge 本地重连门禁通过

- 在真实 Docker 集成中预先建立 Edge 上游连接，再改变 Server IP；授权、更换、取消和重新授权完成后，现有 Edge HTTPS /health 均 200，容器 ID 不变，未修改 Edge 实现/配置。证书验证开启。
- 原生专项仍为 27/27 PASS，Gateway 重连/授权 Mount/API/后台停止共同通过。此前条目中的“Edge 重连待验”本地部分已补齐，真机部分仍待验。
- 本轮未生成包、未部署。剩余是最终 FPK build/权限预检以及真实 fnOS 安装、启停、重启/迁移的事件验证，不以本地测试替代。

## 2026-09-09 - 原生同步器发布准备补查（仍未生成包）

- 官方 API 调用文档确认 cmd/main 等脚本由系统注入当前 token，应用无需自行申请；新增 worker token 更新且不落盘单元测试通过。当前原生专项 27/27，真实 Docker 授权/换目录/取消/轮询停止联调再次 PASS。
- 构建脚本已改为官方 Linux fnpack + Linux tmpfs staging；check 模式实测 cmd/root 程序 755、模板 644，工具 build --help 可运行。官方工具下载 SHA256 为 54B97FA7B70968C4D05C79840F5DAEFF508957D0BB2062FDB0376D00D9615C93，仅为本机下载记录，不是官方签名证明。
- 未运行 fnpack build，最终 FPK 权限门禁尚未执行；未改版本/提交/镜像/包/NAS。真实平台事务、Edge 重连与安装后原生权限仍待验，不能宣称发布通过。

## 2026-09-09 - 原生受限授权同步器：本地实现，未发布

- 用户已批准 Root lifecycle、package 用户降权查询、定时同步及固定 Gateway HUP；下方“等待批准/尚未实现”属于此前阶段记录，不再代表本地源码状态。
- 已接入受保护的 cmd 控制器/模板，15 秒查询官方授权；固定 Server 媒体挂载变化才更新，更新后核验 Mounts/健康并 HUP 原 Gateway。授权解析由 controller 单一实现维护：官方成功结果原子更新持久路径；无短期 token 或临时查询失败沿用最后一次成功结果；仅官方成功空结果清除授权。
- 本地 26 项单元测试、真实 Docker 授权/换目录/取消/重新授权与后台轮询停止测试通过；Bridge 626/626、Web build 通过。官方 API 使用模拟 Unix socket，测试并非 fnOS 平台事件验收。
- 发布前仍须核验原生 token 在真实启动/升级中的生命周期、cmd 新文件及祖先目录权限、平台事务协调、Edge 重连，以及真实 NAS 重启/存储迁移路径。旧 Windows fnpack 归档显示宽权限，不能以历史 cmd/main 安装后 755 推断新 Python/模板文件也安全。
- 本轮未改版本、未提交/Push、未构建镜像/FPK、未部署 NAS。真机仍为此前 1.2.4 现场，不能宣称 /media 或深色选择器已恢复。

## 2026-09-09 - 历史阶段：受限更新接入前 Gateway 重连门禁未通过

- 用户已批准 Root lifecycle 受限更新及普通逻辑降权方案的本地实施。前置测试使用现有 Gateway 配置，发现只重建 Server 且 IP 变化时 Gateway 从 200 退化为超时/502；Server 直连及媒体授权均已正常。
- 本地仅对原 Gateway 发 HUP 后恢复 200，容器未重建、配置未修改。该运行时动作尚未纳入“只更新 Server”的正式受限操作清单，暂停接入等待范围确认。
- 尚未修改正式权限/lifecycle 或部署 NAS；不能把 root helper、定时查询或真机修复记为完成。证据见 CHANGE_LOG.md `FNOS-MEDIA-AUTH-GATEWAY-RECONNECT`。

## 2026-09-09 - 1.2.4 真机授权已持久化但未应用到容器

- 当前真机 manifest 为 1.2.4。只读证据确认官方 API 的原生升级回调已成功取得授权，缓存和磁盘 Compose 均正确；Server 在回调前约 4 秒已创建，实际仍无 `/media`，授权环境为 0，目录 API 为 404 / available=false。
- 之前“只需修持久读取即可恢复”的判断不完整：当前故障位于生成配置到实际容器的应用顺序。不能将正确磁盘文件当作实际挂载已恢复。
- 本地受控更新实验通过：可复现旧容器不受后置渲染/普通 restart 影响；只更新同一测试项目 Server 后授权、更换、取消、重新授权均通过实际 Mount/API 校验；新增子目录无需重建可见。
- 正式修复未接入、NAS 未更新、黑色选择器真机仍未恢复。fnOS 权限/事件触发/平台事务与代理重连仍需验证；不发布新包、不声称真机 PASS。相关记录：CHANGE_LOG.md `FNOS-MEDIA-AUTH-APPLY-ORDER`。
- 后续只读权限证据：`localmediamanager` package 用户调用 Docker 明确被 socket 权限拒绝；不能在现有 callback 中直接运行本地验证的更新命令。未修改权限、未重启容器；正式方案需要先确定受限宿主执行机制及其授权边界。

## 2026-09-08 - fnOS 授权路径持久化修复 1.2.2 发布准备

- 当前版本基线提升为 `1.2.2`。修复 lifecycle 在 `TRIM_DATA_ACCESSIBLE_PATHS` 为空时通过 fnOS 官方 `trim.file.getSharedAccessibleFolders` 重新读取共享授权，并将真实路径缓存到应用 run 目录供后续启动使用。
- 已授权时仍只生成真实 Source → `/media:ro`；官方成功空结果保持明确未授权，临时 API/socket 错误不清除最后成功授权；始终不创建应用自身 media 假回退。未修改前端媒体选择器、数据库、媒体数据、Remote、Gateway 或 SQLite。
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

## 2026-09-12 本地修复状态

- Compose 已补齐 `metatube` 与标准 HTTP forward-proxy `scraper-proxy`，仅加入 `scraper-proxy-net`；MetaTube 配置使用 `${TRIM_PKGVAR}/scraper/metatube`。来源：源码审计与隔离 Docker 启动验证。
- 影片墙已新增批量 `cover-crop` API 与前端微任务聚合缓存；图片仍保持可见区域懒加载。来源：本地 Web build 与代码审计。
- Bridge 628/628、本地 Web build 和 Compose config 均通过；真实 fnOS DNS、代理、MetaTube/JavBus、首屏请求/耗时与选择器回归待用户安装验收，未上传或安装 NAS。
- 已新增 `${TRIM_PKGVAR}/scraper/squid/upstream.conf` 的 Squid-compatible parent 配置入口；scraper-proxy 缺少/无效上游时 fail-closed，最终配置禁止 DIRECT。MetaTube 外部请求已配置为使用同一 scraper-proxy，内部服务通过 NO_PROXY 直连。来源：当前源码、Compose config、隔离 origin → parent Squid → child Squid 链路测试。
- 当前源码/Git 历史/本机归档仍没有可验证的真实日本节点参数，因此本地仅证明 parent-only 路由结构；真实日本出口地区、认证、MetaTube/JavBus 可用性待用户提供兼容的上游 host/port/auth/TLS 信息并在 fnOS 验收。未上传、未安装 NAS，未生成新 FPK。`r`n

## 2026-10-08 - 1.5.7 Phase B-F 集成测试版本地发布

- 授权/范围：用户授权解除本地发布阻塞并生成 Phase B-1/C-Fast/D-Fast/E-Fast/F-Fast 集成版；冻结性能业务逻辑，禁止 NAS 上传/安装和 Adaptive 默认启用。
- 版本与 revision：选择未发现历史产物的 1.5.7；完整 Git SHA `0275e39209196d29834be7f20d962120a3ba664a`。
- 构建：Server/Remote Edge 均 linux/amd64，OCI revision 一致；FPK 不含镜像，合并 tar 仅含两张正式镜像。
- 验证：Bridge 672/672、Performance Harness 27/27、Web build/typecheck、Compose、Shell LF 17/17、Controller 44/44、fnOS native media regression 通过；隔离 lmm-test 新项目健康检查 HTTP 200，数据库迁移正常。旧 lmm-test 卷的 0024 checksum mismatch 被识别为旧测试数据问题，未删除或修改该卷。
- 产物：FPK/tar 位于 `artifacts/fnos-release-1.5.7`；未上传、未安装 NAS，FNOS_PLATFORM_EVENTS 仍待真机验收。

## 2026-10-18 - 1.8.6 孤立资源、JavBus 图片与批量同步本地 fnOS 交付就绪

- 用户要求提供安装包自行试装；仅在本地生成并验证，未连接、上传或部署 NAS，正式数据未操作。版本由 1.8.5 递增为 1.8.6；发布代码 revision `2746506dd549675cb336122b3d251256ee76ffaa`。
- Server 镜像 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:1.8.6` Image ID `sha256:07865bc487cabd9a6b6045af70156a4f673895d4dff5aec94d177cf94966a6b4`；Remote Edge 镜像 `ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:1.8.6` Image ID `sha256:c4558d6b99b053168b540f5aff8ee7e0872f2ecca6346b5a8431437e88f5bf0d`。二者均为 linux/amd64 且 OCI revision 匹配发布代码。
- 合并镜像 tar：`artifacts/fnos-release-1.8.6/localmediamanager-images-1.8.6.tar`，267,132,928 bytes，SHA-256 `192E294454B1D47E374713181F86E8CC68CAC30688B7865A99FB1FA87C099353`。FPK：`artifacts/fnos-release-1.8.6/localmediamanager-1.8.6.fpk`，407,965 bytes，SHA-256 `12911FE5FB13B714BC93A819374D34F3B4ED8BCB44938D4F37D3E0B877F23B2C`。两份文件已复制到桌面 `LMM-fnOS-1.8.6`，副本 SHA-256 一致。
- 本地相关 Bridge Release 测试 117/117、Web Release 构建、fnpack 原生权限及最终 FPK/tar 静态门禁通过；隔离 Docker 原生媒体授权/Gateway 回归在一次本地 35 秒 Gateway 重建超时后完整重跑 PASS。真实 fnOS 平台事件、安装升级、IPX-403 图片下载及历史批量任务状态仍待用户试装反馈，不能视为真机验收。
- 安装顺序：先在 fnOS Docker 手动导入合并镜像 tar 并核对双镜像 1.8.6 标签，再在应用中心上传 FPK 原地升级。保留旧包和数据，不卸载、不删库。
- 2026-10-18 Amane 第二阶段已在 1.8.8 工作树完成本地集成：独立 metadata.amane.* 配置（默认关闭、Token secret）、AmaneProvider、ProviderManager/Composite/同步上下文注册、设置卡片及健康检查端点。Bridge build、Amane 26 项测试、ProviderEngine 66 项回归和 Web production build 通过；NAS 隔离验收和部署仍未执行。
- 2026-10-18 第三阶段本地真实闭环：复用 `lmm-amane-probe-20261018` 及独立 E2E 数据库，`FC2-PPV-2802445` 从 LMM Metadata Completion 执行入口真实提交/轮询/保存；Poster 认证下载并落盘，影片墙状态显示封面完成。修复 `MetadataCompletionWorkflow` 对 Amane 图片资源漏发 Bearer 导致 401 的问题。Amane 容器已停止，卷和隔离证据保留；NAS 未验收。

## 2026-10-25 图片修复与来源客户端核查

- 来源：NAS 2.0.3 实际 API、单部图片修复 #13188、当前源码。图片异常仍 1207；样本缺 Poster/Fanart，MetaTube 有候选地址但图片下载均以 `HttpRequestException` 失败，原 24 张截图未改。旧任务摘要不足以确认 HTTP 状态。旧智能整理“资料不完整”因这项失败从 1528 增为 1529，真实健康不完整仍 1286。
- 候选源码已修正共享 `HttpClient` 发请求后再次设置超时导致 JavBus 异常的问题，并保留连接处理器复用；加入隔离用例。图片修复来源摘要进一步补充无 HTTP 状态时的网络错误类别，不输出完整 URL。此前智能整理统计口径和全库人工导出/导入也仅在未构建源码中。用户要求继续排查、暂不构建，因此上述新行为尚未在 NAS 生效，仍需隔离回归与真机验收。飞牛 CLI 当前无已保存会话，本轮未取得容器日志。
- NAS 2.0.3 强制来源连通探针显示 Amane、MetaTube、JavBus Available，但 JavBus 对同一缺图影片绕过缓存的实际查询 0ms 抛共享 `HttpClient` 属性修改异常。连通探针不能代替查询成功，MDC-NG 仍是 ConfigurationError；因此该影片不能标记“所有来源均无可用结果”。来源：真机只读探针和 Playground，未下载、未写影片。

## 2026-10-25 两类修复入口当前收益预检

- 来源：NAS 2.0.3 实际 Dry Run #13189/#13190、同屏首页/智能整理及历史真实执行 #13183/#13184。离线已有图片/NFO 关联当前可安全修复 0 项，Poster/Fanart 预计覆盖不变；上次唯一 70 张 Screenshot 候选已应用。重复点击离线入口不能下载或生成缺失图片。
- 联网定向补全当前识别 1286 部真实不完整，其中 398 部符合自动尝试条件，每次仅选择 20 部；乐观预计完整数 1199→1219 不代表实际。上一实际 20 部批次仅 1 完成、5 部分、14 无结果。NAS 旧智能整理资料卡 1529 仍混计失败任务，图片异常 1207 为缺 Poster/Fanart 的影片数；当前统计修正和图片来源回退仍只在未构建源码。两次新 Dry Run 均未执行写入，未构建、安装或部署。
- 源码复核又发现定向补全原先未使用同 Provider 的备用图片 URL；现已补入主图失败后的备用尝试及隔离用例，仍未构建、运行用例或安装验证。NAS 2.0.3 保持旧行为。来源：当前 `MetadataCompletionWorkflow`/MetaTube Provider 源码与此前真机 MetaTube 主图 404 日志。
- 普通同步组合来源的源码状态判断发现混合“正常空结果+另一来源搜索/详情失败”可被误标为 `NoResult`；候选源码现改为 `Failed`，执行前被健康/路径检查跳过的已配置来源在其余来源查空时改为 `Blocked`，保留真实全空时的 `NoResult`。附组合来源及真实任务终态的隔离用例；仍未构建或在 NAS 验证，旧运行版状态不可据此修正。来源：当前 `CompositeMetadataProvider.CompositeAsync`、`ProviderDiagnosticsService.FilterMovieProvidersAsync`、普通同步异常映射及源码静态检查。
## 2026-10-25 — 2.0.4 Windows 候选包与 NAS 构建状态

- Windows NSIS 2.0.4 候选已生成：`src-tauri/target/release/bundle/nsis/Local Media Manager_2.0.4_x64-setup.exe`，SHA-256 `FF57B18E3A4D3F97D9FF19AE0F10F468841DB884C9BF4B942D901A33C5A38EB6`。同批 Release EXE、Bridge、Migration 版本均为 2.0.4；Bridge 测试 918/918 通过。独立目录桌面端连接 NAS 2.0.3，首页、影片墙 2485 部、海报及第二页可见且未见明显卡顿。尚未完成 NSIS 原位安装或量化 P50/P95 对照，等待用户上机试装。
- NAS 仍是 2.0.3，未部署。2.0.4 Server 与 Remote Edge 的 linux/amd64 镜像已用默认 Docker builder 构建，OCI revision 均为 `32292189e41e4edd42b876acb62077f43848ab7b`。合并镜像 tar `artifacts/fnos-release/localmediamanager-images-2.0.4.tar`（267362304 bytes，SHA-256 `D889EACEF68F4522A8857ACD4D2FD8AD0D4B04A726FEA15AAD253AD4C5309580`）仅含上述两张镜像；独立 FPK `artifacts/fnos-release/localmediamanager-2.0.4.fpk`（433311 bytes，SHA-256 `7338536C2EA7AD2CEAA6B86012421C10F761DCE7664F3DDF89A45456E9B5D276`）已通过 fnpack 内容与权限检查，不嵌入镜像。来源：本机 Docker 构建、tar/FPK 脚本及 SHA-256 校验。
- 独立 fnOS native media authorization regression 已通过全部业务断言；最终 release preflight 的重复回归也通过业务断言，但本机 Docker Desktop 在临时容器清理时出现 fstrim 等待，预检未获得成功退出码。正恢复本机测试环境并重跑发布门禁；在门禁完整通过前，这两个文件仅为候选产物，不宣称可安装验收通过。NAS 真机 2.0.4 验证待后续人工升级，不自动部署。来源：本机回归、预检日志和 Docker/WSL 状态。

## 2026-10-25 — NAS 2.0.4 用户安装后的实时状态

- 用户报告手动升级在 80% 停留较久。fnOS 系统日志随后于 16:07:06 显示“应用 本地媒体管理器 更新成功”；应用中心当前版本从 2.0.3 变为 2.0.4，应用入口可打开。Docker 本地可见 2.0.4 Server/Remote Edge 镜像，`localmediamanager` Compose 项目最终显示“正在运行”，7 个容器。`https://192.168.3.17:47931/health` 返回 HTTP 200、version 2.0.4、数据库和配置库可用。来源：已登录 fnOS 页面只读查看及 NAS `/health` 实际响应。
- 首次打开 Docker 页面短暂显示“服务未启动/暂无容器”，数秒后加载为“健康/容器可见”；不能据该瞬时页面状态推断 Docker 服务故障或 80% 停留根因。安装耗时原因尚未由 lifecycle 诊断日志证实。上述仅证明升级完成与基础服务启动，影片墙、同步、截图、设置保存及数据保护等完整真机验收仍待进行。本机最终 release preflight 的 Docker 清理故障状态未改变；本轮没有由 Codex 操作 NAS 部署或删除数据。
- 后续只读查看本次 `${TRIM_PKGVAR}/run/fnos-upgrade-diagnostic.log`：2.0.4 回调在 16:07:04–16:07:05 完成 `LOAD_CONTEXT`、`RESOLVE_AUTH`、`RESOLVE_PATHS`、`PREPARE_COMPOSE`、`COMPOSE_CONFIG`；平台启动目标容器前 `status` 一次 `curl /health` rc=7，状态记为 `staged-awaiting-platform-start`，不是最终失败。fnOS 系统日志 16:07:06 更新成功、16:07:32 启用成功；`fnos-media-sync-status.json` 在 16:08:02 为 `synchronized`。诊断日志仅 2.4 KB，排除本次由巨型重复日志直接拖慢。80% 停留的起点与飞牛 App Center 内部各阶段耗时未留在该日志，不能精确归因或给出总分钟数；确定长等待不在这约 1 秒的 LMM 升级回调内。来源：NAS 管理员文件视角只读日志/状态文件及系统日志。
- 用户补充本次升级约 15:25 开始，即到 16:07:06 成功约 42 分钟；此前只描述 16:07 后阶段，不应把后段 26–56 秒当作全程耗时。已读系统日志未包含该安装任务的开始和 80% 各分项时间，无法证明 15:25–16:07 的具体瓶颈。NAS 本地已有 2.0.4 Server/Remote Edge 镜像且 callback 仅约 1 秒；“飞牛平台升级任务前段等待”是定位范围，不是已查明根因。来源：用户报告开始时间、系统日志、回调日志与 Docker 镜像列表。

## 2026-10-26 — 元数据预演任务与来源候选状态

- NAS `/health` 实测仍为 2.0.4。任务 API 原有 5 条 `PreviewReady`，其中两条 0/0 修复预演经核对不可执行、不可回滚，已通过已部署版本的单项丢弃 API 清除；现在剩 3 条有真实待确认计划，活动任务 0。清理前后影片健康 Standard 2487、Complete 1206 不变；没有安装新源码或改动影片资料。
- 当前源码候选已让 MetadataRepair、MetadataCompletion、Organizer 的无可执行项目预演进入 `NoResult`，并增加显式批量预演丢弃；稀疏来源文字字段判定及 MetaTube 缺来源番号的身份保护也已修正。合并专项测试 180/180、TypeScript 检查通过。上述新行为尚未部署 NAS，不能把源码测试当作现网补全率提升。
- 真实缺项 CSV 1281 行中 865 行缺持久番号；旧的 60 部来源样本仅记录已被旧版解析器接受的结果，无法量化新字段判定的在线增益。需在隔离环境采集同批原始来源响应和字段前后对照；低可信号码继续人工核对，不能猜写。
- 同批 60 部高可信样本的旧来源精确命中并集为 23 部，仅有 3 项导演字段的理论新增贡献；隔离测试 Javinizer-Go 的 R18.dev 与 LibreDMM 后，没有发现现有来源之外可填的字段，故没有接入新 Provider。OpenAver 独立 JavDB app 通道依赖非公开签名，37 部未命中样本对该通道未测，不能记成零命中；参见 CHANGE_LOG 的 `METADATA-OPEN-SOURCE-COVERAGE-RECHECK`。
- 对旧 60 部样本中的 11 条未命中项只读复查，5 条来源番号不符、3 条搜索为空、3 条 Amane 无可用详情；此子集可安全新增字段 0，不能外推全库。新源码尚未在与 NAS 同一 MetaTube 服务上运行，仍缺真正的同步前后补全率对照。
- 预演取消链路源码又修正了元数据任务单项误路由、批量取消误收待确认计划和 Worker 覆盖终态。独立真实快照直接调用 TaskCommandService 验证待确认 2→2（批量取消）、显式丢弃后 2→0，影片及图片记录数不变；最终合并专项 186/186、TypeScript 检查及 Web 生产构建通过。NAS 2.0.4 仍是旧取消逻辑，三条有真实计划的预演未触碰；新状态流转需后续安装版验收。
- 同源 JavBus 对照：NAS 2.0.4 Playground 读取旧 60 样本中的分层 20 条，10 条有原始匹配 HTML、10 条没有可重放页面；当前源码隔离重放后接受数仍为 10，当前 NAS 同 10 部的六项文字覆盖理论上只可从 40/60 增至 41/60（1 项导演）。另在独立旧 NAS 数据库快照上真实解析写入 10/10 成功、6 部增加字段，六项覆盖 14/60→35/60；日期不同，不能当作现网增量。当前 NAS 非覆盖单片 JavBus 同步 #13880 实际补导演、时长及 2 个 Provider 类型，手动状态和原始媒体不变；因来源无 Fanart 地址为 `CompletedWithWarnings`，影片仍缺简介、系列及 Fanart。该运行仍是旧版 2.0.4，不证明新源码上线效果。
- JavBus 查询/详情页缺来源番号时借用查询号的同类身份风险已在源码加双阶段核对，来源专项 101/101 通过；当前 NAS 未部署。Windows 直连 JavBus 详情遇站点 verification，继续批量直连不会得到可靠对照；同 NAS 内部 MetaTube 也不能从本机 TCP 直连。后续应仅在可安全取得同源原始响应时继续隔离比较，不能绕过认证或以编号不符结果填库。
- Amane 对旧 60 部样本中两站均未命中的 37 部做只读逐项预览：12 部 FC2 精确命中、24 部无结果、1 部来源报 Unknown 且复查仍失败；三站精确命中并集至少 35/60。当前资料仅 1 部可新增演员、简介、日期 3 项，已用旧 NAS 2.0.4 非覆盖单片同步 #13881 真正保存；用户手动数据及媒体文件不变。该任务与 JavBus #13880 均因来源无 Fanart 地址为 `CompletedWithWarnings`，两任务共新增 4 项目标文字资料，全库 Complete 仍为 1206、Incomplete 1281。详情见 CHANGE_LOG 的 `REAL-AMANE-UNMATCHED-COVERAGE-AND-SINGLE-SYNC`。
## 2026-10-26 — fnOS 媒体挂载权限发布基线确认

- 用户明确选择保留现行授权媒体目录的可写挂载，以维持用户主动发起的重命名、整理、删除；扫描、同步、截图及其他后台自动任务不得擅自改动原始影片。当前 `media_auth_controller.py` 生成 `read_only: false`，Controller 隔离测试亦以此为预期；此前 `/media:ro` 的项目规范与现行代码及运行功能不一致，现已针对性修正当前规范，历史记录保留原时点事实。
- 发布仍需核验真实 Source、Destination、ReadOnly=false、无授权不挂载，以及用户确认文件操作与自动任务的权限边界；真机验收以用户手动安装后的运行态为准。

## 2026-10-26 — 2.0.5 NAS 手动安装候选已完成

- 用户授权整合已核验候选改动并提交以制作下一版 NAS 镜像 tar＋FPK；发布源码修订号为 `2bfd28008b7ec4ddc95eea7ab028f088814740e4`。`VERSION` 及发布标记为 2.0.5；Server/Remote Edge 镜像、Web 与 FPK 修订号一致。
- 可交付文件位于 `artifacts/fnos-release-2.0.5-final/`：`localmediamanager-images-2.0.5.tar`（SHA-256 `A79CB5CF709364E1FF596F953050E20653E95B246D7A9FB8B8FDBC62DB58B8AD`）和 `localmediamanager-2.0.5.fpk`（SHA-256 `1CA4062D09CC593C122E5D3036BEE38D96F64A556012B83CF398D25801081394`）。旧 `artifacts/fnos-release-2.0.5/` 是预检失败的诊断候选，不用于安装。
- Bridge 949/949、Remote Edge 16/16、Controller 47/47、Web 构建、Compose 解析和最终发布预检通过；原生 Docker 集成覆盖授权目录切换/撤销、实际可写挂载、API、Gateway 恢复、worker 退出及故障终止。fnOS 平台升级事件与真实媒体库运行效果仍待用户手动安装后验收。当前 NAS 已安装版仍为 2.0.4；本轮未自动部署。

## 2026-10-26 — NAS 2.0.5 运行证据及后续源码整改

- 用户提供的 `performance-diagnostics-2026-10-26T06-25-55-666Z.zip` 记录 NAS Server/Web 2.0.5、buildRevision `2bfd28008b7ec4ddc95eea7ab028f088814740e4`、2512 部影片、122.6 秒完整诊断；同日 `/health` 只读复查返回 version 2.0.5、status ok、数据库和配置库可用。此前“NAS 仍为 2.0.4”是打包时点记录，现已过时；未由 Codex 部署。
- 诊断中 Dashboard API 22 次 P50/P95 为 326.07/4691.89ms、最慢 6391.41ms；`TASK_QUEUE_WAIT` 435 次 P50/P95 710.88/2005.74ms，均为 `Deferred`，未见 `SQLITE_BUSY/LOCKED`；扫描一次 10791.48ms，其中 11 次进度更新累计 8794.56ms。POST `/api/delete/preview` 唯一 HTTP 错误为 422/17.505ms。后续源码修复尚未发布到 NAS，不得把隔离测试当真机修复后性能。
- 当前工作区已做 Dashboard 缓存文件核查异步化、前台活跃时扫描进度合并及取消传播、收藏/最近播放页永久删除入口与数量预检提示三项源码整改；已通过各自定向隔离测试。未更改正式 NAS 2.0.5，也未生成或提交下一版产物；下次正式发布须按版本规则递增，并在用户手动安装后复测真机 Dashboard、扫描、删除及孤立资源流程。
- 后续用户明确授权将独立重复影片整理入口改为永久删除，并授权核验后提交与生成下一合法版本候选包。重复整理的用户状态合并已移入每候选成功删除的最终事务；10/10 新定向测试、72/72 删除回归、完整 Bridge Release 961/961、Remote Edge Release 16/16、fnOS Controller 47/47、TypeScript 与 Cargo lock 元数据检查通过。`VERSION` 已按规则递增至 2.0.6。发布源码提交 `104fc25b45306df1bfa4ed327374114eeb27a766`，镜像 tar 与 FPK 位于 `artifacts/fnos-release-2.0.6/`，正式预检及原生 Docker 回归通过；哈希和镜像 ID 见 CHANGE_LOG 的 `LMM-2.0.6-NAS-PACKAGE-DELIVERY`。未自动部署 NAS，当前真实服务仍为 2.0.5；新版 Dashboard、扫描、删除的真机性能和数据安全仍待手动安装后验收。取消/部分失败的重复任务需重试原任务以解除保留项保护，暂无安全放弃入口。

## 2026-10-28 — Registry 分层更新候选隔离验证

- 新增 `tools/fnos-registry-update-candidate.ps1`，只处理目标 Server/Remote Edge 镜像的存在性、linux/amd64、revision、OCI Registry 探针、分层 pull 和严格离线 tar 回退；不执行 Compose，不修改 Docker 全局代理、数据卷、数据库或媒体。
- 候选工具现在也从现有 Compose 或显式当前 tag 识别已有安装，目标新 tag 缺失时不会误报为首次安装。
- 保留 Compose 中本地 2.1.0、移除目标 tag 的隔离升级路径判定为 `FirstInstall=false`、`ExistingRelease=true`、`SelectedSource=registry-layered`；pull 后两个目标镜像均通过校验，单机耗时 2.806 秒/10.660 秒。
- 新增 `tools/fnos-registry-upgrade-simulation.ps1` 并通过实际 LMM Server 隔离回归：2.1.0 启动 4.260 秒、2.1.1 启动 4.723 秒，两个版本 `/health` 200，数据库和配置库路径未改变。后续代码复核发现该轮回退基线捕获过晚，3.732 秒记录未验证恢复到 2.1.0；已修正并重测，详见下条及 CHANGE_LOG 的 `LMM-REGISTRY-UPGRADE-SIMULATION-ROLLBACK-FIX`。该结果不替代 fnOS 真机验收。
- 修正模拟器后，本机隔离重测：2.1.0 健康启动 3.758 秒，升级到 2.1.1 健康启动 4.700 秒；`alpine:3.21` 故障容器确实启动并以 exit code 127 退出，触发回退后 `/health` 明确为 2.1.0，用时 3.866 秒。数据库/配置库容器路径保持，数据标记及数据库存在，结果 `PASS`。仅为本机 Compose 隔离结果，不代表 fnOS/GHCR 实际安装。
- 固定运行层已落到 Dockerfile：`docker/runtime.Dockerfile` 构建 Debian/glibc＋FFmpeg 层，`docker/Dockerfile` 不再重复 apt 安装，`docker/runtime.lock.json` 记录 image ID 与 RootFS 层。首次运行层构建 apt 步骤 584.5 秒；两个应用版本 2.1.2/2.1.3 构建后共 12 个 RootFS 层完全一致，`ffmpeg -version` 正常。运行层尚未发布 Registry 或接入正式 fnOS 包。
- 本机 `registry:2` 绑定 `127.0.0.1` 的隔离验证通过：缺少目标 tag 时选择 `registry-layered` 并成功 pull；停止 Registry 后选择 `offline-tar`，270,169,600 字节 tar 的 load 用时 31.015 秒，两个目标镜像重新校验通过；无 Registry 且无 tar 时明确失败。
- Server 2.1.0→2.1.1 层差异：可复用 90,396,364 字节、新增 174,632,889 字节；同 Debian/glibc 基线 Edge 2.1.0→2.1.2：可复用 90,396,244 字节、新增 5,088,204 字节。合计约 360.5 MB→179.7 MB，仅为本机隔离 Registry 估算。
- 正式 fnOS controller 仍固定 `--pull never`，GHCR LMM 2.1.0 manifest 当前不可用；本轮未生成包、未操作 NAS。Registry 认证、lifecycle 接入、失败回退和原地升级卷/数据回归仍未完成。
- 离线 Compose 回退模拟器的 PowerShell JSON 解析误判已修正。回环 Registry 拉取失败后旧容器保持运行；3,734,016 字节测试 tar 导入后离线重试成功，数据标记保持；测试容器、tag、临时目录均清零。`tools.test_fnos_media_controller` 48/48 通过。仅本机隔离验证。
# 2026-10-28 固定运行层最终隔离复核

- 固定 Debian/glibc＋FFmpeg 运行层已由 `docker/runtime.lock.json` 锁定；本次用 `default` Docker context 构建并运行 Server 隔离 Compose，Server 健康检查 HTTP 200，数据库迁移初始化、`/data/data/LocalMediaManager.db`、`/data/config/app_configs.sqlite` 和容器内 FFmpeg 5.1.9 均正常。
- Server RootFS 前 7 层与运行层锁完全一致，说明应用层构建复用了固定运行层。隔离容器、网络和卷已清理，未触碰正式数据。
- 专用 `lmm-test-builder` 已按维护流程登记所有权，但 Docker Desktop BuildKit 仍报 `x-docker-expose-session-sharedkey` 不可打印字符；重启 builder 后仍复现。因此 `lmm-docker-test.ps1 -Action build` 的专用 builder 门禁尚未通过，替代 context 验证不能替代该门禁。
- 新建的临时 `docker-container` builder 也复现相同错误，已清理；问题应归因于当前 Docker Desktop 的 docker-container 会话通道，而非原 builder 缓存所有权。
- 当前仍不生成正式 FPK/镜像 tar，不部署 NAS；待 Docker Desktop/builder 环境修复后再补跑脚本门禁。

## 2026-10-28 — NAS 与 GHCR 只读连通性核验进度

- Windows 到 NAS `192.168.3.17` 的管理端口 5667 与 LMM Bridge 47931 可连通；只读 `/health` 返回 HTTP 200、LMM 2.1.0、status ok，数据库及配置库可用。未读取或修改 Docker daemon、正式数据或代理设置。
- GHCR `/v2/` 认证挑战正常；以匿名 pull token 读取两个官方镜像仓库的 tag 列表均返回 HTTP 200，但 Server 与 Remote Edge 都没有当前源码版本 `2.1.0`。服务端列表最高仅见 `2.0.0-authfix-20261024`，Edge 列表最高为 `1.1.9`。因此开发机可访问 GHCR，但当前 2.1.0 不能从这些公开 tag 拉取；不能据此判断 NAS 到 GHCR 的网络状态。
- `trim-cli` 已有 Windows 可执行文件，但当前没有已保存会话；以独立 profile 做只读 `system info` 返回需要先登录，Docker context 也只有本机 Docker Desktop。NAS Docker 镜像清单、代理配置和实际 registry 请求尚未读取；建立 CLI 会话需用户亲自进行 OAuth 授权，且当前 CLI 请求的 Docker scope 不区分只读与写入。
- 用户已授权当前 scope 仅用于只读查询；CLI 会话仍未建立。一次性授权信息没有提交给 CLI 的 `Authorization code` 提示，未产生已认证 NAS 查询；需由用户在正确的交互式 trim-cli 提示中输入新的有效 code。

## 2026-10-28 — Registry 七镜像分层与离线完整包复核

- 当前 3 份生产 Compose 的 7 个运行服务均设置 `pull_policy: missing`。`tools/build-fnos-image-tar.ps1`、`tools/fnos-release-preflight.ps1` 与独立候选工具从 Compose 动态读取全部唯一镜像引用；完整离线 tar 必须精确包含全部 7 个可加载 tag。
- 修复 Xray 离线加载缺陷：Compose 原先仅使用 digest 引用，不能满足完整 tar 对可加载 repo tag 的要求；改为相同镜像的固定 tag `teddysun/xray:26.9.9`。测试确认 tag 指向现有镜像 ID `0b8610822508…`，未更换镜像内容。
- 完整隔离 tar 共有 7 个 tag、无 untagged image，大小 553,703,424 字节，LMM revision 为 `5b1c5af43379bfe36a1e1e12f7a9f114b78eb1e3`；release preflight 与 7/7 镜像导入校验通过。隔离 `docker load` 用时 74.495 秒。
- 新增本机回环 Registry 七镜像缺失场景：候选工具识别为已有安装（非首次安装），计划选 `registry-layered`；实际拉取 7/7 镜像成功并通过平台/tag/revision 校验，pull 合计 28.812 秒。此为本机回环 Registry 测试，不代表 NAS 外网速度。
- Registry 不可用/失败时完整离线 tar 回退及失败保留旧容器的隔离路径先前已通过；本轮未改 NAS、Docker 全局代理、正式数据库或媒体，也未构建 FPK/发布包。Registry 尚未接入 lifecycle，正式手动 tar＋FPK 基线保持。
- NAS 只读核验仍未完成：`trim-cli` 的交互式 OAuth code 尚未由用户亲自输入；不得读取桌面文档或代填 code。真实 NAS Docker/Registry 出口情况仍未知。

## 2026-10-28 — 固定分层拉取镜像标签

- Compose 的 MetaTube 与 Squid 原先使用 `latest`，与 `pull_policy: missing` 的预期本地 tag 复用策略不一致。Registry manifest 核验确认 MetaTube `latest` 与 `1.4.0` 同为 `sha256:04d58879b76624e180cfdb24cde042b657189eabd3bd4cba851f1d56f7a5be82`；Squid `latest` 与 `6.6-24.04_beta` 同为 `sha256:6a097f68bae708cedbabd6188d68c7e2e7a38cedd05a176e1cc0ba29e3bbe029`，均为 linux/amd64。
- 三份生产 Compose 已固定到上述标签，内容 digest 保持不变；候选计划现解析全部 7 个 tag 并报告 `local-complete`、0 个缺失镜像。release preflight 与 Registry candidate 已增加拒绝 `latest` 的门禁。
- 三份 Compose config 与两个 PowerShell 脚本语法检查通过。该结果为开发机本地验证；未构建 FPK/正式包，未修改 NAS 或 Docker 全局代理，NAS Registry 拉取尚未验收。
- 现有临时 QA tar `tmp/lmm-offline-bundle-qa2-20261028/localmediamanager-images-2.1.0.tar` 仍含 MetaTube/Squid 的旧 `latest` tag；对当前 Compose 精确校验会缺少 `1.4.0`、`6.6-24.04_beta` 并检出旧 tag，不能作为当前候选包交付。候选/预检的 `latest` 负例运行测试因执行环境拦截临时文件测试命令未执行；脚本解析及正常 7 镜像计划已验证。

## 2026-10-28 — 当前七镜像 QA 离线归档

- 按用户确认的范围，用当前 Compose 重建 `tmp/lmm-offline-bundle-qa3-20261028/localmediamanager-images-2.1.0.tar`：553,703,936 字节，SHA-256 `1EB62B9775D488973BD756D5FBB2B6E3CDAA1224419931D9BCD6B37DFE2F29D6`。七个精确标签、平台及 LMM revision 校验通过；候选器 Plan 接受完整离线 tar；实际 `docker load` 成功，7 个 Image ID 前后不变，耗时 68.111 秒。
- 该 QA 包为当前已安装版 2.1.0，不是下一版候选安装包；Registry 不可用时实际触发七镜像离线回退仍需隔离缺层/失败场景验证。NAS 只读 Docker/Registry 核验仍待用户亲自在 trim-cli 输入 OAuth code。

## 2026-10-28 — 七镜像回退与专用构建门禁复核

- 新增并运行 `tools/fnos-registry-full-offline-fallback-simulation.ps1`：临时隔离中模拟全部 7 个 Compose tag 缺失、Registry 不可达，候选器自动选择完整离线 tar 并实际装载。7/7 linux/amd64、Server/Edge revision 验证通过，原镜像 ID、容器集合保持，临时标签和测试目录已清理；load 用时 82.399 秒。独立首次安装 Plan 返回 `FirstInstall=true`、`ExistingRelease=false`，完整本地镜像集选择 `local-complete`。
- `lmm-docker-test.ps1 -Action build` 复核：固定运行层缓存命中并于 1.6 秒构建完成；专用 `lmm-test-builder` 的 Server 构建仍因 Docker Desktop BuildKit gRPC 头 `x-docker-expose-session-sharedkey` 包含非可打印字符失败。未绕过改用默认 builder；无新 FPK、release tar、NAS 操作。
- NAS GHCR 连通性、主机侧拉取认证、Docker/Compose 版本及 App Center 升级行为仍未核验；需完成交互式 trim-cli OAuth 后只读检查。LMM `scraper-proxy` 只用于容器业务请求，不能推定为 Docker daemon 镜像拉取代理。

## 2026-10-28 — LMM 2.1.1 包候选状态

- 已生成 2.1.1 完整七镜像离线 tar 与 FPK，源码发布提交 `0820dff9f7d12608ca901b8914ae0eebea63b8b7`；SHA-256 分别见 `CHANGE_LOG.md` 的 `LMM 2.1.1 离线包规范与发布门禁复核`。
- 隔离升级/回退测试、镜像/FPK 预检、Controller 49/49 通过；首次原生媒体授权回归暴露测试夹具控制目录配置错误，已修正夹具。重跑受 Alpine `apk add` 容器网络/等待阻塞，尚未进入业务断言。
- 当前状态：仅为候选包，原生授权回归未通过完整重跑；在拿到成功退出码前不标记可安装验收通过。未连接、上传或部署 NAS。
- 开发规范现已写明固定 FFmpeg 层耗时实测及其不代表 NAS 增量安装，并再次明确离线包必须含 Compose 全部七个镜像。

## 2026-10-28 — Registry 自动选择接入本地 lifecycle

- 已新增 `fnos/cmd/image_update_controller.py`，由 root `main status` 自动选择本地完整、Registry 分层拉取或离线 TAR 回退；只有镜像全部校验通过后才进入现有容器授权重建。
- 隔离单元场景 4/4、既有 Controller 49/49 通过；未连接或修改 NAS，未重新生成正式包。
- 当前 2.1.1 FPK/TAR 不含本次 lifecycle 改动，不能作为本次自动增量更新实现的交付包；下一步需按当前源码重新构建并通过完整发布门禁。

## 2026-10-29 - Registry 生命周期与安装规范更新

- 本轮增加了 root lifecycle 镜像自动选择控制器及并发锁，隔离测试 4/4、fnOS Controller 49/49 通过。
- 规范已固定：首次安装或 Registry 不可用时使用完整七镜像 tar；已有安装升级优先本地层和 Registry 缺层拉取，正常情况下只上传 FPK。完整 tar 继续作为离线回退，不嵌入 FPK。
- 2.1.1 既有产物不包含本轮控制器；下一合法版本必须重新构建并通过完整发布门禁。当前不连接、不上传、不部署 NAS。

## 2026-10-29 - 2.1.2 候选包已完成

- 2.1.2 tar/FPK 已生成并完成本地发布门禁、实际 tar load 及 7/7 镜像校验；源码 revision 为 `928386a78309473f6f3088a3aad2cb90f9f0c354`。
- 以后已有安装的普通升级通常只上传 FPK：root lifecycle 复用本地层并拉取缺失层；首次安装、Registry 不可用或回退才需要完整 tar。当前未在 NAS 部署，需用户手动安装后再记录真实 fnOS 耗时。
- 运行层重复 apt 安装已从 Dockerfile 移除，后续应用镜像构建复用固定 FFmpeg runtime；本机 host publish 构建因 BuildKit NuGet 恢复长时间无输出而改用已验证本地 .NET 发布目录，需后续在 CI/构建机复核标准 Docker build 网络条件。

## 2026-10-29 - 2.1.2 Registry 发布完成

- 2.1.2 Server/Remote Edge 已按用户授权推送到既有 GHCR；远端 digest 与本地 tar/FPK 门禁记录一致。
- 之前 fnOS 报 `manifest unknown` 的原因已消除。重试 2.1.2 时已有安装无需再次导入 tar；若 Registry 临时不可用，再使用离线 tar 回退。

## 2026-10-29 - 下一部署整改项

- 记录 fnOS 应用中心预拉取先于镜像增量控制器的问题。下一版本必须将镜像准备前置到 Compose 启动前，并用真实 fnOS 升级确认只拉缺失层。
## 2026-10-29 — fnOS OAuth 恢复后的现场核验

- fnOS `system info` 返回模型 `[10,152,128]`；应用中心显示 `localmediamanager` 版本 `2.1.1`、状态 `start`。
- Docker Compose 项目 `localmediamanager` 存在，配置位于 `/vol1/@appcenter/localmediamanager/docker/docker-compose.yaml`，但 `docker container ls --all` 未发现该项目的任何容器；当前只看到独立的 `hermes` 运行容器和已退出的 WAL 维护容器。
- 本地镜像清单包含 Remote Edge `2.1.5`，但未看到匹配的 Server `2.1.5`；同时存在历史 Server 1.8.0、1.8.3、2.0.0-authfix 镜像。Compose 当前运行态尚未具备可安全升级的完整镜像集合。
- 本轮未启动、重建、拉取或删除任何容器/镜像；未读取到正式数据库路径或关键数据数量。由于应用处于无 LMM 容器状态，后续升级必须先完成正式 `/data` 挂载与数据库只读核验，禁止直接启动可能指向空目录的 Compose。
# 2026-10-29 当前轮次

- 用户负责 NAS 手动上传；本轮临时上传的 tar、FPK 和离线副本已删除，NAS 只保留原有数据库、备份和应用状态。
- Windows 本地产物已就绪：`artifacts/fnos-release-2.1.6/localmediamanager-images-2.1.6.tar`、`artifacts/fnos-release-2.1.6/localmediamanager-2.1.6.fpk`。待用户导入七镜像后，再进行 NAS 标签/架构复核和 FPK 安装验收。

# 2026-10-29 NAS 镜像导入复核

- 用户已手动导入七镜像；NAS 逐项核对通过，均为 `linux/amd64` 且标签准确：Amane 0.22.0、nginx 1.27-alpine、Remote Edge 2.1.6、Server 2.1.6、MetaTube 1.4.0、Squid 6.6-24.04_beta、Xray 26.9.9。
- 当前尚未发现 `localmediamanager-2.1.6.fpk`，因此未执行升级；正式数据库和历史备份未修改。

# 2026-10-29 升级前门禁

- 七镜像已在 NAS 导入并核验通过。升级前 DB/WAL/SHM 快照位于 `/vol1/@appdata/localmediamanager/data/data/backups/pre-2.1.6-20261029-2350`。
- FPK 位于用户上传目录 `/vol1/1000/1/localmediamanager-2.1.6.fpk`。fnOS CLI install/task 返回 `10236`，未安装；应用仍为 2.1.1，已清理 0 字节临时 tpk。下一步必须使用 App Center 原地更新入口。


## 2026-11-02 — 2.3.9：升级后 LMM 镜像保留清理（已构建、未部署）

- 源码 revision：`c9a716878caf9937f9937a24756331f8beeb9e14`；新增受限 `image_retention.py`，只处理固定 LMM 三仓库的版本 tag，保留当前及最近两个版本，容器引用或 Docker 查询失败时安全跳过。
- 产物：`artifacts/fnos-release-2.3.9/localmediamanager-images-2.3.9.tar` 与 `artifacts/fnos-release-2.3.9/localmediamanager-2.3.9.fpk`。
- 本地验证：镜像 tar/FPK 发布预检退出码 0；安装预检、镜像保留、媒体控制器专项共 67/67；三镜像 linux/amd64、同一 revision、固定 tag 与 `pull_policy: never`。
- NAS：未连接、未上传、未安装、未升级；真实 App Center 清理时序与平台事件仍待真机确认。
## 2026-11-04 — 2.5.7：收敛截图资源占用（已构建、未部署）

- 源码提交：`8a187802a967fe06182cbc03a330057ca2e59d33`；正式产物绑定该完整 OCI revision。
- 变更：截图候选生成改为每个任务串行；截图任务池上限 2；默认截图任务并行数 1，范围 1–2；FFmpeg 自身线程参数保留。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.5.7.tar` SHA-256 `3EDFE7B49B3C0FFE578F93495B21B51D800322EEFFE70D2BBBB99B98E193E962`；`artifacts/fnos-release/localmediamanager-2.5.7.fpk` SHA-256 `330593639107DAE89AC746F08FBAF10CBE32CC94FFBF499CBF87746EEC98392F`。
- 镜像：Gateway `sha256:d6cc8c0d327662cb925e5b70cbdcf022d60a66ac253ba78bafe68bf1f36dc2d0`；Server `sha256:b583e8621b9630fb2ac439a39d5d8ea6188417cc527304cb076d0ff185593896`；Remote Edge `sha256:f5ca3936f290c0b89ff43e692e0c3e3095e7e4f8ff736235632d44852e8d1ff3`。
- 验证：截图/同步专项 146/146；Web 生产构建；镜像 tar 完整性和 FPK 内容核验通过。`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- NAS：未连接、未上传、未安装、未升级，未迁移或修改数据。

## 2026-11-04 — 2.5.8：简化截图设置（已构建、未部署）

- 源码提交：`05e280d1abf4367539ac97ee5c37a5bc3cc99b1e`；正式产物绑定该完整 OCI revision。
- 变更：移除用户可见的 FFmpeg 线程数设置；截图任务并行数量默认 1，可设置 1–5；FFmpeg 线程由内部自动管理；旧设置字段兼容读取。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.5.8.tar` SHA-256 `A9C1EEA490F331BC004762E65388F2213D9C4B85353AAE87254D83238F1E918B`；`artifacts/fnos-release/localmediamanager-2.5.8.fpk` SHA-256 `6ACD821C7F1942C2FE5297E96BE5DA100418ABF4D27548C4244C07F74DEC7C0D`。
- 镜像：Gateway `sha256:2912844fe29854d1204389eba7c0b5cf908c37db40bca4d0b84f6aa209a29969`；Server `sha256:4e38543dbe0d5a78f94b85640b5ebfba793ec885842e5463ffc9297e9d552f9e`；Remote Edge `sha256:e3669c96707c967f83d42652ecd13a647936214fe7fc85df5a589ac14f53136a`。
- 验证：截图设置专项 48/48；Web、镜像 tar 和 FPK 内容核验通过；`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- NAS：未连接、未上传、未安装、未升级，未迁移或修改数据。


## 2026-11-15 — 2.7.3：NAS newest 分页 SQL 优化（已构建、待用户安装）

- 源码提交：`99ebe53edbd35cb56f873f4cfcf21385819cf6a6`；Server、Gateway、Remote Edge 产物均绑定该完整 revision。
- 变更：`/api/videos` 默认 `newest` 使用两阶段分页查询，先取得当前页 MovieId，再计算完整卡片字段；其他排序路径保持不变。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.7.3.tar` SHA-256 `234759E9534A5D2710FC56F4264346880380EFCEB9DDF33ACFB952A2B6075AB5`；`artifacts/fnpack-installfix/localmediamanager-2.7.3.fpk` SHA-256 `030CA3464ECD56CC2487E5E924E85484EB5DA1830385A2EFD6180719C19DA912`。
- 镜像：Server `sha256:bc9af275805a2f7fd1aa987ffa78c000ade9ff062553ccd4eb52645bcefbab0a`；Gateway `sha256:1c4c4cd619bbc5d7420262caf866ddd4d1ca9ceb360d23b492edbae2d8ff264a`；Remote Edge `sha256:622e5790901647a54bff06328e9ccea94c94295424181424bcb45c108d41ff05`。
- 验证：镜像 tar 完整性、FPK 内容、Compose/版本门禁、Web 构建、fnOS 媒体授权回归通过；未连接、未上传、未安装 NAS，未修改数据库或媒体数据。真机性能前后对比待用户安装后执行。

## 2026-11-16 — 2.7.8 本地发布（未部署 NAS）

- 源码 revision `d7984e6894f88859130d3b74523a32b978dd45db`；Windows 安装包、三镜像合并 tar 和 FPK 已生成并通过发布预检与 fnOS 媒体授权回归。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.7.8.tar`（SHA-256 `14FDCAC3287063AA38A83FA27A707FBBD9C7DE00583FD42AB418AD5F7506A24F`）；`artifacts/fnos-release/localmediamanager-2.7.8.fpk`（SHA-256 `64301C47B1EAF6F933C69EE6E8264472ED6B2DAACF87222309F4F250D75777C1`）；Windows NSIS（SHA-256 `7090A3086DCC990E6649E44E210CACB4D624C7F0F13AF7FFD476B8957F806ABE`）。
- 验证：Bridge 970/970、Web/TypeScript、Release 构建、FPK/tar 预检和 `FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS`；未连接、上传、安装或升级真实 NAS，未 push。
- 真机待办：按手动 tar → FPK 顺序安装，复核首页/影片墙性能、119 条缺失文件、8111 条图片异常、Legacy 图片回退、内嵌定向补全和删除耗时。

## 2026-11-16 — 2.7.9 图片链路本地发布（未部署 NAS）

- 源码 revision `3319498eb97a1a90e22e73457e047ea89ea79354`；Windows 安装包、三镜像合并 tar 和 FPK 已生成并通过发布预检与 fnOS 媒体授权回归。
- 产物：`artifacts/fnos-release/localmediamanager-images-2.7.9.tar`（SHA-256 `63C4193F332AA9635B5BB0A4C28B80396C042E73102742B5112613193E6A8EBB`）；`artifacts/fnos-release/localmediamanager-2.7.9.fpk`（SHA-256 `B5EC91EA31AF11F6F8D43DD07DC9121D8B11B86DA3ABCF285E67397933385871`）；Windows NSIS（SHA-256 `7BFD9F1C77DA5E73EE3B94798CC067441F889AD72C7BEF2358C6EFC39DA44EDB`）。
- 变更：卡图 720→400、缓存 V5、批量图片 ticket + 页面预取；其余继承 2.7.8。
- 验证：Bridge 970/970、Web/TypeScript、Release 构建、FPK/tar 预检和 `FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS`；未连接、上传、安装或升级真实 NAS，未 push。
- 真机待办：安装 2.7.9 后重新采集性能诊断，对比 IMAGE_TOTAL/IMAGE_TICKET_READY、影片墙翻页和 119/8111 数字。

## 2026-11-17 — 2.8.2 构建完成，待用户安装

- 当前真机可访问版本仍为 2.8.1（健康接口可访问）；用户已安装 2.8.1，2.8.2 尚未安装。
- 2.8.2 源码 revision `5682113797ab1bf3bcd8975e6dd25aebbcde7632`；Windows/镜像 tar/FPK 已生成，Bridge 970/970、TypeScript/Web、三镜像同 revision、fnOS release preflight 均 PASS；`FNOS_PLATFORM_EVENTS=NOT_TESTED`。
- 2.8.2 内容：健康分析补齐 `Thumbnail`/`GeneratedCard` 字典键；数据问题页图片关联改为页内预检/执行；原生 install/config callback 启动既有授权 worker。真实效果未验收。
- 2.8.1 现场曾出现媒体库 Offline、容器 `LMM_MEDIA_AUTHORIZED=0`、无媒体挂载；已按原映射手工恢复 Server，当前 4 库 Online、影片 9,445、图片接口恢复，但这是人工恢复，不是 2.8.2 自动授权验收。
- 当前“资料完整/已同步”仍可能停留在旧快照；2.8.2 安装后需运行健康分析并核对影片/图片/NFO 数量。
- 详情页图片“损坏”仍需具体番号；不得在缺口径/挂载证据下归因。
- 回滚点：保留 2.8.1 现场数据库备份与 2.8.1 安装包；2.8.2 安装前须备份 `/vol1/@appdata/localmediamanager/data`，不得卸载清理数据。
## 2026-11-18 — 2.8.4 WIP 优化，未安装

- 当前正式 NAS 仍为 2.8.3，4 个媒体库 Online，9,445 部影片；数据未改动。
- 已在 fnOS 授权列表加入 `/vol1/1000`、`/vol3/1000` 两个存储根（连同原 7 条，共 9 条），但当前 2.8.3 容器仍只有旧 4 个挂载；新增 `/截图` 尚未出现在 LMM 选择器。
- 同版本 FPK 应用中心不允许再次安装，因此根挂载要等 2.8.4 统一打包后安装；安装回调应一次性挂载全部已授权根。
- 2.8.4 WIP 已完成：删除预检复用、同步批量校验单查询、截图批量任务查询与日志批量化、数据问题页内嵌定向补全、媒体根授权状态 UI。
- 验证：Bridge 970/970、TypeScript PASS；未生成 2.8.4 产物、未安装、未 push。
- 剩余：冷搜索首请求、Dashboard 后台快照；正式安装后需验证根目录、`/截图`、媒体库、健康分析和图片。
## 2026-11-18 — 2.8.4 产物完成，待安装

- 源码 revision `b66af339a60da4d0a13c10b898e0f61d79614006`；镜像 tar SHA-256 `4C86CBB82226F0D7923CB34C1F84BC32CDDB4F18CDAA61D32EE580472D2BCB36`；FPK SHA-256 `2C8C372A4DE4290A6BD60571C12B620EBC72883C41F55619C5E4DDC7C1DA18DB`。
- Bridge 970/970、TypeScript、三镜像同 revision、完整 fnOS release preflight PASS；原生授权回归 PASS。
- 包含：删除 fsync 等待移除、删除预检复用/metadata 预检瘦身、同步批量校验单查询、截图批量任务查询/日志批量化/坏帧跳过人物检测、MetadataRepair Thumbnail 修复、媒体根授权状态 UI、页内定向补全。
- 当前 NAS 仍 2.8.3，4 库 Online，9,445 部；未上传/安装/ push。安装 2.8.4 后需验证媒体根（/vol1/1000、/vol3/1000）、/截图、MetadataRepair 预演、删除耗时。
- 2.8.4 首次预检出现一次原生后台授权轮询时序失败；单独复跑与第二次完整预检 PASS，记录为已知非确定性，安装后仍需观察。