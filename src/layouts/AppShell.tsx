import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import HistoryRoundedIcon from '@mui/icons-material/HistoryRounded'
import HomeRoundedIcon from '@mui/icons-material/HomeRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import SettingsRoundedIcon from '@mui/icons-material/SettingsRounded'
import TaskRoundedIcon from '@mui/icons-material/TaskRounded'
import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import BuildRoundedIcon from '@mui/icons-material/BuildRounded'
import { Alert, Box, Dialog, DialogContent, DialogTitle, Divider, InputAdornment, List, ListItemButton, ListItemIcon, ListItemText, Paper, TextField, Typography } from '@mui/material'
import { FormEvent, ReactNode, useEffect, useRef, useState } from 'react'
import { Outlet, useLocation, useNavigate } from 'react-router'
import { BrandMark } from '@/components/BrandMark'
import { buildInfo } from '@/buildInfo'
import { bridge } from '@/services/bridge'
import type { BridgeHealth } from '@/types/media'
import { clientCapabilities } from '@/services/clientPlatform'
import { closeDesktopApp, hideDesktopWindow, onDesktopCloseRequested, onDesktopTrayQuit } from '@/services/desktopWindow'

// One request per page opening, including React StrictMode's effect replay.
let openingCleanup: Promise<unknown> | undefined
const historyChanged = 'lmm:task-history-changed'

type NavItem = readonly [string,string,ReactNode]
const primary:NavItem[]=[['首页','/',<HomeRoundedIcon/>],['影片墙','/media',<MovieRoundedIcon/>],['媒体库','/libraries',<FolderRoundedIcon/>],['演员','/actors',<GroupsRoundedIcon/>],['标签','/tags',<LocalOfferRoundedIcon/>],['收藏','/favorites',<FavoriteRoundedIcon/>],['最近播放','/history',<HistoryRoundedIcon/>]]
const visibleUtility:NavItem[]=[['任务中心','/tasks',<TaskRoundedIcon/>],['AI Provider','/ai-providers',<AutoAwesomeRoundedIcon/>],['设置','/settings',<SettingsRoundedIcon/>]]

