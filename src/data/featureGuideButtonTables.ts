import type { FeatureGuideCard, FeatureGuideSection } from './featureGuideData'

export const GUIDE_BUTTON_CARDS: Record<string, FeatureGuideCard> = {
  homeButtons: {
    id: 'home-buttons-ref',
    title: '首页与侧边栏全部按钮速查表',
    badge: '速查表',
    entry: '侧边栏 → 首页 / 左侧全局导航',
    route: '/',
    guideTarget: 'home-core',
    guideTip: '首页仪表盘四大核心区域（核心总览 / 资料状态 / 需要处理 / 数据问题处理）均支持点击数字卡一键直达！',
    description: '汇总左侧导航壳层与首页仪表盘的全部常用按钮、规则弹窗及卡片直达入口。',
    buttonTable: {
      headers: ['区域 / 控件', '界面精确按钮 / 入口', '作用与使用说明'],
      rows: [
        {
          location: '左侧导航壳层',
          buttons: ['全局搜索 (/)', '立即锁定', '任务中心角标', '指南', '反馈', '发现新版本'],
          note: '开启密码锁后顶部品牌旁出现锁头一键锁屏；活动任务在任务中心旁显示数字角标（上限 999+）；左下角常驻「指南」与「反馈」，检测到新版时展示版本徽章。',
        },
        {
          location: '首次空库引导',
          buttons: ['暂时隐藏', { label: '立即授权媒体目录', tone: 'primary' }, '一键启动 Docker'],
          note: '首次尚无媒体库时显示「4 步快速上手」引导；Windows 桌面端检测到 Docker Desktop 未启动时，顶部给出「一键启动 Docker」并自动轮询就绪。',
        },
        {
          location: '首页顶部栏',
          buttons: ['刷新统计', '影片墙', '搜索'],
          note: '立即重算首页仪表盘与智能整理统计，或直接跳转影片墙 / 全局搜索页。',
        },
        {
          location: '资料状态规则',
          buttons: ['检测项 N/16（滑块图标）', '恢复默认 (9 项)'],
          note: '打开「缺少信息检查项」弹窗，在默认 9 项核心字段（番号、标题、日期、片商、演员、来源标签、封面、背景图、NFO）与 7 项可选字段（导演、系列、简介、时长、我的标签、剧照、截图）间自由勾选；保存或关闭时会缩小飞入滑块图标提示入口位置。',
        },
        {
          location: '状态与问题卡片',
          buttons: [
            { label: '已同步 / 缺少信息 / 未同步', tone: 'code' },
            { label: '缺失文件 / 缺少字幕 / 孤立资源', tone: 'code' },
            { label: '重复影片 / 失败任务', tone: 'code' },
          ],
          note: '点击任一数字卡片直接带着对应筛选条件跳转影片墙、任务中心或智能整理页；「缺少字幕」还支持一键扫描本地字幕或批量补全。',
        },
        {
          location: '可能喜欢',
          buttons: ['换一批', '浏览影片墙', { label: '卡片 ×（不感兴趣）', tone: 'code' }],
          note: '按你的评分、播放次数与演员/标签偏好推荐未看影片；悬停卡片底部查看推荐理由，点 × 永久跳过该推荐并自动补齐新片。',
        },
      ],
    },
    keywords: ['首页按钮', '侧边栏', '检测项', '可能喜欢', '速查表'],
  },

  homeShortcuts: {
    id: 'home-shortcuts-ref',
    title: '全站与播放器完整快捷键速查表',
    badge: '快捷键',
    entry: '全局页面 / 影片墙 / 详情页 / 悬浮影院播放器',
    route: '/settings?section=shortcuts',
    guideTarget: 'settings-shortcuts',
    guideTip: '全站快捷键开关与方向键快进/快退秒数都可以在这里按习惯自定义。',
    description: '桌面浏览器与 Windows 客户端常用键盘快捷键一览，可在「设置 → 快捷键」中开关或微调。',
    buttonTable: {
      headers: ['快捷键', '生效范围', '功能说明'],
      rows: [
        {
          location: '聚焦搜索',
          buttons: [{ label: '/', tone: 'code' }, { label: 'Ctrl + K', tone: 'code' }, { label: 'Esc', tone: 'code' }],
          note: '在任意页面瞬间聚焦并全选全局搜索框；在搜索框内按 Esc 先清空内容，再按失焦。',
        },
        {
          location: '翻页与切图',
          buttons: [{ label: '←', tone: 'code' }, { label: '→', tone: 'code' }, { label: 'Ctrl + G', tone: 'code' }],
          note: '影片墙翻上一页 / 下一页（Ctrl + G 直接跳指定页码）；详情页切换上一部 / 下一部；大图查看器切换上一张 / 下一张。',
        },
        {
          location: '详情页快捷操作',
          buttons: [{ label: '1 – 5', tone: 'code' }, { label: '0', tone: 'code' }, { label: 'P', tone: 'code' }, { label: 'Esc', tone: 'code' }],
          note: '1–5 直接打星并自动收藏（重复按当前星级或按 0 清除评分）；P 立即播放影片；Esc 返回上一页或退出多选。',
        },
        {
          location: '播放器播控',
          buttons: [
            { label: 'Space', tone: 'code' },
            { label: '← / →', tone: 'code' },
            { label: '↑ / ↓', tone: 'code' },
            { label: 'M', tone: 'code' },
            { label: 'F', tone: 'code' },
            { label: 'S', tone: 'code' },
          ],
          note: '播放/暂停、按设置秒数快退/快进、音量 ±5%（滚轮亦可）、静音、全屏（双击画面亦可），以及 S 一键截取当前画面并置顶锁定。',
        },
      ],
    },
    keywords: ['快捷键', '键盘', 'Ctrl+K', 'Space', '截帧', '翻页'],
  },

  wallButtons: {
    id: 'wall-buttons-ref',
    title: '影片墙筛选、显示浮层、多选编辑与右键菜单速查表',
    badge: '速查表',
    entry: '侧边栏 → 影片墙（吸顶工具条 / 显示浮层 / 多选编辑 / 右键）',
    route: '/media',
    guideBanner: true,
    guideTip: '影片墙顶部工具条已吸顶固定，右侧按钮与卡片右键菜单的功能都可以在本表逐项对照。',
    description: '集中列出影片墙搜索、6 组筛选、显示设置浮层、多选编辑栏以及单卡/批量右键菜单的全部精确按钮。',
    buttonTable: {
      headers: ['入口 / 触发方式', '界面精确按钮 / 选项', '作用与操作效果'],
      rows: [
        {
          location: '搜索与 AI 语义',
          buttons: ['搜索框', 'AI 智能搜索', '改用原文搜索', '尝试 AI 语义搜索'],
          note: '支持按标题、番号、演员、标签检索；输入自然语言（如「2024 年以后的五星治愈片」）可点星光图标由 AI 转为结构化筛选，不满意可一键切回原文搜索。',
        },
        {
          location: '6 组筛选与排序',
          buttons: ['收藏评分', '资料状态', '图片', '标签', '媒体库', '排序', { label: '一键清理缺失影片', tone: 'danger' }],
          note: '再次点击当前排序字段即正序/倒序切换；「标签」筛选支持搜索并切换「我的标签 / 同步标签」；筛出缺失文件时顶部出现红色「一键清理缺失影片」；顶部条底边把手可收起筛选栏。',
        },
        {
          location: '「显示」浮层',
          buttons: ['封面方向（竖版 / 横屏）', '浏览模式（分页 / 瀑布流）', '卡片大小 70%–150%', '图片来源（海报 / 缩略图 / 背景图）'],
          note: '横屏大卡统一采用 3:2 比例与三列同构 2 行底栏（第 1 排日期 / 番号或标题 / 评分，第 2 排标题、单视频体积或合集体积与子目录数）；横竖屏切换自动联动推荐图片来源；关闭浮层播放缩小飞入按钮引导动画；瀑布流触底自动续载并显示右下角「回到顶部」。',
        },
        {
          location: '右上角快捷按钮',
          buttons: [{ label: '多选编辑', tone: 'primary' }, '随机', '刷新', '清空'],
          note: '「多选编辑」开启批量编辑栏；「随机」在当前筛选内随机抽一页挑片；桌面卡片底部直接点 1–5 星即可评分并自动收藏，重按清除评分。',
        },
        {
          location: '多选编辑栏',
          buttons: ['全选当前页', '全选当前筛选', '清空选择', '同步', '评分', '标签', '截图', '重命名', { label: '删除', tone: 'danger' }, { label: '完成', tone: 'primary' }],
          note: '批量「标签」支持 + 添加 / − 移除并在每组末尾就地 + 新建标签；批量「删除」自动拆分普通库与只读库分两步确认；按 Esc 或点「完成」退出多选。',
        },
        {
          location: '单卡右键菜单',
          buttons: ['同步信息', '编辑元数据 / NFO', '重命名', '裁切封面 ▸', '生成截图', '生成 GIF', '打开位置', { label: '永久删除原始影片', tone: 'danger' }],
          note: '移动端为卡片右上 ⋮；无需进详情页即可单部同步、微调竖版封面居左/居中/居右/智能裁切、补截图或 GIF、定位本地文件或触发安全删除。',
        },
        {
          location: '批量右键菜单',
          buttons: ['批量同步信息', '批量评分', '批量编辑标签', '批量生成截图 / GIF', '批量重命名', '创建影片聚合 / 查看聚合成员', { label: '永久删除原始影片', tone: 'danger' }],
          note: '多选 ≥2 部同系列/多版本影片可「创建影片聚合」或「追加到已有聚合」，选中已聚合影片可「查看聚合成员」随时解除，绝不动磁盘文件。',
        },
      ],
    },
    keywords: ['影片墙按钮', '右键菜单', '多选编辑', '影片聚合', '显示浮层', '随机'],
  },

  librariesButtons: {
    id: 'lib-buttons-ref',
    title: '媒体库页面全部按钮与菜单速查表',
    badge: '速查表',
    entry: '侧边栏 → 媒体库（顶部栏 / 卡片 / ⋮ 菜单 / 编辑弹窗）',
    route: '/libraries',
    guideOpenEditor: 'first',
    guideTarget: 'lib-editor-source',
    guideTip: '已为你打开媒体库编辑弹窗，可对照速查表核对每一项按钮与开关的精确作用。',
    description: '完整对照媒体库页面顶部按钮、每张库卡片快捷按钮、⋮ 菜单及编辑弹窗内全部选项。',
    buttonTable: {
      headers: ['入口位置', '界面精确按钮', '作用与注意事项'],
      rows: [
        {
          location: '页面顶部栏',
          buttons: ['增量扫描', '全量扫描', { label: '+ 新建媒体库', tone: 'primary' }, '刷新', '预览并清理残留记录'],
          note: '「增量扫描」跳过未改动目录速度极快；「全量扫描」彻底复核全部文件存在性与跨库重链；若有已删库残留记录，顶部自动弹出「预览并清理残留记录」（仅清库内残留，不动原文件）。',
        },
        {
          location: '媒体库卡片直达',
          buttons: ['查看影片', '强制刷新云端', '低速截图', '刷新本地资料', '清理缺失', '继续扫描 / 停止扫描', '查看任务'],
          note: '「强制刷新云端」仅远程网盘库显示；「低速截图」在网盘挂载/远程网盘库显示；「刷新本地资料」仅只读资料库显示；有缺失文件时「文件可用率」右侧出现「清理缺失」。',
        },
        {
          location: '卡片 ⋮ 更多菜单',
          buttons: ['单库增量扫描', '单库全量扫描', '整理文件', '清理缺失记录', '编辑媒体库', { label: '删除媒体库', tone: 'danger' }],
          note: '「整理文件」仅本地标准库可见，可在「集中存储」与「单片目录归档（含单演员目录）」间安全预演迁移；「删除媒体库」仅移除数据库记录，绝不删硬盘或网盘原文件。',
        },
        {
          location: '新建 / 编辑弹窗',
          buttons: [
            '本地 / NAS ｜ 网盘挂载目录 ｜ 远程网盘',
            '启用媒体库',
            '自动归档影片',
            '按演员建目录',
            '扫描时自动导入本地 NFO / 图片',
            '移动外挂字幕到软件目录',
            '扫描忽略列表',
            '应用内授权新目录',
            '添加目录（无上限）',
            '更多可选设置 / 排除规则',
          ],
          note: '单库支持添加任意多个来源目录（无数量上限）；两排 4 个开关仅本地标准库显示且默认全关；只读库弹窗内展示「扫描忽略列表」随时单条恢复或清空；展开「更多可选设置」可填备注与 glob 排除规则（如 sample*、*.txt）。',
        },
      ],
    },
    keywords: ['媒体库按钮', '整理文件', '删除媒体库', '增量扫描', '全量扫描', '清理缺失', '添加目录'],
  },

  actorsButtons: {
    id: 'actors-buttons-ref',
    title: '演员墙与演员详情页全部按钮与菜单速查表',
    badge: '速查表',
    entry: '侧边栏 → 演员 / 演员详情页',
    route: '/actors?actorTab=all',
    guideTarget: 'actors-maintenance',
    guideTip: '演员墙顶部操作栏与演员详情页全部按钮、4:5 裁切和自定义演员操作均列在本表。',
    description: '汇总演员墙顶部筛选/整理工具、自定义演员专用栏、演员详情页操作栏、头像菜单与资料编辑弹窗的全部按钮。',
    buttonTable: {
      headers: ['视图 / 位置', '界面精确按钮', '详细功能说明'],
      rows: [
        {
          location: '演员墙筛选与样式',
          buttons: ['媒体库', '6 维排序（收藏/作品/身高/三围/出道）', '全部 / 同步 / 收藏 / 自定义', '标准卡 / 沉浸卡'],
          note: '支持按作品数、身高、胸/腰/臀围、出道年份等排序；卡片右上星标快速收藏，桌面悬停右下角点「编辑」直改基础信息。',
        },
        {
          location: '演员墙整理与补全',
          buttons: ['整理重复 (N)', '识别推荐演员', { label: '补全全部演员', tone: 'primary' }, 'AI 全库识别马甲/别名重复'],
          note: '「整理重复」可改主名勾选合并（原名保留别名）；「识别推荐演员」从无番号目录/标题提取候选并支持 AI 去噪；「补全全部演员」按 Amane → MetaTube → 日文维基自动补齐档案与头像，跳过已识别男优与脏词。',
        },
        {
          location: '顶部 ⋮ 更多菜单',
          buttons: ['清理空演员', '同时清理已识别男优 / 脏词（可选）', '检查关系'],
          note: '「清理空演员」默认预览 0 部关联影片的空演员；可按需勾选同时清理男优或网页脏词（自定义、手工编辑、已收藏演员默认保护，绝不动影片）；「检查关系」修复历史损坏关联。',
        },
        {
          location: '「自定义」视图专用栏',
          buttons: [{ label: '新建演员', tone: 'primary' }, '库内识别推荐', '补全关联', '合并演员'],
          note: '新建自定义演员时可勾选「创建后自动扫描并关联库内匹配影片」；「补全关联」一键为全部自定义演员重扫全库；删除前自动预检关联影片。',
        },
        {
          location: '详情页顶部与 ⋮ 菜单',
          buttons: ['返回', '收藏 / 已收藏', '补全缺失资料与头像', 'AI 补全简介/别名', '从关联作品选封面', { label: '编辑资料', tone: 'primary' }, '合并到其他演员…', '重新拉取头像', '扫描关联匹配影片'],
          note: '单候选直接补全、多候选弹窗择优；「从关联作品选封面」从关联海报里挑图直进 4:5 裁切；自定义演员另含「上传头像」与「联网补全日系资料」。',
        },
        {
          location: '头像菜单与编辑弹窗',
          buttons: ['上传本地图片…', '从关联作品选封面', '重新联网拉取', '选框大小 25%–100%', '专属目录绑定', '逐字段保护锁', '还原 / 保存资料'],
          note: '点击演员头像弹出 3 项换图菜单并支持 4:5 拖拽滚轮裁切；编辑弹窗可绑定自定义演员专属文件夹，每个字段右上角带独立保护锁防联网覆盖。',
        },
      ],
    },
    keywords: ['演员按钮', '整理重复', '识别推荐演员', '补全全部演员', '清理空演员', '4:5 裁切', '专属目录'],
  },

  tagsButtons: {
    id: 'tags-buttons-ref',
    title: '标签页 6 大分类与全部按钮速查表',
    badge: '速查表',
    entry: '侧边栏 → 标签',
    route: '/tags?category=all',
    guideTarget: 'tags-duplicates',
    guideTip: '标签页顶部整理按钮、6 大分类、跨类型合并与单标签操作全部整理在本表。',
    description: '汇总标签页 6 大分类索引、自定义标签新建、批量选片、三页签重复整理与源站标签防复活删除的全部按钮。',
    buttonTable: {
      headers: ['位置 / 功能', '界面精确按钮 / 入口', '详细说明'],
      rows: [
        {
          location: '6 大分类与筛选',
          buttons: ['全部', '导演', '标签（同步）', '系列', '厂商', '自定义', '媒体库 / 排序 / 收藏筛选'],
          note: '「标签」为刮削同步标签，「自定义」含你的私人标签及「未分类（NFO 导入）」分组；所有实体卡片均支持星标收藏；图标颜色自动跟随主题强调色。',
        },
        {
          location: '新建与批量选片',
          buttons: [{ label: '+ 新建标签', tone: 'primary' }, '＋ 新建主分类', '批量添加影片'],
          note: '新建自定义标签时可同时新建主分类；在自定义标签卡片或标签影片墙顶部点「批量添加影片」可勾选多部片一次打标；详情页与批量弹窗组尾也支持 + 就地快建。',
        },
        {
          location: '整理重复标签（三页签）',
          buttons: ['整理重复标签', '同步标签', '导入的 NFO 标签', '跨源重复', '是否包含自定义标签（默认关）'],
          note: '前两页分别只在同源内部查重；「跨源重复」默认关闭「包含自定义标签」（只处理 NFO 与同步标签），保护私人标签不被意外覆盖。',
        },
        {
          location: '合并标签与后缀补全',
          buttons: ['合并标签（支持跨类型合并）', '合并所选 (N)', '按文件名后缀补全标签'],
          note: '支持主标签与自定义标签自由跨类型合并，自动写入防复活重定向规则；「按文件名后缀补全标签」只增不减识别字幕 / AI-破解 / 无码 / 有码。',
        },
        {
          location: '行内编辑与防复活删除',
          buttons: ['+ 在此分类下新建标签', '重命名分类', '删除空分类', '编辑标签', { label: '删除标签', tone: 'danger' }],
          note: '支持删除源站主标签并写入防复活黑名单（后续同步不再自动加回）；删有关联影片的自定义标签会先拦截并可跳转查看关联影片，无关联删除支持 Toast 一键撤销。',
        },
      ],
    },
    keywords: ['标签按钮', '整理重复标签', '合并标签', '跨类型合并', '批量添加影片', '防复活'],
  },

  aiButtons: {
    id: 'ai-buttons-ref',
    title: 'AI 智能助手全部按钮与配置项速查表',
    badge: '速查表',
    entry: '侧边栏 → AI 智能助手',
    route: '/ai-providers',
    guideTarget: 'ai-configure',
    guideTip: 'AI 全程可选，不配置零上传；本表汇总 AI 服务配置及 5 大快捷工具的全部按钮。',
    description: '涵盖 AI 服务商配置弹窗、缺失资料补全、批量翻译、演员 AI 查重、视觉识图查番号与自然语言搜索的全部按钮。',
    buttonTable: {
      headers: ['模块 / 工具', '界面精确按钮与配置项', '能力说明'],
      rows: [
        {
          location: 'AI 服务配置弹窗',
          buttons: [{ label: '配置 AI 服务', tone: 'primary' }, 'xAI Grok / OpenAI / DeepSeek / OpenRouter', '拉取模型', '测试连接', '协议模式', '思考程度 5 档'],
          note: '支持官方地址或中转站；可分别开关「启用联网搜索」「跟随来源网络代理」「允许视觉查番号（默认关）」及 5 项精细接管范围。',
        },
        {
          location: '缺失资料 AI 补全',
          buttons: ['前往问题中心发起', '详情页 AI 补全', '缺项 / 全部（NFO 视图）', '重新联网查询', '加入忽略名单', { label: '应用 N 项更改', tone: 'primary' }],
          note: '先预览后写入，可逐条勾选建议字段、演员、库内已有标签匹配与候选图（已锁定图片受保护）；确定补不到的影片可「加入忽略名单」。',
        },
        {
          location: '批量标题 / 简介翻译',
          buttons: ['打开批量翻译', '刷新候选', '翻译标题 / 翻译简介', { label: '开始批量翻译', tone: 'primary' }, '停止后续批次'],
          note: '纯文本轻量翻译（不联网省 Token），每批 10 部流式推进并自动保留外语原片名到「原始标题」字段。',
        },
        {
          location: '演员 AI 查重与合并',
          buttons: ['前往演员页查重', 'AI 全库识别马甲/别名重复', '停止'],
          note: '识别同一演员的日文原名、繁简体译名与艺名马甲，按置信度分组并支持逐组改主名合并。',
        },
        {
          location: '视觉识图查番号',
          buttons: ['筛选未识别番号影片', 'AI 识图查番号', '开始识图查番号', '来源核对', { label: '采纳并同步资料', tone: 'primary' }],
          note: '需主动开启「允许视觉查番号」；仅上传你亲手勾选的 1–3 张压缩截图，支持先来源核对再一键采纳同步。',
        },
        {
          location: '自然语言搜索',
          buttons: ['打开搜索页', '影片墙 AI 智能搜索', '改用原文搜索'],
          note: '常见「五星以上 / 2022到2024年」免 AI 本地秒解析，复杂描述一键交由 AI 转为多维筛选条件。',
        },
      ],
    },
    keywords: ['AI 按钮', '批量翻译', '视觉识图', '配置 AI', '自然语言搜索'],
  },

  tasksButtons: {
    id: 'tasks-buttons-ref',
    title: '任务中心与定时自动化全部按钮速查表',
    badge: '速查表',
    entry: '侧边栏 → 任务中心 / 设置 → 自动化任务',
    route: '/tasks',
    guideTarget: 'tasks-stats',
    guideTip: '任务中心顶部 6 张统计卡支持一键筛选，本表涵盖任务控制与全部内置定时计划按钮。',
    description: '汇总任务中心顶部统计卡、批量字幕/解封操作、8 状态 × 14 类型筛选、批量控制栏及定时自动化计划的全部按钮。',
    buttonTable: {
      headers: ['页面 / 区域', '界面精确按钮 / 选项', '功能说明'],
      rows: [
        {
          location: '任务中心顶部栏',
          buttons: ['顶部 6 张直达统计卡', '批量补全字幕', '解除保护', '定时计划', '刷新'],
          note: '点顶部统计卡一键按状态筛选；「批量补全字幕」经 SubtitleCat 补全标准番号外挂字幕；若异常遗留删除保护锁，点「解除保护」安全自愈。',
        },
        {
          location: '筛选与批量控制栏',
          buttons: ['8 状态 × 14 类型筛选', '暂停排队 / 继续暂停', '重试失败', '清除未开始', '清除终态 / 丢弃预演', { label: '清除全部', tone: 'danger' }],
          note: '「重试失败」把当前类型失败/无结果任务分批重入队；「清除全部」自动保留正在运行的任务和带恢复依赖记录。',
        },
        {
          location: '单行任务操作',
          buttons: ['暂停', '继续', '重试', '取消', '删除记录', '查看日志'],
          note: '中文日志区分温和提示（如 SourceNoData 无资料、HealthSkipped 跳过）与真实报错，并提供对应排查建议。',
        },
        {
          location: '自动化定时计划',
          buttons: ['内置计划 / 执行记录', '开关', { label: '立即执行', tone: 'primary' }, '配置'],
          note: '覆盖媒体库自动扫描、元数据自动同步、自动清理、媒体库健康检查、每日 01:32 演员健康体检、演员资料与头像自动补全、自定义标签自动补全、孤立资源自动扫描及定时自动备份。',
        },
      ],
    },
    keywords: ['任务中心按钮', '批量补全字幕', '解除保护', '重试失败', '定时计划', '查看日志'],
  },

  settingsButtons: {
    id: 'settings-buttons-ref',
    title: '插件中心、日志诊断与全部 10 大设置分类速查表',
    badge: '速查表',
    entry: '侧边栏 → 设置（左侧全部 10 大分类 + 实时搜索框）',
    route: '/settings?section=general',
    guideTarget: 'settings-appearance',
    guideTip: '左侧顶部有实时搜索框（可搜「代理 / 核显 / 字幕 / 已删」），本表浓缩全部 10 大设置分类的核心按钮。',
    description: '一表掌握常规外观、访问锁、数据服务器、播放器、插件与 Docker 一键部署、站点 Cookie、4 级代理、媒体存储、数据备份与诊断关于的全部关键按钮。',
    buttonTable: {
      headers: ['设置分类', '核心精确按钮与选项', '说明与保护机制'],
      rows: [
        {
          location: '常规与外观 & 访问锁',
          buttons: ['4 背景 × 10 强调色', '影片墙默认排序（6 项 + 倒序/正序）', '前往影片墙调整', '前往首页调整（缺少信息检查项）', '应用语言', '托盘行为', '开启密码锁 / 修改密码或密保', '飞牛 47832 直连开关'],
          note: '外观点击即刻预览；影片墙默认排序对齐筛选栏 6 项（导入时间 / 标题 / 发行日期 / 收藏评分 / 文件大小 / 文件数量）及倒序/正序；密码与密保加密存在数据目录 access-lock.json，忘记可走密保或删除该文件 / 设环境变量 LMM_RESET_ACCESS_LOCK=1 重置。',
        },
        {
          location: '数据服务器（桌面端）',
          buttons: ['本机服务 / Docker · NAS Server', '服务器地址', '测试连接', '下载 NAS 证书', '切回本机模式'],
          note: 'Windows 桌面端无缝切连 NAS Server 并一键下载 20 年私有 CA 根证书 lmm-local-ca.crt；远程不可达时可一键切回本机模式。',
        },
        {
          location: '播放器 & 快捷键',
          buttons: ['自定义播放器 (.exe / 协议模板)', '软解转码清晰度（原画 / 720p）', '硬件 VAAPI 转码', '字幕字号 16–56px', '记住位置/大小/进度/音量', '全局快捷键开关'],
          note: '支持核显硬编与异常自动回退 CPU 软解；外置播放器支持 Windows 本地直带外挂字幕与远程自动拉取。',
        },
        {
          location: '插件中心与一键部署',
          buttons: [{ label: '一键部署 / 更新刮削服务', tone: 'primary' }, '下载 docker-compose.yml', '站点 Cookie (5 站)', '一键连接浏览器插件', '复制一键配对码', '检测全部来源', '同步源调试（展开调试）', '一键下载并配置 FFmpeg'],
          note: '飞牛/Windows 均可一键部署独立项目 lmm-scraper（Amane + MetaTube），与主程序隔离；配套「Local Media Manager（浏览器插件）」支持全新安装零点击自动配对、JavBus 影院暗幕与已入库/已删除角标、标准片库统计及 5 站 Cookie 一键同步。',
        },
        {
          location: '4 级代理与中继',
          buttons: ['代理模式（自动 / 仅直连 / 仅手动）', '自动检测网络', '备用代理（支持 http/socks5）', '直连排除域名'],
          note: '默认「自动（推荐）」经 47839 统一代理中继同步服务主程序与刮削容器，修改热生效；含防自环与账密脱敏覆盖。',
        },
        {
          location: '媒体资源、缓存与重命名',
          buttons: ['更换文件夹 / 选择 NAS 目录', '最小文件大小', '扫描后自动同步', '检查缓存 / 清理缓存 / 重建缩略图', '11 字段拖拽排序', '本地学习词表'],
          note: '更换媒体资源目录自动安全迁移已有图片/NFO；「清理缓存」只清可重建缩略图 .lmm-cache，绝不删海报与剧照原图。',
        },
        {
          location: '数据、备份与已删番号簿',
          buttons: ['立即备份', '定时自动备份', '选择备份文件 / 恢复备份 (CONFIRM)', '删除后自动记入已删番号簿', '导入历史删除记录', '查看 / 导出 / 清空'],
          note: '恢复备份须输入 CONFIRM 生成重启恢复计划并先留档 pre-restore/；已删番号簿支持把历史删片记录一次补录并供后续查重避坑。',
        },
        {
          location: '诊断、日志与关于更新',
          buttons: ['执行基础诊断', '常开详细日志（滚动限容）', '导出时隐藏媒体文件名', '清理日志', '一键导出日志包', { label: '一键更新（桌面）', tone: 'primary' }, '检查更新'],
          note: '运行日志常开详细模式并自动滚动限容；日志包自动脱敏 API Key、Token、Cookie 与文件名，可直接贴到 GitHub Issue。',
        },
      ],
    },
    keywords: ['设置按钮', '插件中心', '站点 Cookie', '同步源调试', '一键导出日志包', '一键更新', 'CONFIRM'],
  },

  detailButtons: {
    id: 'detail-buttons-ref',
    title: '影片详情页、「重新同步」5 项与元数据/NFO 编辑器速查表',
    badge: '速查表',
    entry: '任意影片 → 详情页 / 「重新同步 ▾」 / 「编辑 / NFO」',
    route: '/media',
    guideBanner: true,
    guideTip: '请先点击下方任意一部影片进入详情页，进入后将自动圈住底部核心操作栏。',
    guideRelay: [{
      routePrefix: '/movies/',
      target: 'movie-detail-resync',
      title: '详情页核心操作栏',
      tip: '这里集中了「播放影片」「重新同步 ▾」「上一部 / 下一部」，正下方是「编辑 / NFO」「AI 补全」「生成截图」「更多操作」。',
    }],
    description: '完整列出影片详情页全部交互区、「更多操作」菜单、「重新同步」5 项下拉与元数据/NFO 编辑器按钮。',
    buttonTable: {
      headers: ['区块 / 菜单', '界面精确按钮 / 交互', '作用与适用场景'],
      rows: [
        {
          location: '主图与图片轨',
          buttons: ['剧照 / 截图 / GIF 3 Tab', '返回封面', '悬浮 影片墙 / 详情图', '上传剧照 / 截图 / GIF', '大图查看器右键'],
          note: '单击缩略图主图预览，双击或点主图进全屏大图（支持缩放 / 设为影片墙封面 / 设为详情封面 / 设为剧照）；右键还可「同时设为影片墙与详情封面」或「删除图片」。',
        },
        {
          location: '头部与元信息区',
          buttons: ['复制番号', '复制片名', '译为中文', '演员轨末尾 编辑', '收藏评分', '我的标签 + 添加', '时间轴标注（看点跳播）'],
          note: '多视频文件在「关联文件」区左键切换分段播放，右键可「设为默认播放主版本 / 复制路径 / 删除此文件」；时间轴标注点选直接空降对应秒数。',
        },
        {
          location: '吸底主栏与外露栏',
          buttons: ['返回', { label: '播放影片', tone: 'primary' }, '重新同步 ▾', '上一部 / 下一部', '编辑 / NFO', 'AI 补全', '生成截图', '重命名', '更多操作'],
          note: '只读库与网盘片自动锁定禁用「重命名」；网盘片点「生成截图」执行按需单部低频抽帧（最多 4 张防风控）。',
        },
        {
          location: '「更多操作」菜单',
          buttons: ['导入字幕', 'AI 识图查番号', '复制直链（网盘）', '打开目录 / 打开图片目录', '重新识别', '修改番号', { label: '永久删除 / 仅从资料库移除', tone: 'danger' }],
          note: '「修改番号」只改数据库标准番号不改文件名；文件区支持「识别详情」看正则置信度，外挂字幕区展示 托管 / 网盘 / 同目录 状态。',
        },
        {
          location: '「重新同步 ▾」5 项',
          buttons: ['自动多源同步', '选择候选匹配…', 'AI 智能补全与翻译…', 'AI 视觉识图查番号…', { label: '强制覆盖重同步', tone: 'danger' }],
          note: '「自动多源」只补缺项；「选择候选匹配」可改号切换 Amane/MetaTube/JavBus 或点智能猜号 Chips；「强制覆盖」重拉未锁定字段与官图，仍保留个人评分、自定义标签与手动锁。',
        },
        {
          location: '元数据 / NFO 编辑器',
          buttons: ['表单 / XML (N 项改动)', '读 NFO', '解析文件名', '测时长', '解锁', '12 项逐字段锁', '另存 .lmm.nfo / 覆盖原文件 / 仅存库'],
          note: '修改非空字段自动加锁防覆盖，清空自动消锁；图片槽支持拖拽本地图直接替换；检测到外部「用户 NFO」时绝不擅自覆盖，由你显式选择写入策略。',
        },
      ],
    },
    keywords: ['详情页按钮', '重新同步', '选择候选匹配', '强制覆盖', '元数据编辑器', '字段锁', '修改番号'],
  },

  playerButtons: {
    id: 'player-buttons-ref',
    title: '悬浮影院内置播放器与外置播放全部按钮速查表',
    badge: '速查表',
    entry: '任意影片 → 播放影片（悬浮影院顶栏 / 外置菜单 / 底部播控栏）',
    route: '/media',
    guideBanner: true,
    guideTip: '请先点击下方任意一部影片进入详情页，软件会引导你开播并圈出底部播控工具栏。',
    guideRelay: [
      {
        routePrefix: '/movies/',
        target: 'movie-detail-play',
        title: '打开悬浮影院播放器',
        tip: '点击高亮的「播放影片」打开悬浮影院，弹出后会自动标出底部打点、截图、GIF 与字幕工具栏。',
      },
      {
        routePrefix: '*',
        target: 'player-bottom-controls',
        title: '悬浮影院底部播控栏',
        tip: '这里集中了时间轴标注、截图 (S)、GIF 时长胶囊、字幕导入、倍速、音量与全屏；顶部栏可切外部播放器或置顶窗口。',
      },
    ],
    description: '汇总内置悬浮影院播放器顶栏、各平台外置播放方案及底部播控栏全部按钮。',
    buttonTable: {
      headers: ['区域 / 场景', '界面精确按钮', '作用与使用建议'],
      rows: [
        {
          location: '悬浮窗顶栏',
          buttons: ['分段徽章（第 i / N 段）', '外部打开', '置顶窗口', '播放器设置', '× 关闭'],
          note: '自由拖拽顶栏移动与边角无比例锁定缩放，自动记忆位置和尺寸；开启「置顶窗口」后切页继续小窗播放。',
        },
        {
          location: '外置播放菜单',
          buttons: [
            'Windows 桌面：PotPlayer / VLC / MPV / 自定义 .exe',
            '网页桌面：飞牛播放器 · 下载 .m3u 播放（推荐） · 复制视频直链',
            '手机端：飞牛自带播放器 · VLC / nPlayer / Infuse · 防抖',
          ],
          note: 'Windows 桌面本地与远程模式均可自动挂载外挂字幕；浏览器无法直解老旧格式或特殊音轨时，除核显/软解 HLS 转码外，也可一键下载 .m3u 交给本地播放器直连播放。',
        },
        {
          location: '底部播控栏',
          buttons: ['进度条（雪碧图预览）', '播放/暂停', '上一段 / 下一段', '打点标注', '截图 (S)', 'GIF（3/5/8/10秒）', '字幕', '倍速 (0.5x–2x)', '音量/静音', '全屏'],
          note: '「截图 (S)」截取当前帧并置顶锁定防覆盖；「打点标注」一键记下精彩时间点写入详情页；「GIF」截取动图直存详情页；「字幕」支持切换或当场上传 .srt/.ass/.vtt。',
        },
      ],
    },
    keywords: ['播放器按钮', '外部打开', 'm3u', '置顶窗口', '雪碧图', '打点', '截帧'],
  },

  datacenterButtons: {
    id: 'dc-buttons-ref',
    title: '数据中心、智能整理 5 大分类、三模式查重与安全删除速查表',
    badge: '速查表',
    entry: '侧边栏 → 首页 → 数据问题处理 / 智能整理 / 重复影片',
    route: '/smart-organization',
    guideBanner: true,
    guideTip: '智能整理、数据中心、三模式查重、重命名预演与安全删除的全部按钮集中在本表。',
    description: '完整覆盖数据中心统计、智能整理 5 大分类、3 种查重对比、自学习重命名预演与安全删除弹窗的全部按钮。',
    buttonTable: {
      headers: ['模块 / 分类', '界面精确按钮 / 模式', '核心能力与防误删保护'],
      rows: [
        {
          location: '数据中心概览',
          buttons: ['概览 / 问题 / 重复影片 3 Tab', '导入 MDCX/Emby 资料', '12 张资源统计卡', '21 种问题筛选', '批量深度重新同步'],
          note: '点击任一统计卡直筛对应缺项并批量修复；「导入 MDCX/Emby 资料」支持先扫描目录预演再确认只读导入。',
        },
        {
          location: '智能整理顶部 & 缺失文件',
          buttons: [{ label: '一键扫描所有问题', tone: 'primary' }, '5 分类卡片', '一键清理缺失记录', '在影片墙中查看缺失影片'],
          note: '并发扫描全库健康与孤立资源；清理缺失记录默认勾选「保护已评分/已收藏影片」，仅删失联记录不动现存原文件。',
        },
        {
          location: '资料不完整 & 工具菜单',
          buttons: ['9 组子筛选 Chips', '深度同步', '深度补全', 'AI 补全', '批量修复标准番号', '补全后缀自定义标签', '关联磁盘已有图片/NFO'],
          note: '「工具」菜单内置三大批处理神器，其中「关联磁盘已有图片/NFO」不联网只读扫描磁盘现成图片与 NFO 直接回填修复。',
        },
        {
          location: '孤立资源清理',
          buttons: ['重新扫描', '停止', '全选全部可清理资源', { label: '清理所选 (N)', tone: 'danger' }],
          note: '盘点不再被任何影片引用的残余海报、剧照、截图、NFO 与缓存，展示预计释放空间，支持逐项反选后确认清理。',
        },
        {
          location: '重复影片 · 3 大模式',
          buttons: ['规则查重', '同片多文件排查', '视觉查重（64 帧 pHash）', '对比画面', '一键选删旧有码', '修改保留文件名'],
          note: '每组自动保底留 1 份；「对比画面」同时间点并排对比画质且支持当场试播；合并清理时自动将待删副本的评分、收藏、播放记录与标签汇总到保留片，并自动排除 _v1~_v4 / FC2 _1 续段防误删。',
        },
        {
          location: '重命名预演与安全删除',
          buttons: ['调整规则', '点击目标名行内编辑', '自学习 Chips（自动去掉 / 记住简称）', { label: '校验并重命名', tone: 'primary' }, '仅从软件移除记录', { label: '确认移入回收站 / 永久删除', tone: 'danger' }],
          note: '重命名绝不静默改名，先干跑预演标出冲突并记住你的简化习惯；安全删除支持只读库两步确认（默认勾选自动忽略，可选移入 _LMM_待清理目录）与已删番号簿留档。',
        },
      ],
    },
    keywords: ['数据中心按钮', '智能整理', '孤立资源', '对比画面', '视觉查重', '关联磁盘已有图片', '校验并重命名'],
  },

  cloudButtons: {
    id: 'cloud-buttons-ref',
    title: '远程网盘连接管理与多目录绑定全部按钮速查表',
    badge: '速查表',
    entry: '侧边栏 → 媒体库 → 新建 / 编辑 → 来源选「远程网盘」',
    route: '/libraries',
    guideOpenEditor: 'cloud',
    guideTarget: 'lib-editor-source',
    guideTip: '已为你打开远程网盘配置视图，选「远程网盘」后点下方「管理连接」即可对照本表操作。',
    description: '汇总远程网盘连接管理、网盘目录浏览、单库网络/定时策略及卡片快捷操作的全部按钮。',
    buttonTable: {
      headers: ['功能环节', '界面精确按钮与控件', '使用说明'],
      rows: [
        {
          location: '连接配置管理',
          buttons: [{ label: '管理连接', tone: 'primary' }, '新建连接 / 编辑连接', '测试连接', '一键纠正 /dav', { label: '删除连接', tone: 'danger' }],
          note: '支持 OpenList（网盘推荐，兼容 115/夸克/阿里等）与 WebDAV（通用远程/NAS）；地址填错末尾 /dav 时自动给出「一键纠正」。',
        },
        {
          location: '远程目录浏览与绑定',
          buttons: ['添加目录（无上限）', '面包屑路径', '上一级', '刷新（绕过缓存）', '加载更多', { label: '选择当前目录', tone: 'primary' }, '更换'],
          note: '每页分页加载 200 项，右上角「刷新」绕过 OpenList 缓存直拉最新目录；单个网盘库支持绑定任意多个远程目录（无数量上限）。',
        },
        {
          location: '防风控与定时策略',
          buttons: ['此库网络策略（直连 / 走代理）', '定时全量扫（手动 / 每天 / 每周）', '强制刷新云端', '低速截图', '继续扫描'],
          note: 'PikPak 等海外网盘可单独设为「走代理」；遇 115 限流或超时时已扫目录立即入库并温和暂停，稍后点「继续扫描」续扫无需重头再来。',
        },
      ],
    },
    keywords: ['网盘按钮', '管理连接', 'OpenList', 'WebDAV', '强制刷新云端', '低速截图', '继续扫描'],
  },
}

