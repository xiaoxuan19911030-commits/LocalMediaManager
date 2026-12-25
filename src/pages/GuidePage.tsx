import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import ArrowForwardRoundedIcon from '@mui/icons-material/ArrowForwardRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import ExpandMoreRoundedIcon from '@mui/icons-material/ExpandMoreRounded'
import FeedbackOutlinedIcon from '@mui/icons-material/FeedbackOutlined'
import LightbulbOutlinedIcon from '@mui/icons-material/LightbulbOutlined'
import MenuBookRoundedIcon from '@mui/icons-material/MenuBookRounded'
import OpenInNewRoundedIcon from '@mui/icons-material/OpenInNewRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import {
  Box,
  Button,
  ButtonBase,
  Chip,
  Collapse,
  Divider,
  IconButton,
  InputAdornment,
  List,
  ListItemButton,
  ListItemText,
  Paper,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Typography,
} from '@mui/material'
import { alpha } from '@mui/material/styles'
import { useEffect, useMemo, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router'
import { clearGuideRelay, startGuideRelay } from '@/components/GuideSpotlightOverlay'
import { GuideVisualDiagram } from '@/components/GuideVisualDiagram'
import { WorkspacePage } from '@/components/workspace/Workspace'
import {
  FEATURE_GUIDE_SECTIONS,
  GUIDE_HOT_TAGS,
  type FeatureGuideCard,
  type FeatureGuideSection,
  type GuideButtonChip,
} from '@/data/featureGuideData'
import { GUIDE_CARD_CASES, GUIDE_ENRICHED_STEPS, type GuideRealCase } from '@/data/featureGuideCases'
import { GUIDE_CARD_FAQS } from '@/data/featureGuideFaqs'
import { clientCapabilities } from '@/services/clientPlatform'
import { desktopPlatform } from '@/services/desktopPlatform'
import { buildFeedbackUrl } from '@/utils/feedbackLinks'
import { scrollMainTo } from '@/utils/mainScroll'

const ONLINE_GUIDE_URL = 'https://xiaoxuan19911030-commits.github.io/LocalMediaManager/guide.html'

const GUIDE_SYNONYM_GROUPS: string[][] = [
  ['裁切', '裁剪', '切图', '剪裁'],
  ['代理', '梯子', 'proxy', 'vpn', 'socks5', '47839'],
  ['刮削', '同步', '元数据', '资料'],
  ['核显', '硬解', 'vaapi', '转码', '卡顿', '720p'],
  ['备份', '恢复', '还原', '迁移', '重装'],
  ['删除', '清理', '已删', '回收站', '删盘'],
  ['网盘', '云盘', 'openlist', '115', 'webdav', '风控'],
  ['字幕', 'srt', 'ass', 'vtt', '外挂'],
  ['报错', '错误', '失败', '排障', '异常', '故障', '404', '403', '429', '500'],
  ['演员', '女优', '头像', '别名', '合并'],
  ['标签', '分类', 'tag', '后缀'],
  ['归档', '整理', '重命名', '目录'],
]

function resolveCardFaqs(card: FeatureGuideCard): Array<{ q: string; a: string }> {
  return card.faqs && card.faqs.length > 0 ? card.faqs : (GUIDE_CARD_FAQS[card.id] ?? [])
}

function resolveCardSteps(card: FeatureGuideCard): string[] {
  return GUIDE_ENRICHED_STEPS[card.id] ?? card.steps ?? []
}

function resolveCardCases(card: FeatureGuideCard): GuideRealCase[] {
  return card.cases && card.cases.length > 0 ? card.cases : (GUIDE_CARD_CASES[card.id] ?? [])
}

function normalizeButtonChip(item: string | GuideButtonChip): GuideButtonChip {
  return typeof item === 'string' ? { label: item, tone: 'default' } : item
}

function expandSearchGroups(raw: string): string[][] {
  const tokens = raw.trim().toLowerCase().split(/\s+/).filter(Boolean)
  return tokens.map((token) => {
    const aliases = new Set<string>([token])
    for (const group of GUIDE_SYNONYM_GROUPS) {
      if (group.includes(token)) {
        for (const item of group) aliases.add(item)
      } else {
        for (const item of group) {
          if (item.length >= 2 && token.includes(item)) {
            for (const peer of group) {
              if (peer.length >= 2 && peer !== item) {
                aliases.add(token.replace(item, peer))
              }
            }
          }
        }
      }
    }
    return [...aliases]
  })
}

function scoreCardMatch(
  card: FeatureGuideCard,
  section: FeatureGuideSection,
  groups: string[][],
): { score: number; matchedFaqIndices: number[] } {
  if (groups.length === 0) return { score: 1, matchedFaqIndices: [] }
  const titleText = card.title.toLowerCase()
  const keywordText = [
    card.badge ?? '',
    ...(card.keywords ?? []),
    ...(card.buttonTable
      ? card.buttonTable.rows.flatMap((row) => [
          row.location,
          ...row.buttons.map((b) => (typeof b === 'string' ? b : b.label)),
        ])
      : []),
  ].join(' ').toLowerCase()
  const summaryText = `${card.entry} ${card.description}`.toLowerCase()
  const bodyText = [
    ...resolveCardSteps(card),
    ...resolveCardCases(card).flatMap((c) => [c.title, c.before ?? '', c.action, c.after]),
    card.tip ?? '',
    ...(card.table ? [...card.table.headers, ...card.table.rows.flat()] : []),
    ...(card.buttonTable ? card.buttonTable.rows.map((row) => row.note) : []),
  ].join(' ').toLowerCase()
  const faqTexts = resolveCardFaqs(card).map((f) => `${f.q} ${f.a}`.toLowerCase())
  const secTitle = section.title.toLowerCase()

  let totalScore = 0
  const matchedFaqSet = new Set<number>()

  for (const aliases of groups) {
    const primary = aliases[0]
    let groupBest = 0

    const checkBucket = (text: string, primaryScore: number, aliasScore: number) => {
      if (text.includes(primary)) {
        groupBest = Math.max(groupBest, primaryScore)
      } else if (aliases.slice(1).some((a) => text.includes(a))) {
        groupBest = Math.max(groupBest, aliasScore)
      }
    }

    checkBucket(titleText, 120, 85)
    checkBucket(keywordText, 65, 45)
    checkBucket(summaryText, 40, 28)
    checkBucket(bodyText, 24, 16)

    faqTexts.forEach((ft, idx) => {
      if (ft.includes(primary)) {
        matchedFaqSet.add(idx)
        groupBest = Math.max(groupBest, 16)
      } else if (aliases.slice(1).some((a) => ft.includes(a))) {
        matchedFaqSet.add(idx)
        groupBest = Math.max(groupBest, 10)
      }
    })

    if (secTitle.includes(primary)) {
      groupBest = Math.max(groupBest, 8)
    }

    if (groupBest === 0) return { score: 0, matchedFaqIndices: [] }
    totalScore += groupBest
  }

  return { score: totalScore, matchedFaqIndices: [...matchedFaqSet] }
}

function escapeRegExp(str: string): string {
  return str.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

function HighlightText({ text, terms }: { text: string; terms: string[] }) {
  if (!terms.length || !text) return <>{text}</>
  const regex = new RegExp(`(${terms.map(escapeRegExp).join('|')})`, 'gi')
  const parts = text.split(regex)
  if (parts.length <= 1) return <>{text}</>
  const lowerSet = new Set(terms.map((t) => t.toLowerCase()))
  return (
    <>
      {parts.map((part, idx) => (
        lowerSet.has(part.toLowerCase()) ? (
          <Box
            key={idx}
            component="mark"
            sx={(theme) => ({
              bgcolor: alpha(theme.palette.warning.main, theme.palette.mode === 'dark' ? 0.34 : 0.28),
              color: 'inherit',
              px: 0.35,
              borderRadius: '4px',
              fontWeight: 750,
            })}
          >
            {part}
          </Box>
        ) : (
          <span key={idx}>{part}</span>
        )
      ))}
    </>
  )
}

interface GuideRenderEntry {
  card: FeatureGuideCard
  sectionId: string
  sectionTitle: string
  score: number
  matchedFaqIndices: number[]
}

function relayBadgeText(card: FeatureGuideCard): string | undefined {
  if (card.guideRelay && card.guideRelay.length > 0) {
    return `${card.guideRelay.length + 1} 步跨页接力`
  }
  if (card.guideOpenEditor) return '自动弹出编辑窗'
  if (card.guideAutoOpen === 'batch') return '自动开启多选'
  if (card.guideAutoOpen === 'display') return '自动弹出显示浮层'
  if (card.guideTarget) return '一步精准定位'
  return undefined
}

export default function GuidePage() {
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()
  const [activeSectionId, setActiveSectionId] = useState<string>(FEATURE_GUIDE_SECTIONS[0].id)
  const [selectedCardId, setSelectedCardId] = useState<string>(FEATURE_GUIDE_SECTIONS[0].cards[0]?.id ?? '')
  const [viewMode, setViewMode] = useState<'guide' | 'buttons'>('guide')
  const [mobileDetailOpen, setMobileDetailOpen] = useState(false)
  const [openFaqKeys, setOpenFaqKeys] = useState<Record<string, boolean>>({})
  const [deepLinkFlash, setDeepLinkFlash] = useState(false)
  const [searchInput, setSearchInput] = useState('')
  const [searchSectionId, setSearchSectionId] = useState<string | null>(null)
  const query = searchInput.trim()
  const searchGroups = useMemo(() => expandSearchGroups(query), [query])
  const needle = searchGroups.length > 0 ? query.toLowerCase() : ''
  const highlightTerms = useMemo(
    () => [...new Set(searchGroups.flat())].sort((a, b) => b.length - a.length),
    [searchGroups],
  )

  const updateSearchInput = (nextValue: string) => {
    setSearchInput(nextValue)
    setSearchSectionId(null)
    setMobileDetailOpen(false)
  }

  // Deep-link support from any <HelpTip /> (?) icon: /guide?section=<id>&card=<id>&tab=buttons
  useEffect(() => {
    const reqSec = searchParams.get('section')?.trim()
    const reqCard = searchParams.get('card')?.trim()
    const reqTab = searchParams.get('tab')?.trim()
    if (!reqSec && !reqCard && !reqTab) return

    let matchedSec = reqSec ? FEATURE_GUIDE_SECTIONS.find((s) => s.id === reqSec) : undefined
    let matchedCard: FeatureGuideCard | undefined
    if (reqCard) {
      for (const sec of FEATURE_GUIDE_SECTIONS) {
        const hit = sec.cards.find((c) => c.id === reqCard)
        if (hit) {
          matchedSec = sec
          matchedCard = hit
          break
        }
      }
    }
    if (matchedSec) {
      setActiveSectionId(matchedSec.id)
      const targetCard = matchedCard ?? matchedSec.cards.find((c) => !c.buttonTable)
      if (targetCard) {
        setSelectedCardId(targetCard.id)
        if (targetCard.buttonTable) setViewMode('buttons')
        else setViewMode(reqTab === 'buttons' ? 'buttons' : 'guide')
      } else {
        setViewMode(reqTab === 'buttons' ? 'buttons' : 'guide')
      }
      setSearchInput('')
      setSearchSectionId(null)
      setMobileDetailOpen(true)
      setDeepLinkFlash(true)
      window.setTimeout(() => setDeepLinkFlash(false), 900)
      scrollMainTo(0, 'smooth')
    }

    const next = new URLSearchParams(searchParams)
    next.delete('section')
    next.delete('card')
    next.delete('tab')
    setSearchParams(next, { replace: true })
  }, [searchParams, setSearchParams])

  const isFaqOpen = (cardId: string, idx: number, matchedFaqIndices: number[]) => {
    const key = `${cardId}-${idx}`
    if (key in openFaqKeys) return openFaqKeys[key]
    if (needle && matchedFaqIndices.includes(idx)) return true
    return idx === 0
  }
  const toggleFaq = (cardId: string, idx: number, matchedFaqIndices: number[]) => {
    const key = `${cardId}-${idx}`
    const current = key in openFaqKeys ? openFaqKeys[key] : (needle && matchedFaqIndices.includes(idx)) || idx === 0
    setOpenFaqKeys((prev) => ({ ...prev, [key]: !current }))
  }

  const totalCardCount = useMemo(
    () => FEATURE_GUIDE_SECTIONS.reduce((sum, sec) => sum + sec.cards.length, 0),
    [],
  )

  const searchMatches = useMemo(() => {
    if (!needle) {
      return {
        guideCards: [] as GuideRenderEntry[],
        tableCards: [] as GuideRenderEntry[],
        sectionCounts: new Map<string, number>(),
      }
    }
    const guideCards: GuideRenderEntry[] = []
    const tableCards: GuideRenderEntry[] = []
    const sectionCounts = new Map<string, number>()

    FEATURE_GUIDE_SECTIONS.forEach((sec) => {
      let secHit = 0
      sec.cards.forEach((card) => {
        const match = scoreCardMatch(card, sec, searchGroups)
        if (match.score <= 0) return
        secHit += 1
        const entry: GuideRenderEntry = {
          card,
          sectionId: sec.id,
          sectionTitle: sec.title,
          score: match.score,
          matchedFaqIndices: match.matchedFaqIndices,
        }
        if (card.buttonTable) tableCards.push(entry)
        else guideCards.push(entry)
      })
      if (secHit > 0) sectionCounts.set(sec.id, secHit)
    })

    guideCards.sort((a, b) => b.score - a.score)
    tableCards.sort((a, b) => b.score - a.score)
    return { guideCards, tableCards, sectionCounts }
  }, [needle, searchGroups])

  const totalSearchHits = searchMatches.guideCards.length + searchMatches.tableCards.length

  const activeData = useMemo(() => {
    if (needle) {
      const scopedSection = searchSectionId
        ? FEATURE_GUIDE_SECTIONS.find((s) => s.id === searchSectionId)
        : undefined
      const guideCards = scopedSection
        ? searchMatches.guideCards.filter((x) => x.sectionId === scopedSection.id)
        : searchMatches.guideCards
      const tableCards = scopedSection
        ? searchMatches.tableCards.filter((x) => x.sectionId === scopedSection.id)
        : searchMatches.tableCards
      return {
        title: scopedSection ? `搜索「${query}」· ${scopedSection.title}` : `搜索「${query}」`,
        subtitle: scopedSection
          ? `该分组命中 ${guideCards.length} 项功能指引 · ${tableCards.length} 张速查表（按相关度排序）`
          : `全站命中 ${guideCards.length} 项功能指引 · ${tableCards.length} 张速查表（按相关度排序）`,
        guideCards,
        tableCards,
      }
    }
    const sec = FEATURE_GUIDE_SECTIONS.find((s) => s.id === activeSectionId) ?? FEATURE_GUIDE_SECTIONS[0]
    const guideCards: GuideRenderEntry[] = sec.cards
      .filter((c) => !c.buttonTable)
      .map((card) => ({ card, sectionId: sec.id, sectionTitle: sec.title, score: 1, matchedFaqIndices: [] }))
    const tableCards: GuideRenderEntry[] = sec.cards
      .filter((c) => Boolean(c.buttonTable))
      .map((card) => ({ card, sectionId: sec.id, sectionTitle: sec.title, score: 1, matchedFaqIndices: [] }))
    return {
      title: sec.title,
      subtitle: sec.subtitle,
      guideCards,
      tableCards,
    }
  }, [activeSectionId, needle, query, searchMatches, searchSectionId])

  const hasTables = activeData.tableCards.length > 0
  const effectiveMode: 'guide' | 'buttons' = !hasTables
    ? 'guide'
    : activeData.guideCards.length === 0
      ? 'buttons'
      : viewMode

  const selectedEntry = activeData.guideCards.find((x) => x.card.id === selectedCardId) ?? activeData.guideCards[0]

  const totalTableRowCount = useMemo(
    () => activeData.tableCards.reduce((sum, x) => sum + (x.card.buttonTable?.rows.length ?? 0), 0),
    [activeData.tableCards],
  )

  const headerSearch = (
    <TextField
      size="small"
      fullWidth
      value={searchInput}
      onChange={(event) => updateSearchInput(event.target.value)}
      placeholder="搜功能、报错或按钮（支持空格多词，如：裁切 / 404 / 演员 头像）"
      sx={{ maxWidth: { lg: 440 }, ml: { lg: 'auto' }, display: 'block' }}
      slotProps={{
        input: {
          sx: { borderRadius: 99, height: 38 },
          startAdornment: (
            <InputAdornment position="start">
              <SearchRoundedIcon fontSize="small" color="action"/>
            </InputAdornment>
          ),
          endAdornment: searchInput ? (
            <IconButton size="small" aria-label="清空功能搜索" onClick={() => updateSearchInput('')} sx={{ p: 0.25 }}>
              <CloseRoundedIcon sx={{ fontSize: 16 }}/>
            </IconButton>
          ) : undefined,
        },
      }}
    />
  )

  const hotTagsStrip = (
    <Stack direction="row" spacing={0.65} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', mt: 0.25 }}>
      <Typography variant="caption" color="text.secondary" sx={{ mr: 0.25 }}>
        常用速查：
      </Typography>
      {GUIDE_HOT_TAGS.map((tag) => (
        <Chip
          key={tag.label}
          size="small"
          clickable
          variant={query === tag.query ? 'filled' : 'outlined'}
          color={query === tag.query ? 'primary' : 'default'}
          label={tag.label}
          onClick={() => updateSearchInput(query === tag.query ? '' : tag.query)}
          sx={{ height: 24, fontSize: '0.73rem', borderColor: 'divider' }}
        />
      ))}
    </Stack>
  )

  const handleNavigateCard = (card: FeatureGuideCard) => {
    if (!card.route) return
    if (card.guideRelay && card.guideRelay.length > 0) {
      startGuideRelay(card.guideRelay)
    } else {
      clearGuideRelay()
    }
    const [basePath, existingQuery = ''] = card.route.split('?')
    const params = new URLSearchParams(existingQuery)
    if (card.guideAutoOpen === 'batch') params.set('openBatch', '1')
    if (card.guideAutoOpen === 'display') params.set('openDisplay', '1')
    if (card.guideOpenEditor) params.set('openEditor', card.guideOpenEditor)
    const target = card.guideBanner ? 'banner' : card.guideTarget
    if (target) {
      params.set('guide', target)
      params.set('guideTitle', card.title)
      params.set('guideTip', card.guideTip ?? `入口：${card.entry}`)
    }
    const qs = params.toString()
    navigate(qs ? `${basePath}?${qs}` : basePath)
  }

  const openExternalUrl = (url: string) => {
    if (clientCapabilities().isDesktop) {
      void desktopPlatform.openUrl(url).catch(() => {
        window.open(url, '_blank', 'noopener,noreferrer')
      })
    } else {
      window.open(url, '_blank', 'noopener,noreferrer')
    }
  }

  const openOnlineGuide = () => openExternalUrl(ONLINE_GUIDE_URL)

  const openGuideFeedback = (guideLocation?: string) => {
    openExternalUrl(buildFeedbackUrl({
      template: 'guide_feedback.yml',
      guideLocation,
    }))
  }

  const renderDetailPanel = (entry: GuideRenderEntry) => {
    const { card, sectionTitle, matchedFaqIndices } = entry
    const relayHint = relayBadgeText(card)
    const cardSteps = resolveCardSteps(card)
    const cardCases = resolveCardCases(card)
    const cardFaqs = resolveCardFaqs(card)
    return (
      <Paper
        key={card.id}
        variant="outlined"
        sx={(theme) => ({
          borderRadius: 3,
          overflow: 'hidden',
          position: { md: 'sticky' },
          top: 16,
          borderColor: deepLinkFlash ? theme.palette.primary.main : theme.palette.divider,
          boxShadow: deepLinkFlash
            ? `0 0 0 3px ${alpha(theme.palette.primary.main, 0.25)}`
            : theme.palette.mode === 'dark'
              ? '0 14px 34px rgba(0,0,0,0.34)'
              : '0 10px 28px rgba(15,23,42,0.05)',
          transition: 'border-color .25s ease, box-shadow .25s ease',
        })}
      >
        {/* Mobile back bar */}
        <Box sx={{ display: { xs: 'flex', md: 'none' }, px: 2, py: 1.25, borderBottom: '1px solid', borderColor: 'divider' }}>
          <Button size="small" startIcon={<ArrowBackRoundedIcon/>} onClick={() => setMobileDetailOpen(false)}>
            返回列表
          </Button>
        </Box>

        {/* Detail Header */}
        <Box
          sx={{
            px: { xs: 2.25, md: 3 },
            py: 2.25,
            borderBottom: '1px solid',
            borderColor: 'divider',
            display: 'flex',
            alignItems: 'flex-start',
            justifyContent: 'space-between',
            gap: 2,
            flexWrap: 'wrap',
          }}
        >
          <Box sx={{ minWidth: 0, flex: 1 }}>
            <Stack direction="row" spacing={0.75} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
              <Typography variant="caption" color="primary.main" sx={{ fontWeight: 800, whiteSpace: 'nowrap' }}>
                {sectionTitle}
              </Typography>
              {card.badge && (
                <Chip
                  size="small"
                  label={card.badge}
                  sx={(theme) => ({
                    height: 20,
                    fontSize: '0.68rem',
                    fontWeight: 750,
                    whiteSpace: 'nowrap',
                    bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.2 : 0.1),
                    color: 'primary.main',
                  })}
                />
              )}
              {relayHint && (
                <Chip
                  size="small"
                  variant="outlined"
                  label={relayHint}
                  sx={{ height: 20, fontSize: '0.68rem', fontWeight: 650, whiteSpace: 'nowrap', borderColor: 'divider', color: 'text.secondary' }}
                />
              )}
            </Stack>
            <Typography variant="h6" sx={{ fontWeight: 850, mt: 0.45, lineHeight: 1.35, fontSize: '1.12rem' }}>
              <HighlightText text={card.title} terms={highlightTerms}/>
            </Typography>
            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.5 }}>
              <Box component="span" sx={{ fontWeight: 750, color: 'text.primary' }}>入口：</Box>
              <HighlightText text={card.entry} terms={highlightTerms}/>
            </Typography>
          </Box>

          {card.route && (
            <Button
              size="small"
              variant="contained"
              endIcon={<ArrowForwardRoundedIcon fontSize="small"/>}
              onClick={() => handleNavigateCard(card)}
              sx={{ borderRadius: 99, px: 2, py: 0.65, flexShrink: 0, whiteSpace: 'nowrap', fontWeight: 750 }}
            >
              {card.routeLabel ?? '立即前往引导操作'}
            </Button>
          )}
        </Box>

        {/* Detail Body */}
        <Box sx={{ px: { xs: 2.25, md: 3 }, py: 2.25 }}>
          <Stack spacing={2}>
            <Typography variant="body2" color="text.secondary" sx={{ fontSize: '0.88rem', lineHeight: 1.7 }}>
              <HighlightText text={card.description} terms={highlightTerms}/>
            </Typography>

            {card.diagram && <GuideVisualDiagram kind={card.diagram}/>}

            {card.table && (
              <TableContainer component={Paper} variant="outlined" sx={{ borderRadius: 2 }}>
                <Table size="small">
                  <TableHead>
                    <TableRow sx={(theme) => ({ bgcolor: alpha(theme.palette.text.primary, theme.palette.mode === 'dark' ? 0.04 : 0.025) })}>
                      {card.table.headers.map((header) => (
                        <TableCell key={header} sx={{ fontWeight: 750, whiteSpace: 'nowrap', fontSize: '0.78rem', color: 'text.secondary' }}>
                          {header}
                        </TableCell>
                      ))}
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {card.table.rows.map((row) => (
                      <TableRow key={row[0]} hover>
                        <TableCell sx={{ fontWeight: 750, whiteSpace: 'nowrap' }}>{row[0]}</TableCell>
                        <TableCell sx={{ whiteSpace: { md: 'nowrap' } }}>{row[1]}</TableCell>
                        <TableCell sx={{ color: 'text.secondary', lineHeight: 1.6 }}>{row[2]}</TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </TableContainer>
            )}

            {cardSteps.length > 0 && (
              <Stack spacing={1}>
                <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 800, letterSpacing: '0.04em' }}>
                  操作要点
                </Typography>
                <Stack spacing={1}>
                  {cardSteps.map((step, idx) => (
                    <Stack key={idx} direction="row" spacing={1.25} sx={{ alignItems: 'flex-start' }}>
                      <Box
                        sx={(theme) => ({
                          width: 21,
                          height: 21,
                          borderRadius: '50%',
                          flexShrink: 0,
                          mt: 0.15,
                          display: 'flex',
                          alignItems: 'center',
                          justifyContent: 'center',
                          fontSize: '0.72rem',
                          fontWeight: 800,
                          bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.2 : 0.12),
                          color: 'primary.main',
                        })}
                      >
                        {idx + 1}
                      </Box>
                      <Typography variant="body2" sx={{ lineHeight: 1.65, flex: 1, fontSize: '0.85rem' }}>
                        <HighlightText text={step} terms={highlightTerms}/>
                      </Typography>
                    </Stack>
                  ))}
                </Stack>
              </Stack>
            )}

            {cardCases.length > 0 && (
              <Stack spacing={1}>
                <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 800, letterSpacing: '0.04em' }}>
                  实战案例
                </Typography>
                <Stack spacing={1.1}>
                  {cardCases.map((item) => (
                    <Box
                      key={item.title}
                      sx={(theme) => ({
                        p: 1.5,
                        borderRadius: '10px',
                        border: '1px solid',
                        borderColor: theme.palette.divider,
                        bgcolor: theme.palette.mode === 'dark'
                          ? alpha(theme.palette.common.white, 0.025)
                          : alpha(theme.palette.common.black, 0.018),
                      })}
                    >
                      <Typography variant="body2" sx={{ fontWeight: 800, fontSize: '0.83rem', mb: 0.85 }}>
                        <HighlightText text={item.title} terms={highlightTerms}/>
                      </Typography>
                      <Stack spacing={0.6}>
                        {item.before && (
                          <Stack direction="row" spacing={0.85} sx={{ alignItems: 'flex-start' }}>
                            <Box
                              component="span"
                              sx={(theme) => ({
                                px: 0.65,
                                py: 0.1,
                                borderRadius: '5px',
                                fontSize: '0.68rem',
                                fontWeight: 750,
                                flexShrink: 0,
                                mt: 0.15,
                                bgcolor: theme.palette.action.hover,
                                color: 'text.secondary',
                              })}
                            >
                              改前
                            </Box>
                            <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.79rem', lineHeight: 1.6 }}>
                              <HighlightText text={item.before} terms={highlightTerms}/>
                            </Typography>
                          </Stack>
                        )}
                        <Stack direction="row" spacing={0.85} sx={{ alignItems: 'flex-start' }}>
                          <Box
                            component="span"
                            sx={(theme) => ({
                              px: 0.65,
                              py: 0.1,
                              borderRadius: '5px',
                              fontSize: '0.68rem',
                              fontWeight: 750,
                              flexShrink: 0,
                              mt: 0.15,
                              bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.22 : 0.12),
                              color: 'primary.main',
                            })}
                          >
                            操作
                          </Box>
                          <Typography variant="caption" color="text.primary" sx={{ fontSize: '0.79rem', lineHeight: 1.6 }}>
                            <HighlightText text={item.action} terms={highlightTerms}/>
                          </Typography>
                        </Stack>
                        <Stack direction="row" spacing={0.85} sx={{ alignItems: 'flex-start' }}>
                          <Box
                            component="span"
                            sx={(theme) => ({
                              px: 0.65,
                              py: 0.1,
                              borderRadius: '5px',
                              fontSize: '0.68rem',
                              fontWeight: 750,
                              flexShrink: 0,
                              mt: 0.15,
                              bgcolor: alpha(theme.palette.success.main, theme.palette.mode === 'dark' ? 0.22 : 0.12),
                              color: 'success.main',
                            })}
                          >
                            效果
                          </Box>
                          <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.79rem', lineHeight: 1.6 }}>
                            <HighlightText text={item.after} terms={highlightTerms}/>
                          </Typography>
                        </Stack>
                      </Stack>
                    </Box>
                  ))}
                </Stack>
              </Stack>
            )}

            {card.tip && (
              <Box
                sx={(theme) => {
                  const isDark = theme.palette.mode === 'dark'
                  const toneColor = card.tipTone === 'warning'
                    ? theme.palette.warning.main
                    : card.tipTone === 'success'
                      ? theme.palette.success.main
                      : theme.palette.primary.main
                  return {
                    px: 1.6,
                    py: 1.15,
                    borderRadius: '10px',
                    bgcolor: alpha(toneColor, isDark ? 0.12 : 0.065),
                    border: '1px solid',
                    borderColor: alpha(toneColor, isDark ? 0.34 : 0.26),
                  }
                }}
              >
                <Stack direction="row" spacing={0.85} sx={{ alignItems: 'flex-start' }}>
                  <LightbulbOutlinedIcon
                    sx={{
                      fontSize: 16,
                      mt: 0.2,
                      color: card.tipTone === 'warning'
                        ? 'warning.main'
                        : card.tipTone === 'success'
                          ? 'success.main'
                          : 'primary.main',
                      flexShrink: 0,
                    }}
                  />
                  <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.6, fontSize: '0.79rem' }}>
                    <HighlightText text={card.tip} terms={highlightTerms}/>
                  </Typography>
                </Stack>
              </Box>
            )}

            {cardFaqs.length > 0 && (
              <Box sx={{ pt: 1.5, borderTop: '1px solid', borderColor: 'divider' }}>
                <Typography variant="caption" sx={{ fontWeight: 850, color: 'text.primary', display: 'block', mb: 1, fontSize: '0.8rem' }}>
                  常见问题与疑问
                </Typography>
                <Stack spacing={1}>
                  {cardFaqs.map((faq, idx) => {
                    const open = isFaqOpen(card.id, idx, matchedFaqIndices)
                    return (
                      <Paper
                        key={faq.q}
                        variant="outlined"
                        sx={(theme) => ({
                          borderRadius: '10px',
                          overflow: 'hidden',
                          bgcolor: theme.palette.mode === 'dark'
                            ? alpha(theme.palette.common.white, 0.025)
                            : alpha(theme.palette.common.black, 0.018),
                        })}
                      >
                        <ButtonBase
                          onClick={() => toggleFaq(card.id, idx, matchedFaqIndices)}
                          sx={{
                            width: '100%',
                            px: 1.5,
                            py: 1.1,
                            display: 'flex',
                            alignItems: 'center',
                            justifyContent: 'space-between',
                            gap: 1.25,
                            textAlign: 'left',
                          }}
                        >
                          <Stack direction="row" spacing={1} sx={{ alignItems: 'center', minWidth: 0 }}>
                            <Box
                              component="span"
                              sx={(theme) => ({
                                px: 0.7,
                                py: 0.1,
                                borderRadius: 1,
                                fontSize: '0.68rem',
                                fontWeight: 850,
                                flexShrink: 0,
                                bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.22 : 0.12),
                                color: 'primary.main',
                              })}
                            >
                              Q
                            </Box>
                            <Typography variant="body2" sx={{ fontWeight: 750, fontSize: '0.83rem', lineHeight: 1.45 }}>
                              <HighlightText text={faq.q} terms={highlightTerms}/>
                            </Typography>
                          </Stack>
                          <ExpandMoreRoundedIcon
                            sx={{
                              fontSize: 18,
                              color: open ? 'primary.main' : 'text.secondary',
                              transform: open ? 'rotate(180deg)' : 'rotate(0deg)',
                              transition: 'transform .16s ease',
                              flexShrink: 0,
                            }}
                          />
                        </ButtonBase>
                        <Collapse in={open}>
                          <Typography
                            variant="body2"
                            color="text.secondary"
                            sx={{ px: 1.5, pl: 5, pb: 1.3, fontSize: '0.81rem', lineHeight: 1.65 }}
                          >
                            <HighlightText text={faq.a} terms={highlightTerms}/>
                          </Typography>
                        </Collapse>
                      </Paper>
                    )
                  })}
                </Stack>
              </Box>
            )}

            <Stack
              direction="row"
              spacing={1}
              sx={{
                pt: 1.4,
                borderTop: '1px dashed',
                borderColor: 'divider',
                alignItems: 'center',
                justifyContent: 'space-between',
                flexWrap: 'wrap',
              }}
            >
              <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.76rem' }}>
                发现本节说明有误、引导跳偏或希望补充更多案例？
              </Typography>
              <Button
                size="small"
                variant="text"
                startIcon={<FeedbackOutlinedIcon sx={{ fontSize: 15 }}/>}
                endIcon={<OpenInNewRoundedIcon sx={{ fontSize: 13 }}/>}
                onClick={() => openGuideFeedback(`${sectionTitle} · ${card.title}`)}
                sx={{ fontSize: '0.76rem', fontWeight: 700, px: 1, py: 0.25, borderRadius: 99, whiteSpace: 'nowrap' }}
              >
                报错 / 补充指南
              </Button>
            </Stack>
          </Stack>
        </Box>
      </Paper>
    )
  }

  return (
    <WorkspacePage
      pageBackground="paper"
      headerAlign="left"
      title="功能指南"
      description={`${FEATURE_GUIDE_SECTIONS.length} 大模块 · ${totalCardCount} 项指引与全按钮速查（100% 离线内置 · 支持跨页多步接力引导）。`}
      primaryActions={[
        {
          key: 'guide-feedback',
          label: '报错 / 补充指南',
          icon: <FeedbackOutlinedIcon fontSize="small"/>,
          variant: 'outlined',
          onClick: () => openGuideFeedback(
            selectedEntry ? `${selectedEntry.sectionTitle} · ${selectedEntry.card.title}` : activeData.title,
          ),
        },
        {
          key: 'online-guide',
          label: '官网在线版',
          icon: <OpenInNewRoundedIcon fontSize="small"/>,
          variant: 'outlined',
          onClick: openOnlineGuide,
        },
      ]}
      headerSearch={headerSearch}
      stats={hotTagsStrip}
    >
      <Box
        sx={{
          display: 'grid',
          gridTemplateColumns: { xs: 'minmax(0, 1fr)', lg: '188px minmax(0, 1fr)' },
          gap: { xs: 2, lg: 3 },
          width: '100%',
          minWidth: 0,
          alignItems: 'start',
          pb: 6,
        }}
      >
        {/* Column 1: Featherweight Left Module Navigation */}
        <Box sx={{ minWidth: 0, maxWidth: '100%', position: { lg: 'sticky' }, top: 16 }}>
          <List
            sx={{
              display: 'flex',
              flexDirection: { xs: 'row', lg: 'column' },
              overflowX: { xs: 'auto', lg: 'visible' },
              gap: { xs: 0.6, lg: 0.3 },
              p: 0,
              scrollbarWidth: 'none',
              '&::-webkit-scrollbar': { display: 'none' },
            }}
          >
            {needle && totalSearchHits > 0 && (
              <Box sx={{ display: 'contents' }}>
                <ListItemButton
                  selected={searchSectionId === null}
                  onClick={() => {
                    setSearchSectionId(null)
                    setMobileDetailOpen(false)
                    scrollMainTo(0, 'smooth')
                  }}
                  sx={(theme) => ({
                    flexShrink: 0,
                    width: { xs: 'auto', lg: '100%' },
                    borderRadius: 1.75,
                    px: { xs: 1.35, lg: 1.5 },
                    py: { xs: 0.55, lg: 0.72 },
                    whiteSpace: 'nowrap',
                    position: 'relative',
                    border: { xs: '1px solid', lg: 'none' },
                    borderColor: searchSectionId === null ? 'primary.main' : 'divider',
                    '&.Mui-selected': {
                      bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.1),
                      color: 'primary.main',
                      '&::before': {
                        content: { xs: 'none', lg: '""' },
                        position: 'absolute',
                        left: 0,
                        top: 7,
                        bottom: 7,
                        width: 3,
                        borderRadius: 99,
                        bgcolor: 'primary.main',
                      },
                    },
                  })}
                >
                  <ListItemText
                    primary={`全部命中 (${totalSearchHits})`}
                    slotProps={{
                      primary: {
                        sx: { fontSize: '0.86rem', fontWeight: searchSectionId === null ? 800 : 600, whiteSpace: 'nowrap' },
                      },
                    }}
                  />
                </ListItemButton>
                <Divider sx={{ my: 0.75, mx: 1, display: { xs: 'none', lg: 'block' } }}/>
              </Box>
            )}
            {(['nav', 'topic'] as const).map((groupKey, groupIndex) => {
              const items = FEATURE_GUIDE_SECTIONS.filter(
                (section) => section.group === groupKey && (!needle || (searchMatches.sectionCounts.get(section.id) ?? 0) > 0),
              )
              if (items.length === 0) return null
              return (
                <Box key={groupKey} sx={{ display: 'contents' }}>
                  {groupIndex > 0 && (
                    <Divider sx={{ my: 1, mx: 1, display: { xs: 'none', lg: 'block' } }}/>
                  )}
                  <Typography
                    variant="caption"
                    color="text.secondary"
                    sx={{
                      display: { xs: 'none', lg: 'block' },
                      px: 1.5,
                      pt: groupIndex === 0 ? 0.25 : 0.2,
                      pb: 0.5,
                      fontSize: '0.7rem',
                      fontWeight: 750,
                      letterSpacing: '0.05em',
                      opacity: 0.72,
                    }}
                  >
                    {groupKey === 'nav' ? '按导航栏页面' : '专题与子页面'}
                  </Typography>
                  {items.map((section) => {
                    const selected = needle ? searchSectionId === section.id : activeSectionId === section.id
                    const hitCount = needle ? (searchMatches.sectionCounts.get(section.id) ?? 0) : 0
                    return (
                      <ListItemButton
                        key={section.id}
                        selected={selected}
                        onClick={() => {
                          if (needle) {
                            setSearchSectionId(section.id)
                            const firstMatch = searchMatches.guideCards.find((x) => x.sectionId === section.id)
                            if (firstMatch) setSelectedCardId(firstMatch.card.id)
                            setMobileDetailOpen(false)
                          } else {
                            setActiveSectionId(section.id)
                            const firstGuide = section.cards.find((c) => !c.buttonTable)
                            setSelectedCardId(firstGuide?.id ?? '')
                            setViewMode('guide')
                            setMobileDetailOpen(false)
                          }
                          scrollMainTo(0, 'smooth')
                        }}
                        sx={(theme) => ({
                          flexShrink: 0,
                          width: { xs: 'auto', lg: '100%' },
                          borderRadius: 1.75,
                          px: { xs: 1.35, lg: 1.5 },
                          py: { xs: 0.55, lg: 0.72 },
                          whiteSpace: 'nowrap',
                          position: 'relative',
                          border: { xs: '1px solid', lg: 'none' },
                          borderColor: selected ? 'primary.main' : 'divider',
                          '&.Mui-selected': {
                            bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.1),
                            color: 'primary.main',
                            '&::before': {
                              content: { xs: 'none', lg: '""' },
                              position: 'absolute',
                              left: 0,
                              top: 7,
                              bottom: 7,
                              width: 3,
                              borderRadius: 99,
                              bgcolor: 'primary.main',
                            },
                          },
                        })}
                      >
                        <ListItemText
                          primary={needle ? `${section.title} (${hitCount})` : section.title}
                          slotProps={{
                            primary: {
                              sx: { fontSize: '0.86rem', fontWeight: selected ? 750 : 550, whiteSpace: 'nowrap' },
                            },
                          }}
                        />
                      </ListItemButton>
                    )
                  })}
                </Box>
              )
            })}
          </List>
        </Box>

        {/* Columns 2 & 3 Workspace: Section Bar + Segmented Pill Slider + Split Pane / Full-Width Table */}
        <Stack spacing={2} sx={{ minWidth: 0, maxWidth: '100%', overflowX: 'clip' }}>
          {/* Section Header + Smooth Segmented Pill Slider */}
          <Stack
            direction={{ xs: 'column', sm: 'row' }}
            spacing={1.5}
            useFlexGap
            sx={{ alignItems: { sm: 'center' }, justifyContent: 'space-between', flexWrap: 'wrap' }}
          >
            <Box sx={{ minWidth: 0, flex: '1 1 240px' }}>
              <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                <Typography variant="h6" sx={{ fontWeight: 850, letterSpacing: '-0.01em' }}>
                  {activeData.title}
                </Typography>
                {needle && (
                  <Button
                    size="small"
                    variant="text"
                    onClick={() => updateSearchInput('')}
                    sx={{ borderRadius: 99, minWidth: 0, px: 1, py: 0.15, fontSize: '0.76rem' }}
                  >
                    退出搜索
                  </Button>
                )}
              </Stack>
              <Typography variant="body2" color="text.secondary" sx={{ mt: 0.25 }}>
                {activeData.subtitle}
              </Typography>
            </Box>

            {hasTables && (
              <Box
                sx={(theme) => ({
                  display: 'inline-flex',
                  p: 0.45,
                  borderRadius: 99,
                  bgcolor: theme.palette.action.hover,
                  border: '1px solid',
                  borderColor: 'divider',
                  gap: 0.35,
                  flexShrink: 0,
                  alignSelf: { xs: 'flex-start', sm: 'auto' },
                })}
              >
                <ButtonBase
                  onClick={() => setViewMode('guide')}
                  sx={(theme) => ({
                    px: 1.75,
                    py: 0.65,
                    borderRadius: 99,
                    fontSize: '0.82rem',
                    fontWeight: 750,
                    whiteSpace: 'nowrap',
                    color: effectiveMode === 'guide' ? 'primary.main' : 'text.secondary',
                    bgcolor: effectiveMode === 'guide' ? theme.palette.background.paper : 'transparent',
                    boxShadow: effectiveMode === 'guide' ? '0 2px 6px rgba(0,0,0,0.08)' : 'none',
                    transition: 'all .16s ease',
                  })}
                >
                  {`功能指引 (${activeData.guideCards.length})`}
                </ButtonBase>
                <ButtonBase
                  onClick={() => setViewMode('buttons')}
                  sx={(theme) => ({
                    px: 1.75,
                    py: 0.65,
                    borderRadius: 99,
                    fontSize: '0.82rem',
                    fontWeight: 750,
                    whiteSpace: 'nowrap',
                    color: effectiveMode === 'buttons' ? 'primary.main' : 'text.secondary',
                    bgcolor: effectiveMode === 'buttons' ? theme.palette.background.paper : 'transparent',
                    boxShadow: effectiveMode === 'buttons' ? '0 2px 6px rgba(0,0,0,0.08)' : 'none',
                    transition: 'all .16s ease',
                  })}
                >
                  {`全部按钮速查 (${totalTableRowCount})`}
                </ButtonBase>
              </Box>
            )}
          </Stack>

          {/* Empty Search */}
          {activeData.guideCards.length === 0 && activeData.tableCards.length === 0 ? (
            <Paper variant="outlined" sx={{ p: 4.5, borderRadius: 3, textAlign: 'center' }}>
              <Stack spacing={1} sx={{ alignItems: 'center' }}>
                <MenuBookRoundedIcon color="disabled" sx={{ fontSize: 38 }}/>
                <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>
                  未找到包含「{query}」的指引
                </Typography>
                <Typography variant="body2" color="text.secondary">
                  试试换个关键词：媒体库、归档、头像、已删番号簿、核显、快捷键、无损恢复。
                </Typography>
                <Button size="small" variant="outlined" onClick={() => updateSearchInput('')} sx={{ mt: 0.5, borderRadius: 99 }}>
                  清空搜索
                </Button>
              </Stack>
            </Paper>
          ) : effectiveMode === 'buttons' ? (
            /* Full-Width Pill-Button Reference Table(s) — ZERO Truncation */
            <Stack spacing={2}>
              {activeData.tableCards.map(({ card }) => (
                <Paper key={card.id} variant="outlined" sx={{ borderRadius: 2.75, overflow: 'hidden' }}>
                  <Stack
                    direction={{ xs: 'column', sm: 'row' }}
                    spacing={1.25}
                    sx={{
                      px: 2.25,
                      py: 1.6,
                      borderBottom: '1px solid',
                      borderColor: 'divider',
                      alignItems: { sm: 'center' },
                      justifyContent: 'space-between',
                    }}
                  >
                    <Box sx={{ minWidth: 0 }}>
                      <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>
                        {card.title}
                      </Typography>
                      <Typography variant="caption" color="text.secondary">
                        入口：{card.entry}
                      </Typography>
                    </Box>
                    {card.route && (
                      <Button
                        size="small"
                        variant="outlined"
                        endIcon={<ArrowForwardRoundedIcon fontSize="small"/>}
                        onClick={() => handleNavigateCard(card)}
                        sx={{ borderRadius: 99, px: 1.6, flexShrink: 0, whiteSpace: 'nowrap', alignSelf: { xs: 'flex-start', sm: 'auto' } }}
                      >
                        立即前往引导操作
                      </Button>
                    )}
                  </Stack>

                  {card.buttonTable && (
                    <TableContainer>
                      <Table size="small">
                        <TableHead>
                          <TableRow sx={(theme) => ({ bgcolor: alpha(theme.palette.text.primary, theme.palette.mode === 'dark' ? 0.04 : 0.025) })}>
                            {(card.buttonTable.headers ?? ['入口位置', '界面精确按钮', '作用与注意事项']).map((header, hIdx) => (
                              <TableCell
                                key={header}
                                sx={{
                                  fontWeight: 750,
                                  whiteSpace: 'nowrap',
                                  color: 'text.secondary',
                                  fontSize: '0.78rem',
                                  width: hIdx === 0 ? { md: 148 } : hIdx === 1 ? { md: '38%' } : undefined,
                                }}
                              >
                                {header}
                              </TableCell>
                            ))}
                          </TableRow>
                        </TableHead>
                        <TableBody>
                          {card.buttonTable.rows.map((row) => (
                            <TableRow key={row.location} hover sx={{ '& td': { verticalAlign: 'top', py: 1.35 } }}>
                              <TableCell sx={{ fontWeight: 750, fontSize: '0.84rem', whiteSpace: { md: 'nowrap' } }}>
                                <HighlightText text={row.location} terms={highlightTerms}/>
                              </TableCell>
                              <TableCell>
                                <Box sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 0.6 }}>
                                  {row.buttons.map((rawBtn, bIdx) => {
                                    const chip = normalizeButtonChip(rawBtn)
                                    return (
                                      <Box key={`${chip.label}-${bIdx}`} sx={{ display: 'inline-flex', alignItems: 'center', gap: 0.6 }}>
                                        {bIdx > 0 && (
                                          <Box component="span" sx={{ color: 'text.disabled', fontSize: '0.76rem', userSelect: 'none' }}>
                                            ·
                                          </Box>
                                        )}
                                        <Box
                                          component="span"
                                          sx={(theme) => {
                                            const isDark = theme.palette.mode === 'dark'
                                            if (chip.tone === 'primary') {
                                              return {
                                                display: 'inline-flex',
                                                alignItems: 'center',
                                                px: 1.05,
                                                py: 0.24,
                                                borderRadius: 99,
                                                fontSize: '0.74rem',
                                                fontWeight: 750,
                                                lineHeight: 1.4,
                                                whiteSpace: 'nowrap',
                                                bgcolor: theme.palette.primary.main,
                                                color: theme.palette.primary.contrastText,
                                                border: '1px solid transparent',
                                              }
                                            }
                                            if (chip.tone === 'danger') {
                                              return {
                                                display: 'inline-flex',
                                                alignItems: 'center',
                                                px: 1.05,
                                                py: 0.24,
                                                borderRadius: 99,
                                                fontSize: '0.74rem',
                                                fontWeight: 700,
                                                lineHeight: 1.4,
                                                whiteSpace: 'nowrap',
                                                bgcolor: alpha(theme.palette.error.main, isDark ? 0.16 : 0.08),
                                                color: theme.palette.error.main,
                                                border: `1px solid ${alpha(theme.palette.error.main, isDark ? 0.45 : 0.35)}`,
                                              }
                                            }
                                            if (chip.tone === 'code') {
                                              return {
                                                display: 'inline-flex',
                                                alignItems: 'center',
                                                px: 0.85,
                                                py: 0.2,
                                                borderRadius: 1,
                                                fontSize: '0.74rem',
                                                fontWeight: 650,
                                                lineHeight: 1.4,
                                                whiteSpace: 'nowrap',
                                                fontFamily: 'ui-monospace, SFMono-Regular, Consolas, monospace',
                                                bgcolor: theme.palette.action.hover,
                                                color: theme.palette.text.primary,
                                                border: `1px solid ${theme.palette.divider}`,
                                              }
                                            }
                                            return {
                                              display: 'inline-flex',
                                              alignItems: 'center',
                                              px: 1.05,
                                              py: 0.24,
                                              borderRadius: 99,
                                              fontSize: '0.74rem',
                                              fontWeight: 650,
                                              lineHeight: 1.4,
                                              whiteSpace: 'nowrap',
                                              bgcolor: alpha(theme.palette.primary.main, isDark ? 0.14 : 0.07),
                                              color: theme.palette.primary.main,
                                              border: `1px solid ${alpha(theme.palette.primary.main, isDark ? 0.42 : 0.32)}`,
                                            }
                                          }}
                                        >
                                          {chip.label}
                                        </Box>
                                      </Box>
                                    )
                                  })}
                                </Box>
                              </TableCell>
                              <TableCell sx={{ color: 'text.secondary', fontSize: '0.83rem', lineHeight: 1.68 }}>
                                <HighlightText text={row.note} terms={highlightTerms}/>
                              </TableCell>
                            </TableRow>
                          ))}
                        </TableBody>
                      </Table>
                    </TableContainer>
                  )}
                </Paper>
              ))}
            </Stack>
          ) : (
            /* 3-Column Master-Detail Split: Column 2 (Cards List) + Column 3 (Permanent Docked Right Detail Pane) */
            <Box
              sx={{
                display: 'grid',
                gridTemplateColumns: { xs: 'minmax(0, 1fr)', md: '300px minmax(0, 1fr)', xl: '330px minmax(0, 1fr)' },
                gap: 2.25,
                alignItems: 'start',
              }}
            >
              {/* Column 2: Compact Card List */}
              <Stack
                spacing={1.15}
                sx={{ display: { xs: mobileDetailOpen ? 'none' : 'flex', md: 'flex' }, minWidth: 0 }}
              >
                {activeData.guideCards.map(({ card, sectionTitle }) => {
                  const isSelected = selectedEntry?.card.id === card.id
                  const relayHint = relayBadgeText(card)
                  return (
                    <Paper
                      key={card.id}
                      variant="outlined"
                      onClick={() => {
                        setSelectedCardId(card.id)
                        setMobileDetailOpen(true)
                      }}
                      sx={(theme) => ({
                        p: 1.75,
                        borderRadius: 2.25,
                        cursor: 'pointer',
                        position: 'relative',
                        display: 'flex',
                        flexDirection: 'column',
                        gap: 0.7,
                        borderColor: isSelected ? theme.palette.primary.main : theme.palette.divider,
                        background: isSelected
                          ? `linear-gradient(135deg, ${alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.18 : 0.09)}, ${theme.palette.background.paper} 68%)`
                          : theme.palette.background.paper,
                        transition: 'border-color .14s ease, background .14s ease',
                        '&:hover': {
                          borderColor: alpha(theme.palette.primary.main, 0.55),
                        },
                        '&::before': isSelected
                          ? {
                              content: '""',
                              position: 'absolute',
                              left: 0,
                              top: 12,
                              bottom: 12,
                              width: 3.5,
                              borderRadius: '0 4px 4px 0',
                              bgcolor: 'primary.main',
                            }
                          : undefined,
                      })}
                    >
                      <Stack direction="row" spacing={0.85} sx={{ alignItems: 'flex-start', justifyContent: 'space-between' }}>
                        <Typography
                          variant="subtitle2"
                          sx={{
                            fontWeight: 800,
                            fontSize: '0.88rem',
                            lineHeight: 1.4,
                            color: isSelected ? 'primary.main' : 'text.primary',
                          }}
                        >
                          <HighlightText text={card.title} terms={highlightTerms}/>
                        </Typography>
                        {card.badge && (
                          <Chip
                            size="small"
                            label={card.badge}
                            sx={(theme) => ({
                              height: 19,
                              fontSize: '0.67rem',
                              fontWeight: 750,
                              flexShrink: 0,
                              whiteSpace: 'nowrap',
                              '& .MuiChip-label': { px: 0.85, whiteSpace: 'nowrap' },
                              bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.2 : 0.1),
                              color: 'primary.main',
                            })}
                          />
                        )}
                      </Stack>
                      <Typography
                        variant="caption"
                        color="text.secondary"
                        sx={{
                          fontSize: '0.78rem',
                          lineHeight: 1.5,
                          display: '-webkit-box',
                          WebkitLineClamp: 2,
                          WebkitBoxOrient: 'vertical',
                          overflow: 'hidden',
                        }}
                      >
                        <HighlightText text={card.description} terms={highlightTerms}/>
                      </Typography>
                      <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between', mt: 0.25 }}>
                        <Typography variant="caption" color="text.secondary" sx={{ fontSize: '0.71rem', opacity: 0.8 }} noWrap>
                          {needle ? `${sectionTitle} · ` : ''}{relayHint ?? '点击查看'}
                        </Typography>
                        <Typography variant="caption" color="primary.main" sx={{ fontSize: '0.72rem', fontWeight: 750, flexShrink: 0 }}>
                          {isSelected ? '阅读中 →' : '查看'}
                        </Typography>
                      </Stack>
                    </Paper>
                  )
                })}
              </Stack>

              {/* Column 3: Permanent Docked Right Detail Panel */}
              <Box sx={{ display: { xs: mobileDetailOpen ? 'block' : 'none', md: 'block' }, minWidth: 0 }}>
                {selectedEntry && renderDetailPanel(selectedEntry)}
              </Box>
            </Box>
          )}
        </Stack>
      </Box>
    </WorkspacePage>
  )
}