export default function AppShell(){
  const navigate=useNavigate();const{pathname}=useLocation();const[search,setSearch]=useState('');const[bridgeOnline,setBridgeOnline]=useState<boolean>();const[health,setHealth]=useState<BridgeHealth>()
  const [cleanupError, setCleanupError] = useState('')
  const [webPlayback, setWebPlayback] = useState<{ movieId: number; mediaFileId: number; url: string }>()
  const [webPlaybackRecorded, setWebPlaybackRecorded] = useState(false)
  const searchRef=useRef<HTMLInputElement|null>(null);const shortcutsEnabled=useRef(true);const minimizedAtStartup=useRef(false);const closeBehavior=useRef<'exit'|'minimizeToTray'>('exit');const pathRef=useRef(pathname)
  useEffect(()=>{
    let active=true
    let consecutiveFailures=0
    let cleanupObserved=false
    let timer:number|undefined
    const check=async()=>{
      try {
        const value=await bridge.health()
        if(!active)return
        consecutiveFailures=0
        setHealth(value)
        setBridgeOnline(true)
        if (!cleanupObserved) {
          cleanupObserved=true
          openingCleanup ??= bridge.cleanupTasks('terminal').then(() => {
            window.dispatchEvent(new Event(historyChanged))
          })
          void openingCleanup.catch((reason: Error) => { if (active) setCleanupError('自动整理任务历史失败：' + reason.message) })
        }
      } catch {
        if(!active)return
        consecutiveFailures+=1
        if(consecutiveFailures>=3)setBridgeOnline(false)
      } finally {
        if(active)timer=window.setTimeout(check,consecutiveFailures>0?1000:5000)
      }
    }
    void check()
    return()=>{active=false;if(timer!==undefined)window.clearTimeout(timer)}
  },[])
  useEffect(()=>{pathRef.current=pathname},[pathname])
  useEffect(()=>{bridge.allSettings().then(settings=>{shortcutsEnabled.current=settings.system?.globalShortcutsEnabled??true;closeBehavior.current=settings.system?.closeBehavior??'exit';if(clientCapabilities().isDesktop&&settings.system?.startMinimizedToTray&&!minimizedAtStartup.current){minimizedAtStartup.current=true;void hideDesktopWindow()}}).catch(()=>undefined)},[])
  useEffect(()=>{if(!clientCapabilities().isDesktop)return;let unlistenClose:(()=>void)|undefined;let unlistenTray:(()=>void)|undefined;const quit=async()=>{if(await confirmExitIfTasksRunning()){await runAutoBackupIfDue();void closeDesktopApp()}};onDesktopCloseRequested(async event=>{if(pathRef.current.startsWith('/settings'))return;event.preventDefault();if(closeBehavior.current==='minimizeToTray'){void hideDesktopWindow();return}await quit()}).then(value=>{unlistenClose=value}).catch(()=>undefined);onDesktopTrayQuit(()=>{void quit()}).then(value=>{unlistenTray=value}).catch(()=>undefined);return()=>{unlistenClose?.();unlistenTray?.()}},[])
  useEffect(()=>{if(!clientCapabilities().isWeb)return;const onPlayback=(event:Event)=>{const detail=(event as CustomEvent<{movieId:number;mediaFileId:number;url:string}>).detail;setWebPlayback(detail);setWebPlaybackRecorded(false)};window.addEventListener('lmm:web-playback',onPlayback);return()=>window.removeEventListener('lmm:web-playback',onPlayback)},[])
  const recordWebPlayback=()=>{if(!webPlayback||webPlaybackRecorded)return;setWebPlaybackRecorded(true);void bridge.recordPlayback(webPlayback.movieId,{mediaFileId:webPlayback.mediaFileId,startedAt:new Date().toISOString(),endedAt:new Date().toISOString(),playerName:'html5-web-video'})}
  useEffect(()=>{const handle=(event:KeyboardEvent)=>{if(!shortcutsEnabled.current||event.defaultPrevented||!event.ctrlKey||event.key.toLowerCase()!=='f')return;if(isShortcutBlocked(event))return;event.preventDefault();searchRef.current?.focus();searchRef.current?.select()};window.addEventListener('keydown',handle);return()=>window.removeEventListener('keydown',handle)},[])
  const submit=(event:FormEvent)=>{event.preventDefault();const value=search.trim();if(value)navigate(`/search?q=${encodeURIComponent(value)}`)}
  const nav=(items:NavItem[])=>items.map(([label,path,icon])=><ListItemButton key={path} selected={path==='/'?pathname===path:pathname.startsWith(path)} onClick={()=>navigate(path)} sx={{borderRadius:1.75,mb:.4}}><ListItemIcon sx={{minWidth:38}}>{icon}</ListItemIcon><ListItemText primary={label}/></ListItemButton>)
  return <Box onContextMenu={(event) => event.preventDefault()} sx={{height:'100vh',display:'grid',gridTemplateColumns:'220px minmax(0,1fr)',overflow:'hidden'}}>
    <Paper square elevation={0} sx={{borderRight:1,borderColor:'divider',display:'flex',flexDirection:'column',minHeight:0}}>
      <Box sx={{px:2,py:2}}><BrandMark/></Box><Divider/>
      <Box component="form" onSubmit={submit} sx={{px:1.25,pt:1.25}}><TextField inputRef={searchRef} size="small" fullWidth value={search} onChange={(event)=>setSearch(event.target.value)} placeholder="全局搜索"
        slotProps={{input:{startAdornment:<InputAdornment position="start"><SearchRoundedIcon fontSize="small"/></InputAdornment>}}}/></Box>
      <Box sx={{ flex: 1, minHeight: 0, overflowY: 'auto' }}><List sx={{px:1,py:1}}>{nav(primary)}</List><Divider sx={{mx:1}}/><List sx={{px:1,py:1}}>{nav(visibleUtility)}</List></Box>
      <Box><Divider/><Box sx={{px:2,py:1.25}}><Typography variant="caption" color={bridgeOnline===false?'error.main':'text.secondary'} title={buildInfo.revision} sx={{display:'block',overflowWrap:'anywhere'}}>LMM {buildInfo.version}</Typography><Typography variant="caption" color={bridgeOnline===false?'error.main':'text.secondary'}>{bridgeOnline===false?'服务暂时无响应':`服务 ${health?.version ?? 'unknown'} 已连接`}</Typography></Box></Box>
    </Paper>
    <Box component="main" sx={{overflowY:'auto',p:{xs:2,md:3},minWidth:0}}>{bridgeOnline===false&&<Alert severity="error" sx={{mb:2}}>服务已停止响应。请稍后重试；未完成的持久任务会在下次连接后恢复为可重试状态。</Alert>}{cleanupError && <Alert severity="warning" sx={{ mb: 2 }} onClose={() => setCleanupError('')}>{cleanupError}</Alert>}<Outlet/></Box>
    <Dialog open={Boolean(webPlayback)} onClose={()=>setWebPlayback(undefined)} maxWidth="lg" fullWidth>
      <DialogTitle>播放</DialogTitle>
      <DialogContent><video key={webPlayback?.url} src={webPlayback?.url} controls autoPlay onPlay={recordWebPlayback} style={{width:'100%',maxHeight:'70vh',background:'#000'}} /></DialogContent>
    </Dialog>
  </Box>
}

function isShortcutBlocked(event: KeyboardEvent) {
  if (document.querySelector('.MuiModal-root, .MuiPopover-root')) return true
  const target = event.target
  if (!(target instanceof HTMLElement)) return false
  if (target.isContentEditable) return true
  const tag = target.tagName.toLowerCase()
  return tag === 'input' || tag === 'textarea' || tag === 'select' || Boolean(target.closest('[contenteditable="true"], input, textarea, select'))
}

async function confirmExitIfTasksRunning() {
  try {
    const activeTasks = await bridge.tasksPage(1, 0, 'active')
    if (activeTasks.total === 0) return true
    return window.confirm(`仍有 ${activeTasks.total} 个任务未完成，退出后会中断当前任务。确定退出吗？`)
  } catch {
    return true
  }
}

async function runAutoBackupIfDue() {
  try {
    const [settings, overview] = await Promise.all([bridge.allSettings(), bridge.dataSafetyOverview()])
    if (!settings.dataBackup?.enabled) return
    const last = overview.lastBackupAt ? new Date(overview.lastBackupAt).getTime() : 0
    const interval = Math.max(1, settings.dataBackup.frequencyDays) * 24 * 60 * 60 * 1000
    if (!last || Date.now() - last >= interval) {
      await bridge.createBackup({ includeConfig: true, includeGeneratedCache: false })
    }
  } catch {
    // 退出备份失败不能阻塞用户关闭应用；失败详情保留在 Bridge 日志中。
  }
}
