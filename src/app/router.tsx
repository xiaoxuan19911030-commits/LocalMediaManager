import { lazy, Suspense, type ComponentType } from 'react'
import { CircularProgress, Box } from '@mui/material'
import { Navigate, createHashRouter } from 'react-router'
import AppShell from '@/layouts/AppShell'
import HomePage from '@/pages/HomePage'
const MediaPage = deferred(() => import('@/pages/MediaPage'))
const SettingsPage = deferred(() => import('@/pages/SettingsPage'))
const LibrariesPage = deferred(() => import('@/pages/LibrariesPage'))
const MovieDetailPage = deferred(() => import('@/pages/MovieDetailPage'))
const SearchPage = deferred(() => import('@/pages/SearchPage'))
const TasksPage = deferred(() => import('@/pages/TasksPage'))
const EntityPage = deferred(() => import('@/pages/EntityPage'))
const ActorDetailPage = deferred(() => import('@/pages/ActorDetailPage'))
const TagCategoriesPage = deferred(() => import('@/pages/TagCategoriesPage'))
const CollectionPage = deferred(() => import('@/pages/CollectionPage'))
const DataCenterPage = deferred(() => import('@/pages/DataCenterPage'))
const AiProvidersPage = deferred(() => import('@/pages/AiProvidersPage'))
const MetadataRepairPage = deferred(() => import('@/pages/MetadataRepairPage'))
const MetadataCompletionPage = deferred(() => import('@/pages/MetadataCompletionPage'))
const SmartOrganizationPage = deferred(() => import('@/pages/SmartOrganizationPage'))
const OrphanResourcesPage = deferred(() => import('@/pages/OrphanResourcesPage'))
const OrganizerPage = deferred(() => import('@/pages/OrganizerPage'))

function deferred<P extends object>(load: () => Promise<{ default: ComponentType<P> }>) {
  const Page = lazy(load)
  return (props: P) => <Suspense fallback={<Box sx={{ display: 'grid', placeItems: 'center', minHeight: 160 }}><CircularProgress/></Box>}><Page {...props}/></Suspense>
}

export const router = createHashRouter([{ path: '/', Component: AppShell, children: [
  { index: true, Component: HomePage },
  { path: 'media', Component: MediaPage },
  { path: 'movies/:id', Component: MovieDetailPage },
  { path: 'search', Component: SearchPage },
  { path: 'libraries', Component: LibrariesPage },
  { path: 'tags', Component: TagCategoriesPage },
  { path: 'tags/custom', element: <EntityPage type="tags" /> },
  { path: 'tags/movie-tags', element: <EntityPage type="movie-tags" /> },
  { path: 'tags/genres', element: <EntityPage type="genres" /> },
  { path: 'tags/directors', element: <EntityPage type="directors" /> },
  { path: 'tags/series', element: <EntityPage type="series" /> },
  { path: 'tags/studios', element: <EntityPage type="studios" /> },
  { path: 'actors', element: <EntityPage type="actors" /> },
  { path: 'actors/:id', Component: ActorDetailPage },
  { path: 'favorites', element: <CollectionPage kind="favorites" /> },
  { path: 'history', element: <CollectionPage kind="history" /> },
  { path: 'data-center', Component: DataCenterPage },
  { path: 'orphan-resources', Component: OrphanResourcesPage },
  { path: 'smart-organization', Component: SmartOrganizationPage },
  { path: 'metadata-repair', Component: MetadataRepairPage },
  { path: 'metadata-completion', Component: MetadataCompletionPage },
  { path: 'metadata', element: <Navigate to="/data-center?tab=overview" replace /> },
  { path: 'diagnostics', element: <Navigate to="/data-center?tab=diagnostics" replace /> },
  { path: 'organizer', Component: OrganizerPage },
  { path: 'duplicates', element: <Navigate to="/data-center?tab=duplicates" replace /> },
  { path: 'maintenance', element: <Navigate to="/data-center?tab=diagnostics" replace /> },
  { path: 'tasks', Component: TasksPage },
  { path: 'plugins', element: <Navigate to="/settings" replace /> },
  { path: 'ai-providers', Component: AiProvidersPage },
  { path: 'settings', Component: SettingsPage },
]}])
