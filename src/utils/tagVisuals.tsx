import AccessTimeRoundedIcon from '@mui/icons-material/AccessTimeRounded'
import ApartmentRoundedIcon from '@mui/icons-material/ApartmentRounded'
import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import AutoFixHighRoundedIcon from '@mui/icons-material/AutoFixHighRounded'
import AutoStoriesRoundedIcon from '@mui/icons-material/AutoStoriesRounded'
import BeachAccessRoundedIcon from '@mui/icons-material/BeachAccessRounded'
import BoltRoundedIcon from '@mui/icons-material/BoltRounded'
import BookmarksRoundedIcon from '@mui/icons-material/BookmarksRounded'
import BusinessRoundedIcon from '@mui/icons-material/BusinessRounded'
import CameraAltRoundedIcon from '@mui/icons-material/CameraAltRounded'
import CategoryRoundedIcon from '@mui/icons-material/CategoryRounded'
import CheckroomRoundedIcon from '@mui/icons-material/CheckroomRounded'
import CollectionsBookmarkRoundedIcon from '@mui/icons-material/CollectionsBookmarkRounded'
import DiamondRoundedIcon from '@mui/icons-material/DiamondRounded'
import Diversity3RoundedIcon from '@mui/icons-material/Diversity3Rounded'
import EventRoundedIcon from '@mui/icons-material/EventRounded'
import FaceRetouchingNaturalRoundedIcon from '@mui/icons-material/FaceRetouchingNaturalRounded'
import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import FilterVintageRoundedIcon from '@mui/icons-material/FilterVintageRounded'
import FourKRoundedIcon from '@mui/icons-material/FourKRounded'
import GroupsRoundedIcon from '@mui/icons-material/GroupsRounded'
import HdRoundedIcon from '@mui/icons-material/HdRounded'
import HighQualityRoundedIcon from '@mui/icons-material/HighQualityRounded'
import LabelRoundedIcon from '@mui/icons-material/LabelRounded'
import LocalMoviesRoundedIcon from '@mui/icons-material/LocalMoviesRounded'
import LocalOfferRoundedIcon from '@mui/icons-material/LocalOfferRounded'
import LockOpenRoundedIcon from '@mui/icons-material/LockOpenRounded'
import LockRoundedIcon from '@mui/icons-material/LockRounded'
import MovieCreationRoundedIcon from '@mui/icons-material/MovieCreationRounded'
import MovieRoundedIcon from '@mui/icons-material/MovieRounded'
import MusicNoteRoundedIcon from '@mui/icons-material/MusicNoteRounded'
import PersonRoundedIcon from '@mui/icons-material/PersonRounded'
import PhotoCameraFrontRoundedIcon from '@mui/icons-material/PhotoCameraFrontRounded'
import SchoolRoundedIcon from '@mui/icons-material/SchoolRounded'
import SpaRoundedIcon from '@mui/icons-material/SpaRounded'
import StarsRoundedIcon from '@mui/icons-material/StarsRounded'
import StorefrontRoundedIcon from '@mui/icons-material/StorefrontRounded'
import StyleRoundedIcon from '@mui/icons-material/StyleRounded'
import SubtitlesRoundedIcon from '@mui/icons-material/SubtitlesRounded'
import TheaterComedyRoundedIcon from '@mui/icons-material/TheaterComedyRounded'
import TheatersRoundedIcon from '@mui/icons-material/TheatersRounded'
import VerifiedRoundedIcon from '@mui/icons-material/VerifiedRounded'
import VideoLibraryRoundedIcon from '@mui/icons-material/VideoLibraryRounded'
import VideocamRoundedIcon from '@mui/icons-material/VideocamRounded'
import ViewInArRoundedIcon from '@mui/icons-material/ViewInArRounded'
import WhatshotRoundedIcon from '@mui/icons-material/WhatshotRounded'
import WorkRoundedIcon from '@mui/icons-material/WorkRounded'
import WorkspacePremiumRoundedIcon from '@mui/icons-material/WorkspacePremiumRounded'
import type { ReactNode } from 'react'

export interface TagBadgeVisual {
  icon: ReactNode
  accent: string
  bgLight: string
  bgDark: string
}

interface PaletteEntry {
  accent: string
  bgLight: string
  bgDark: string
}

