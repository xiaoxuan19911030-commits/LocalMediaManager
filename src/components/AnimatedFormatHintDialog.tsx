import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import GifBoxRoundedIcon from '@mui/icons-material/GifBoxRounded'
import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, Stack, Typography } from '@mui/material'

const ANIMATED_FORMAT_HINT_KEY = 'lmm.animatedFormatHintSeen.v1'

export function hasSeenAnimatedFormatHint(): boolean {
  try {
    return window.localStorage.getItem(ANIMATED_FORMAT_HINT_KEY) === '1'
  } catch {
    return false
  }
}

export function markAnimatedFormatHintSeen(): void {
  try {
    window.localStorage.setItem(ANIMATED_FORMAT_HINT_KEY, '1')
  } catch {
    // ignore storage errors
  }
}

export function AnimatedFormatHintDialog({
  open,
  busy = false,
  onChoose,
  onCancel,
}: {
  open: boolean
  busy?: boolean
  onChoose: (format: 'gif' | 'webp') => void
  onCancel: () => void
}) {
  return (
    <Dialog
      open={open}
      onClose={busy ? undefined : onCancel}
      maxWidth="xs"
      fullWidth
      sx={{ zIndex: 2200 }}
    >
      <DialogTitle sx={{ display: 'flex', alignItems: 'center', gap: 1, pb: 1 }}>
        <AutoAwesomeRoundedIcon color="primary"/>
        <span>动图格式小提示</span>
      </DialogTitle>
      <DialogContent dividers>
        <Stack spacing={1.25}>
          <Typography variant="body2" sx={{ lineHeight: 1.6 }}>
            当前默认生成 <strong>普通 GIF（.gif）</strong>。如果你希望动图<strong>更清晰、体积省一半以上</strong>，推荐切换为 <strong>动态 WebP（.webp）</strong>：
          </Typography>
          <Alert severity="info" icon={false} sx={{ py: 0.75, fontSize: '0.8rem' }}>
            • <strong>动态 WebP（.webp）</strong>：真彩色无 256 色颗粒感、体积通常只有 GIF 的 1/3～1/2，Windows / Mac / 手机相册与主流浏览器均原生支持。<br/>
            • <strong>普通 GIF（.gif）</strong>：传统通用格式，老旧软件与聊天工具兼容性最好。
          </Alert>
          <Typography variant="caption" color="text.secondary">
            本提示仅首次使用动图功能时显示一次；之后随时可在「设置 → 截图与媒体处理」中自由切换。
          </Typography>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ flexWrap: 'wrap', gap: 0.75, px: 2, py: 1.25 }}>
        <Button
          size="small"
          color="inherit"
          disabled={busy}
          startIcon={<GifBoxRoundedIcon/>}
          onClick={() => {
            markAnimatedFormatHintSeen()
            onChoose('gif')
          }}
        >
          继续用普通 GIF
        </Button>
        <Button
          size="small"
          variant="contained"
          disabled={busy}
          startIcon={<AutoAwesomeRoundedIcon/>}
          onClick={() => {
            markAnimatedFormatHintSeen()
            onChoose('webp')
          }}
        >
          切换为动态 WebP 并生成
        </Button>
      </DialogActions>
    </Dialog>
  )
}
