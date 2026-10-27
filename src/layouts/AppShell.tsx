import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import FolderRoundedIcon from '@mui/icons-material/FolderRounded'
import HistoryRoundedIcon from '@mui/icons-material/HistoryRounded'
import HomeRoundedIcon from '@mui/icons-material/HomeRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import PushPinRoundedIcon from '@mui/icons-material/PushPinRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import SettingsRoundedIcon from '@mui/icons-material/SettingsRounded'
import TaskRoundedIcon from '@mui/icons-material/TaskRounded'
import StorageRoundedIcon from '@mui/icons-material/StorageRounded'
import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import BuildRoundedIcon from '@mui/icons-material/BuildRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import { Alert, Box, Button, Divider, InputAdornment, List, ListItemButton, ListItemIcon, ListItemText, Paper, TextField, Typography } from '@mui/material'
import { FormEvent, ReactNode, useEffect, useRef, useState } from 'react'
import { Outlet, useLocation, useNavigate } from 'react-router'
import { BrandMark } from '@/components/BrandMark'
import { buildInfo } from '@/buildInfo'
import { bridge } from '@/services/bridge'
import type { BridgeHealth } from '@/types/media'
import type { PlaybackSettings } from '@/types/settings'
import { clientCapabilities } from '@/services/clientPlatform'
import { closeDesktopApp, hideDesktopWindow, onDesktopCloseRequested, onDesktopTrayQuit } from '@/services/desktopWindow'

// One request per page opening, including React StrictMode's effect replay.
let openingCleanup: Promise<unknown> | undefined
const historyChanged = 'lmm:task-history-changed'
const defaultPlaybackSettings: PlaybackSettings = { playerPath: '', useSystemDefault: true, rememberPosition: true, rememberSize: true, defaultMode: 'floating', seekForwardSeconds: 30, seekBackwardSeconds: 5, rememberProgress: true, playbackRate: 1, autoPlayNext: false, rememberVolume: true, defaultMuted: false, volume: 1, windowX: 0, windowY: 0, windowWidth: 960, windowHeight: 600 }
function clampPlayerRect(rect:{x:number;y:number;width:number;height:number}) { const minWidth=Math.min(480,Math.max(240,window.innerWidth-16));const minHeight=Math.min(320,Math.max(180,window.innerHeight-16));const width=Math.min(Math.max(rect.width,minWidth),Math.max(minWidth,window.innerWidth-16));const height=Math.min(Math.max(rect.height,minHeight),Math.max(minHeight,window.innerHeight-16));return {x:Math.min(Math.max(8,rect.x),Math.max(8,window.innerWidth-width-8)),y:Math.min(Math.max(8,rect.y),Math.max(8,window.innerHeight-height-8)),width,height} }

type NavItem = readonly [string,string,ReactNode]
const primary:NavItem[]=[['首页','/',<HomeRoundedIcon/>],['影片墙','/media',<MovieRoundedIcon/>],['媒体库','/libraries',<FolderRoundedIcon/>],['演员','/actors',<GroupsRoundedIcon/>],['标签','/tags',<LocalOfferRoundedIcon/>],['收藏','/favorites',<FavoriteRoundedIcon/>],['最近播放','/history',<HistoryRoundedIcon/>]]
const visibleUtility:NavItem[]=[['数据中心','/data-center',<StorageRoundedIcon/>],['任务中心','/tasks',<TaskRoundedIcon/>],['AI Provider','/ai-providers',<AutoAwesomeRoundedIcon/>],['设置','/settings',<SettingsRoundedIcon/>]]

