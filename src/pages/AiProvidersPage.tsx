import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import CloudRoundedIcon from '@mui/icons-material/CloudRounded'
import ImageSearchRoundedIcon from '@mui/icons-material/ImageSearchRounded'
import ManageSearchRoundedIcon from '@mui/icons-material/ManageSearchRounded'
import PeopleAltRoundedIcon from '@mui/icons-material/PeopleAltRounded'
import SettingsRoundedIcon from '@mui/icons-material/SettingsRounded'
import TranslateRoundedIcon from '@mui/icons-material/TranslateRounded'
import DriveFileRenameOutlineRoundedIcon from '@mui/icons-material/DriveFileRenameOutlineRounded'
import { Alert, Box, Button, Card, CardContent, Chip, CircularProgress, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router'
import { StatusBadge } from '@/components/workspace/StatusBadges'
import { WorkspacePage } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import type { AiProviderStatus } from '@/types/settings'

export default function AiProvidersPage() {
  const navigate = useNavigate()
  const [status, setStatus] = useState<AiProviderStatus>()
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  const loadStatus = useCallback(() => {
    setLoading(true)
    setError('')
    bridge.aiProviderStatus()
      .then((res) => setStatus(res))
      .catch((reason: Error) => setError(reason.message || '读取 AI Provider 状态失败。'))
      .finally(() => setLoading(false))
  }, [])

  useEffect(() => {
    loadStatus()
    const onUpdated = () => loadStatus()
    window.addEventListener('lmm:settings-updated', onUpdated)
    return () => window.removeEventListener('lmm:settings-updated', onUpdated)
  }, [loadStatus])

  const configured = Boolean(status?.configured)
  const enabled = Boolean(status?.enabled)

  const capabilityCards = [
    {
      title: 'A1 / A2 / A3 影片资料与翻译补全',
      description: '影片详情页手动点击「AI 补全」：结合联网查询补全缺失资料、翻译中文标题/简介，并自动匹配已有标签分类。',
      icon: <TranslateRoundedIcon/>,
      badge: configured
        ? (status?.preferForWebEnrich ? { label: 'AI 优先 + 手动预览', tone: 'success' as const } : { label: '详情页手动触发', tone: 'info' as const })
        : { label: '未启用', tone: 'neutral' as const },
    },
    {
      title: '过长文件名智能缩短（A4 番号兜底）',
      description: '整理重命名超长标题时 AI 优先提炼简短文件名（失败回退本地词表）；正则低置信度时辅助推测番号。',
      icon: <DriveFileRenameOutlineRoundedIcon/>,
      badge: configured && (status?.preferForRenameShortening || status?.preferForNumberGuess)
        ? { label: '已开启优先兜底', tone: 'success' as const }
        : { label: configured ? '已关闭自动接管' : '未启用', tone: 'neutral' as const },
    },
    {
      title: '视觉识图查番号',
      description: '在详情页手动勾选 1–3 张本地截图压缩后发送给多模态模型识别候选番号，仅作为预览候选供手工采纳。',
      icon: <ImageSearchRoundedIcon/>,
      badge: !configured
        ? { label: '未启用', tone: 'neutral' as const }
        : status?.allowVisionLookup
          ? { label: '已开启（手动勾选）', tone: 'success' as const }
          : { label: '隐私开关已关闭', tone: 'warning' as const },
    },
    {
      title: 'B1 / B2 演员资料、马甲归并 & 候选消歧',
      description: '演员补全优先查询 AI、重复演员弹窗提供马甲同人建议，多源刮削重名候选时由 AI 辅助选出最佳匹配。',
      icon: <PeopleAltRoundedIcon/>,
      badge: configured && (status?.preferForActorProfile || status?.preferForCandidateMatch)
        ? { label: 'AI 优先已开启', tone: 'success' as const }
        : { label: configured ? '预览可用' : '未启用', tone: 'neutral' as const },
    },
    {
      title: 'B3 自然语言智能搜索',
      description: '在影片墙或搜索框输入口语化条件（如「2023 年后 4K 泳衣高分中字」），AI 仅转成结构化条件，SQLite 仍由后端安全查询。',
      icon: <ManageSearchRoundedIcon/>,
      badge: configured
        ? { label: '已就绪（手动点击图标）', tone: 'success' as const }
        : { label: '未启用', tone: 'neutral' as const },
    },
  ]

  const goToSettings = () => navigate('/settings?section=plugins&plugin=ai')

  return (
    <WorkspacePage
      title="AI Provider"
      description="支持 xAI Grok、OpenAI 兼容中转站与本地网关的统一能力总览；配置统一在「设置 → 插件中心」保存。"
      primaryActions={[
        {
          key: 'configure',
          label: '前往配置 AI Provider',
          icon: <SettingsRoundedIcon/>,
          variant: 'contained',
          onClick: goToSettings,
        },
      ]}
    >
      {error && <Alert severity="error" sx={{ mb: 2 }}>{error}</Alert>}

      <Card variant="outlined" sx={{ mb: 2.5 }}>
        <CardContent>
          <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: { md: 'center' }, justifyContent: 'space-between' }}>
            <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center', minWidth: 0 }}>
              <Box sx={{ width: 48, height: 48, borderRadius: 2.25, bgcolor: 'action.hover', color: 'primary.main', display: 'grid', placeItems: 'center', flexShrink: 0 }}>
                {loading ? <CircularProgress size={22}/> : <CloudRoundedIcon/>}
              </Box>
              <Box sx={{ minWidth: 0 }}>
                <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                  <Typography sx={{ fontWeight: 800 }}>OpenAI 兼容服务 / xAI Grok</Typography>
                  <StatusBadge
                    label={configured ? '已配置并启用' : enabled ? '已开启但参数不完整' : '默认关闭'}
                    tone={configured ? 'success' : enabled ? 'warning' : 'neutral'}
                  />
                </Stack>
                <Typography variant="body2" color="text.secondary" noWrap>
                  {status
                    ? `模型：${status.model || '未设置'} · 接口：${status.baseUrl || '未设置'} · 协议：${status.protocolMode === 'responses' ? 'Responses API' : 'Chat Completions'}`
                    : '正在读取配置状态…'}
                </Typography>
              </Box>
            </Stack>
            <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
              {status && (
                <>
                  <Chip size="small" icon={<AutoAwesomeRoundedIcon/>} label={status.enableWebSearch ? '联网搜索已开' : '仅离线推理'} variant="outlined"/>
                  <Chip size="small" label={status.allowVisionLookup ? '允许视觉查番号' : '视觉查番号已关'} color={status.allowVisionLookup ? 'primary' : 'default'} variant="outlined"/>
                </>
              )}
              <Button size="small" variant="outlined" startIcon={<SettingsRoundedIcon/>} onClick={goToSettings}>
                在设置中修改
              </Button>
            </Stack>
          </Stack>
        </CardContent>
      </Card>

      <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(290px, 1fr))', gap: 1.5 }}>
        {capabilityCards.map(item => (
          <Card key={item.title} variant="outlined">
            <CardContent>
              <Stack spacing={1}>
                <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center' }}>
                  <Box sx={{ width: 42, height: 42, borderRadius: 2, bgcolor: 'action.hover', color: 'primary.main', display: 'grid', placeItems: 'center', flexShrink: 0 }}>
                    {item.icon}
                  </Box>
                  <Box sx={{ flex: 1, minWidth: 0 }}>
                    <Typography sx={{ fontWeight: 800 }} noWrap>{item.title}</Typography>
                  </Box>
                  <StatusBadge label={item.badge.label} tone={item.badge.tone}/>
                </Stack>
                <Typography variant="body2" color="text.secondary">
                  {item.description}
                </Typography>
              </Stack>
            </CardContent>
          </Card>
        ))}
      </Box>

      <Alert severity="info" sx={{ mt: 2.5 }}>
        安全与回退约定：AI 绝不直接访问数据库或硬盘文件，所有详情补全、重命名缩短、视觉查番号与演员马甲合并均先预览后由你确认保存；当 AI 关闭、超额或网络异常时，系统自动回退 Crawl4AI、本地正则与原有刮削器。
      </Alert>
    </WorkspacePage>
  )
}
