import { Box, ButtonBase, Chip, Stack, Typography } from '@mui/material'
import { alpha, type Theme } from '@mui/material/styles'
import { useState, type ReactNode } from 'react'

export type GuideDiagramKind =
  | 'lib-type-explorer'
  | 'quickstart-flow'
  | 'wall-toolbar'
  | 'archive-tree'
  | 'two-step-delete'
  | 'deleted-history-loop'
  | 'timeline-markers'
  | 'transcode-pipeline'
  | 'autoproxy-chain'
  | 'tag-three-tabs'
  | 'actor-crop'
  | 'cloud-multilevel'
  | 'backup-safety'
  | 'docker-deploy-flow'
  | 'automation-schedule'

const frameSx = (theme: Theme) => ({
  p: 1.75,
  borderRadius: 2.25,
  border: '1px solid',
  borderColor: alpha(theme.palette.divider, 0.8),
  bgcolor: theme.palette.mode === 'dark'
    ? alpha(theme.palette.common.white, 0.03)
    : alpha(theme.palette.common.black, 0.022),
})

interface InteractiveCardItem {
  key: string
  kicker: string
  title: string
  sub?: string
  detail: ReactNode
}

function InteractiveCardStrip({
  heading,
  items,
  columns,
}: {
  heading: string
  items: InteractiveCardItem[]
  columns?: number
}) {
  const [selectedKey, setSelectedKey] = useState(items[0]?.key ?? '')
  const activeItem = items.find((i) => i.key === selectedKey) ?? items[0]

  return (
    <Box sx={frameSx}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', mb: 1.1, flexWrap: 'wrap' }}>
        <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800 }}>
          {heading}
        </Typography>
        <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.7rem' }}>
          点击任意卡片查看对应说明
        </Typography>
      </Stack>

      <Box
        sx={{
          display: 'grid',
          gridTemplateColumns: columns
            ? { xs: '1fr', sm: `repeat(${columns}, minmax(0, 1fr))` }
            : 'repeat(auto-fit, minmax(150px, 1fr))',
          gap: 1,
        }}
      >
        {items.map((item) => {
          const active = item.key === activeItem?.key
          return (
            <ButtonBase
              key={item.key}
              onClick={() => setSelectedKey(item.key)}
              sx={(theme) => ({
                display: 'flex',
                flexDirection: 'column',
                alignItems: 'flex-start',
                textAlign: 'left',
                px: 1.4,
                py: 1.05,
                borderRadius: 1.75,
                border: '1.5px solid',
                borderColor: active ? theme.palette.primary.main : theme.palette.divider,
                bgcolor: active
                  ? alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.09)
                  : theme.palette.background.paper,
                transition: 'all .14s ease',
                '&:hover': {
                  borderColor: alpha(theme.palette.primary.main, 0.6),
                },
              })}
            >
              <Typography variant="caption" sx={{ fontWeight: 800, color: 'primary.main', fontSize: '0.7rem', lineHeight: 1.3 }}>
                {item.kicker}
              </Typography>
              <Typography variant="caption" sx={{ fontWeight: 800, color: 'text.primary', fontSize: '0.8rem', lineHeight: 1.35, mt: 0.2 }}>
                {item.title}
              </Typography>
              {item.sub && (
                <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.72rem', lineHeight: 1.4, mt: 0.25 }}>
                  {item.sub}
                </Typography>
              )}
            </ButtonBase>
          )
        })}
      </Box>

      {activeItem && (
        <Box
          sx={(theme) => ({
            mt: 1.15,
            px: 1.5,
            py: 1.1,
            borderRadius: 1.5,
            bgcolor: theme.palette.background.paper,
            border: '1px solid',
            borderColor: 'divider',
            fontSize: '0.8rem',
            color: 'text.secondary',
            lineHeight: 1.6,
          })}
        >
          {activeItem.detail}
        </Box>
      )}
    </Box>
  )
}

type SimSource = 'local' | 'cloud_mount' | 'remote_cloud'
type SimLibType = 'Standard' | 'Imported' | 'Local' | 'Folder'

