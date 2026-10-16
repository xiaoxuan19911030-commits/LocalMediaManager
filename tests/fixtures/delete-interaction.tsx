import { createRoot } from 'react-dom/client'
import { useState } from 'react'
import { MemoryRouter } from 'react-router'
import { ThemeProvider, createTheme, Button, Stack } from '@mui/material'
import { MovieWall } from '@/components/workspace/MovieWall'
import { SafeDeleteDialog } from '@/components/SafeDeleteDialog'
import type { SafeDeletePreviewCommand } from '@/types/media'
import { LMM_DATA_CHANGED_EVENT } from '@/services/bridge'

// Test-only HTTP boundary: this fixture NEVER contacts any Server or filesystem.
let searches=0, globals=0, reads=0, nextTask=1
const tasks=new Map<number,any>()
const deleted=new Set<number>()
const original=new Map<number,HTMLElement>()
let baselineSearches=0, baselineScroll=0
const records:object[]=[]
const filters={}
const originalImages=new Map<number,HTMLImageElement|null>()
const media=Array.from({length:12},(_,i)=>({dataId:i+1,code:`TEST-${i+1}`,title:`Fixture ${i+1}`,path:`/test/${i+1}.mp4`,grade:0,favorite:false,releaseDate:'',importedAt:'',coverUrl:'data:image/svg+xml,'+encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="100" height="150"><rect width="100" height="150" fill="gray"/></svg>`),metadataStatus:{state:'unscraped',icon:'',label:'未刮削',missingItems:[],checks:[]}}))
window.addEventListener(LMM_DATA_CHANGED_EVENT,()=>globals++)
window.fetch=async (input,init) => {
 const url=new URL(String(input),location.origin),path=url.pathname
 const body=init?.body?JSON.parse(String(init.body)):null
 let result:any
 if(path==='/api/settings/all')result={movieWallDisplay:{posterOrientation:'portrait',posterSize:'small',wallImageSource:'poster',detailImageSource:'fanart',defaultViewMode:'grid',coverCropMode:'Center'},system:{globalShortcutsEnabled:false}}
 else if(path==='/api/libraries')result=[]
 else if(path==='/api/search/advanced'){searches++;result={items:media.filter(m=>!deleted.has(m.dataId)),total:12-deleted.size,limit:12,offset:0}}
 else if(path==='/api/delete/tasks/active')result=[...tasks.values()].filter(t=>['Pending','Running','Paused'].includes(t.status))
 else if(/^\/api\/delete\/tasks\/\d+\/state$/.test(path))result=tasks.get(Number(path.split('/')[4]))
 else if(path==='/api/videos/cards'){reads++;result=media.filter(m=>url.searchParams.get('ids')?.split(',').includes(String(m.dataId))&&!deleted.has(m.dataId))}
 else if(path==='/api/delete/preview')result={...body,movieCount:body.movieIds.length,estimatedBytes:body.movieIds.length*4,deletesOriginalMedia:true,requiresStrongConfirmation:true,confirmationToken:'fixture',warnings:[],items:body.movieIds.map((id:number)=>({movieId:id,code:`TEST-${id}`,title:`Fixture ${id}`,primaryExists:true,estimatedBytes:4,databaseInfo:[],warnings:[],files:[{kind:'Video',path:`/test/${id}.mp4`,exists:true,size:4,willDelete:true,status:'Ready'}]}))}
 else if(path==='/api/delete/wall-count')result={total:media.filter(m=>!deleted.has(m.dataId)&&!body.excludedMovieIds.includes(m.dataId)).length}
 else if(path==='/api/delete/execute'){const taskId=nextTask++;tasks.set(taskId,{taskId,status:'Running',movieIds:body.movieIds,success:0,failed:0,remaining:body.movieIds.length,items:[]});result={taskId,status:'Pending',totalItems:body.movieIds.length,message:'测试任务已持久化受理'}}
 else if(path==='/api/images/crops')result=[]
 else throw new Error(`Unexpected fixture request: ${path}`)
 return Response.json(result)
}
function App(){
 const [command,setCommand]=useState<SafeDeletePreviewCommand>()
 const [mounted,setMounted]=useState(true)
 const [report,setReport]=useState('等待操作')
 const capture=()=>{original.clear();document.querySelectorAll<HTMLElement>('[data-lmm-movie-card]').forEach(node=>{const id=Number(node.textContent?.match(/TEST-(\d+)/)?.[1]);if(id){original.set(id,node);originalImages.set(id,node.querySelector("img"))}});baselineSearches=searches;baselineScroll=window.scrollY;setReport('已记录卡片节点与请求基线')}
 const inspect=()=>{const ids=[...document.querySelectorAll<HTMLElement>('[data-lmm-movie-card]')].map(n=>Number(n.textContent?.match(/TEST-(\d+)/)?.[1]));const affected=new Set([...tasks.values()].flatMap(t=>t.movieIds));const stable=[...original].filter(([id])=>ids.includes(id)&&!affected.has(id)).every(([id,node])=>[...document.querySelectorAll('[data-lmm-movie-card]')].some(n=>n===node));const imageNodesStable=[...original].filter(([id])=>ids.includes(id)&&!affected.has(id)).every(([id,node])=>node.querySelector("img")===originalImages.get(id));const value={imageNodesStable,ids,searches,extraPageRequests:searches-baselineSearches,globalRefreshEvents:globals,targetedCardReads:reads,unchangedCardNodes:stable,scrollY:window.scrollY,baselineScroll};records.push(value);setReport(JSON.stringify(records,null,2))}
 const finish=(fail:boolean)=>{for(const task of tasks.values())if(task.status==='Running'){task.status=fail?'CompletedWithErrors':'Completed';task.items=task.movieIds.map((id:number,index:number)=>{const success=!fail||index===0;if(success)deleted.add(id);return{movieId:id,status:success?'Success':'Failed',message:success?'视频和记录已删除':'测试权限不足，原影片保留'}});task.success=task.items.filter((i:any)=>i.status==='Success').length;task.failed=task.items.length-task.success;task.remaining=0}}
 return <><Stack direction="row" spacing={1} sx={{position:"sticky",top:0,zIndex:1000,bgcolor:"background.paper"}}><Button onClick={capture}>记录基线</Button><Button onClick={()=>setCommand({movieIds:[1],mode:'permanent'})}>单部删除测试</Button><Button onClick={()=>setCommand({movieIds:[2,3],mode:'permanent'})}>批量删除测试</Button><Button onClick={()=>finish(false)}>后台成功</Button><Button onClick={()=>finish(true)}>后台部分失败</Button><Button onClick={()=>setMounted(x=>!x)}>切换挂载</Button><Button onClick={inspect}>检查局部状态</Button></Stack><pre id="test-report" style={{position:"fixed",bottom:0,right:0,zIndex:9999,maxHeight:180,overflow:"auto",background:"white",pointerEvents:"none"}}>{report}</pre>{mounted&&<MovieWall title="隔离影片墙" description={n=>`共 ${n} 部影片`} stateKey="lmm.delete.fixture" initialSearch="TEST" defaults={filters} pageSize={12}/>}<div style={{height:1800}}/><SafeDeleteDialog command={command} onClose={()=>setCommand(undefined)} onLaunched={()=>setCommand(undefined)}/></>
}
sessionStorage.removeItem('lmm.delete.fixture')
createRoot(document.getElementById('root')!).render(<ThemeProvider theme={createTheme()}><MemoryRouter><App/></MemoryRouter></ThemeProvider>)