const PALETTES: readonly PaletteEntry[] = [
  { accent: '#2563eb', bgLight: 'rgba(37, 99, 235, 0.10)', bgDark: 'rgba(59, 130, 246, 0.18)' },   // 0 blue
  { accent: '#0891b2', bgLight: 'rgba(8, 145, 178, 0.10)', bgDark: 'rgba(6, 182, 212, 0.18)' },   // 1 cyan
  { accent: '#059669', bgLight: 'rgba(5, 150, 105, 0.10)', bgDark: 'rgba(16, 185, 129, 0.18)' },  // 2 emerald
  { accent: '#d97706', bgLight: 'rgba(217, 119, 6, 0.11)', bgDark: 'rgba(245, 158, 11, 0.18)' },  // 3 amber
  { accent: '#ea580c', bgLight: 'rgba(234, 88, 12, 0.10)', bgDark: 'rgba(249, 115, 22, 0.18)' },  // 4 orange
  { accent: '#e11d48', bgLight: 'rgba(225, 29, 72, 0.10)', bgDark: 'rgba(244, 63, 94, 0.18)' },   // 5 rose
  { accent: '#db2777', bgLight: 'rgba(219, 39, 119, 0.10)', bgDark: 'rgba(236, 72, 153, 0.18)' }, // 6 pink
  { accent: '#7c3aed', bgLight: 'rgba(124, 58, 237, 0.10)', bgDark: 'rgba(139, 92, 246, 0.18)' }, // 7 violet
  { accent: '#4f46e5', bgLight: 'rgba(79, 70, 229, 0.10)', bgDark: 'rgba(99, 102, 241, 0.18)' },  // 8 indigo
  { accent: '#0d9488', bgLight: 'rgba(13, 148, 136, 0.10)', bgDark: 'rgba(20, 184, 166, 0.18)' }, // 9 teal
]

const ICON_POOL: readonly (() => ReactNode)[] = [
  () => <StyleRoundedIcon fontSize="small"/>,
  () => <BookmarksRoundedIcon fontSize="small"/>,
  () => <LabelRoundedIcon fontSize="small"/>,
  () => <AutoStoriesRoundedIcon fontSize="small"/>,
  () => <FilterVintageRoundedIcon fontSize="small"/>,
  () => <StarsRoundedIcon fontSize="small"/>,
  () => <DiamondRoundedIcon fontSize="small"/>,
  () => <LocalOfferRoundedIcon fontSize="small"/>,
  () => <CategoryRoundedIcon fontSize="small"/>,
  () => <AutoAwesomeRoundedIcon fontSize="small"/>,
  () => <WhatshotRoundedIcon fontSize="small"/>,
  () => <BoltRoundedIcon fontSize="small"/>,
  () => <FavoriteRoundedIcon fontSize="small"/>,
  () => <SpaRoundedIcon fontSize="small"/>,
  () => <LocalMoviesRoundedIcon fontSize="small"/>,
  () => <TheaterComedyRoundedIcon fontSize="small"/>,
]

const SEMANTIC_RULES: readonly { pattern: RegExp; palette: number; icon: () => ReactNode }[] = [
  { pattern: /\b4k\b|2160p/i, palette: 1, icon: () => <FourKRoundedIcon fontSize="small"/> },
  { pattern: /fhd|1080p|720p|高清|高畫質|ハイビジョン|フルハイビジョン/i, palette: 0, icon: () => <HdRoundedIcon fontSize="small"/> },
  { pattern: /画质|畫質|蓝光|藍光|blu-?ray/i, palette: 1, icon: () => <HighQualityRoundedIcon fontSize="small"/> },
  { pattern: /\bvr\b|3d/i, palette: 7, icon: () => <ViewInArRoundedIcon fontSize="small"/> },
  { pattern: /字幕|中字|sub/i, palette: 2, icon: () => <SubtitlesRoundedIcon fontSize="small"/> },
  { pattern: /ai-?破解|ltx|破解|无码|無碼|無修正|无修正|步兵/i, palette: 4, icon: () => <LockOpenRoundedIcon fontSize="small"/> },
  { pattern: /有码|有碼|騎兵|骑兵|薄馬賽克|數位馬賽克|ギリモザ|デジモ/i, palette: 8, icon: () => <LockRoundedIcon fontSize="small"/> },
  { pattern: /独占|獨占|獨家|独家|dmm|配信専用|mgs|セール|精选|精選|ベスト/i, palette: 3, icon: () => <WorkspacePremiumRoundedIcon fontSize="small"/> },
  { pattern: /単体|單體|单体|av女優|女优|美少女|高颜值|娇小|可爱|清纯/i, palette: 6, icon: () => <FaceRetouchingNaturalRoundedIcon fontSize="small"/> },
  { pattern: /多人|3p|4p|多p|乱交|濫交|轮奸|輪姦/i, palette: 5, icon: () => <Diversity3RoundedIcon fontSize="small"/> },
  { pattern: /剧情|劇情|ドラマ|戲劇|戏剧|電影|电影|企画|企划/i, palette: 7, icon: () => <TheatersRoundedIcon fontSize="small"/> },
  { pattern: /纪录片|紀錄片|ドキュメンタリー|サンプル動画/i, palette: 1, icon: () => <VideocamRoundedIcon fontSize="small"/> },
  { pattern: /第一人稱|第一人称|主観|主觀|主观|自拍|個人撮影|个人摄影|ハメ撮り|盗撮|のぞき|偷拍/i, palette: 9, icon: () => <PhotoCameraFrontRoundedIcon fontSize="small"/> },
  { pattern: /時間|小時|小时|时长|持續|持续|20[0-9]{2}年代/i, palette: 3, icon: () => <AccessTimeRoundedIcon fontSize="small"/> },
  { pattern: /合集|総集編|总集编|系列|デビュー|首次亮相/i, palette: 8, icon: () => <CollectionsBookmarkRoundedIcon fontSize="small"/> },
  { pattern: /制服|コスプレ|角色扮演|丝袜|絲襪|パンスト|タイツ|連褲襪|连裤袜|内衣|內衣/i, palette: 6, icon: () => <CheckroomRoundedIcon fontSize="small"/> },
  { pattern: /泳装|泳裝|競泳|水着|温泉|溫泉|旅行|海边|海邊/i, palette: 1, icon: () => <BeachAccessRoundedIcon fontSize="small"/> },
  { pattern: /校生|高中|大学|大學|教師|教师|校园|校園|学生|學生/i, palette: 2, icon: () => <SchoolRoundedIcon fontSize="small"/> },
  { pattern: /\bol\b|职场|職場|办公|辦公|秘书|秘書|女社长/i, palette: 0, icon: () => <WorkRoundedIcon fontSize="small"/> },
  { pattern: /偶像|アイドル|芸能人|艺人|藝人|音乐|音樂/i, palette: 6, icon: () => <MusicNoteRoundedIcon fontSize="small"/> },
  { pattern: /按摩|エステ|オイル|ローション|spa|精油/i, palette: 9, icon: () => <SpaRoundedIcon fontSize="small"/> },
  { pattern: /人妻|主婦|主妇|已婚|熟女|成熟|姐姐|お姉さん|姉・妹|姐妹/i, palette: 5, icon: () => <FavoriteRoundedIcon fontSize="small"/> },
  { pattern: /素人|業餘|业余/i, palette: 4, icon: () => <PersonRoundedIcon fontSize="small"/> },
  { pattern: /高|苗條|苗条|スレンダー|長身|好身材|巨乳|美乳|美脚|美尻|白虎|無毛|パイパン/i, palette: 6, icon: () => <AutoAwesomeRoundedIcon fontSize="small"/> },
  { pattern: /中出|潮吹|顔射|顏射|口交|フェラ|乳交|パイズリ|深喉|騎乗位|女上位|接吻|キス|おもちゃ|玩具|自慰|オナニー/i, palette: 5, icon: () => <WhatshotRoundedIcon fontSize="small"/> },
  { pattern: /摄影|撮影|写真|寫真/i, palette: 1, icon: () => <CameraAltRoundedIcon fontSize="small"/> },
  { pattern: /年代|年份|202\d|201\d/i, palette: 3, icon: () => <EventRoundedIcon fontSize="small"/> },
  { pattern: /认证|認證|官方|正版/i, palette: 2, icon: () => <VerifiedRoundedIcon fontSize="small"/> },
  { pattern: /修复|修復|增强|增強|高清化/i, palette: 7, icon: () => <AutoFixHighRoundedIcon fontSize="small"/> },
]

