import BlockRoundedIcon from '@mui/icons-material/BlockRounded'
import BrokenImageRoundedIcon from '@mui/icons-material/BrokenImageRounded'
import ContentCopyRoundedIcon from '@mui/icons-material/ContentCopyRounded'
import DescriptionRoundedIcon from '@mui/icons-material/DescriptionRounded'
import FolderOffRoundedIcon from '@mui/icons-material/FolderOffRounded'
import RefreshRoundedIcon from '@mui/icons-material/RefreshRounded'
import { Alert, Box, Button, Card, CardActionArea, CardContent, Chip, Stack, Typography } from '@mui/material'
import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { EmptyState } from '@/components/ProductComponents'
import { WorkspacePage, refreshAction } from '@/components/workspace/Workspace'
import { bridge } from '@/services/bridge'
import type { SmartOrganizationCategory, SmartOrganizationCategoryKey, SmartOrganizationIssue, SmartOrganizationReport } from '@/types/media'

const icons: Record<SmartOrganizationCategoryKey, ReactNode> = {
  duplicates: <ContentCopyRoundedIcon/>,
  'missing-media': <FolderOffRoundedIcon/>,
  metadata: <DescriptionRoundedIcon/>,
  images: <BrokenImageRoundedIcon/>,
  tasks: <BlockRoundedIcon/>,
}

export default function SmartOrganizationPage() {
  const navigate = useNavigate()
  const [data, setData] = useState<SmartOrganizationReport>()
  const [category, setCategory] = useState<SmartOrganizationCategoryKey>()
  const [error, setError] = useState('')
  const abortController = useRef<AbortController | undefined>(undefined)
  const load = useCallback(() => {
    abortController.current?.abort()
    const controller = new AbortController()
    abortController.current = controller
    setError('')
    bridge.smartOrganization(category, 200, controller.signal).then(result => {
      if (!controller.signal.aborted) setData(result)
    }).catch((reason: Error) => {
      if (!controller.signal.aborted) setError(reason.message)
    })
  }, [category])
  useEffect(() => {
    void load()
    return () => abortController.current?.abort()
  }, [load])

  const select = (next: SmartOrganizationCategoryKey) => setCategory(current => current === next ? undefined : next)
  return <WorkspacePage title="智能整理" description="只扫描并展示需要关注的项目；不会自动修改文件、影片资料或任务。" primaryActions={[refreshAction(load, '刷新')]}
    error={error} loading={!data}>
    {data && <Stack spacing={2}>
      <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit,minmax(160px,1fr))', gap: 1.25 }}>
        {data.categories.map(item => <CategoryCard key={item.key} item={item} active={category === item.key} onClick={() => select(item.key)}/>) }
      </Box>
      {category && <Alert severity="info" action={<Button color="inherit" size="small" startIcon={<RefreshRoundedIcon/>} onClick={() => setCategory(undefined)}>查看全部</Button>}>
        正在查看：{data.categories.find(item => item.key === category)?.label}。仅展示检测结果，不执行修复。
      </Alert>}
      <IssueList issues={data.issues} onMovie={(id) => navigate(`/movies/${id}`)} onTask={() => navigate('/tasks')}/>
    </Stack>}
  </WorkspacePage>
}

function CategoryCard({ item, active, onClick }: { item: SmartOrganizationCategory; active: boolean; onClick: () => void }) {
  return <Card variant="outlined" sx={{ borderColor: active ? 'primary.main' : 'divider', bgcolor: active ? 'action.selected' : undefined }}>
    <CardActionArea onClick={onClick} sx={{ minHeight: 112 }}>
      <CardContent sx={{ '&:last-child': { pb: 2 } }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', color: item.count ? 'warning.main' : 'success.main' }}>{icons[item.key]}<Typography sx={{ fontWeight: 800 }}>{item.label}</Typography></Stack>
        <Typography variant="h4" sx={{ mt: 1, fontWeight: 850 }}>{item.count}</Typography>
      </CardContent>
    </CardActionArea>
  </Card>
}

function IssueList({ issues, onMovie, onTask }: { issues: SmartOrganizationIssue[]; onMovie: (id: number) => void; onTask: () => void }) {
  if (!issues.length) return <EmptyState title="未发现需要处理的问题" description="当前检测范围内的媒体、资料、图片和任务都没有异常。"/>
  return <Stack spacing={1}>
    {issues.map((item, index) => <Card key={`${item.category}-${item.movieId ?? ''}-${item.taskId ?? ''}-${index}`} variant="outlined">
      <CardContent sx={{ py: 1.25, '&:last-child': { pb: 1.25 } }}>
        <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
          <Chip size="small" color={item.severity === 'error' ? 'error' : 'warning'} label={item.title}/>
          {item.movieId && <Button size="small" onClick={() => onMovie(item.movieId!)}>查看影片</Button>}
          {item.taskId && <Button size="small" onClick={onTask}>查看任务 #{item.taskId}</Button>}
        </Stack>
        <Typography variant="body2" color="text.secondary" sx={{ mt: .75 }}>{item.detail}</Typography>
      </CardContent>
    </Card>)}
  </Stack>
}