const LIB_SIM_DATA: Record<SimLibType, {
  name: string
  sub: (src: SimSource) => string
  brief: (src: SimSource) => string
  fit: string
  behavior: (src: SimSource) => string
  safety: (src: SimSource) => string
}> = {
  Standard: {
    name: '标准影片库',
    sub: (src) => (src === 'local' ? '有番号 · 在线同步' : '有番号 · 云端防风控'),
    brief: (src) => (src === 'local' ? '日韩 / FC2 · 支持归档与已删簿' : '12 层递归 · 限流自动暂停续扫'),
    fit: '有番号影片（日韩、FC2），推荐用本软件同步资料，避免其他软件不兼容。',
    behavior: (src) => (src === 'local'
      ? '自动识别番号联网同步；默认不移动原片，可按需开「自动归档 / 单演员目录 / 移动字幕」。'
      : '自动识别番号联网同步；跳过自动截帧与哈希防风控，支持按需低速截图。'),
    safety: (src) => (src === 'local'
      ? '扫描不动原片；支持已删番号簿防重下。'
      : '不改云端原片；掉线标「离线」防误删记录。'),
  },
  Imported: {
    name: '只读资料库',
    sub: () => '只读不写 · 复制资料',
    brief: () => 'Emby / MDCX / Kodi 成品库',
    fit: '已用 Emby / MDCX / Kodi 整理好的本地目录（仅本地磁盘可用）。',
    behavior: () => '只读扫描，将现成 .nfo 与海报剧照复制到本软件存储，不自动联网同步。',
    safety: () => '严禁移动、重命名、直删盘；移出支持扫描忽略列表与可选移至 _LMM_待清理。',
  },
  Local: {
    name: '普通媒体库',
    sub: (src) => (src === 'local' ? '无番号平铺 · 仅自动截图' : '无番号平铺 · 按需截图'),
    brief: (src) => (src === 'local' ? '单部视频 · 不同步' : '单部视频 · 详情页按需截图 · 不同步'),
    fit: '无番号单部视频、自拍、短片、散片。',
    behavior: (src) => (src === 'local'
      ? '平铺浏览，本地盘仅自动截图，不联网同步、不自动识别字幕。'
      : '平铺浏览，跳过自动截帧防风控，详情页可按需截图，不同步。'),
    safety: () => '不移动原片；不记已删番号簿；可绑自定义演员与私人标签。',
  },
  Folder: {
    name: '文件夹媒体库',
    sub: (src) => (src === 'local' ? '目录合集 · 仅自动截图' : '目录合集 · 按需截图'),
    brief: (src) => (src === 'local' ? '合集卡片 · 主播/AI短剧 · 不同步' : '合集卡片 · 详情页按需截图 · 不同步'),
    fit: '按主播、主题、AI 短剧或分季打包的无番号目录合集。',
    behavior: (src) => (src === 'local'
      ? '聚合为合集卡片，支持子目录切换与选分集封面；本地盘仅自动截图、不同步。'
      : '合集卡片浏览；详情页按需截图，不联网同步。'),
    safety: () => '保持原目录与分季结构；不自动识别字幕；支持整夹重命名。',
  },
}

