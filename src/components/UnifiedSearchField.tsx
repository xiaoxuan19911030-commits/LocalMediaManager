import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import { IconButton, InputAdornment, TextField, Tooltip } from '@mui/material'
import type { SxProps, Theme } from '@mui/material'
import type { KeyboardEvent, ReactNode, Ref } from 'react'

export function UnifiedSearchField({
  value,
  onChange,
  onSubmit,
  placeholder,
  onClear,
  extraEndAdornment,
  sx,
  inputRef,
}: {
  value: string
  onChange: (value: string) => void
  onSubmit: () => void
  placeholder: string
  onClear?: () => void
  extraEndAdornment?: ReactNode
  sx?: SxProps<Theme>
  inputRef?: Ref<HTMLInputElement | HTMLTextAreaElement>
}) {
  const clear = () => {
    onChange('')
    onClear?.()
  }
  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'Enter') {
      event.preventDefault()
      onSubmit()
    } else if (event.key === 'Escape') {
      if (value) clear()
      else event.currentTarget.blur()
    }
  }

  return <TextField
    inputRef={inputRef}
    size="small"
    value={value}
    onChange={(event) => onChange(event.target.value)}
    onKeyDown={onKeyDown}
    placeholder={placeholder}
    sx={sx}
    slotProps={{
      input: {
        startAdornment: <InputAdornment position="start"><SearchRoundedIcon fontSize="small"/></InputAdornment>,
        endAdornment: (value || extraEndAdornment) ? (
          <InputAdornment position="end">
            {extraEndAdornment}
            {value && <Tooltip title="清除搜索"><IconButton size="small" aria-label="清除搜索" onClick={clear}><CloseRoundedIcon fontSize="small"/></IconButton></Tooltip>}
          </InputAdornment>
        ) : undefined,
      },
    }}
  />
}
