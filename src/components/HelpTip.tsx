import HelpOutlineRoundedIcon from '@mui/icons-material/HelpOutlineRounded'
import { IconButton, Tooltip } from '@mui/material'
import type { MouseEvent } from 'react'
import { useNavigate } from 'react-router'

interface HelpTipProps {
  title: string
  heading?: string
  ariaLabel?: string
  guideSection?: string
  guideCard?: string
}

function resolveGuideTarget(heading?: string, title?: string): { section: string; card?: string } {
  const hay = `${heading ?? ''} ${title ?? ''}`
  if (/按演员建目录|单演员|自动归档|目录结构|集中托管/.test(hay)) return { section: 'libraries', card: 'lib-archive-actor' }
  if (/缺少信息|多次同步无结果|资料完整度/.test(hay)) return { section: 'health', card: 'health-noresult-suppress' }
  if (/外挂字幕|本地\s*NFO|sidecar/i.test(hay)) return { section: 'libraries', card: 'lib-sidecar' }
  if (/media-roots|媒体授权|Docker\s*挂载|授权新媒体目录/i.test(hay)) return { section: 'quickstart', card: 'qs-library' }
  if (/远程连接模式|局域网内直连|证书|47931/.test(hay)) return { section: 'ops', card: 'ops-desktop-nas-cert' }
  if (/网盘|OpenList|WebDAV/i.test(hay)) return { section: 'cloud', card: 'cloud-connect' }
  if (/孤立|重复条目|同片多文件|pHash|视觉复核/i.test(hay)) return { section: 'datacenter', card: 'org-datacenter' }
  if (/Docker\s*部署|本机\s*Docker|Compose|lmm-scraper/i.test(hay)) return { section: 'settings', card: 'set-docker-deploy' }
  if (/同步服务|JavBus|FFmpeg|调试边界|Cookie/i.test(hay)) return { section: 'settings', card: 'set-plugins-providers' }
  if (/代理|自动网络|47839|socks5/i.test(hay)) return { section: 'settings', card: 'net-autoproxy' }
  if (/缓存|存储挂载|存储目录|同步与数据保护/.test(hay)) return { section: 'settings', card: 'set-media-storage' }
  if (/设置持久化|播放器|核显|转码/.test(hay)) return { section: 'settings', card: 'set-playback' }
  if (/防误触|快捷键/.test(hay)) return { section: 'settings', card: 'set-shortcuts' }
  if (/自动化/.test(hay)) return { section: 'settings', card: 'set-automation' }
  if (/备份|恢复|已删/.test(hay)) return { section: 'settings', card: 'del-history-ledger' }
  if (/日志|诊断|隐私|网关|更新机制/.test(hay)) return { section: 'settings', card: 'sec-desktop-remote' }
  if (/重命名|无番号|调整方式/.test(hay)) return { section: 'settings', card: 'org-rename' }
  if (/语言/.test(hay)) return { section: 'settings', card: 'set-general-appearance' }
  if (/密码锁|47832/.test(hay)) return { section: 'settings', card: 'sec-lock-direct' }
  return { section: 'quickstart', card: 'qs-library' }
}

export function HelpTip({ title, heading, ariaLabel, guideSection, guideCard }: HelpTipProps) {
  const navigate = useNavigate()

  const handleClick = (event: MouseEvent<HTMLButtonElement>) => {
    event.stopPropagation()
    const resolved = guideSection
      ? { section: guideSection, card: guideCard }
      : resolveGuideTarget(heading, title)
    const params = new URLSearchParams()
    params.set('section', resolved.section)
    if (resolved.card) params.set('card', resolved.card)
    navigate(`/guide?${params.toString()}`)
  }

  const tooltipLabel = heading ? `${heading} · 点击查看详细指南与答疑` : '点击查看详细指南与常见答疑'

  return (
    <Tooltip title={tooltipLabel} arrow placement="top">
      <IconButton
        size="small"
        aria-label={ariaLabel ?? heading ?? title}
        onClick={handleClick}
        sx={{
          p: 0.25,
          color: 'text.secondary',
          verticalAlign: 'middle',
          '&:hover': { color: 'primary.main', bgcolor: 'action.hover' },
        }}
      >
        <HelpOutlineRoundedIcon sx={{ fontSize: 16 }} />
      </IconButton>
    </Tooltip>
  )
}