function LibraryTypeExplorer() {
  const [source, setSource] = useState<SimSource>('local')
  const [libType, setLibType] = useState<SimLibType>('Standard')

  const effectiveType: SimLibType = source !== 'local' && libType === 'Imported' ? 'Standard' : libType
  const cur = LIB_SIM_DATA[effectiveType]
  const sources: Array<[SimSource, string]> = [
    ['local', '本地 / NAS'],
    ['cloud_mount', '网盘挂载'],
    ['remote_cloud', '远程网盘'],
  ]
  const types: SimLibType[] = ['Standard', 'Imported', 'Local', 'Folder']

  return (
    <Box sx={frameSx}>
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', mb: 1.25 }}>
        <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800 }}>
          交互选型：先选来源，再点 4 种库对比
        </Typography>
        <Box
          sx={(theme) => ({
            display: 'inline-flex',
            p: 0.35,
            borderRadius: 99,
            bgcolor: theme.palette.background.paper,
            border: '1px solid',
            borderColor: 'divider',
            gap: 0.25,
          })}
        >
          {sources.map(([key, label]) => {
            const active = source === key
            return (
              <ButtonBase
                key={key}
                onClick={() => {
                  setSource(key)
                  if (key !== 'local' && libType === 'Imported') setLibType('Standard')
                }}
                sx={(theme) => ({
                  px: 1.25,
                  py: 0.35,
                  borderRadius: 99,
                  fontSize: '0.73rem',
                  fontWeight: 750,
                  whiteSpace: 'nowrap',
                  color: active ? theme.palette.primary.contrastText : theme.palette.text.secondary,
                  bgcolor: active ? theme.palette.primary.main : 'transparent',
                  transition: 'all .14s ease',
                })}
              >
                {label}
              </ButtonBase>
            )
          })}
        </Box>
      </Stack>

      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0, 1fr))' }, gap: 1 }}>
        {types.map((t) => {
          const meta = LIB_SIM_DATA[t]
          const disabled = t === 'Imported' && source !== 'local'
          const active = !disabled && effectiveType === t
          return (
            <ButtonBase
              key={t}
              disabled={disabled}
              onClick={() => setLibType(t)}
              sx={(theme) => ({
                display: 'flex',
                flexDirection: 'column',
                alignItems: 'flex-start',
                textAlign: 'left',
                px: 1.4,
                py: 1.05,
                borderRadius: 1.75,
                border: '1.5px solid',
                borderColor: active ? theme.palette.primary.main : theme.palette.divider,
                bgcolor: active
                  ? alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.09)
                  : theme.palette.background.paper,
                opacity: disabled ? 0.45 : 1,
                transition: 'all .14s ease',
                '&:hover': disabled ? undefined : { borderColor: alpha(theme.palette.primary.main, 0.6) },
              })}
            >
              <Typography variant="caption" sx={{ fontWeight: 800, color: 'primary.main', fontSize: '0.72rem' }}>
                {meta.name}{disabled ? '（仅本地可用）' : ''}
              </Typography>
              <Typography variant="caption" sx={{ fontWeight: 800, color: 'text.primary', fontSize: '0.82rem', mt: 0.2 }}>
                {meta.sub(source)}
              </Typography>
              <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.72rem', mt: 0.2 }}>
                {meta.brief(source)}
              </Typography>
            </ButtonBase>
          )
        })}
      </Box>

      <Box
        sx={(theme) => ({
          mt: 1.15,
          p: 1.35,
          borderRadius: 1.5,
          bgcolor: theme.palette.background.paper,
          border: '1px solid',
          borderColor: 'divider',
          display: 'grid',
          gridTemplateColumns: { xs: '1fr', sm: 'repeat(3, minmax(0, 1fr))' },
          gap: 1.25,
        })}
      >
        <Box>
          <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800, display: 'block', mb: 0.25 }}>适用内容</Typography>
          <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.55, display: 'block' }}>{cur.fit}</Typography>
        </Box>
        <Box>
          <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800, display: 'block', mb: 0.25 }}>核心行为</Typography>
          <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.55, display: 'block' }}>{cur.behavior(source)}</Typography>
        </Box>
        <Box>
          <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800, display: 'block', mb: 0.25 }}>原片保护</Typography>
          <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.55, display: 'block' }}>{cur.safety(source)}</Typography>
        </Box>
      </Box>
    </Box>
  )
}