export default function AppShell(){
  const navigate=useNavigate();const{pathname,search:locationSearch}=useLocation();const routeKey=pathname+locationSearch;const[search,setSearch]=useState('');const[bridgeOnline,setBridgeOnline]=useState<boolean>();const[health,setHealth]=useState<BridgeHealth>()
  const [cleanupError, setCleanupError] = useState('')
  const [webPlayback, setWebPlayback] = useState<{ movieId: number; mediaFileId: number; url: string; displayName: string }>()
  const [webPlaybackRecorded, setWebPlaybackRecorded] = useState(false)
  const [playerError, setPlayerError] = useState('')
  const [playbackSettings, setPlaybackSettings] = useState<PlaybackSettings>(defaultPlaybackSettings)
  const [playbackSettingsLoaded, setPlaybackSettingsLoaded] = useState(false)
  const playbackSettingsRef = useRef(playbackSettings)
  const [playerRect, setPlayerRect] = useState({ x: 40, y: 40, width: 960, height: 600 })
  const [playerPinned, setPlayerPinned] = useState(true)
  const [resumePosition, setResumePosition] = useState(0)
  const playerRef = useRef<HTMLDivElement|null>(null)
  const videoRef = useRef<HTMLVideoElement|null>(null)
  const dragRef = useRef<{ x: number; y: number; left: number; top: number } | undefined>(undefined)
  const saveRectTimer = useRef<number | undefined>(undefined)
  const saveVolumeTimer = useRef<number | undefined>(undefined)
  const playbackPosition = useRef(0)
  const lastPositionSave = useRef(0)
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
          openingCleanup ??= new Promise<void>((resolve, reject) => {
            window.setTimeout(() => {
              void bridge.cleanupTasks('terminal').then(() => {
                window.dispatchEvent(new Event(historyChanged))
              }).then(resolve, reject)
            }, 1500)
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
  useEffect(()=>{bridge.allSettings().then(settings=>{shortcutsEnabled.current=settings.system?.globalShortcutsEnabled??true;closeBehavior.current=settings.system?.closeBehavior??'exit';if(clientCapabilities().isDesktop&&settings.system?.startMinimizedToTray&&!minimizedAtStartup.current){minimizedAtStartup.current=true;void hideDesktopWindow()}}).catch(()=>undefined)},[])
  useEffect(()=>{if(!clientCapabilities().isDesktop)return;let unlistenClose:(()=>void)|undefined;let unlistenTray:(()=>void)|undefined;const quit=async()=>{if(await confirmExitIfTasksRunning()){await runAutoBackupIfDue();void closeDesktopApp()}};onDesktopCloseRequested(async event=>{if(pathRef.current.startsWith('/settings'))return;event.preventDefault();if(closeBehavior.current==='minimizeToTray'){void hideDesktopWindow();return}await quit()}).then(value=>{unlistenClose=value}).catch(()=>undefined);onDesktopTrayQuit(()=>{void quit()}).then(value=>{unlistenTray=value}).catch(()=>undefined);return()=>{unlistenClose?.();unlistenTray?.()}},[])
  useEffect(()=>{
    if(!clientCapabilities().isWeb){setPlaybackSettingsLoaded(true);return}
    let active=true
    const applySettings=(settings:PlaybackSettings)=>{playbackSettingsRef.current=settings;setPlaybackSettings(settings);setPlaybackSettingsLoaded(true)}
    void bridge.playbackSettings().then(settings=>{if(active)applySettings(settings)}).catch(()=>{if(active)setPlaybackSettingsLoaded(true)})
    const onSettings=(event:Event)=>applySettings((event as CustomEvent<PlaybackSettings>).detail)
    const onPlayback=(event:Event)=>{
      const detail=(event as CustomEvent<{movieId:number;mediaFileId:number;url:string;displayName:string}>).detail
      playbackPosition.current=0;setResumePosition(0);setPlayerError('')
      void bridge.movie(detail.movieId).then(movie=>{const position=movie.lastPositionSeconds??0;playbackPosition.current=position;setResumePosition(position)}).catch(()=>undefined)
      setWebPlayback(detail);setWebPlaybackRecorded(false)
    }
    window.addEventListener('lmm:playback-settings-updated',onSettings)
    window.addEventListener('lmm:web-playback',onPlayback)
    return()=>{active=false;window.removeEventListener('lmm:playback-settings-updated',onSettings);window.removeEventListener('lmm:web-playback',onPlayback)}
  },[])
  useEffect(()=>{if(!webPlayback||!playbackSettingsLoaded)return;const settings=playbackSettings;const width=settings.rememberSize?settings.windowWidth:960;const height=settings.rememberSize?settings.windowHeight:600;const savedPosition=settings.rememberPosition&&(settings.windowX!==0||settings.windowY!==0);const x=savedPosition?settings.windowX:Math.max(16,(window.innerWidth-width)/2);const y=savedPosition?settings.windowY:Math.max(16,(window.innerHeight-height)/2);setPlayerRect(clampPlayerRect({x,y,width,height}));if(settings.defaultMode==='fullscreen')window.setTimeout(()=>{void playerRef.current?.requestFullscreen?.().catch(()=>undefined)},0)},[webPlayback?.url,playbackSettingsLoaded])
  useEffect(()=>()=>{if(saveRectTimer.current!==undefined)window.clearTimeout(saveRectTimer.current);if(saveVolumeTimer.current!==undefined)window.clearTimeout(saveVolumeTimer.current)},[])
  useEffect(()=>{if(!webPlayback)return;const resize=()=>{if(document.fullscreenElement)return;setPlayerRect(rect=>clampPlayerRect(rect))};window.addEventListener('resize',resize);return()=>window.removeEventListener('resize',resize)},[webPlayback])
  useEffect(()=>{const video=videoRef.current;if(!webPlayback||!video||!playbackSettings.rememberProgress||resumePosition<=0)return;const restore=()=>{if(video.duration>0)video.currentTime=Math.min(resumePosition,Math.max(0,video.duration-1))};if(video.readyState>=1)restore();else{video.addEventListener('loadedmetadata',restore,{once:true});return()=>video.removeEventListener('loadedmetadata',restore)}},[webPlayback?.url,resumePosition,playbackSettings.rememberProgress])
  const persistPlayerRect=(rect:{x:number;y:number;width:number;height:number})=>{setPlayerRect(rect);if(saveRectTimer.current!==undefined)window.clearTimeout(saveRectTimer.current);saveRectTimer.current=window.setTimeout(()=>{const next={...playbackSettingsRef.current,windowX:rect.x,windowY:rect.y,windowWidth:rect.width,windowHeight:rect.height};playbackSettingsRef.current=next;setPlaybackSettings(next);void bridge.savePlaybackSettings(next).then(saved=>{playbackSettingsRef.current=saved;setPlaybackSettings(saved)}).catch(()=>undefined)},450)}
  const recordWebPlayback=()=>{if(!webPlayback||webPlaybackRecorded)return;setWebPlaybackRecorded(true);void bridge.recordPlayback(webPlayback.movieId,{mediaFileId:webPlayback.mediaFileId,startedAt:new Date().toISOString(),endedAt:new Date().toISOString(),playerName:'html5-web-video'});const video=videoRef.current;if(video&&playbackSettings.rememberProgress&&playbackPosition.current>0)video.currentTime=playbackPosition.current}
  const saveCurrentPosition=()=>{const video=videoRef.current;if(!webPlayback||!video||!playbackSettings.rememberProgress||!Number.isFinite(video.currentTime))return;playbackPosition.current=Math.floor(video.currentTime);void bridge.savePlaybackPosition(webPlayback.movieId,playbackPosition.current).catch(()=>undefined)}
  const closePlayback=()=>{saveCurrentPosition();if(videoRef.current){videoRef.current.pause();videoRef.current.removeAttribute('src');videoRef.current.load()}if(document.fullscreenElement)void document.exitFullscreen().catch(()=>undefined);setWebPlayback(undefined)}
  useEffect(()=>{if(webPlayback&&!playerPinned&&routeKey!==pathRef.current)closePlayback();pathRef.current=routeKey},[routeKey,playerPinned,webPlayback])
  const savePlaybackPreference=(next: PlaybackSettings)=>{playbackSettingsRef.current=next;setPlaybackSettings(next);void bridge.savePlaybackSettings(next).catch((reason: Error)=>setPlayerError(`播放器设置保存失败：${reason.message}`))}
  const onVideoVolumeChange=()=>{const video=videoRef.current;if(!video||!playbackSettingsRef.current.rememberVolume)return;const volume=video.volume;if(saveVolumeTimer.current!==undefined)window.clearTimeout(saveVolumeTimer.current);saveVolumeTimer.current=window.setTimeout(()=>{const next={...playbackSettingsRef.current,volume};if(next.volume!==playbackSettingsRef.current.volume)savePlaybackPreference(next)},350)}
  useEffect(()=>{if(videoRef.current)videoRef.current.playbackRate=playbackSettings.playbackRate},[playbackSettings.playbackRate])
  useEffect(()=>{
    if(!webPlayback)return
    const onKey=(event:KeyboardEvent)=>{
      if(event.defaultPrevented||event.altKey||event.ctrlKey||event.metaKey)return
      const target=event.target
      if(target instanceof HTMLElement&&(target.isContentEditable||/^(input|textarea|select)$/.test(target.tagName.toLowerCase())))return
      const direction=event.key.startsWith('Arrow')
      if(target instanceof HTMLButtonElement&&!direction)return
      const video=videoRef.current
      const settings=playbackSettingsRef.current
      let handled=true
      switch(event.key){
        case'Escape':closePlayback();break
        case' ':if(video){if(video.paused)void video.play().catch(()=>undefined);else video.pause()}break
        case'f':case'F':if(video){if(document.fullscreenElement)void document.exitFullscreen().catch(()=>undefined);else void playerRef.current?.requestFullscreen?.().catch(()=>undefined)}break
        case'm':case'M':if(video)video.muted=!video.muted;break
        case'ArrowLeft':if(video)video.currentTime=Math.max(0,video.currentTime-settings.seekBackwardSeconds);break
        case'ArrowRight':if(video)video.currentTime=Math.min(video.duration||Infinity,video.currentTime+settings.seekForwardSeconds);break
        case'ArrowUp':if(video){video.muted=false;video.volume=Math.min(1,video.volume+.05)}break
        case'ArrowDown':if(video){video.muted=false;video.volume=Math.max(0,video.volume-.05)}break
        default:handled=false
      }
      if(handled){event.preventDefault();event.stopImmediatePropagation()}
    }
    // Capture before Chrome's native media controls and MovieWall's page keys.
    window.addEventListener('keydown',onKey,true)
    return()=>window.removeEventListener('keydown',onKey,true)
  },[webPlayback])
  useEffect(()=>{const handle=(event:KeyboardEvent)=>{if(!shortcutsEnabled.current||event.defaultPrevented||!event.ctrlKey||event.key.toLowerCase()!=='f')return;if(isShortcutBlocked(event))return;event.preventDefault();searchRef.current?.focus();searchRef.current?.select()};window.addEventListener('keydown',handle);return()=>window.removeEventListener('keydown',handle)},[])
  const submit=(event:FormEvent)=>{event.preventDefault();const value=search.trim();if(value)navigate(`/search?q=${encodeURIComponent(value)}`)}
  const nav=(items:NavItem[])=>items.map(([label,path,icon])=><ListItemButton key={path} selected={path==='/'?pathname===path:pathname.startsWith(path)} onClick={()=>navigate(path)} sx={{borderRadius:1.75,mb:.4}}><ListItemIcon sx={{minWidth:38}}>{icon}</ListItemIcon><ListItemText primary={label}/></ListItemButton>)
  return <Box onContextMenu={(event) => event.preventDefault()} sx={{height:'100%',minHeight:'100vh',display:'grid',gridTemplateColumns:'220px minmax(0,1fr)',overflow:'hidden'}}>
    <Paper square elevation={0} sx={{borderRight:1,borderColor:'divider',display:'flex',flexDirection:'column',minHeight:'100vh',height:'100%'}}>
      <Box sx={{px:2,py:2}}><BrandMark/></Box><Divider/>
      <Box component="form" onSubmit={submit} sx={{px:1.25,pt:1.25}}><TextField inputRef={searchRef} size="small" fullWidth value={search} onChange={(event)=>setSearch(event.target.value)} placeholder="全局搜索"
        slotProps={{input:{startAdornment:<InputAdornment position="start"><SearchRoundedIcon fontSize="small"/></InputAdornment>}}}/></Box>
      <Box sx={{ flex: 1, minHeight: 0, overflowY: 'auto' }}><List sx={{px:1,py:1}}>{nav(primary)}</List><Divider sx={{mx:1}}/><List sx={{px:1,py:1}}>{nav(visibleUtility)}</List></Box>
      <Box><Divider/><Box sx={{px:2,py:1.25}}><Typography variant="caption" color={bridgeOnline===false?'error.main':'text.secondary'} title={buildInfo.revision} sx={{display:'block',overflowWrap:'anywhere'}}>LMM {buildInfo.version}</Typography><Typography variant="caption" color={bridgeOnline===false?'error.main':'text.secondary'}>{bridgeOnline===false?'服务暂时无响应':`服务 ${health?.version ?? 'unknown'} 已连接`}</Typography></Box></Box>
    </Paper>
    <Box component="main" sx={{overflowY:'auto',p:{xs:2,md:3},minWidth:0,bgcolor:pathname.startsWith('/settings')?'background.paper':undefined}}>{bridgeOnline===false&&<Alert severity="error" sx={{mb:2}}>服务已停止响应。请稍后重试；未完成的持久任务会在下次连接后恢复为可重试状态。</Alert>}{cleanupError && <Alert severity="warning" sx={{ mb: 2 }} onClose={() => setCleanupError('')}>{cleanupError}</Alert>}<Outlet/></Box>
    {webPlayback&&playbackSettingsLoaded&&<Box ref={playerRef} onPointerUp={()=>{if(playerRef.current){const r=playerRef.current.getBoundingClientRect();persistPlayerRect(clampPlayerRect({x:r.left,y:r.top,width:r.width,height:r.height}))}}} sx={{position:'fixed',left:playerRect.x,top:playerRect.y,width:playerRect.width,height:playerRect.height,minWidth:Math.min(480,window.innerWidth-16),minHeight:Math.min(320,window.innerHeight-16),maxWidth:'calc(100vw - 16px)',maxHeight:'calc(100vh - 16px)',zIndex:playerPinned?1600:10,resize:'both',overflow:'hidden',display:'flex',flexDirection:'column',bgcolor:'#101319',color:'white',border:'1px solid rgba(255,255,255,.18)',borderRadius:1.5,boxShadow:'0 20px 70px rgba(0,0,0,.55)'}}>
      <Box onPointerDown={event=>{if((event.target as HTMLElement).closest('button'))return;dragRef.current={x:event.clientX,y:event.clientY,left:playerRect.x,top:playerRect.y};event.currentTarget.setPointerCapture(event.pointerId)}} onPointerMove={event=>{const drag=dragRef.current;if(!drag)return;persistPlayerRect(clampPlayerRect({...playerRect,x:drag.left+event.clientX-drag.x,y:drag.top+event.clientY-drag.y}))}} onPointerUp={()=>{dragRef.current=undefined}} sx={{height:42,flex:'0 0 42px',display:'flex',alignItems:'center',justifyContent:'center',position:'relative',px:1.25,cursor:'move',userSelect:'none',borderBottom:'1px solid rgba(255,255,255,.12)'}}><Typography variant="body1" noWrap sx={{ maxWidth: 'calc(100% - 100px)', fontWeight: 700, fontSize: '1.05rem', textAlign: 'center' }}>{webPlayback.displayName}</Typography><Box sx={{display:'flex',gap:.5,position:'absolute',right:8}}><Button size="small" color={playerPinned?'primary':'inherit'} title={playerPinned?'取消置顶':'置顶播放器'} aria-label={playerPinned?'取消置顶':'置顶播放器'} aria-pressed={playerPinned} onClick={()=>setPlayerPinned(value=>!value)}><PushPinRoundedIcon fontSize="small" sx={{ opacity: playerPinned ? 1 : .55, transform: playerPinned ? 'none' : 'rotate(45deg)' }}/></Button><Button size="small" color="inherit" title="播放器设置" aria-label="播放器设置" onClick={()=>{closePlayback();navigate('/settings?section=playback')}}><SettingsRoundedIcon fontSize="small"/></Button><Button size="small" color="inherit" aria-label="关闭播放器" onClick={closePlayback}><CloseRoundedIcon fontSize="small"/></Button></Box></Box>
      {playerError&&<Alert severity="warning" onClose={()=>setPlayerError('')}>{playerError}</Alert>}
      <video ref={videoRef} key={webPlayback.url} src={webPlayback.url} controls autoPlay onPlay={recordWebPlayback} onPause={saveCurrentPosition} onVolumeChange={onVideoVolumeChange} onError={()=>setPlayerError('视频播放中断。请重新打开播放器；若反复出现，请检查网络或文件格式。')} onEnded={()=>closePlayback()} onTimeUpdate={()=>{const video=videoRef.current;if(!video)return;playbackPosition.current=Math.floor(video.currentTime);if(Date.now()-lastPositionSave.current>10000){lastPositionSave.current=Date.now();saveCurrentPosition()}}} onLoadedMetadata={event=>{const video=event.currentTarget;video.playbackRate=playbackSettings.playbackRate;video.volume=playbackSettings.rememberVolume?playbackSettings.volume:1;video.muted=playbackSettings.defaultMuted;if(playbackSettings.rememberProgress&&resumePosition>0)video.currentTime=Math.min(resumePosition,Math.max(0,video.duration-1))}} style={{width:'100%',minHeight:0,flex:1,background:'#000',objectFit:'contain'}}/>
    </Box>}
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
