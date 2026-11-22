import { Box, Fade, Typography } from '@mui/material'
import { useEffect, useState } from 'react'
import { BrandMark } from '@/components/BrandMark'

export function BrandSplash() {
  const [visible, setVisible] = useState(true)
  useEffect(() => {
    const frame = window.requestAnimationFrame(() => setVisible(false))
    return () => window.cancelAnimationFrame(frame)
  }, [])
  return <Fade in={visible} unmountOnExit timeout={{ enter: 0, exit: 90 }}><Box sx={{ position: 'fixed', inset: 0, zIndex: 2000, bgcolor: 'background.default', display: 'grid', placeItems: 'center', pointerEvents: 'none' }}>
    <Box sx={{ textAlign: 'center' }}><Box sx={{ transform: 'scale(1.35)', mb: 2.5 }}><BrandMark/></Box><Typography variant="body2" color="text.secondary">正在连接媒体服务</Typography></Box>
  </Box></Fade>
}