function WallToolbarExplorer() {
  const items: Array<{ key: string; label: string; highlight?: boolean; tip: string }> = [
    { key: 'search', label: '🔍 搜番号 / 演员 / 标签', tip: '支持去横杠模糊搜番号；配置 AI 后右侧支持自然语言搜片；搜已删番号自动避雷提醒。' },
    { key: 'filter', label: '评分 / 状态 / 标签 / 排序 ▾', tip: '6 组多维筛选自由叠加，再点当前排序即正/倒序切换；底边把手可收起筛选栏。' },
    { key: 'display', label: '⚙ 显示设置', highlight: true, tip: '调整竖版/横屏大卡、分页/瀑布流、70%–150% 卡片大小与展示墙图片来源。' },
    { key: 'batch', label: '☑ 多选编辑', highlight: true, tip: '批量同步、评分、打标签、截图、重命名预览、影片聚合与两步安全删除。' },
  ]
  const [active, setActive] = useState('display')
  const cur = items.find((i) => i.key === active) ?? items[0]
  return (
    <Box sx={frameSx}>
      <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800, display: 'block', mb: 1 }}>
        交互图示 · 点击按钮查看影片墙顶栏作用
      </Typography>
      <Box sx={(theme) => ({ p: 1, borderRadius: 1.5, border: 1, borderColor: 'divider', bgcolor: theme.palette.background.paper, display: 'flex', gap: 0.75, flexWrap: 'wrap' })}>
        {items.map((item) => (
          <Chip
            key={item.key}
            size="small"
            clickable
            label={item.label}
            color={active === item.key || item.highlight ? 'primary' : 'default'}
            variant={active === item.key ? 'filled' : 'outlined'}
            onClick={() => setActive(item.key)}
            sx={{ fontWeight: 700, fontSize: '0.74rem' }}
          />
        ))}
      </Box>
      <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 1, lineHeight: 1.6 }}>
        {cur.tip}
      </Typography>
    </Box>
  )
}

function TimelineMarkersExplorer() {
  const items = [
    { key: 'mark', label: '▶ 04:18 时间轴打点', color: 'primary' as const, pct: 18, tip: '播放器按 B 或点「标注」记下精彩时间点与备注，进详情页点击角标直接秒跳。' },
    { key: 'shot', label: '📷 18:40 截帧点位', color: 'warning' as const, pct: 48, tip: '播放器按 S 或点「截图」自动记下精确秒数并置顶锁定，点击秒跳该画面。' },
    { key: 'gif', label: '🎞 32:05 动图点位', color: 'info' as const, pct: 76, tip: '点「GIF」截取 3/5/8/10 秒动图（支持 GIF / 动态 WebP），同样保留精确时间戳。' },
  ]
  const [active, setActive] = useState('mark')
  const cur = items.find((i) => i.key === active) ?? items[0]
  return (
    <Box sx={frameSx}>
      <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800, display: 'block', mb: 1 }}>
        交互图示 · 点击点位查看时间轴秒跳机制
      </Typography>
      <Box sx={(theme) => ({ p: 1.25, borderRadius: 1.5, border: 1, borderColor: 'divider', bgcolor: theme.palette.background.paper })}>
        <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', mb: 1.1 }}>
          {items.map((item) => (
            <Chip
              key={item.key}
              size="small"
              clickable
              color={item.color}
              variant={active === item.key ? 'filled' : 'outlined'}
              label={item.label}
              onClick={() => setActive(item.key)}
              sx={{ height: 24, fontSize: '0.73rem', fontWeight: 700 }}
            />
          ))}
        </Stack>
        <Box sx={{ position: 'relative', height: 8, borderRadius: 99, bgcolor: 'action.hover' }}>
          <Box sx={{ width: `${cur.pct}%`, height: '100%', borderRadius: 99, bgcolor: 'primary.main', opacity: 0.45, transition: 'width .2s ease' }}/>
          {items.map((item) => (
            <Box
              key={item.key}
              onClick={() => setActive(item.key)}
              sx={{
                position: 'absolute',
                left: `${item.pct}%`,
                top: '50%',
                transform: `translate(-50%, -50%) scale(${active === item.key ? 1.35 : 1})`,
                width: 11,
                height: 11,
                borderRadius: '50%',
                bgcolor: `${item.color}.main`,
                border: '2px solid #fff',
                boxShadow: 1,
                cursor: 'pointer',
                transition: 'transform .15s ease',
              }}
            />
          ))}
        </Box>
        <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 1, lineHeight: 1.55 }}>
          {cur.tip}
        </Typography>
      </Box>
    </Box>
  )
}