function stableHash(text: string): number {
  let h = 2166136261
  for (let i = 0; i < text.length; i += 1) {
    h ^= text.charCodeAt(i)
    h = Math.imul(h, 16777619)
  }
  return h >>> 0
}

export function getTagBadgeVisual(
  name: string,
  categoryKey: 'directors' | 'genres' | 'series' | 'studios' | 'tags' | 'all' = 'genres',
): TagBadgeVisual {
  const clean = (name || '').trim()
  const hash = stableHash(clean.toLocaleLowerCase() || categoryKey)

  if (categoryKey === 'studios') {
    const p = PALETTES[[3, 4, 8, 0][hash % 4]]
    const studioIcons = [
      () => <ApartmentRoundedIcon fontSize="small"/>,
      () => <BusinessRoundedIcon fontSize="small"/>,
      () => <StorefrontRoundedIcon fontSize="small"/>,
    ]
    return { icon: studioIcons[hash % studioIcons.length](), ...p }
  }

  if (categoryKey === 'directors') {
    const p = PALETTES[[7, 8, 9][hash % 3]]
    const directorIcons = [
      () => <MovieCreationRoundedIcon fontSize="small"/>,
      () => <GroupsRoundedIcon fontSize="small"/>,
      () => <LocalMoviesRoundedIcon fontSize="small"/>,
    ]
    return { icon: directorIcons[hash % directorIcons.length](), ...p }
  }

  if (categoryKey === 'series') {
    const p = PALETTES[[1, 0, 7][hash % 3]]
    const seriesIcons = [
      () => <VideoLibraryRoundedIcon fontSize="small"/>,
      () => <MovieRoundedIcon fontSize="small"/>,
      () => <CollectionsBookmarkRoundedIcon fontSize="small"/>,
    ]
    return { icon: seriesIcons[hash % seriesIcons.length](), ...p }
  }

  for (const rule of SEMANTIC_RULES) {
    if (rule.pattern.test(clean)) {
      const p = PALETTES[rule.palette]
      return { icon: rule.icon(), ...p }
    }
  }

  if (categoryKey === 'tags') {
    const p = PALETTES[[2, 9, 1, 3, 6, 7][hash % 6]]
    return { icon: ICON_POOL[hash % ICON_POOL.length](), ...p }
  }

  const p = PALETTES[hash % PALETTES.length]
  return { icon: ICON_POOL[(hash >>> 3) % ICON_POOL.length](), ...p }
}
