import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import ShieldOutlinedIcon from '@mui/icons-material/ShieldOutlined'
import { Box, Button, Chip, CircularProgress, Dialog, DialogActions, DialogContent, IconButton, Stack, Typography } from '@mui/material'
import { alpha, type Theme } from '@mui/material/styles'

interface AutoTagBackfillDialogProps {
  open: boolean
  running: boolean
  onClose: () => void
  onConfirm: () => void
}

interface RuleCardSpec {
  title: string
  category: string
  tone: 'primary' | 'secondary' | 'warning' | 'success'
  highlightedToken?: string
  tokens: string[]
  description: string
}

const ruleCards: RuleCardSpec[] = [
  {
    title: '字幕',
    category: '其他',
    tone: 'primary',
    tokens: ['-C', '-CH', '-CHS', '-SUB', '中字', '外挂 .srt/.ass'],
    description: '包含中文字幕标记或同目录外挂字幕文件时标记为「字幕」。',
  },
  {
    title: 'AI-破解',
    category: '马赛克',
    tone: 'secondary',
    highlightedToken: '_restored',
    tokens: ['-LTX', '-UMR', '-PJ', '破解', '去码'],
    description: 'AI 去码、修复或破解版文件名标记为「AI-破解」。',
  },
  {
    title: '无码',
    category: '马赛克',
    tone: 'warning',
    tokens: ['-U', '-UC', '-UN', '-LEAK', 'FC2', '流出'],
    description: '原生无码或流出片源标记为「无码」；-UC / -CU 同时标记「无码 + 字幕」。',
  },
  {
    title: '有码 & 客观词',
    category: '马赛克',
    tone: 'success',
    tokens: ['标准库已刮削', '白虎 / 丝袜 / 制服 / 多人'],
    description: '标准库已刮削且非无码/破解自动标「有码」；高可信客观词仅匹配已有标签，不新建。',
  },
]

function toneColor(theme: Theme, tone: RuleCardSpec['tone']): string {
  return theme.palette[tone].main
}