export function GuideVisualDiagram({ kind }: { kind: GuideDiagramKind }) {
  switch (kind) {
    case 'lib-type-explorer':
      return <LibraryTypeExplorer/>

    case 'quickstart-flow':
      return (
        <InteractiveCardStrip
          heading="新手 4 步上手流程"
          items={[
            { key: '1', kicker: '第 1 步', title: '建库扫描', sub: '选目录 · 零改原片', detail: '按内容分开建库（标准/只读/普通/文件夹），飞牛支持应用内授权目录，扫描绝不改动原视频。' },
            { key: '2', kicker: '第 2 步', title: '部署与代理', sub: '一键拉起 · 47839中继', detail: '「设置 → 插件中心」一键部署独立项目 lmm-scraper，代理选「自动」自动打通 47839 容器中继。' },
            { key: '3', kicker: '第 3 步', title: '外观配色', sub: '4 背景 × 10 强调色', detail: '「设置 → 常规与外观」自由搭配背景与强调色，点「前往影片墙调整」微调卡片大小与瀑布流。' },
            { key: '4', kicker: '第 4 步', title: '任务中心', sub: '异步排队 · 中文日志', detail: '所有扫描、同步、截图、归档均在后台排队不卡页，随时可看日志、暂停或重试。' },
          ]}
        />
      )

    case 'wall-toolbar':
      return <WallToolbarExplorer/>

    case 'archive-tree':
      return (
        <InteractiveCardStrip
          heading="归档目录结构切换对比"
          columns={3}
          items={[
            {
              key: 'off',
              kicker: '默认关闭',
              title: '原片不动',
              sub: '资料集中存软件目录',
              detail: (
                <Box sx={{ fontFamily: 'monospace', fontSize: '0.76rem', lineHeight: 1.6 }}>
                  原视频留在原目录不动；封面 / NFO / 截图全部保存在软件 MediaStorage。
                </Box>
              ),
            },
            {
              key: 'flat',
              kicker: '开启归档',
              title: '按片建 <番号>/',
              sub: '兼容 Emby / 飞牛影视',
              detail: (
                <Box sx={{ fontFamily: 'monospace', fontSize: '0.76rem', lineHeight: 1.6 }}>
                  📁 媒体库/ → 📁 <b>SSIS-001/</b>（SSIS-001.mp4 · SSIS-001.nfo · poster.jpg · extrafanart/）
                </Box>
              ),
            },
            {
              key: 'actor',
              kicker: '开启单演员目录',
              title: '按 <演员>/<番号>/',
              sub: '自动联动开启归档',
              detail: (
                <Box sx={{ fontFamily: 'monospace', fontSize: '0.76rem', lineHeight: 1.6 }}>
                  📁 媒体库/ → 📁 <b>演员主名/</b> → 📁 <b>SSIS-001/</b>（单演员）；多人或无演员保持扁平 📁 <b>MULTI-002/</b>
                </Box>
              ),
            },
          ]}
        />
      )

    case 'two-step-delete':
      return (
        <InteractiveCardStrip
          heading="混选安全删除两步流程"
          columns={2}
          items={[
            {
              key: 's1',
              kicker: '步骤 1/2',
              title: '普通 / 标准可写库',
              sub: '移入回收站或永久删除',
              detail: '显示真实可读路径，支持「仅从软件移除」或「移入回收站/删盘」；也可点「跳过普通库」直接处理只读库。',
            },
            {
              key: 's2',
              kicker: '步骤 2/2',
              title: '只读资料库（零删盘）',
              sub: '自动忽略 + 可选待清理',
              detail: '绝不直接删盘：默认勾选「以后扫描自动忽略」，可选勾选「移至同库 _LMM_待清理目录」（软件自动排除扫描）。',
            },
          ]}
        />
      )

    case 'deleted-history-loop':
      return (
        <InteractiveCardStrip
          heading="已删番号簿防重下闭环"
          columns={3}
          items={[
            { key: '1', kicker: '① 删片记号', title: '写轻量独立表', sub: '零磁盘残留', detail: '标准库删片默认记录番号（1 万条不到 1 MB），原盘彻底清空无残余。' },
            { key: '2', kicker: '② 搜片避雷', title: '自动弹提醒条', sub: '含去横杠模糊搜', detail: '影片墙搜到曾删过的番号且库内无片时，顶部自动弹出已删时间与避雷提示。' },
            { key: '3', kicker: '③ 重下自消', title: '再次入库清记录', sub: '支持历史补录', detail: '重新下载入库同番号时自动移除旧记录；支持在设置页一键「导入历史删除」。' },
          ]}
        />
      )

    case 'timeline-markers':
      return <TimelineMarkersExplorer/>

    case 'transcode-pipeline':
      return (
        <InteractiveCardStrip
          heading="智能播放与转码自动分流"
          columns={3}
          items={[
            { key: 'direct', kicker: 'MP4 / WebM', title: '原画直放', sub: '零转码 · 零 CPU', detail: '浏览器原生支持的格式直接分段直出，瞬间起播无任何转码损耗。' },
            { key: 'vaapi', kicker: 'WMV / ISO / HEVC', title: 'VAAPI 核显硬编', sub: '2 秒低延迟 HLS', detail: '飞牛 NAS 具备 Intel / AMD 核显时自动挂 /dev/dri 硬编，任一异常无缝回退 CPU。' },
            { key: 'cpu', kicker: '无核显兜底', title: 'CPU 软解 / 外置', sub: '可选 720p 流畅', detail: '纯 CPU NAS 可在设置切「720p 流畅」降负载，也可一键下 .m3u 或唤起本地播放器直连。' },
          ]}
        />
      )

    case 'autoproxy-chain':
      return (
        <InteractiveCardStrip
          heading="4 级全自动网络探测链"
          items={[
            { key: '1', kicker: '① 直连', title: 'TUN / 旁路由', detail: '优先检测当前网络能否直通目标站，旁路由或透明代理环境零配置即用。' },
            { key: '2', kicker: '② 系统代理', title: '环境变量', detail: '自动读取 Windows 系统代理或容器 HTTP_PROXY / ALL_PROXY 变量。' },
            { key: '3', kicker: '③ 备用地址', title: 'http / socks5', detail: '使用你手填的备用代理地址（原生支持 socks5:// 与账号密码脱敏）。' },
            { key: '4', kicker: '④ 自动扫端口', title: '34 端口 + 47839 中继', detail: '自动扫描 7890/7897/10808 等 34 个常用端口并经 47839 中继共享给刮削容器，修改热生效。' },
          ]}
        />
      )

    case 'tag-three-tabs':
      return (
        <InteractiveCardStrip
          heading="重复标签三页签分治"
          columns={3}
          items={[
            { key: 't1', kicker: '页签 1', title: '同步标签内部', sub: '不动自定义标签', detail: '仅合并源站同步标签内部的简繁异体与中日同义词，完全不触碰自定义标签。' },
            { key: 't2', kicker: '页签 2', title: 'NFO 标签内部', sub: '不动自定义标签', detail: '仅合并导入 NFO 标签内部的重复项，不影响你手工维护的自定义标签。' },
            { key: 't3', kicker: '页签 3', title: '跨源重复', sub: '自定义开关默认关', detail: '顶部「包含自定义标签」默认关闭（只处理 NFO 与同步标签）；开启后也默认保护自定义标签并可调方向。' },
          ]}
        />
      )

    case 'actor-crop':
      return (
        <InteractiveCardStrip
          heading="演员头像更换与体检方式"
          columns={3}
          items={[
            { key: 'upload', kicker: '方式 1', title: '本地上传 4:5 裁剪', sub: '自动修 EXIF 与白底', detail: '支持电脑/手机传图，内置拖拽、滚轮缩放与 25%–100% 选框裁剪，保存后自动加锁防覆盖。' },
            { key: 'movie', kicker: '方式 2', title: '从参演封面选图', sub: '直进 4:5 裁切器', detail: '列出该演员所有关联影片海报网格，选定任意封面直接裁切为人像头像。' },
            { key: 'audit', kicker: '方式 3', title: '每日体检 & 多源补全', sub: '保护手工编辑', detail: '每天 01:32 只读体检异常与重复别名；一键补全按 Amane → MetaTube → 日文维基兜底。' },
          ]}
        />
      )

    case 'cloud-multilevel':
      return (
        <InteractiveCardStrip
          heading="OpenList / 115 防风控扫描链"
          columns={3}
          items={[
            { key: '1', kicker: '最深 12 层', title: '多级递归扫描', sub: '支持深层嵌套目录', detail: '兼容 /111/1111/单部影片/ 等深层网盘目录，可单独配直连或走代理。' },
            { key: '2', kicker: '30s + 重试', title: '低速节流防风控', sub: '跳过截帧与哈希', detail: '单目录超时放宽至 30 秒并瞬断重试 1 次，不自动拉视频截帧防封号。' },
            { key: '3', kicker: '遇限流即停', title: '已扫影片立即入库', sub: '绝不误删记录', detail: '遇 115 限流或异常立即暂停后续请求，保留已扫影片入库并跳过缺失清理，稍后点「继续扫描」。' },
          ]}
        />
      )

    case 'backup-safety':
      return (
        <InteractiveCardStrip
          heading="两种备份区别与恢复说明"
          columns={2}
          items={[
            { key: 'zip', kicker: '软件内 .zip', title: '轻量数据库与配置', sub: '1 秒备份 · 日常防误操作', detail: '仅含 SQLite 与设置（不含图片与原片），支持退出/定时自动备份，输入 CONFIRM 生成重启原子恢复。' },
            { key: 'full', kicker: '完整目录备份', title: 'data/ + tls/ 全量', sub: '卸载重装 100% 还原', detail: '迁移或卸载重装前备份完整 data/（含库、配置与默认 MediaStorage）和 tls/（20 年 CA 证书）。' },
          ]}
        />
      )

    case 'docker-deploy-flow':
      return (
        <InteractiveCardStrip
          heading="3 种环境部署刮削服务对比"
          columns={3}
          items={[
            { key: 'fnos', kicker: '飞牛 NAS', title: '一键部署 lmm-scraper', sub: '自动避让端口与回填', detail: '在插件中心点「一键部署」，独立拉起 Amane + MetaTube，升级卸载 LMM 主程序互不干扰。' },
            { key: 'win', kicker: 'Windows 桌面', title: 'Docker Desktop 一键', sub: '首页支持一键启动', detail: '本机模式自动检测 Docker Desktop 状态，一键拉起容器并自动回填地址与 Token。' },
            { key: 'nas', kicker: '群晖 / 绿联等', title: '下载 Compose 模板', sub: '新建独立项目启动', detail: '点「下载 docker-compose.yml」在 NAS Docker 新建项目 lmm-scraper，填 Token 即可使用。' },
          ]}
        />
      )

    case 'automation-schedule':
      return (
        <InteractiveCardStrip
          heading="内置夜间巡检计划"
          columns={3}
          items={[
            { key: 'a', kicker: '01:32', title: '演员健康体检', sub: '只读巡检', detail: '只读排查异常/重复/脏词并在演员页显示角标，绝不擅自删除数据。' },
            { key: 'b', kicker: '01:45', title: '缺失截图补全', sub: '服从手动模式开关', detail: '为本地缺少截图的影片自动补图；关闭「自动生成截图」后自动跳过。' },
            { key: 'c', kicker: '按周期', title: '定时备份与清理', sub: '滚动保留 5/10/20 份', detail: '按每 1/3/7 天自动生成数据库备份并滚动清理旧包与过期日志。' },
          ]}
        />
      )
  }
}
