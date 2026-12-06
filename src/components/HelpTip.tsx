import HelpOutlineRoundedIcon from '@mui/icons-material/HelpOutlineRounded'
import { Box, IconButton, Popover, Tooltip, Typography } from '@mui/material'
import { useState, type MouseEvent } from 'react'

interface HelpTipProps {
  title: string
  heading?: string
  ariaLabel?: string
}

export function HelpTip({ title, heading, ariaLabel }: HelpTipProps) {
  const [anchorEl, setAnchorEl] = useState<HTMLButtonElement | null>(null)
  const open = Boolean(anchorEl)

  const handleClick = (event: MouseEvent<HTMLButtonElement>) => {
    event.stopPropagation()
    setAnchorEl(current => current ? null : event.currentTarget)
  }

  return (
    <>
      <Tooltip
        title={title}
        open={open ? false : undefined}
        arrow
        placement="top"
        enterTouchDelay={0}
        slotProps={{ tooltip: { sx: { maxWidth: 340, whiteSpace: 'pre-line', fontSize: '0.78rem', lineHeight: 1.55 } } }}
      >
        <IconButton
          size="small"
          aria-label={ariaLabel ?? heading ?? title}
          onClick={handleClick}
          sx={{
            p: 0.25,
            color: open ? 'primary.main' : 'text.secondary',
            bgcolor: open ? 'action.selected' : 'transparent',
            verticalAlign: 'middle',
            '&:hover': { color: 'primary.main', bgcolor: 'action.hover' },
          }}
        >
          <HelpOutlineRoundedIcon sx={{ fontSize: 16 }} />
        </IconButton>
      </Tooltip>
      <Popover
        open={open}
        anchorEl={anchorEl}
        onClose={() => setAnchorEl(null)}
        anchorOrigin={{ vertical: 'top', horizontal: 'center' }}
        transformOrigin={{ vertical: 'bottom', horizontal: 'center' }}
        slotProps={{
          paper: {
            sx: {
              maxWidth: 340,
              px: 1.5,
              py: 1.15,
              borderRadius: 2,
              bgcolor: theme => theme.palette.mode === 'dark' ? '#1e293b' : '#0f172a',
              color: '#f8fafc',
              boxShadow: 6,
            },
          },
        }}
      >
        <Box sx={{ whiteSpace: 'pre-line', fontSize: '0.78rem', lineHeight: 1.55 }}>
          {heading && (
            <Typography variant="caption" sx={{ display: 'block', fontWeight: 700, color: '#93c5fd', mb: 0.4 }}>
              {heading}
            </Typography>
          )}
          {title}
        </Box>
      </Popover>
    </>
  )
}
