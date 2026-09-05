import { Navigate, createHashRouter } from 'react-router'
import AppShell from '@/layouts/AppShell'
import HomePage from '@/pages/HomePage'
import MediaPage from '@/pages/MediaPage'
import SettingsPage from '@/pages/SettingsPage'
import LibrariesPage from '@/pages/LibrariesPage'
import MovieDetailPage from '@/pages/MovieDetailPage'
import SearchPage from '@/pages/SearchPage'
import TasksPage from '@/pages/TasksPage'
import EntityPage from '@/pages/EntityPage'
import ActorDetailPage from '@/pages/ActorDetailPage'
import TagCategoriesPage from '@/pages/TagCategoriesPage'
import CollectionPage from '@/pages/CollectionPage'
import DataCenterPage from '@/pages/DataCenterPage'
import AiProvidersPage from '@/pages/AiProvidersPage'
import MetadataRepairPage from '@/pages/MetadataRepairPage'
import MetadataCompletionPage from '@/pages/MetadataCompletionPage'
import SmartOrganizationPage from '@/pages/SmartOrganizationPage'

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
  { path: 'smart-organization', Component: SmartOrganizationPage },
  { path: 'metadata-repair', Component: MetadataRepairPage },
  { path: 'metadata-completion', Component: MetadataCompletionPage },
  { path: 'metadata', element: <Navigate to="/data-center?tab=overview" replace /> },
  { path: 'diagnostics', element: <Navigate to="/data-center?tab=diagnostics" replace /> },
  { path: 'organizer', element: <Navigate to="/data-center?tab=duplicates" replace /> },
  { path: 'duplicates', element: <Navigate to="/data-center?tab=duplicates" replace /> },
  { path: 'maintenance', element: <Navigate to="/data-center?tab=diagnostics" replace /> },
  { path: 'tasks', Component: TasksPage },
  { path: 'plugins', element: <Navigate to="/settings" replace /> },
  { path: 'ai-providers', Component: AiProvidersPage },
  { path: 'settings', Component: SettingsPage },
]}])