export const GUIDE_OPS_SECTION: FeatureGuideSection = {
  id: 'ops',
  group: 'topic',
  title: '升级、恢复与多端部署',
  subtitle: '整合自官网用户指南的装后高频运维文档：无损升级、卸载重装 100% 恢复、桌面连 NAS 证书与通用 NAS 刮削部署。',
  cards: [
    {
      id: 'ops-upgrade',
      title: '各端覆盖升级更新教程（切勿先卸载）',
      badge: '必看',
      entry: '设置 → 关于与更新（Windows） / 飞牛应用中心 / Docker Compose',
      route: '/settings?section=about',
      guideTarget: 'settings-about',
      guideTip: 'Windows 本地模式可直接在这里点「一键更新」；NAS 端可查看当前版本并按下方两步覆盖升级。',
      description: '核心原则：所有平台一律直接覆盖升级，切勿先卸载再重装！升级前建议先在「设置 → 数据与备份」点一次「立即备份」。',
      steps: [
        'Windows 桌面端（最简单）：在「设置 → 关于」点「一键更新」，自动沿用当前代理下载官方安装程序、校验 SHA-256 并覆盖安装；或手动退出 LMM 后直接双击新版本安装包安装到原目录，数据自动保留。',
        '飞牛 fnOS 原生应用（FPK 两步，版本必须严格一致）：① 下载 localmediamanager-images-<版本>.tar，在飞牛「Docker → 本地镜像 → 导入」导入；② 确认本地镜像已出现新版本 server、remote-edge、gateway 三个镜像后，在「应用中心 → 手动安装」上传同版本 localmediamanager-<版本>.fpk 直接覆盖升级。',
        '通用 NAS / Linux Docker Compose：先备份 data/ 与 tls/，再在 docker-compose.yml 目录执行 docker compose pull 与 docker compose up -d，持久卷数据原样保留。',
      ],
      tip: '飞牛升级时若跳过镜像导入直接传 FPK，应用中心会提示 No such image 并安全中止，先导入同版本镜像 tar 即可。',
      tipTone: 'warning',
      keywords: ['升级', '更新', 'FPK', '一键更新', 'Docker Compose', '覆盖安装'],
    },
    {
      id: 'ops-recovery',
      title: '安全备份与卸载重装 100% 无损恢复',
      badge: '数据安全',
      entry: '设置 → 数据与备份（备份目录 / 上传备份恢复）',
      route: '/settings?section=data',
      guideTarget: 'settings-data-deleted-history',
      guideTip: '这里管理数据库自动备份与 .zip 恢复；若需卸载重装 100% 还原图片与证书，请务必按本卡同时备份 data/ 与 tls/ 目录。',
      description: '分清软件内 .zip 备份与完整目录备份的区别：.zip 只含数据库与配置（轻量回滚误操作），完整迁移或卸载重装必须备份 data/ 与 tls/ 两个目录。',
      steps: [
        '必须备份清单：完整 data/（含 LocalMediaManager.db、config/、默认 data/MediaStorage/；若已将媒体资源改到独立目录，则该独立目录不受卸载影响）以及完整 tls/（NAS 20 年私有 CA 证书）。',
        '飞牛卸载重装 100% 恢复顺序：① 先在应用中心停用应用；② 将备份的 data/ 与 tls/ 原样拷回覆盖（若新实例曾提前启动过，删除运行目录下 run/data-identity）；③ 重新授权与之前完全相同的顶层媒体目录；④ 启动应用即恢复全部影片、评分、标签、图片与证书。',
        'Windows 无损还原：彻底退出软件后可备份/替换 %LOCALAPPDATA%\\local.media.manager\\数据；使用软件内「选择备份文件 → 恢复备份」输入 CONFIRM 后，重新启动程序完成安全替换（旧库自动留档在 pre-restore/）。',
      ],
      tip: '原始影片文件本身绝不会随软件卸载被删除；但飞牛卸载会清理应用私有目录，因此重装前务必先拷出 data/ 与 tls/。',
      tipTone: 'info',
      keywords: ['无损恢复', '卸载重装', '备份', 'tls', 'data-identity', '迁移', 'pre-restore'],
    },
    {
      id: 'ops-desktop-nas-cert',
      title: 'Windows 桌面端连接 NAS 与 20 年私有 CA 证书安装',
      entry: 'Windows 桌面端 → 设置 → 数据服务器',
      route: '/settings?section=dataServer',
      guideTarget: 'settings-data-server',
      guideTip: '在 Windows 桌面端切换「Docker / NAS Server」模式后，填写 https://<NAS_IP>:47931 并点击「下载 NAS 证书」。',
      description: '想在电脑上用桌面端外置播放器（PotPlayer / VLC / MPV）直连家里 NAS 片库？只需 4 步一次性安装 20 年私有根证书，后续升级换 IP 通常免重装。',
      steps: [
        '在 Windows 桌面端打开「设置 → 数据服务器」，运行模式选「Docker / NAS Server」，地址填 https://<NAS_IP>:47931。',
        '点「下载 NAS 证书」，或电脑浏览器直接访问 https://<NAS_IP>:47931/ca.crt 下载 lmm-local-ca.crt（首次访问会自动把当前局域网 IP 签入服务器证书）。',
        '双击证书 →「安装证书」→「将所有的证书都放入下列存储」→ 浏览选择「受信任的根证书颁发机构」（切勿选「个人」或自动选择，否则仍会报 SSL 不信任）。',
        '回到设置页点「测试连接」通过并保存即可。若 NAS 离线想临时切回单机，点「切回本机模式」即可。',
      ],
      tip: '哪些情况不需要装证书？① 只在浏览器用网页版；② 只在飞牛 App 或手机浏览器使用；③ 只在 Windows 纯电脑单机模式使用。另外 47931 端口仅限局域网，请勿映射到公网。',
      tipTone: 'success',
      keywords: ['证书', 'ca.crt', '47931', '数据服务器', '桌面连 NAS', 'HTTPS', 'SSL'],
    },
    {
      id: 'ops-nas-compose-scraper',
      title: '通用 NAS（群晖 / 绿联 / 威联通 / Unraid）手动部署刮削器',
      entry: '设置 → 插件中心 → 下载 docker-compose.yml / 复制模板',
      route: '/settings?section=plugins',
      guideTarget: 'settings-plugins-deploy',
      guideTip: '非飞牛通用 NAS 可在这里一键复制或下载标准 docker-compose.yml，新建独立项目 lmm-scraper 启动。',
      description: '非飞牛系统（群晖、绿联、威联通、Unraid 或纯 Linux Docker）只需在 NAS Docker 中新建独立项目 lmm-scraper，即可与 LMM 主程序完全隔离运行 Amane + MetaTube。',
      steps: [
        '在「设置 → 插件中心」顶部点击「下载 docker-compose.yml」或复制模板，在 NAS Docker「Compose / 项目」中新建独立项目 lmm-scraper 并启动（请勿放进 LMM 安装目录或 plugins 目录）。',
        '默认容器与端口：Amane 容器名 lmm-amane（端口 18086:8000，数据卷 ./scraper-data/amane-data:/data）；MetaTube 容器名 lmm-metatube（端口 8080:8080，数据卷 ./scraper-data/metatube-data:/config）。',
        '启动几秒后，在项目目录读取 Amane Token 文件：<项目路径>/scraper-data/amane-data/token。',
        '回到 LMM「设置 → 插件中心」展开 Amane 与 MetaTube，填入 http://<NAS_IP>:18086/、Amane Token 及 http://<NAS_IP>:8080/，点「测试同步」通过并保存。',
      ],
      tip: '如果后续在插件中心修改或开启了网络代理并想让模板带上代理参数，请重新点「下载 docker-compose.yml」，无需手工拼接环境变量。',
      tipTone: 'info',
      keywords: ['群晖', '绿联', '威联通', 'Unraid', 'Compose', 'lmm-scraper', '18086', '8080', 'Token'],
    },
  ],
}
