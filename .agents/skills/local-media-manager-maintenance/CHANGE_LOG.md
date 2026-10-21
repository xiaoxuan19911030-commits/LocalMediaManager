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

