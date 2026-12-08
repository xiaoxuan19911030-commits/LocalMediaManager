import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import HelpOutlineRoundedIcon from '@mui/icons-material/HelpOutlineRounded'
import { Box, Button, Chip, Rating, Stack, Tooltip, Typography } from '@mui/material'

const starLabels = ['', '一星', '二星', '三星', '四星', '五星'] as const

export function FavoriteRatingControl({
  value,
  onChange,
  size = 'large',
  showHint = false,
  hintText,
  shortcutTip,
  disabled = false,
}: {
  value: number
  onChange: (next: number | null) => void
  size?: 'small' | 'medium' | 'large'
  showHint?: boolean
  hintText?: string
  shortcutTip?: string
  disabled?: boolean
}) {
  const safeValue = Number.isFinite(value) && value > 0 ? Math.min(5, Math.max(0, Math.round(value))) : 0
  const rated = safeValue > 0

  return (
    <Stack spacing={0.5} sx={{ minWidth: 0 }}>
      <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
        <Rating
          value={safeValue}
          precision={1}
          size={size}
          disabled={disabled}
          onChange={(_, next) => onChange(next)}
          sx={{
            '& .MuiRating-icon': {
              p: size === 'large' ? 0.3 : size === 'medium' ? 0.2 : 0.15,
              ...(size === 'large'
                ? { fontSize: { xs: '1.9rem', sm: '2.2rem' } }
                : size === 'medium'
                  ? { fontSize: '1.65rem' }
                  : {}),
            },
          }}
        />
        <Chip
          size="small"
          icon={rated ? <FavoriteRoundedIcon sx={{ fontSize: '0.9rem !important' }}/> : undefined}
          color={rated ? 'warning' : 'default'}
          variant={rated ? 'filled' : 'outlined'}
          label={rated ? `已收藏 · ${starLabels[safeValue]}` : '未收藏'}
          sx={{ fontWeight: 700 }}
        />
        <Button size="small" disabled={disabled || !rated} onClick={() => onChange(null)}>
          清除评分
        </Button>
        {shortcutTip && (
          <Tooltip title={shortcutTip}>
            <Box component="span" sx={{ display: 'inline-flex', alignItems: 'center', color: 'text.secondary', cursor: 'help' }}>
              <HelpOutlineRoundedIcon sx={{ fontSize: 17 }}/>
            </Box>
          </Tooltip>
        )}
      </Stack>
      {showHint && (
        <Typography variant="caption" color="text.secondary">
          {hintText ?? (rated
            ? '评分即收藏：修改星级保持收藏，点击「清除评分」将取消收藏。'
            : '评分即收藏：评 1–5 星会自动加入「我的收藏」，清除评分即取消收藏。')}
        </Typography>
      )}
    </Stack>
  )
}
