import { WorkspacePage } from '@/components/workspace/Workspace'
import OrphanResourcePanel from '@/components/workspace/OrphanResourcePanel'

export default function OrphanResourcesPage() {
  return <WorkspacePage title="孤立资源" description="只清理可以证明不再使用的资源；未知归属、共享资源及离线文件保持不变。">
    <OrphanResourcePanel />
  </WorkspacePage>
}
