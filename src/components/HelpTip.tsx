import HelpOutlineRoundedIcon from '@mui/icons-material/HelpOutlineRounded'
import { IconButton, Tooltip } from '@mui/material'

interface HelpTipProps {
  title: string
  ariaLabel?: string
}

export function HelpTip({ title, ariaLabel }: HelpTipProps) {
  return (
    <Tooltip title={title} arrow placement="top" enterTouchDelay={0}>
      <IconButton
        size="small"
        aria-label={ariaLabel ?? title}
        sx={{ p: 0.25, color: 'text.secondary', '&:hover': { color: 'text.primary' } }}
      >
        <HelpOutlineRoundedIcon sx={{ fontSize: 16 }} />
      </IconButton>
    </Tooltip>
  )
}