export function AutoTagBackfillDialog({ open, running, onClose, onConfirm }: AutoTagBackfillDialogProps) {
  return (
    <Dialog
      open={open}
      onClose={() => { if (!running) onClose() }}
      fullWidth
      maxWidth="sm"
      slotProps={{
        paper: {
          sx: { borderRadius: 3, overflow: 'hidden' },
        },
      }}
    >
      <Box sx={{ px: 2.75, pt: 2.5, pb: 1.75, display: 'flex', alignItems: 'flex-start', gap: 1.5, borderBottom: 1, borderColor: 'divider' }}>
        <Box
          sx={(theme) => ({
            width: 40,
            height: 40,
            borderRadius: 2.5,
            display: 'grid',
            placeItems: 'center',
            flexShrink: 0,
            background: `linear-gradient(135deg, ${theme.palette.primary.main}, ${theme.palette.secondary.main})`,
            color: theme.palette.common.white,
            boxShadow: `0 6px 14px ${alpha(theme.palette.primary.main, 0.28)}`,
          })}
        >
          <LocalOfferRoundedIcon sx={{ fontSize: 20 }}/>
        </Box>
        <Box sx={{ flex: 1, minWidth: 0 }}>
          <Typography variant="h6" sx={{ fontWeight: 800, lineHeight: 1.25 }}>补全自定义标签</Typography>
          <Typography variant="body2" color="text.secondary" sx={{ mt: 0.45 }}>
            将扫描全库影片文件名后缀、同目录外挂字幕与刮削词，自动补全以下自定义标签：
          </Typography>
        </Box>
        <IconButton size="small" aria-label="关闭弹窗" disabled={running} onClick={onClose} sx={{ mt: -0.5, mr: -0.5 }}>
          <CloseRoundedIcon fontSize="small"/>
        </IconButton>
      </Box>

      <DialogContent sx={{ px: 2.75, py: 2.25 }}>
        <Stack spacing={1.75}>
          <Box sx={{ display: 'grid', gridTemplateColumns: { xs: '1fr', sm: 'repeat(2, minmax(0, 1fr))' }, gap: 1.25 }}>
            {ruleCards.map((rule) => (
              <Box
                key={rule.title}
                sx={(theme) => ({
                  p: 1.5,
                  borderRadius: 2,
                  border: 1,
                  borderColor: 'divider',
                  bgcolor: alpha(toneColor(theme, rule.tone), theme.palette.mode === 'dark' ? 0.08 : 0.045),
                  display: 'flex',
                  flexDirection: 'column',
                  gap: 0.85,
                })}
              >
                <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1 }}>
                  <Stack direction="row" spacing={0.75} sx={{ alignItems: 'center', minWidth: 0 }}>
                    <Box
                      aria-hidden="true"
                      sx={(theme) => ({
                        width: 8,
                        height: 8,
                        borderRadius: '50%',
                        bgcolor: toneColor(theme, rule.tone),
                        flexShrink: 0,
                      })}
                    />
                    <Typography variant="subtitle2" sx={{ fontWeight: 800 }}>{rule.title}</Typography>
                  </Stack>
                  <Chip size="small" variant="outlined" label={`分类：${rule.category}`} sx={{ height: 21, fontSize: '0.7rem' }}/>
                </Box>
                <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5 }}>
                  {rule.highlightedToken && (
                    <Box
                      component="span"
                      sx={(theme) => ({
                        px: 0.85,
                        py: 0.2,
                        borderRadius: 1,
                        fontFamily: 'ui-monospace, Consolas, monospace',
                        fontSize: '0.72rem',
                        fontWeight: 700,
                        bgcolor: alpha(toneColor(theme, rule.tone), theme.palette.mode === 'dark' ? 0.25 : 0.14),
                        color: theme.palette.mode === 'dark' ? theme.palette[rule.tone].light : theme.palette[rule.tone].dark,
                        border: 1,
                        borderColor: alpha(toneColor(theme, rule.tone), 0.35),
                      })}
                    >
                      {rule.highlightedToken}
                    </Box>
                  )}
                  {rule.tokens.map((token) => (
                    <Box
                      key={token}
                      component="span"
                      sx={{
                        px: 0.75,
                        py: 0.2,
                        borderRadius: 1,
                        fontFamily: token.startsWith('-') || /^[A-Z0-9._-]+$/.test(token) ? 'ui-monospace, Consolas, monospace' : 'inherit',
                        fontSize: '0.72rem',
                        fontWeight: 600,
                        bgcolor: 'action.hover',
                        color: 'text.primary',
                      }}
                    >
                      {token}
                    </Box>
                  ))}
                </Box>
                <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.45 }}>
                  {rule.description}
                </Typography>
              </Box>
            ))}
          </Box>

          <Box
            sx={(theme) => ({
              px: 1.5,
              py: 1.15,
              borderRadius: 2,
              border: 1,
              borderColor: alpha(theme.palette.primary.main, 0.28),
              bgcolor: alpha(theme.palette.primary.main, theme.palette.mode === 'dark' ? 0.12 : 0.06),
              display: 'flex',
              alignItems: 'flex-start',
              gap: 1,
            })}
          >
            <ShieldOutlinedIcon color="primary" sx={{ fontSize: 18, mt: '1px', flexShrink: 0 }}/>
            <Typography variant="caption" color="text.secondary" sx={{ lineHeight: 1.5 }}>
              <strong>安全保障：</strong>仅追加自定义标签，不改名或移动任何视频文件、不触碰星级评分；你曾手动删除过的标签会被纠错记忆跳过，不会重复打回。
            </Typography>
          </Box>
        </Stack>
      </DialogContent>

      <DialogActions sx={{ px: 2.75, py: 1.75, borderTop: 1, borderColor: 'divider', bgcolor: 'background.default', gap: 1 }}>
        <Button onClick={onClose} disabled={running}>取消</Button>
        <Button
          variant="contained"
          startIcon={running ? <CircularProgress size={16} color="inherit"/> : <AutoAwesomeRoundedIcon/>}
          disabled={running}
          onClick={onConfirm}
        >
          {running ? '正在识别补全…' : '开始自动识别'}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
