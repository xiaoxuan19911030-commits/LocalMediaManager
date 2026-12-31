import ArrowBackRoundedIcon from '@mui/icons-material/ArrowBackRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import CropLandscapeRoundedIcon from '@mui/icons-material/CropLandscapeRounded'
import CropPortraitRoundedIcon from '@mui/icons-material/CropPortraitRounded'
import DarkModeRoundedIcon from '@mui/icons-material/DarkModeRounded'
import FavoriteBorderRoundedIcon from '@mui/icons-material/FavoriteBorderRounded'
import FavoriteRoundedIcon from '@mui/icons-material/FavoriteRounded'
import LightModeRoundedIcon from '@mui/icons-material/LightModeRounded'
import MenuRoundedIcon from '@mui/icons-material/MenuRounded'
import PlayArrowRoundedIcon from '@mui/icons-material/PlayArrowRounded'
import SearchRoundedIcon from '@mui/icons-material/SearchRounded'
import { formatBytes as formatByteSize, formatDurationMinutes } from '@/utils/format'
import {
  Alert,
  AppBar,
  BottomNavigation,
  BottomNavigationAction,
  Box,
  Button,
  Card,
  CardActionArea,
  CardContent,
  Checkbox,
  Chip,
  CircularProgress,
  Dialog,
  DialogContent,
  DialogTitle,
  Divider,
  Drawer,
  FormControlLabel,
  IconButton,
  InputAdornment,
  List,
  ListItemButton,
  ListItemIcon,
  ListItemText,
  MenuItem,
  OutlinedInput,
  Pagination,
  Paper,
  Select,
  Stack,
  TextField,
  ToggleButton,
  ToggleButtonGroup,
  Toolbar,
  Tooltip,
  Typography,
  useMediaQuery,
} from '@mui/material'
import { alpha, useTheme } from '@mui/material/styles'
import { useEffect, useMemo, useRef, useState } from 'react'
import { BrandMark } from '@/components/BrandMark'
import { NavActorsIcon, NavFavoritesIcon, NavHistoryIcon, NavMoviesIcon } from '@/components/NavIcons'
import { PublicCinemaPlayerDialog } from '@/components/PublicCinemaPlayerDialog'
import { buildInfo } from '@/buildInfo'
import { accessLock, type AccessLockResult, type AccessLockStatus } from '@/services/accessLock'
import { bridge } from '@/services/bridge'
import { useColorMode } from '@/themes/ThemeContext'
import type {
  PublicCinemaActor,
  PublicCinemaMovieCard,
  PublicCinemaMovieDetail,
  PublicCinemaMoviePage,
  PublicCinemaOverview,
} from '@/types/media'

type CamoSection = 'media' | 'actors' | 'favorites' | 'history'
type CamoOrientation = 'portrait' | 'landscape'
type CamoSort = 'rating' | 'year' | 'newest' | 'title' | 'size'

const PUBLIC_FAVORITES_STORAGE_KEY = 'lmm.publicCinema.favorites.v1'
const PUBLIC_RECENT_STORAGE_KEY = 'lmm.publicCinema.recent.v1'
const DEMO_RECENT_STORAGE_KEY = 'lmm.publicCinema.demoRecent.v1'

function readStoredPublicCards(key: string): PublicCinemaMovieCard[] {
  try {
    const raw = window.localStorage.getItem(key)
    if (!raw) return []
    const parsed = JSON.parse(raw)
    return Array.isArray(parsed) ? parsed.filter((x): x is PublicCinemaMovieCard => Boolean(x && typeof x.id === 'number')) : []
  } catch {
    return []
  }
}

function writeStoredPublicCards(key: string, items: PublicCinemaMovieCard[]) {
  try {
    window.localStorage.setItem(key, JSON.stringify(items.slice(0, 60)))
  } catch { /* ignore storage quota */ }
}

function readStoredIds(key: string): number[] {
  try {
    const raw = window.localStorage.getItem(key)
    if (!raw) return []
    const parsed = JSON.parse(raw)
    return Array.isArray(parsed) ? parsed.filter((x): x is number => typeof x === 'number') : []
  } catch {
    return []
  }
}

function writeStoredIds(key: string, ids: number[]) {
  try {
    window.localStorage.setItem(key, JSON.stringify(ids.slice(0, 60)))
  } catch { /* ignore */ }
}

function detailToPublicCard(detail: PublicCinemaMovieDetail): PublicCinemaMovieCard {
  return {
    id: detail.id,
    title: detail.title,
    originalTitle: detail.originalTitle,
    releaseDate: detail.releaseDate,
    year: detail.year,
    durationSeconds: detail.durationSeconds,
    rating: detail.rating,
    resolutionLabel: detail.resolutionLabel,
    fileSizeBytes: detail.fileSizeBytes,
    genres: detail.genres,
    director: detail.director,
    hasCover: detail.hasCover,
    coverUrl: detail.coverUrl,
    fanartUrl: detail.fanartUrl,
    tmdbId: detail.tmdbId,
    playable: detail.mediaFiles.length > 0,
  }
}

interface DemoMovie {
  id: number
  title: string
  enTitle: string
  year: number
  rating: number
  runtimeMin: number
  resolution: '4K' | '1080P'
  sizeGb: number
  director: string
  cast: string[]
  tags: string[]
  favorite: boolean
  colors: [string, string, string]
  summary: string
}

type MovieSeed = [
  title: string,
  enTitle: string,
  year: number,
  rating: number,
  runtimeMin: number,
  resolution: '4K' | '1080P',
  sizeGb: number,
  director: string,
  cast: string[],
  tags: string[],
  favorite: boolean,
  summary: string,
]

const PALETTES: readonly [string, string, string][] = [
  ['#0f172a', '#1d4ed8', '#38bdf8'],
  ['#1c1917', '#9a3412', '#fb923c'],
  ['#064e3b', '#0d9488', '#5eead4'],
  ['#1e1b4b', '#4338ca', '#818cf8'],
  ['#052e16', '#15803d', '#4ade80'],
  ['#172554', '#0369a1', '#7dd3fc'],
  ['#3b0764', '#a21caf', '#f472b6'],
  ['#1e293b', '#0284c7', '#bae6fd'],
  ['#27272a', '#b91c1c', '#f87171'],
  ['#1f2937', '#b45309', '#fbbf24'],
  ['#0c4a6e', '#0891b2', '#67e8f9'],
  ['#312e81', '#6d28d9', '#c4b5fd'],
]

const MOVIE_SEEDS: readonly MovieSeed[] = [
  ['肖申克的救赎', 'The Shawshank Redemption', 1994, 9.7, 142, '4K', 24.6, '弗兰克·德拉邦特', ['蒂姆·罗宾斯', '摩根·弗里曼'], ['剧情', '高分经典'], true, '银行家安迪蒙冤入狱，在漫长铁窗岁月里凭借冷静与希望赢得自由与跨越数十年的友谊。'],
  ['霸王别姬', 'Farewell My Concubine', 1993, 9.6, 171, '4K', 26.4, '陈凯歌', ['张国荣', '张丰毅', '巩俐'], ['剧情', '华语精选', '高分经典'], true, '两位京剧名伶在半个世纪的时代风云里浮沉，戏梦人生交织成一段荡气回肠的绝唱。'],
  ['阿甘正传', 'Forrest Gump', 1994, 9.5, 142, '4K', 22.8, '罗伯特·泽米吉斯', ['汤姆·汉克斯', '罗宾·怀特'], ['剧情', '高分经典'], true, '单纯执着的阿甘一路奔跑，阴差阳错见证并参与了数十年间诸多历史瞬间。'],
  ['泰坦尼克号', 'Titanic', 1997, 9.5, 194, '4K', 31.2, '詹姆斯·卡梅隆', ['莱昂纳多·迪卡普里奥', '凯特·温斯莱特'], ['剧情', '冒险', '高分经典'], true, '豪华邮轮处女航之上，两个截然不同阶层的年轻人跨越偏见坠入爱河，共同面对冰海绝境。'],
  ['千与千寻', 'Spirited Away', 2001, 9.4, 125, '1080P', 11.4, '宫崎骏', ['柊瑠美', '入野自由'], ['动画', '奇幻', '高分经典'], true, '少女千寻随父母搬家途中误入神秘汤屋世界，在经历成长与考验后找回名字并救出父母。'],
  ['星际穿越', 'Interstellar', 2014, 9.4, 169, '4K', 29.8, '克里斯托弗·诺兰', ['马修·麦康纳', '安妮·海瑟薇'], ['科幻', '冒险', '高分经典'], true, '近未来地球农作物持续枯萎，前宇航员库珀穿越土星附近的虫洞，在浩瀚星海中为人类寻找新家园。'],
  ['盗梦空间', 'Inception', 2010, 9.4, 148, '4K', 25.3, '克里斯托弗·诺兰', ['莱昂纳多·迪卡普里奥', '约瑟夫·高登-莱维特'], ['科幻', '悬疑', '动作'], true, '造梦师团队潜入目标的多层潜意识梦境，试图在时间层层放大的梦境迷宫中完成高风险任务。'],
  ['楚门的世界', 'The Truman Show', 1998, 9.4, 103, '4K', 16.5, '彼得·威尔', ['金·凯瑞', '劳拉·琳妮'], ['剧情', '科幻'], true, '楚门生活在一座看似宁静完美的海岛小镇，却在细微异常中察觉周围的一切竟是一场全球直播。'],
  ['辛德勒的名单', "Schindler's List", 1993, 9.5, 195, '4K', 28.9, '史蒂文·斯皮尔伯格', ['连姆·尼森', '本·金斯利'], ['剧情', '战争', '传记'], false, '二战期间，德国商人辛德勒散尽家财拟下救命名单，保护上千名犹太工人免遭屠戮。'],
  ['美丽人生', 'Life Is Beautiful', 1997, 9.5, 116, '1080P', 10.6, '罗伯托·贝尼尼', ['罗伯托·贝尼尼', '尼可莱塔·布拉斯基'], ['剧情', '喜剧', '战争'], false, '战火吞噬平静生活，幽默乐观的父亲在集中营里为儿子编织了一场温暖的积分游戏。'],
  ['海上钢琴师', 'The Legend of 1900', 1998, 9.3, 165, '4K', 21.7, '朱塞佩·托纳多雷', ['蒂姆·罗斯', '普路特·泰勒·文斯'], ['剧情', '高分经典'], false, '生于远洋客轮的天才钢琴师一生未曾踏上陆地，用八十八个琴键奏响广阔无垠的世界。'],
  ['三傻大闹宝莱坞', '3 Idiots', 2009, 9.2, 171, '1080P', 14.2, '拉吉库马尔·希拉尼', ['阿米尔·汗', '马德哈万'], ['喜剧', '剧情'], false, '三名工学院好友在严苛的教育体制下追寻真正热爱，用笑声与勇气改写彼此人生。'],
  ['机器人总动员', 'WALL·E', 2008, 9.3, 98, '4K', 17.4, '安德鲁·斯坦顿', ['本·贝尔特', '艾丽莎·奈特'], ['动画', '科幻'], true, '地球荒废数百年后，孤独清理垃圾的小机器人瓦力遇见探测飞船伊娃，踏上星际归途。'],
  ['放牛班的春天', 'The Chorus', 2004, 9.3, 97, '1080P', 9.2, '克里斯托夫·巴拉蒂', ['热拉尔·朱尼奥', '让-巴蒂斯特·莫尼耶'], ['剧情', '高分经典'], false, '怀才不遇的音乐教师走进严厉的寄宿学校，用合唱团的歌声融化顽皮少年心中的坚冰。'],
  ['无间道', 'Infernal Affairs', 2002, 9.3, 101, '4K', 18.4, '刘伟强', ['刘德华', '梁朝伟', '黄秋生'], ['犯罪', '悬疑', '华语精选'], true, '警队与黑帮互派卧底长达十年，身份随时可能败露的猫鼠博弈将两人推向命运悬崖。'],
  ['疯狂动物城', 'Zootopia', 2016, 9.2, 109, '4K', 19.6, '拜伦·霍华德', ['金妮弗·古德温', '杰森·贝特曼'], ['动画', '喜剧', '冒险'], false, '怀揣警察梦的兔子朱迪与机敏狐狸尼克联手追查动物失踪奇案，打破城市中的偏见壁垒。'],
  ['寻梦环游记', 'Coco', 2017, 9.1, 105, '4K', 18.9, '李·昂克里奇', ['安东尼·冈萨雷斯', '盖尔·加西亚·贝纳尔'], ['动画', '奇幻', '剧情'], false, '热爱音乐的男孩米格意外踏入绚丽亡灵世界，揭开家族往事并懂得爱与铭记的意义。'],
  ['大话西游之大圣娶亲', 'A Chinese Odyssey Part Two', 1995, 9.2, 95, '1080P', 8.9, '刘镇伟', ['周星驰', '朱茵', '吴孟达'], ['喜剧', '奇幻', '华语精选'], false, '至尊宝穿越五百年只为救回所爱，却在命运玩笑中戴上金箍，体会爱而不得的宿命。'],
  ['教父', 'The Godfather', 1972, 9.3, 175, '4K', 29.4, '弗朗西斯·福特·科波拉', ['马龙·白兰度', '阿尔·帕西诺'], ['犯罪', '剧情', '高分经典'], false, '柯里昂家族在风起云涌的黑帮江湖里权力更迭，小儿子迈克逐步走上掌门人之路。'],
  ['教父2', 'The Godfather Part II', 1974, 9.3, 202, '4K', 32.1, '弗朗西斯·福特·科波拉', ['阿尔·帕西诺', '罗伯特·德尼罗'], ['犯罪', '剧情'], false, '双线并进描绘老教父早年发迹史与迈克执掌家族帝国后的孤寂与冷峻抉择。'],
  ['当幸福来敲门', 'The Pursuit of Happyness', 2006, 9.2, 117, '4K', 19.1, '加布里埃莱·穆奇诺', ['威尔·史密斯', '贾登·史密斯'], ['剧情', '传记'], false, '陷入贫困的单亲父亲带着年幼儿子辗转奔波，以永不言弃的韧劲叩开人生转机。'],
  ['触不可及', 'The Intouchables', 2011, 9.3, 112, '1080P', 10.4, '奥利维埃·纳卡什', ['弗朗索瓦·克鲁塞', '奥玛·希'], ['喜剧', '剧情', '传记'], false, '高位截瘫的富豪雇佣率真幽默的街头青年作看护，两个世界的人结下真挚动人的友情。'],
  ['蝙蝠侠：黑暗骑士', 'The Dark Knight', 2008, 9.2, 152, '4K', 27.6, '克里斯托弗·诺兰', ['克里斯蒂安·贝尔', '希斯·莱杰'], ['动作', '犯罪', '科幻'], true, '哥谭市迎来疯狂诡谲的小丑，蝙蝠侠在秩序与混乱的极限博弈中被迫做出艰难牺牲。'],
  ['控方证人', 'Witness for the Prosecution', 1957, 9.6, 116, '1080P', 9.8, '比利·怀尔德', ['泰隆·鲍华', '玛琳·黛德丽'], ['悬疑', '犯罪', '高分经典'], false, '重病初愈的资深大律师接手一桩离奇谋杀案，法庭之上层层反转直到最后一刻。'],
  ['十二怒汉', '12 Angry Men', 1957, 9.4, 96, '1080P', 8.5, '西德尼·吕美特', ['亨利·方达', '马丁·鲍尔萨姆'], ['剧情', '悬疑'], false, '一间闷热的陪审团讨论室里，八号陪审员用冷静推理逐步瓦解十一人看似铁板的偏见。'],
  ['龙猫', 'My Neighbor Totoro', 1988, 9.2, 86, '1080P', 8.4, '宫崎骏', ['日高法子', '坂本千夏'], ['动画', '奇幻'], false, '搬到乡间老屋的姐妹俩在郁郁葱葱的森林里遇见温和软萌的大龙猫，度过治愈盛夏。'],
  ['幽灵公主', 'Princess Mononoke', 1997, 8.9, 134, '1080P', 12.1, '宫崎骏', ['松田洋治', '石田百合子'], ['动画', '冒险', '奇幻'], false, '身负诅咒的少年踏上西行之路，在人类铁厂与森林神兽的激烈冲突间寻找共存之道。'],
  ['哈尔的移动城堡', "Howl's Moving Castle", 2004, 9.1, 119, '1080P', 11.2, '宫崎骏', ['倍赏千惠子', '木村拓哉'], ['动画', '奇幻'], false, '被施魔法变成老太婆的少女苏菲住进神秘魔法师的移动城堡，彼此治愈并走出阴霾。'],
  ['飞屋环游记', 'Up', 2009, 9.1, 96, '4K', 16.8, '彼特·道格特', ['爱德华·阿斯纳', '乔丹·长井'], ['动画', '冒险', '喜剧'], false, '老爷爷用成千上万只气球将老屋送上云端，带着热心童子军向南美仙境瀑布启航。'],
  ['心灵奇旅', 'Soul', 2020, 8.7, 100, '4K', 17.5, '彼特·道格特', ['杰米·福克斯', '蒂娜·菲'], ['动画', '喜剧', '奇幻'], false, '怀揣爵士梦的中学音乐老师意外跌入灵魂世界，重新发现日常微光与活在当下的火花。'],
  ['指环王：护戒使者', 'The Fellowship of the Ring', 2001, 9.1, 178, '4K', 33.4, '彼得·杰克逊', ['伊利亚·伍德', '伊恩·麦克莱恩'], ['奇幻', '冒险', '动作'], false, '霍比特人佛罗多临危受命，与八位伙伴组成护戒同盟踏上销毁至尊魔戒的史诗征途。'],
  ['指环王：双塔奇兵', 'The Two Towers', 2002, 9.2, 179, '4K', 33.8, '彼得·杰克逊', ['伊利亚·伍德', '维果·莫腾森'], ['奇幻', '冒险', '战争'], false, '护戒小队分头行动，圣盔谷暴雨夜战一触即发，中土世界迎来生死存亡之战。'],
  ['指环王：王者无敌', 'The Return of the King', 2003, 9.3, 201, '4K', 36.2, '彼得·杰克逊', ['伊利亚·伍德', '维果·莫腾森'], ['奇幻', '冒险', '高分经典'], true, '中土决战在刚铎城下打响，佛罗多抵达末日火山边缘，护戒征程迎来壮丽终章。'],
  ['黑客帝国', 'The Matrix', 1999, 9.1, 136, '4K', 24.1, '拉娜·沃卓斯基', ['基努·里维斯', '劳伦斯·菲什伯恩'], ['科幻', '动作'], false, '程序员尼奥服下红色药丸从虚拟母体中苏醒，踏上对抗机器帝国与探寻真实的觉醒之路。'],
  ['阿凡达', 'Avatar', 2009, 8.8, 162, '4K', 28.5, '詹姆斯·卡梅隆', ['萨姆·沃辛顿', '佐伊·索尔达娜'], ['科幻', '冒险', '动作'], false, '前海军陆战队员通过阿凡达化身深入瑰丽潘多拉星球，最终站到守护纳美家园一边。'],
  ['火星救援', 'The Martian', 2015, 8.5, 144, '4K', 23.2, '雷德利·斯科特', ['马特·达蒙', '杰西卡·查斯坦'], ['科幻', '冒险'], false, '宇航员马克因沙尘暴独自滞留火星，靠硬核植物学与乐观精神在红色星球自救求生。'],
  ['流浪地球2', 'The Wandering Earth II', 2023, 8.3, 173, '4K', 29.5, '郭帆', ['吴京', '刘德华', '李雪健'], ['科幻', '华语精选', '冒险'], false, '太阳危机迫近，人类启动移山计划与数字生命之争，在太空电梯与月球危机中守望家园。'],
  ['沙丘', 'Dune', 2021, 7.8, 155, '4K', 26.8, '丹尼斯·维伦纽瓦', ['提莫西·查拉梅', '丽贝卡·弗格森'], ['科幻', '冒险'], false, '厄崔迪家族奉命接管香料星球厄拉科斯，年轻继承人保罗在沙漠危机中走向命运转折。'],
  ['沙丘2', 'Dune: Part Two', 2024, 8.2, 166, '4K', 28.9, '丹尼斯·维伦纽瓦', ['提莫西·查拉梅', '赞达亚'], ['科幻', '动作', '冒险'], false, '保罗融入弗雷曼人阵营驾驭沙虫，在广袤黄沙间联合起义向帝国权力核心发起反击。'],
  ['奥本海默', 'Oppenheimer', 2023, 8.8, 180, '4K', 30.4, '克里斯托弗·诺兰', ['基里安·墨菲', '小罗伯特·唐尼'], ['传记', '剧情'], false, '理论物理学家奥本海默主持曼哈顿计划，在改变历史进程的同时直面良知与政治风暴。'],
  ['绿皮书', 'Green Book', 2018, 8.9, 130, '4K', 21.4, '彼得·法雷里', ['维果·莫腾森', '马赫沙拉·阿里'], ['剧情', '喜剧', '传记'], false, '性格迥异的白人司机与黑人钢琴家结伴南下巡演，一路碰撞化作跨越偏见的温暖默契。'],
  ['我不是药神', 'Dying to Survive', 2018, 9.0, 117, '4K', 18.2, '文牧野', ['徐峥', '王传君', '周一围'], ['剧情', '喜剧', '华语精选'], true, '平凡小店老板因代购平价救命药卷入现实漩涡，在利益与良知之间完成自我救赎。'],
  ['让子弹飞', 'Let the Bullets Fly', 2010, 9.0, 132, '4K', 20.6, '姜文', ['姜文', '葛优', '周润发'], ['喜剧', '动作', '华语精选'], false, '北洋年间悍匪张牧之化身县长空降鹅城，与当地恶霸展开一场机锋犀利的智勇对决。'],
  ['活着', 'To Live', 1994, 9.3, 132, '1080P', 11.8, '张艺谋', ['葛优', '巩俐'], ['剧情', '华语精选'], false, '富家少爷福贵历经时代变迁与家庭离散，在跌宕岁月里用最朴素的韧性守住生活微光。'],
  ['饮食男女', 'Eat Drink Man Woman', 1994, 9.2, 124, '1080P', 10.9, '李安', ['郎雄', '杨贵媚', '吴倩莲'], ['剧情', '华语精选'], false, '台北老厨师每逢周日为三个女儿烹制满桌佳肴，在烟火人间里道出亲情与代际心声。'],
  ['少年派的奇幻漂流', 'Life of Pi', 2012, 9.1, 127, '4K', 22.1, '李安', ['苏拉·沙玛', '伊尔凡·可汗'], ['冒险', '奇幻', '剧情'], false, '海难之后，印度少年派与孟加拉虎在太平洋小舟上漂流二百余日，见证绚丽与残酷。'],
  ['摔跤吧！爸爸', 'Dangal', 2016, 9.0, 161, '1080P', 13.6, '涅提·蒂瓦里', ['阿米尔·汗', '法缇玛·萨那·纱卡'], ['剧情', '传记'], false, '曾获摔跤冠军的父亲打破乡村偏见，将两个女儿一路训练站上国际赛场最高领奖台。'],
  ['看不见的客人', 'The Invisible Guest', 2016, 8.8, 106, '1080P', 9.6, '奥里奥尔·保罗', ['马里奥·卡萨斯', '阿娜·瓦格纳'], ['悬疑', '犯罪'], false, '身陷密室命案的企业家与金牌辩护律师在三小时内层层复盘，真相在最后时刻彻底逆转。'],
  ['致命魔术', 'The Prestige', 2006, 8.9, 130, '4K', 21.9, '克里斯托弗·诺兰', ['休·杰克曼', '克里斯蒂安·贝尔'], ['悬疑', '科幻', '剧情'], false, '维多利亚时代两位魔术师由挚友反目成仇，为追求极致舞台奇迹走上偏执不归路。'],
  ['禁闭岛', 'Shutter Island', 2010, 8.9, 138, '4K', 23.5, '马丁·斯科塞斯', ['莱昂纳多·迪卡普里奥', '马克·鲁法洛'], ['悬疑', '剧情'], false, '联邦警官登岛调查精神病院女囚失踪案，暴雨封岛之下却逐渐怀疑起自己的记忆。'],
  ['拯救大兵瑞恩', 'Saving Private Ryan', 1998, 9.1, 169, '4K', 28.4, '史蒂文·斯皮尔伯格', ['汤姆·汉克斯', '马特·达蒙'], ['战争', '剧情', '动作'], false, '诺曼底登陆后，一支八人小队深入敌后，奉命寻找家中唯一幸存的伞兵瑞恩。'],
  ['血战钢锯岭', 'Hacksaw Ridge', 2016, 8.7, 139, '4K', 24.3, '梅尔·吉布森', ['安德鲁·加菲尔德', '萨姆·沃辛顿'], ['战争', '传记', '剧情'], false, '坚持不持武器的军医多斯在冲绳惨烈峭壁阵地上赤手空拳救回七十五名战友。'],
  ['地球脉动', 'Planet Earth', 2006, 9.7, 550, '4K', 34.2, '艾雷斯泰·法瑟吉尔', ['大卫·爱登堡'], ['纪录片', '高分经典'], true, '横跨全球极地、深海、雨林与高山，以震撼航拍与长焦镜头记录地球生生不息的自然奇观。'],
  ['地球脉动 第二季', 'Planet Earth II', 2016, 9.8, 300, '4K', 32.8, '大卫·爱登堡', ['大卫·爱登堡'], ['纪录片', '高分经典'], false, '贴地跟拍岛屿、草原、沙漠与城市中的野生生灵，展现生命适应环境的惊人智慧。'],
  ['蓝色星球 第二季', 'Blue Planet II', 2017, 9.8, 350, '4K', 35.6, '詹姆斯·霍尼伯内', ['大卫·爱登堡'], ['纪录片', '高分经典'], false, '深入万米深海与珊瑚礁秘境，揭开占地球表面七成的蔚蓝海洋鲜为人知的奇观。'],
  ['航拍中国', 'Aerial China', 2017, 9.2, 300, '4K', 27.4, '余乐', ['李龙滨'], ['纪录片', '华语精选'], false, '全程高空俯瞰视角，带领观众飞越壮美山河，领略不同地域的四季变迁与人文风貌。'],
  ['河西走廊', 'Hexi Corridor', 2015, 9.7, 500, '1080P', 24.8, '赵启辰', ['吕树廷'], ['纪录片', '华语精选'], false, '以宏阔历史叙事与情景再现，回望丝绸之路咽喉河西走廊两千年的文明交汇。'],
  ['舌尖上的中国', 'A Bite of China', 2012, 9.4, 350, '1080P', 18.6, '陈晓卿', ['李立宏'], ['纪录片', '华语精选'], false, '走遍大江南北记录食材采集、时令转化与家常手艺，在一蔬一饭里品读中国人情。'],
  ['徒手攀岩', 'Free Solo', 2018, 8.9, 100, '4K', 16.2, '金国威', ['亚历克斯·霍诺德'], ['纪录片', '冒险'], false, '跟拍攀岩家亚历克斯历时数年准备，无保护绳挑战九百米垂直花岗岩酋长岩的全过程。'],
  ['海洋', 'Oceans', 2009, 9.1, 104, '1080P', 10.3, '雅克·贝汉', ['皮尔斯·布鲁斯南'], ['纪录片'], false, '历时五年跨越五大洲，以诗意镜头描绘深海巨鲸、迁徙鱼群与风浪中的生命律动。'],
]

export const CAMOUFLAGE_DEMO_MOVIES: readonly DemoMovie[] = MOVIE_SEEDS.map((seed, idx) => ({
  id: idx + 1,
  title: seed[0],
  enTitle: seed[1],
  year: seed[2],
  rating: seed[3],
  runtimeMin: seed[4],
  resolution: seed[5],
  sizeGb: seed[6],
  director: seed[7],
  cast: seed[8],
  tags: seed[9],
  favorite: seed[10],
  colors: PALETTES[idx % PALETTES.length],
  summary: seed[11],
}))

interface DemoPerson {
  name: string
  role: string
  count: number
  colors: [string, string, string]
}

const DEMO_PEOPLE: readonly DemoPerson[] = (() => {
  const map = new Map<string, { role: string; count: number; idx: number }>()
  CAMOUFLAGE_DEMO_MOVIES.forEach((m, idx) => {
    const dir = map.get(m.director)
    if (dir) dir.count += 1
    else map.set(m.director, { role: '导演', count: 1, idx })
    for (const actor of m.cast) {
      const existing = map.get(actor)
      if (existing) existing.count += 1
      else map.set(actor, { role: '演员', count: 1, idx: idx + 3 })
    }
  })
  return [...map.entries()]
    .sort((a, b) => b[1].count - a[1].count || a[0].localeCompare(b[0], 'zh-CN'))
    .slice(0, 36)
    .map(([name, info]) => ({
      name,
      role: info.role,
      count: info.count,
      colors: PALETTES[info.idx % PALETTES.length],
    }))
})()

const DEMO_TAGS: readonly { name: string; count: number }[] = (() => {
  const counts = new Map<string, number>()
  for (const m of CAMOUFLAGE_DEMO_MOVIES) {
    for (const t of m.tags) counts.set(t, (counts.get(t) ?? 0) + 1)
  }
  return [...counts.entries()]
    .sort((a, b) => b[1] - a[1])
    .map(([name, count]) => ({ name, count }))
})()

function readInitialOrientation(): CamoOrientation {
  try {
    const raw = window.localStorage.getItem('lmm.movieWallDisplay')
    if (raw) {
      const parsed = JSON.parse(raw) as { posterOrientation?: string }
      if (parsed.posterOrientation === 'landscape') return 'landscape'
      if (parsed.posterOrientation === 'portrait') return 'portrait'
    }
  } catch { /* ignore */ }
  return 'portrait'
}

function formatBytes(bytes: number): string {
  if (!bytes || bytes <= 0) return ''
  return bytes >= 1024 * 1024 * 1024
    ? formatByteSize(bytes, { empty: '', decimals: 1 })
    : `${Math.max(1, Math.round(bytes / (1024 * 1024)))} MB`
}

function formatDurationMin(seconds: number): string {
  return formatDurationMinutes(seconds, '')
}

function paletteForId(id: number): [string, string, string] {
  return PALETTES[Math.abs(id) % PALETTES.length]
}

function DemoPosterSvg({
  movie,
  orientation,
}: {
  movie: DemoMovie
  orientation: CamoOrientation
}) {
  const portrait = orientation === 'portrait'
  const w = portrait ? 200 : 300
  const h = portrait ? 300 : 200
  const gradId = `lmm-camo-${movie.id}-${portrait ? 'p' : 'l'}`
  return (
    <Box
      component="svg"
      viewBox={`0 0 ${w} ${h}`}
      role="img"
      aria-label={movie.title}
      sx={{ width: '100%', display: 'block', aspectRatio: portrait ? '2 / 3' : '3 / 2' }}
    >
      <defs>
        <linearGradient id={gradId} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" stopColor={movie.colors[0]} />
          <stop offset="56%" stopColor={movie.colors[1]} />
          <stop offset="100%" stopColor={movie.colors[2]} />
        </linearGradient>
      </defs>
      <rect width={w} height={h} fill={`url(#${gradId})`} />
      <circle cx={portrait ? 168 : 254} cy={portrait ? 48 : 38} r={portrait ? 54 : 58} fill="rgba(255,255,255,0.08)" />
      <circle cx={portrait ? 28 : 42} cy={portrait ? 268 : 178} r={portrait ? 64 : 70} fill="rgba(0,0,0,0.22)" />
      <rect x="0" y={portrait ? 186 : 112} width={w} height={portrait ? 114 : 88} fill="rgba(0,0,0,0.26)" />
      <rect x="12" y="12" width={movie.resolution === '4K' ? 34 : 50} height="20" rx="6" fill="rgba(15,23,42,0.58)" />
      <text x={movie.resolution === '4K' ? 29 : 37} y="26" textAnchor="middle" fill="#ffffff" fontSize="11" fontWeight="700">
        {movie.resolution}
      </text>
      <rect x={w - 58} y="12" width="46" height="20" rx="6" fill="rgba(245,158,11,0.92)" />
      <text x={w - 35} y="26" textAnchor="middle" fill="#111827" fontSize="11" fontWeight="800">
        ★ {movie.rating.toFixed(1)}
      </text>
      <text x="14" y={portrait ? 244 : 154} fill="#ffffff" fontSize={portrait ? 18 : 20} fontWeight="800">
        {movie.title.length > 9 ? `${movie.title.slice(0, 9)}…` : movie.title}
      </text>
      <text x="14" y={portrait ? 266 : 176} fill="rgba(255,255,255,0.78)" fontSize="11.5" fontWeight="600">
        {movie.enTitle.length > (portrait ? 22 : 30) ? `${movie.enTitle.slice(0, portrait ? 21 : 29)}…` : movie.enTitle}
      </text>
      <text x="14" y={portrait ? 285 : 191} fill="rgba(255,255,255,0.62)" fontSize="10.5" fontWeight="600">
        {movie.year} · {movie.director}
      </text>
    </Box>
  )
}

function PublicPosterImage({
  movie,
  orientation,
}: {
  movie: PublicCinemaMovieCard
  orientation: CamoOrientation
}) {
  const [failed, setFailed] = useState(false)
  const portrait = orientation === 'portrait'
  const rawUrl = portrait ? movie.coverUrl : (movie.fanartUrl || movie.coverUrl)
  const imgUrl = !failed && rawUrl ? bridge.resolvePublicCinemaUrl(rawUrl) : ''
  const colors = paletteForId(movie.id)

  return (
    <Box
      sx={{
        position: 'relative',
        width: '100%',
        aspectRatio: portrait ? '2 / 3' : '3 / 2',
        overflow: 'hidden',
        background: `linear-gradient(135deg, ${colors[0]} 0%, ${colors[1]} 58%, ${colors[2]} 100%)`,
      }}
    >
      {imgUrl ? (
        <Box
          component="img"
          src={imgUrl}
          alt={movie.title}
          loading="lazy"
          onError={() => setFailed(true)}
          sx={{ width: '100%', height: '100%', objectFit: 'cover', display: 'block' }}
        />
      ) : (
        <Box sx={{ position: 'absolute', inset: 0, display: 'flex', flexDirection: 'column', justifyContent: 'flex-end', p: 1.5, background: 'linear-gradient(180deg, transparent 20%, rgba(0,0,0,0.45) 100%)' }}>
          <Typography variant="subtitle1" sx={{ color: '#fff', fontWeight: 800, lineHeight: 1.25, display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical', overflow: 'hidden' }}>
            {movie.title}
          </Typography>
          {movie.originalTitle && movie.originalTitle !== movie.title && (
            <Typography variant="caption" noWrap sx={{ color: 'rgba(255,255,255,0.75)', mt: 0.25 }}>
              {movie.originalTitle}
            </Typography>
          )}
        </Box>
      )}
      {movie.resolutionLabel && (
        <Box
          sx={{
            position: 'absolute',
            top: 8,
            left: 8,
            px: 0.75,
            py: 0.2,
            borderRadius: 1,
            bgcolor: 'rgba(15,23,42,0.68)',
            color: '#fff',
            fontSize: '0.68rem',
            fontWeight: 700,
            backdropFilter: 'blur(4px)',
          }}
        >
          {movie.resolutionLabel}
        </Box>
      )}
      {movie.rating > 0 && (
        <Box
          sx={{
            position: 'absolute',
            top: 8,
            right: 8,
            px: 0.75,
            py: 0.2,
            borderRadius: 1,
            bgcolor: 'rgba(245,158,11,0.92)',
            color: '#111827',
            fontSize: '0.68rem',
            fontWeight: 800,
          }}
        >
          ★ {movie.rating.toFixed(1)}
        </Box>
      )}
    </Box>
  )
}

function PublicActorAvatar({ actor }: { actor: PublicCinemaActor }) {
  const [failed, setFailed] = useState(false)
  const imgUrl = !failed && actor.avatarUrl ? bridge.resolvePublicCinemaUrl(actor.avatarUrl) : ''
  const colors = paletteForId(actor.id)
  return (
    <Box
      sx={{
        aspectRatio: '4 / 5',
        display: 'grid',
        placeItems: 'center',
        position: 'relative',
        overflow: 'hidden',
        background: `linear-gradient(145deg, ${colors[0]} 0%, ${colors[1]} 65%, ${colors[2]} 100%)`,
      }}
    >
      {imgUrl ? (
        <Box
          component="img"
          src={imgUrl}
          alt={actor.name}
          loading="lazy"
          onError={() => setFailed(true)}
          sx={{ width: '100%', height: '100%', objectFit: 'cover', objectPosition: 'center top', display: 'block' }}
        />
      ) : (
        <Typography sx={{ fontSize: '2.4rem', fontWeight: 800, color: 'rgba(255,255,255,0.9)', userSelect: 'none' }}>
          {actor.name.slice(0, 1)}
        </Typography>
      )}
      <Box
        sx={{
          position: 'absolute',
          inset: 'auto 0 0 0',
          px: 1.25,
          py: 0.95,
          background: 'linear-gradient(180deg, transparent 0%, rgba(0,0,0,0.78) 100%)',
          color: '#fff',
        }}
      >
        <Typography variant="body2" noWrap sx={{ fontWeight: 700, fontSize: '0.84rem' }}>{actor.name}</Typography>
        <Typography variant="caption" sx={{ color: 'rgba(255,255,255,0.8)', display: 'block' }}>
          {actor.movieCount} 部作品
        </Typography>
      </Box>
    </Box>
  )
}

export default function CamouflageWorkspace({
  status,
  onUnlocked,
}: {
  status: AccessLockStatus
  onUnlocked: (remembered: boolean, result: AccessLockResult) => void
}) {
  const theme = useTheme()
  const { mode, setMode } = useColorMode()
  const isMobile = useMediaQuery(theme.breakpoints.down('md'))
  const mainRef = useRef<HTMLDivElement | null>(null)
  const gridContainerRef = useRef<HTMLDivElement | null>(null)

  // Dynamic column count via ResizeObserver so every full page fills complete rows with zero partial tail.
  const [gridWidth, setGridWidth] = useState<number>(() =>
    typeof window !== 'undefined' ? Math.max(320, window.innerWidth - 260) : 1200,
  )
  const [orientation, setOrientation] = useState<CamoOrientation>(readInitialOrientation)

  useEffect(() => {
    const node = gridContainerRef.current ?? mainRef.current
    if (!node) return
    const measure = () => {
      const next = Math.floor(node.clientWidth)
      if (next > 0) setGridWidth(next)
    }
    measure()
    if (typeof ResizeObserver === 'undefined') {
      window.addEventListener('resize', measure)
      return () => window.removeEventListener('resize', measure)
    }
    const observer = new ResizeObserver(() => measure())
    observer.observe(node)
    return () => observer.disconnect()
  }, [isMobile])

  const { columns, pageSize } = useMemo(() => {
    const gap = 14
    if (isMobile) {
      const cols = orientation === 'portrait' ? 2 : 1
      return { columns: cols, pageSize: cols * (orientation === 'portrait' ? 6 : 5) }
    }
    const minCardWidth = orientation === 'portrait' ? 185 : 290
    const cols = Math.max(orientation === 'portrait' ? 2 : 1, Math.floor((gridWidth + gap) / (minCardWidth + gap)))
    const rows = orientation === 'portrait' ? 3 : 4
    return { columns: cols, pageSize: cols * rows }
  }, [gridWidth, isMobile, orientation])

  const cardGridSx = useMemo(() => ({
    display: 'grid',
    gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`,
    gap: 1.75,
  }), [columns])

  // Real Public Cinema Space state (active automatically when enabled public library has movies)
  const [publicOverview, setPublicOverview] = useState<PublicCinemaOverview | null>(null)
  const [publicProbeDone, setPublicProbeDone] = useState(!status.hasPublicCinemaLibrary)
  const realPublicMode = Boolean(publicOverview?.hasPublicLibrary && publicOverview.movieCount > 0)

  const [section, setSection] = useState<CamoSection>('media')
  const [mobileDrawerOpen, setMobileDrawerOpen] = useState(false)
  const [searchQuery, setSearchQuery] = useState('')
  const [activeTag, setActiveTag] = useState('')
  const [activeActor, setActiveActor] = useState('')
  const [activeActorId, setActiveActorId] = useState<number | null>(null)
  const [activeLibraryId, setActiveLibraryId] = useState<number | 'all'>('all')
  const [resolutionFilter, setResolutionFilter] = useState<'all' | '4K' | '1080P' | '720P'>('all')
  const [sortBy, setSortBy] = useState<CamoSort>('rating')
  const [page, setPage] = useState(1)

  // Real public space data
  const [publicPageData, setPublicPageData] = useState<PublicCinemaMoviePage | null>(null)
  const [publicLoading, setPublicLoading] = useState(false)
  const [publicActors, setPublicActors] = useState<PublicCinemaActor[]>([])
  const [publicFavorites, setPublicFavorites] = useState<PublicCinemaMovieCard[]>(() => readStoredPublicCards(PUBLIC_FAVORITES_STORAGE_KEY))
  const [publicRecent, setPublicRecent] = useState<PublicCinemaMovieCard[]>(() => readStoredPublicCards(PUBLIC_RECENT_STORAGE_KEY))
  const [demoRecentIds, setDemoRecentIds] = useState<number[]>(() => readStoredIds(DEMO_RECENT_STORAGE_KEY))
  const [selectedPublicMovieId, setSelectedPublicMovieId] = useState<number | null>(null)
  const [selectedPublicDetail, setSelectedPublicDetail] = useState<PublicCinemaMovieDetail | null>(null)
  const [detailLoading, setDetailLoading] = useState(false)
  const [selectedPlayFileId, setSelectedPlayFileId] = useState<number | undefined>(undefined)
  const [playerOpen, setPlayerOpen] = useState(false)
  const [stillPreviewUrl, setStillPreviewUrl] = useState<string>('')

  const togglePublicFavorite = (detail: PublicCinemaMovieDetail) => {
    setPublicFavorites(prev => {
      const exists = prev.some(item => item.id === detail.id)
      const next = exists ? prev.filter(item => item.id !== detail.id) : [detailToPublicCard(detail), ...prev]
      writeStoredPublicCards(PUBLIC_FAVORITES_STORAGE_KEY, next)
      return next
    })
  }

  const recordPublicRecent = (detail: PublicCinemaMovieDetail) => {
    setPublicRecent(prev => {
      const next = [detailToPublicCard(detail), ...prev.filter(item => item.id !== detail.id)].slice(0, 48)
      writeStoredPublicCards(PUBLIC_RECENT_STORAGE_KEY, next)
      return next
    })
  }

  const recordDemoRecent = (movieId: number) => {
    setDemoRecentIds(prev => {
      const next = [movieId, ...prev.filter(id => id !== movieId)].slice(0, 48)
      writeStoredIds(DEMO_RECENT_STORAGE_KEY, next)
      return next
    })
  }

  // Demo fallback selection
  const [selectedDemoMovie, setSelectedDemoMovie] = useState<DemoMovie | null>(null)
  const [playFailed, setPlayFailed] = useState(false)

  // Hidden unlock dialog triggered by 3 rapid clicks on top-left BrandMark within 2 seconds
  const clickTimesRef = useRef<number[]>([])
  const [unlockOpen, setUnlockOpen] = useState(false)
  const [password, setPassword] = useState('')
  const [remember, setRemember] = useState(false)
  const [forgot, setForgot] = useState(false)
  const [answer, setAnswer] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [unlockError, setUnlockError] = useState('')

  // Probe public cinema overview on mount when server indicates a public library exists
  useEffect(() => {
    if (!status.hasPublicCinemaLibrary) {
      setPublicOverview(null)
      setPublicProbeDone(true)
      return
    }
    const controller = new AbortController()
    bridge.publicCinemaOverview(controller.signal)
      .then(ov => {
        if (!controller.signal.aborted) {
          setPublicOverview(ov)
          setPublicProbeDone(true)
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setPublicOverview(null)
          setPublicProbeDone(true)
        }
      })
    return () => controller.abort()
  }, [status.hasPublicCinemaLibrary])

  // Fetch real public movies whenever filter / page / dynamic pageSize changes
  useEffect(() => {
    if (!realPublicMode) return
    if (section !== 'media') return
    const controller = new AbortController()
    setPublicLoading(true)
    const apiSort = sortBy === 'size' ? 'duration' : sortBy
    bridge.publicCinemaMovies({
      query: searchQuery || undefined,
      genre: activeTag || undefined,
      actorId: activeActorId ?? undefined,
      libraryId: activeLibraryId === 'all' ? undefined : activeLibraryId,
      resolution: resolutionFilter === 'all' ? undefined : resolutionFilter,
      sort: apiSort,
      page,
      pageSize,
    }, controller.signal)
      .then(data => {
        if (!controller.signal.aborted) setPublicPageData(data)
      })
      .catch(() => undefined)
      .finally(() => {
        if (!controller.signal.aborted) setPublicLoading(false)
      })
    return () => controller.abort()
  }, [realPublicMode, section, searchQuery, activeTag, activeActorId, activeLibraryId, resolutionFilter, sortBy, page, pageSize])

  // Fetch real public actors on demand
  useEffect(() => {
    if (!realPublicMode) return
    if (section !== 'actors') return
    const controller = new AbortController()
    bridge.publicCinemaActors(searchQuery || undefined, controller.signal)
      .then(items => { if (!controller.signal.aborted) setPublicActors(items) })
      .catch(() => undefined)
    return () => controller.abort()
  }, [realPublicMode, section, searchQuery])

  // Fetch real public movie detail when selected
  useEffect(() => {
    if (!realPublicMode || !selectedPublicMovieId) {
      setSelectedPublicDetail(null)
      return
    }
    const controller = new AbortController()
    setDetailLoading(true)
    bridge.publicCinemaMovie(selectedPublicMovieId, controller.signal)
      .then(detail => {
        if (!controller.signal.aborted) {
          setSelectedPublicDetail(detail)
          setSelectedPlayFileId(detail.mediaFiles[0]?.id)
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) setSelectedPublicDetail(null)
      })
      .finally(() => {
        if (!controller.signal.aborted) setDetailLoading(false)
      })
    return () => controller.abort()
  }, [realPublicMode, selectedPublicMovieId])

  const scrollMainTop = () => {
    if (mainRef.current) mainRef.current.scrollTo({ top: 0, behavior: 'smooth' })
    else window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  const handleBrandClick = () => {
    const now = Date.now()
    const recent = clickTimesRef.current.filter(ts => now - ts <= 2000)
    recent.push(now)
    clickTimesRef.current = recent
    if (recent.length >= 3) {
      clickTimesRef.current = []
      setPassword('')
      setForgot(false)
      setAnswer('')
      setNewPassword('')
      setConfirmPassword('')
      setUnlockError('')
      setUnlockOpen(true)
      return
    }
    if (recent.length === 1) {
      setSelectedDemoMovie(null)
      setSelectedPublicMovieId(null)
      setSection('media')
      setActiveTag('')
      setActiveActor('')
      setActiveActorId(null)
      setPage(1)
      setMobileDrawerOpen(false)
    }
  }

  const navItems: Array<{ key: CamoSection; label: string; icon: React.ReactNode }> = [
    { key: 'media', label: '影片墙', icon: <NavMoviesIcon/> },
    { key: 'actors', label: '演员', icon: <NavActorsIcon/> },
    { key: 'favorites', label: '收藏', icon: <NavFavoritesIcon/> },
    { key: 'history', label: '最近播放', icon: <NavHistoryIcon/> },
  ]

  // Demo catalog filtering + dynamic column-aligned pagination
  const filteredDemoMovies = useMemo(() => {
    if (realPublicMode) return []
    const q = searchQuery.trim().toLowerCase()
    const baseList = section === 'history'
      ? demoRecentIds.map(id => CAMOUFLAGE_DEMO_MOVIES.find(m => m.id === id)).filter((m): m is DemoMovie => Boolean(m))
      : CAMOUFLAGE_DEMO_MOVIES
    const items = baseList.filter(movie => {
      if (section === 'favorites' && !movie.favorite) return false
      if (activeTag && !movie.tags.includes(activeTag)) return false
      if (activeActor && movie.director !== activeActor && !movie.cast.includes(activeActor)) return false
      if (resolutionFilter !== 'all' && movie.resolution !== resolutionFilter) return false
      if (!q) return true
      return movie.title.toLowerCase().includes(q)
        || movie.enTitle.toLowerCase().includes(q)
        || movie.director.toLowerCase().includes(q)
        || movie.cast.some(c => c.toLowerCase().includes(q))
        || movie.tags.some(t => t.toLowerCase().includes(q))
    })
    if (section === 'history') return items
    return [...items].sort((a, b) => {
      if (sortBy === 'year' || sortBy === 'newest') return b.year - a.year || b.rating - a.rating
      if (sortBy === 'title') return a.title.localeCompare(b.title, 'zh-CN')
      if (sortBy === 'size') return b.sizeGb - a.sizeGb
      return b.rating - a.rating || b.year - a.year
    })
  }, [realPublicMode, section, demoRecentIds, searchQuery, activeTag, activeActor, resolutionFilter, sortBy])

  const filteredPublicLocalMovies = useMemo(() => {
    if (!realPublicMode || (section !== 'favorites' && section !== 'history')) return []
    const sourceList = section === 'favorites' ? publicFavorites : publicRecent
    const q = searchQuery.trim().toLowerCase()
    return sourceList.filter(movie => {
      if (activeTag && !movie.genres.includes(activeTag)) return false
      if (resolutionFilter !== 'all' && movie.resolutionLabel !== resolutionFilter) return false
      if (!q) return true
      return movie.title.toLowerCase().includes(q)
        || (movie.originalTitle?.toLowerCase().includes(q) ?? false)
        || (movie.director?.toLowerCase().includes(q) ?? false)
        || movie.genres.some(g => g.toLowerCase().includes(q))
    })
  }, [realPublicMode, section, publicFavorites, publicRecent, searchQuery, activeTag, resolutionFilter])

  const demoTotalPages = Math.max(1, Math.ceil(filteredDemoMovies.length / pageSize))
  const safeDemoPage = Math.min(page, demoTotalPages)
  const pagedDemoMovies = useMemo(
    () => filteredDemoMovies.slice((safeDemoPage - 1) * pageSize, safeDemoPage * pageSize),
    [filteredDemoMovies, safeDemoPage, pageSize],
  )

  const publicTotalPages = Math.max(1, Math.ceil((publicPageData?.total ?? 0) / pageSize))
  const safePublicPage = Math.min(page, publicTotalPages)

  const submitUnlock = async () => {
    if (!password) {
      setUnlockError('请输入访问密码。')
      return
    }
    setBusy(true)
    setUnlockError('')
    try {
      const result = await accessLock.unlock(password, remember)
      setUnlockOpen(false)
      onUnlocked(remember, result)
    } catch (reason) {
      setUnlockError(reason instanceof Error ? reason.message : '解锁失败。')
    } finally {
      setBusy(false)
    }
  }

  const submitReset = async () => {
    setBusy(true)
    setUnlockError('')
    try {
      const result = await accessLock.reset(answer, newPassword, confirmPassword)
      setUnlockOpen(false)
      onUnlocked(false, result)
    } catch (reason) {
      setUnlockError(reason instanceof Error ? reason.message : '重置失败。')
    } finally {
      setBusy(false)
    }
  }

  const openDemoMovie = (movie: DemoMovie) => {
    setPlayFailed(false)
    setSelectedDemoMovie(movie)
    scrollMainTop()
  }

  const openPublicMovie = (movieId: number) => {
    setSelectedPublicMovieId(movieId)
    scrollMainTop()
  }

  const navigateSection = (next: CamoSection) => {
    setSelectedDemoMovie(null)
    setSelectedPublicMovieId(null)
    setSection(next)
    setActiveTag('')
    setActiveActor('')
    setActiveActorId(null)
    setResolutionFilter('all')
    setPage(1)
    setMobileDrawerOpen(false)
    scrollMainTop()
  }

  const renderDemoMovieCard = (movie: DemoMovie) => (
    <Card
      key={movie.id}
      variant="outlined"
      sx={{
        borderRadius: 2,
        overflow: 'hidden',
        transition: 'transform 160ms ease, border-color 160ms ease, box-shadow 160ms ease',
        '&:hover': {
          transform: 'translateY(-2px)',
          borderColor: 'primary.main',
          boxShadow: t => `0 8px 22px ${alpha(t.palette.common.black, t.palette.mode === 'dark' ? 0.35 : 0.1)}`,
        },
      }}
    >
      <CardActionArea onClick={() => openDemoMovie(movie)}>
        <DemoPosterSvg movie={movie} orientation={orientation}/>
        <CardContent sx={{ px: 1.25, py: 1, '&:last-child': { pb: 1 } }}>
          <Typography variant="body2" noWrap sx={{ fontWeight: 700, fontSize: '0.86rem', lineHeight: 1.35 }}>
            {movie.title}
          </Typography>
          <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1, mt: 0.35 }}>
            <Typography variant="caption" color="text.secondary" noWrap sx={{ fontVariantNumeric: 'tabular-nums' }}>
              {movie.year} · {movie.runtimeMin} 分钟
            </Typography>
            <Typography variant="caption" color="text.secondary" sx={{ fontVariantNumeric: 'tabular-nums', flexShrink: 0 }}>
              {movie.sizeGb.toFixed(1)} GB
            </Typography>
          </Box>
        </CardContent>
      </CardActionArea>
    </Card>
  )

  const renderPublicMovieCard = (movie: PublicCinemaMovieCard) => (
    <Card
      key={movie.id}
      variant="outlined"
      sx={{
        borderRadius: 2,
        overflow: 'hidden',
        transition: 'transform 160ms ease, border-color 160ms ease, box-shadow 160ms ease',
        '&:hover': {
          transform: 'translateY(-2px)',
          borderColor: 'primary.main',
          boxShadow: t => `0 8px 22px ${alpha(t.palette.common.black, t.palette.mode === 'dark' ? 0.35 : 0.1)}`,
        },
      }}
    >
      <CardActionArea onClick={() => openPublicMovie(movie.id)}>
        <PublicPosterImage movie={movie} orientation={orientation}/>
        <CardContent sx={{ px: 1.25, py: 1, '&:last-child': { pb: 1 } }}>
          <Typography variant="body2" noWrap sx={{ fontWeight: 700, fontSize: '0.86rem', lineHeight: 1.35 }}>
            {movie.title}
          </Typography>
          <Box sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1, mt: 0.35 }}>
            <Typography variant="caption" color="text.secondary" noWrap sx={{ fontVariantNumeric: 'tabular-nums' }}>
              {[movie.year ? String(movie.year) : '', formatDurationMin(movie.durationSeconds)].filter(Boolean).join(' · ') || '普通电影'}
            </Typography>
            {movie.fileSizeBytes > 0 && (
              <Typography variant="caption" color="text.secondary" sx={{ fontVariantNumeric: 'tabular-nums', flexShrink: 0 }}>
                {formatBytes(movie.fileSizeBytes)}
              </Typography>
            )}
          </Box>
        </CardContent>
      </CardActionArea>
    </Card>
  )

  const sidebarContent = (
    <Box sx={{ display: 'flex', flexDirection: 'column', height: '100%' }}>
      <Box sx={{ px: 1.5, py: 1.75, display: 'flex', alignItems: 'center' }}>
        <Box
          role="button"
          tabIndex={0}
          onClick={handleBrandClick}
          onKeyDown={event => {
            if (event.key === 'Enter' || event.key === ' ') {
              event.preventDefault()
              handleBrandClick()
            }
          }}
          sx={{ flex: 1, minWidth: 0, cursor: 'pointer', userSelect: 'none' }}
        >
          <BrandMark/>
        </Box>
      </Box>
      <Divider/>
      <Box sx={{ px: 1.25, pt: 1.25 }}>
        <OutlinedInput
          size="small"
          fullWidth
          placeholder="全局搜索 ( / )"
          value={searchQuery}
          inputProps={{ 'aria-label': '全局搜索' }}
          onChange={event => {
            setSearchQuery(event.target.value)
            setSelectedDemoMovie(null)
            setSelectedPublicMovieId(null)
            setPage(1)
            if (section === 'actors') setSection('media')
          }}
          startAdornment={
            <InputAdornment position="start">
              <SearchRoundedIcon fontSize="small"/>
            </InputAdornment>
          }
          endAdornment={searchQuery ? (
            <InputAdornment position="end">
              <IconButton size="small" edge="end" aria-label="清空搜索" onClick={() => { setSearchQuery(''); setPage(1) }}>
                <CloseRoundedIcon sx={{ fontSize: 16 }}/>
              </IconButton>
            </InputAdornment>
          ) : undefined}
        />
      </Box>
      <Box sx={{ flex: 1, minHeight: 0, overflowY: 'auto' }}>
        <List sx={{ px: 1.1, py: 1 }}>
          {navItems.map(item => (
            <ListItemButton
              key={item.key}
              selected={!selectedDemoMovie && !selectedPublicMovieId && section === item.key}
              onClick={() => navigateSection(item.key)}
              sx={t => {
                const dark = t.palette.mode === 'dark'
                return {
                  position: 'relative',
                  borderRadius: 2.25,
                  mb: 0.45,
                  py: 0.82,
                  px: 1.25,
                  '&:hover': { transform: 'translateX(2px)' },
                  '&.Mui-selected': {
                    bgcolor: alpha(t.palette.primary.main, dark ? 0.18 : 0.11),
                    color: 'primary.main',
                    '& .MuiListItemText-primary': { fontWeight: 750 },
                    '&::before': {
                      content: '""',
                      position: 'absolute',
                      left: -4,
                      top: 7,
                      bottom: 7,
                      width: 3.5,
                      borderRadius: 99,
                      bgcolor: 'primary.main',
                      boxShadow: dark ? `0 0 10px ${alpha(t.palette.primary.main, 0.65)}` : 'none',
                    },
                  },
                  '&.Mui-selected:hover': { bgcolor: alpha(t.palette.primary.main, dark ? 0.24 : 0.16) },
                  '@media (prefers-reduced-motion: reduce)': { transition: 'none', '&:hover': { transform: 'none' } },
                }
              }}
            >
              <ListItemIcon sx={{ minWidth: 34 }}>{item.icon}</ListItemIcon>
              <ListItemText primary={item.label}/>
            </ListItemButton>
          ))}
        </List>
      </Box>
      <Divider/>
      <Box sx={{ px: 1.75, py: 1.1, display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 1 }}>
        <Typography variant="caption" sx={{ fontWeight: 600, color: 'text.secondary', fontVariantNumeric: 'tabular-nums' }}>
          LMM {buildInfo.version}{buildInfo.devTag ? ` ${buildInfo.devTag}` : ''}
        </Typography>
        <Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
          <Tooltip title={mode === 'dark' ? '切换浅色外观' : '切换深色外观'}>
            <IconButton
              size="small"
              aria-label={mode === 'dark' ? '切换浅色外观' : '切换深色外观'}
              onClick={() => setMode(mode === 'dark' ? 'light' : 'dark')}
              sx={{ color: 'text.secondary' }}
            >
              {mode === 'dark' ? <LightModeRoundedIcon sx={{ fontSize: 16 }}/> : <DarkModeRoundedIcon sx={{ fontSize: 16 }}/>}
            </IconButton>
          </Tooltip>
          <Typography variant="caption" sx={{ fontWeight: 600, color: 'success.main' }}>
            在线
          </Typography>
        </Stack>
      </Box>
    </Box>
  )

  const inDetailView = Boolean(selectedPublicMovieId || selectedDemoMovie)

  return (
    <Box sx={{ display: 'flex', height: '100%', bgcolor: 'background.default', color: 'text.primary' }}>
      {!isMobile ? (
        <Box
          component="aside"
          sx={{
            width: 220,
            flexShrink: 0,
            borderRight: 1,
            borderColor: 'divider',
            bgcolor: 'background.paper',
            position: 'sticky',
            top: 0,
            height: '100vh',
          }}
        >
          {sidebarContent}
        </Box>
      ) : (
        <>
          <AppBar
            position="fixed"
            elevation={0}
            color="default"
            sx={{ borderBottom: 1, borderColor: 'divider', bgcolor: 'background.paper' }}
          >
            <Toolbar variant="dense" sx={{ gap: 1 }}>
              <IconButton edge="start" size="small" aria-label="展开菜单" onClick={() => setMobileDrawerOpen(true)}>
                <MenuRoundedIcon/>
              </IconButton>
              <Box
                role="button"
                tabIndex={0}
                onClick={handleBrandClick}
                onKeyDown={event => {
                  if (event.key === 'Enter' || event.key === ' ') {
                    event.preventDefault()
                    handleBrandClick()
                  }
                }}
                sx={{ flex: 1, minWidth: 0, cursor: 'pointer', userSelect: 'none' }}
              >
                <BrandMark compact/>
              </Box>
            </Toolbar>
          </AppBar>
          <Drawer
            open={mobileDrawerOpen}
            onClose={() => setMobileDrawerOpen(false)}
            slotProps={{ paper: { sx: { width: 228 } } }}
          >
            {sidebarContent}
          </Drawer>
        </>
      )}

      <Box
        component="main"
        ref={mainRef}
        tabIndex={0}
        sx={{
          flex: 1,
          minWidth: 0,
          overflowY: 'auto',
          px: { xs: 1.5, md: 2.25 },
          pt: isMobile ? 7.5 : 0,
          pb: isMobile ? 9 : 4,
        }}
      >
        <Box ref={gridContainerRef} sx={{ width: '100%', minWidth: 0 }}>
          {!publicProbeDone ? (
            <Stack sx={{ py: 12, alignItems: 'center', justifyContent: 'center' }} spacing={1.5}>
              <CircularProgress size={28}/>
              <Typography variant="caption" color="text.secondary">正在加载影音库…</Typography>
            </Stack>
          ) : realPublicMode && selectedPublicMovieId ? (
            /* Real Public Cinema Movie Detail View */
            <Stack spacing={2.5} sx={{ pt: 2 }}>
              <Box>
                <Button
                  size="small"
                  variant="outlined"
                  color="inherit"
                  startIcon={<ArrowBackRoundedIcon/>}
                  onClick={() => setSelectedPublicMovieId(null)}
                  sx={{ borderColor: 'divider', borderRadius: 2 }}
                >
                  返回影片墙
                </Button>
              </Box>
              {detailLoading || !selectedPublicDetail ? (
                <Stack sx={{ py: 10, alignItems: 'center' }}><CircularProgress size={28}/></Stack>
              ) : (
                <>
                  <Paper
                    variant="outlined"
                    sx={{
                      position: 'relative',
                      overflow: 'hidden',
                      borderRadius: 3,
                      p: { xs: 2, md: 3 },
                      background: t => `linear-gradient(135deg, ${alpha(paletteForId(selectedPublicDetail.id)[1], t.palette.mode === 'dark' ? 0.28 : 0.12)} 0%, ${alpha(t.palette.background.paper, 0.95)} 70%)`,
                    }}
                  >
                    {selectedPublicDetail.fanartUrl && (
                      <Box
                        component="img"
                        src={bridge.resolvePublicCinemaUrl(selectedPublicDetail.fanartUrl)}
                        alt=""
                        aria-hidden
                        sx={{
                          position: 'absolute',
                          inset: 0,
                          width: '100%',
                          height: '100%',
                          objectFit: 'cover',
                          opacity: theme.palette.mode === 'dark' ? 0.18 : 0.1,
                          filter: 'blur(18px)',
                          transform: 'scale(1.08)',
                          pointerEvents: 'none',
                        }}
                      />
                    )}
                    <Stack direction={{ xs: 'column', md: 'row' }} spacing={3} sx={{ position: 'relative', zIndex: 1, alignItems: { md: 'flex-start' } }}>
                      <Box sx={{ width: { xs: 190, sm: 220, md: 240 }, flexShrink: 0, borderRadius: 2.25, overflow: 'hidden', border: 1, borderColor: 'divider', boxShadow: 4 }}>
                        <PublicPosterImage
                          movie={{
                            id: selectedPublicDetail.id,
                            title: selectedPublicDetail.title,
                            originalTitle: selectedPublicDetail.originalTitle,
                            releaseDate: selectedPublicDetail.releaseDate,
                            year: selectedPublicDetail.year,
                            durationSeconds: selectedPublicDetail.durationSeconds,
                            rating: selectedPublicDetail.rating,
                            resolutionLabel: selectedPublicDetail.resolutionLabel,
                            fileSizeBytes: selectedPublicDetail.fileSizeBytes,
                            genres: selectedPublicDetail.genres,
                            director: selectedPublicDetail.director,
                            hasCover: selectedPublicDetail.hasCover,
                            coverUrl: selectedPublicDetail.coverUrl,
                            fanartUrl: selectedPublicDetail.fanartUrl,
                            tmdbId: selectedPublicDetail.tmdbId,
                            playable: selectedPublicDetail.mediaFiles.length > 0,
                          }}
                          orientation="portrait"
                        />
                      </Box>
                      <Stack spacing={1.75} sx={{ flex: 1, minWidth: 0 }}>
                        <Box>
                          <Typography variant="h4" sx={{ fontWeight: 850, letterSpacing: '-0.02em', lineHeight: 1.2 }}>
                            {selectedPublicDetail.title}
                          </Typography>
                          {selectedPublicDetail.originalTitle && selectedPublicDetail.originalTitle !== selectedPublicDetail.title && (
                            <Typography variant="subtitle1" color="text.secondary" sx={{ mt: 0.35 }}>
                              {selectedPublicDetail.originalTitle}
                            </Typography>
                          )}
                        </Box>
                        <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                          {selectedPublicDetail.rating > 0 && (
                            <Chip size="small" color="warning" label={`★ ${selectedPublicDetail.rating.toFixed(1)}`} sx={{ fontWeight: 800 }}/>
                          )}
                          {selectedPublicDetail.year && <Chip size="small" variant="outlined" label={`${selectedPublicDetail.year} 年`}/>}
                          {selectedPublicDetail.durationSeconds > 0 && <Chip size="small" variant="outlined" label={formatDurationMin(selectedPublicDetail.durationSeconds)}/>}
                          {selectedPublicDetail.resolutionLabel && <Chip size="small" variant="outlined" label={selectedPublicDetail.resolutionLabel}/>}
                          {selectedPublicDetail.fileSizeBytes > 0 && <Chip size="small" variant="outlined" label={formatBytes(selectedPublicDetail.fileSizeBytes)}/>}
                          {selectedPublicDetail.country && <Chip size="small" variant="outlined" label={selectedPublicDetail.country}/>}
                        </Stack>
                        <Stack direction="row" spacing={1.25} useFlexGap sx={{ alignItems: 'center', pt: 0.5, flexWrap: 'wrap' }}>
                          <Button
                            variant="contained"
                            size="medium"
                            startIcon={<PlayArrowRoundedIcon/>}
                            disabled={selectedPublicDetail.mediaFiles.length === 0}
                            onClick={() => {
                              recordPublicRecent(selectedPublicDetail)
                              setPlayerOpen(true)
                            }}
                            sx={{ flexShrink: 0, whiteSpace: 'nowrap', borderRadius: 2, px: 2.75 }}
                          >
                            立即播放
                          </Button>
                          <Button
                            variant={publicFavorites.some(f => f.id === selectedPublicDetail.id) ? 'contained' : 'outlined'}
                            color={publicFavorites.some(f => f.id === selectedPublicDetail.id) ? 'error' : 'inherit'}
                            size="medium"
                            startIcon={publicFavorites.some(f => f.id === selectedPublicDetail.id) ? <FavoriteRoundedIcon/> : <FavoriteBorderRoundedIcon/>}
                            onClick={() => togglePublicFavorite(selectedPublicDetail)}
                            sx={{ flexShrink: 0, whiteSpace: 'nowrap', borderRadius: 2, borderColor: 'divider' }}
                          >
                            {publicFavorites.some(f => f.id === selectedPublicDetail.id) ? '已收藏' : '收藏'}
                          </Button>
                          {selectedPublicDetail.mediaFiles.length > 1 && (
                            <Select
                              size="small"
                              value={selectedPlayFileId ?? selectedPublicDetail.mediaFiles[0]?.id ?? ''}
                              onChange={e => setSelectedPlayFileId(Number(e.target.value))}
                              sx={{ minWidth: 160, fontSize: '0.82rem' }}
                            >
                              {selectedPublicDetail.mediaFiles.map((file, idx) => (
                                <MenuItem key={file.id} value={file.id}>
                                  {file.fileName || `版本 ${idx + 1}`} ({file.resolutionLabel})
                                </MenuItem>
                              ))}
                            </Select>
                          )}
                        </Stack>
                        {selectedPublicDetail.description && (
                          <Typography variant="body1" sx={{ lineHeight: 1.75, maxWidth: 840 }}>
                            {selectedPublicDetail.description}
                          </Typography>
                        )}
                        <Divider/>
                        <Stack spacing={1}>
                          {selectedPublicDetail.director && (
                            <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                              <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 48 }}>导演</Typography>
                              <Chip size="small" variant="outlined" label={selectedPublicDetail.director}/>
                            </Stack>
                          )}
                          {selectedPublicDetail.studio && (
                            <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                              <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 48 }}>制片</Typography>
                              <Chip size="small" variant="outlined" label={selectedPublicDetail.studio}/>
                            </Stack>
                          )}
                          {selectedPublicDetail.series && (
                            <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                              <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 48 }}>系列</Typography>
                              <Chip size="small" variant="outlined" label={selectedPublicDetail.series}/>
                            </Stack>
                          )}
                          {selectedPublicDetail.genres.length > 0 && (
                            <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                              <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 48 }}>类型</Typography>
                              {selectedPublicDetail.genres.map(g => (
                                <Chip
                                  key={g}
                                  size="small"
                                  clickable
                                  label={g}
                                  onClick={() => {
                                    setSelectedPublicMovieId(null)
                                    setActiveTag(g)
                                    setSection('media')
                                    setPage(1)
                                  }}
                                />
                              ))}
                            </Stack>
                          )}
                        </Stack>
                      </Stack>
                    </Stack>
                  </Paper>

                  {selectedPublicDetail.actors.length > 0 && (
                    <Stack spacing={1.25}>
                      <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>演职员</Typography>
                      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(3, minmax(0, 1fr))', sm: 'repeat(auto-fill, minmax(132px, 1fr))' }, gap: 1.5 }}>
                        {selectedPublicDetail.actors.map(actor => (
                          <Card key={actor.id} variant="outlined" sx={{ borderRadius: 2, overflow: 'hidden' }}>
                            <CardActionArea onClick={() => {
                              setSelectedPublicMovieId(null)
                              setActiveActorId(actor.id)
                              setActiveActor(actor.name)
                              setSection('media')
                              setPage(1)
                            }}>
                              <PublicActorAvatar actor={actor}/>
                            </CardActionArea>
                          </Card>
                        ))}
                      </Box>
                    </Stack>
                  )}

                  {selectedPublicDetail.stills.length > 0 && (
                    <Stack spacing={1.25}>
                      <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>剧照与画面</Typography>
                      <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2, minmax(0, 1fr))', sm: 'repeat(auto-fill, minmax(220px, 1fr))' }, gap: 1.25 }}>
                        {selectedPublicDetail.stills.map(still => {
                          const url = bridge.resolvePublicCinemaUrl(still.url)
                          return (
                            <Box
                              key={still.id}
                              component="img"
                              src={url}
                              alt="剧照"
                              loading="lazy"
                              onClick={() => setStillPreviewUrl(url)}
                              sx={{
                                width: '100%',
                                aspectRatio: '16 / 9',
                                objectFit: 'cover',
                                borderRadius: 2,
                                cursor: 'pointer',
                                border: 1,
                                borderColor: 'divider',
                                transition: 'transform 160ms ease',
                                '&:hover': { transform: 'scale(1.02)' },
                              }}
                            />
                          )
                        })}
                      </Box>
                    </Stack>
                  )}
                </>
              )}
            </Stack>
          ) : selectedDemoMovie ? (
            /* Demo 60-Movie Fallback Detail View */
            <Stack spacing={2.5} sx={{ pt: 2 }}>
              <Box>
                <Button
                  size="small"
                  variant="outlined"
                  color="inherit"
                  startIcon={<ArrowBackRoundedIcon/>}
                  onClick={() => setSelectedDemoMovie(null)}
                  sx={{ borderColor: 'divider', borderRadius: 2 }}
                >
                  返回{section === 'favorites' ? '收藏' : '影片墙'}
                </Button>
              </Box>
              <Paper
                variant="outlined"
                sx={{
                  position: 'relative',
                  overflow: 'hidden',
                  borderRadius: 3,
                  p: { xs: 2, md: 3 },
                  background: t => `linear-gradient(135deg, ${alpha(selectedDemoMovie.colors[1], t.palette.mode === 'dark' ? 0.32 : 0.14)} 0%, ${alpha(t.palette.background.paper, 0.94)} 68%)`,
                }}
              >
                <Stack direction={{ xs: 'column', md: 'row' }} spacing={3} sx={{ alignItems: { md: 'flex-start' } }}>
                  <Box sx={{ width: { xs: 190, sm: 220, md: 240 }, flexShrink: 0, borderRadius: 2.25, overflow: 'hidden', border: 1, borderColor: 'divider', boxShadow: 4 }}>
                    <DemoPosterSvg movie={selectedDemoMovie} orientation="portrait"/>
                  </Box>
                  <Stack spacing={1.75} sx={{ flex: 1, minWidth: 0 }}>
                    <Box>
                      <Typography variant="h4" sx={{ fontWeight: 850, letterSpacing: '-0.02em', lineHeight: 1.2 }}>
                        {selectedDemoMovie.title}
                      </Typography>
                      <Typography variant="subtitle1" color="text.secondary" sx={{ mt: 0.35 }}>
                        {selectedDemoMovie.enTitle}
                      </Typography>
                    </Box>
                    <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                      <Chip size="small" color="warning" label={`★ ${selectedDemoMovie.rating.toFixed(1)}`} sx={{ fontWeight: 800 }}/>
                      <Chip size="small" variant="outlined" label={`${selectedDemoMovie.year} 年`}/>
                      <Chip size="small" variant="outlined" label={`${selectedDemoMovie.runtimeMin} 分钟`}/>
                      <Chip size="small" variant="outlined" label={selectedDemoMovie.resolution}/>
                      <Chip size="small" variant="outlined" label={`${selectedDemoMovie.sizeGb.toFixed(1)} GB`}/>
                    </Stack>
                    <Stack direction="row" spacing={1.25} sx={{ alignItems: 'center', pt: 0.5, flexWrap: 'wrap' }}>
                      <Button
                        variant="contained"
                        startIcon={<PlayArrowRoundedIcon/>}
                        onClick={() => {
                          recordDemoRecent(selectedDemoMovie.id)
                          setPlayFailed(true)
                        }}
                        sx={{ flexShrink: 0, whiteSpace: 'nowrap', borderRadius: 2, px: 2.5 }}
                      >
                        播放
                      </Button>
                      {playFailed && (
                        <Typography
                          variant="caption"
                          sx={{
                            px: 1.5,
                            py: 0.65,
                            borderRadius: 1.5,
                            border: 1,
                            borderColor: 'divider',
                            color: 'text.secondary',
                            bgcolor: t => alpha(t.palette.background.paper, 0.72),
                          }}
                        >
                          连接失败
                        </Typography>
                      )}
                    </Stack>
                    <Typography variant="body1" sx={{ lineHeight: 1.75, maxWidth: 820 }}>
                      {selectedDemoMovie.summary}
                    </Typography>
                    <Divider/>
                    <Stack spacing={1}>
                      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                        <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 44 }}>导演</Typography>
                        <Chip
                          size="small"
                          variant="outlined"
                          clickable
                          label={selectedDemoMovie.director}
                          onClick={() => {
                            setSelectedDemoMovie(null)
                            setActiveActor(selectedDemoMovie.director)
                            setSection('media')
                            setPage(1)
                          }}
                        />
                      </Stack>
                      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                        <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 44 }}>主演</Typography>
                        {selectedDemoMovie.cast.map(person => (
                          <Chip
                            key={person}
                            size="small"
                            variant="outlined"
                            clickable
                            label={person}
                            onClick={() => {
                              setSelectedDemoMovie(null)
                              setActiveActor(person)
                              setSection('media')
                              setPage(1)
                            }}
                          />
                        ))}
                      </Stack>
                      <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                        <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, minWidth: 44 }}>类型</Typography>
                        {selectedDemoMovie.tags.map(tag => (
                          <Chip
                            key={tag}
                            size="small"
                            clickable
                            label={tag}
                            onClick={() => {
                              setSelectedDemoMovie(null)
                              setActiveTag(tag)
                              setSection('media')
                              setPage(1)
                            }}
                          />
                        ))}
                      </Stack>
                    </Stack>
                  </Stack>
                </Stack>
              </Paper>
            </Stack>
          ) : !inDetailView && (
            <>
              {section === 'actors' && (
                <Stack spacing={2} sx={{ pt: 2.25 }}>
                  <Box>
                    <Typography variant="h5" sx={{ fontWeight: 800 }}>演员</Typography>
                    <Typography variant="body2" color="text.secondary">
                      共 {realPublicMode ? publicActors.length : DEMO_PEOPLE.length} 位影人 · 点击查看关联影片
                    </Typography>
                  </Box>
                  <Box sx={{ display: 'grid', gridTemplateColumns: { xs: 'repeat(2, minmax(0, 1fr))', sm: 'repeat(auto-fill, minmax(168px, 1fr))' }, gap: 1.75 }}>
                    {realPublicMode ? publicActors.map(actor => (
                      <Card
                        key={actor.id}
                        variant="outlined"
                        sx={{
                          borderRadius: 2.25,
                          overflow: 'hidden',
                          transition: 'transform 160ms ease, border-color 160ms ease',
                          '&:hover': { transform: 'translateY(-2px)', borderColor: 'primary.main' },
                        }}
                      >
                        <CardActionArea
                          onClick={() => {
                            setActiveActorId(actor.id)
                            setActiveActor(actor.name)
                            setSection('media')
                            setPage(1)
                          }}
                        >
                          <PublicActorAvatar actor={actor}/>
                        </CardActionArea>
                      </Card>
                    )) : DEMO_PEOPLE.map(person => (
                      <Card
                        key={person.name}
                        variant="outlined"
                        sx={{
                          borderRadius: 2.25,
                          overflow: 'hidden',
                          transition: 'transform 160ms ease, border-color 160ms ease',
                          '&:hover': { transform: 'translateY(-2px)', borderColor: 'primary.main' },
                        }}
                      >
                        <CardActionArea
                          onClick={() => {
                            setActiveActor(person.name)
                            setSection('media')
                            setPage(1)
                          }}
                        >
                          <Box
                            sx={{
                              aspectRatio: '4 / 5',
                              display: 'grid',
                              placeItems: 'center',
                              position: 'relative',
                              background: `linear-gradient(145deg, ${person.colors[0]} 0%, ${person.colors[1]} 65%, ${person.colors[2]} 100%)`,
                            }}
                          >
                            <Typography sx={{ fontSize: '2.5rem', fontWeight: 800, color: 'rgba(255,255,255,0.9)', userSelect: 'none' }}>
                              {person.name.slice(0, 1)}
                            </Typography>
                            <Box
                              sx={{
                                position: 'absolute',
                                inset: 'auto 0 0 0',
                                px: 1.25,
                                py: 1,
                                background: 'linear-gradient(180deg, transparent 0%, rgba(0,0,0,0.72) 100%)',
                                color: '#fff',
                              }}
                            >
                              <Typography variant="body2" noWrap sx={{ fontWeight: 700, fontSize: '0.84rem' }}>{person.name}</Typography>
                              <Typography variant="caption" sx={{ color: 'rgba(255,255,255,0.8)', display: 'block' }}>
                                {person.role} · {person.count} 部作品
                              </Typography>
                            </Box>
                          </Box>
                        </CardActionArea>
                      </Card>
                    ))}
                  </Box>
                </Stack>
              )}

              {(section === 'media' || section === 'favorites' || section === 'history') && (
                <Box sx={{ minWidth: 0 }}>
                  {/* Real MovieWall-style Sticky Top Filter Toolbar */}
                  <Paper
                    variant="outlined"
                    sx={{
                      position: 'sticky',
                      top: isMobile ? 48 : 0,
                      zIndex: 10,
                      px: 1.25,
                      py: 0.75,
                      borderRadius: '0 0 14px 14px',
                      borderTopColor: 'transparent',
                      mb: 1.5,
                      width: '100%',
                      boxSizing: 'border-box',
                      bgcolor: t => t.palette.mode === 'dark' ? 'rgba(19,24,35,.95)' : 'rgba(255,255,255,.97)',
                      backdropFilter: 'blur(12px)',
                      WebkitBackdropFilter: 'blur(12px)',
                    }}
                  >
                    <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                      <Stack direction="row" spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                        <Typography variant="subtitle2" sx={{ fontWeight: 800, px: 0.5 }}>
                          {section === 'favorites' ? '收藏' : section === 'history' ? '最近播放' : '影片墙'}
                        </Typography>
                        <Typography variant="caption" color="text.secondary" sx={{ fontVariantNumeric: 'tabular-nums' }}>
                          共 {realPublicMode
                            ? (section === 'media' ? (publicPageData?.total ?? publicOverview?.movieCount ?? 0) : filteredPublicLocalMovies.length)
                            : filteredDemoMovies.length} 部
                        </Typography>
                        {activeTag && (
                          <Chip size="small" color="primary" label={`类型：${activeTag}`} onDelete={() => { setActiveTag(''); setPage(1) }}/>
                        )}
                        {activeActor && (
                          <Chip size="small" color="primary" label={`影人：${activeActor}`} onDelete={() => { setActiveActor(''); setActiveActorId(null); setPage(1) }}/>
                        )}
                      </Stack>

                      <Stack direction="row" spacing={0.85} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                        {realPublicMode && (publicOverview?.libraries.length ?? 0) > 1 && (
                          <Select
                            size="small"
                            value={activeLibraryId}
                            onChange={e => {
                              const raw = e.target.value
                              setActiveLibraryId(raw === 'all' ? 'all' : Number(raw))
                              setPage(1)
                            }}
                            sx={{ minWidth: 108, fontSize: '0.78rem', '& .MuiSelect-select': { py: 0.55 } }}
                          >
                            <MenuItem value="all">全部媒体库</MenuItem>
                            {publicOverview!.libraries.map(lib => (
                              <MenuItem key={lib.id} value={lib.id}>{lib.name} ({lib.movieCount})</MenuItem>
                            ))}
                          </Select>
                        )}
                        <Select
                          size="small"
                          value={activeTag || '__all__'}
                          onChange={e => { setActiveTag(e.target.value === '__all__' ? '' : String(e.target.value)); setPage(1) }}
                          sx={{ minWidth: 108, fontSize: '0.78rem', '& .MuiSelect-select': { py: 0.55 } }}
                        >
                          <MenuItem value="__all__">全部类型</MenuItem>
                          {realPublicMode
                            ? (publicPageData?.availableGenres ?? []).map(g => <MenuItem key={g} value={g}>{g}</MenuItem>)
                            : DEMO_TAGS.map(t => <MenuItem key={t.name} value={t.name}>{t.name} ({t.count})</MenuItem>)}
                        </Select>
                        <Select
                          size="small"
                          value={resolutionFilter}
                          onChange={e => { setResolutionFilter(e.target.value as 'all' | '4K' | '1080P' | '720P'); setPage(1) }}
                          sx={{ minWidth: 92, fontSize: '0.78rem', '& .MuiSelect-select': { py: 0.55 } }}
                        >
                          <MenuItem value="all">全部画质</MenuItem>
                          <MenuItem value="4K">4K 超清</MenuItem>
                          <MenuItem value="1080P">1080P</MenuItem>
                          {realPublicMode && <MenuItem value="720P">720P</MenuItem>}
                        </Select>
                        <Select
                          size="small"
                          value={sortBy}
                          onChange={e => { setSortBy(e.target.value as CamoSort); setPage(1) }}
                          sx={{ minWidth: 108, fontSize: '0.78rem', '& .MuiSelect-select': { py: 0.55 } }}
                        >
                          <MenuItem value="rating">评分最高</MenuItem>
                          <MenuItem value="year">年份最新</MenuItem>
                          {realPublicMode ? (
                            <MenuItem value="newest">最新入库</MenuItem>
                          ) : (
                            <MenuItem value="size">文件大小</MenuItem>
                          )}
                          <MenuItem value="title">片名排序</MenuItem>
                        </Select>
                        <ToggleButtonGroup
                          size="small"
                          exclusive
                          value={orientation}
                          onChange={(_, next: CamoOrientation | null) => { if (next) { setOrientation(next); setPage(1) } }}
                          aria-label="卡片方向"
                        >
                          <ToggleButton value="portrait" sx={{ py: 0.4, px: 0.85 }} title="竖屏海报">
                            <CropPortraitRoundedIcon fontSize="small"/>
                          </ToggleButton>
                          <ToggleButton value="landscape" sx={{ py: 0.4, px: 0.85 }} title="横屏大卡">
                            <CropLandscapeRoundedIcon fontSize="small"/>
                          </ToggleButton>
                        </ToggleButtonGroup>
                      </Stack>
                    </Stack>
                  </Paper>

                  {realPublicMode ? (
                    section === 'media' ? (
                      publicLoading && !publicPageData ? (
                        <Stack sx={{ py: 10, alignItems: 'center' }}><CircularProgress size={28}/></Stack>
                      ) : (publicPageData?.items.length ?? 0) === 0 ? (
                        <Paper variant="outlined" sx={{ p: 6, textAlign: 'center', borderRadius: 2.25 }}>
                          <Typography variant="body2" color="text.secondary">没有找到匹配的影片。</Typography>
                        </Paper>
                      ) : (
                        <>
                          <Box sx={cardGridSx}>
                            {publicPageData!.items.map(renderPublicMovieCard)}
                          </Box>
                          {publicTotalPages > 1 && (
                            <Stack direction="row" sx={{ justifyContent: 'center', mt: 3 }}>
                              <Paper variant="outlined" sx={{ px: 1.5, py: 0.75, borderRadius: 99, display: 'inline-flex', alignItems: 'center', gap: 1.25 }}>
                                <Pagination
                                  size="small"
                                  color="primary"
                                  count={publicTotalPages}
                                  page={safePublicPage}
                                  onChange={(_, nextPage) => { setPage(nextPage); scrollMainTop() }}
                                />
                                <Typography variant="caption" color="text.secondary" sx={{ pr: 0.5, fontVariantNumeric: 'tabular-nums' }}>
                                  第 {safePublicPage} / {publicTotalPages} 页
                                </Typography>
                              </Paper>
                            </Stack>
                          )}
                        </>
                      )
                    ) : filteredPublicLocalMovies.length === 0 ? (
                      <Paper variant="outlined" sx={{ p: 6, textAlign: 'center', borderRadius: 2.25 }}>
                        <Typography variant="body2" color="text.secondary">
                          {section === 'favorites' ? '还没有收藏影片，在影片详情页点「收藏」即可加入。' : '暂无最近播放记录。'}
                        </Typography>
                      </Paper>
                    ) : (
                      <Box sx={cardGridSx}>
                        {filteredPublicLocalMovies.map(renderPublicMovieCard)}
                      </Box>
                    )
                  ) : pagedDemoMovies.length === 0 ? (
                    <Paper variant="outlined" sx={{ p: 6, textAlign: 'center', borderRadius: 2.25 }}>
                      <Typography variant="body2" color="text.secondary">
                        {section === 'history' ? '暂无最近播放记录。' : '没有找到匹配的影片。'}
                      </Typography>
                    </Paper>
                  ) : (
                    <>
                      <Box sx={cardGridSx}>
                        {pagedDemoMovies.map(renderDemoMovieCard)}
                      </Box>
                      {demoTotalPages > 1 && (
                        <Stack direction="row" sx={{ justifyContent: 'center', mt: 3 }}>
                          <Paper variant="outlined" sx={{ px: 1.5, py: 0.75, borderRadius: 99, display: 'inline-flex', alignItems: 'center', gap: 1.25 }}>
                            <Pagination
                              size="small"
                              color="primary"
                              count={demoTotalPages}
                              page={safeDemoPage}
                              onChange={(_, nextPage) => { setPage(nextPage); scrollMainTop() }}
                            />
                            <Typography variant="caption" color="text.secondary" sx={{ pr: 0.5, fontVariantNumeric: 'tabular-nums' }}>
                              第 {safeDemoPage} / {demoTotalPages} 页
                            </Typography>
                          </Paper>
                        </Stack>
                      )}
                    </>
                  )}
                </Box>
              )}
            </>
          )}
        </Box>
      </Box>

      {/* Real Public Cinema Integrated ArtPlayer Dialog */}
      {isMobile && (
        <Paper
          elevation={3}
          sx={{
            position: 'fixed',
            bottom: 0,
            left: 0,
            right: 0,
            zIndex: 20,
            borderTop: 1,
            borderColor: 'divider',
          }}
        >
          <BottomNavigation
            showLabels
            value={section}
            onChange={(_, next: CamoSection) => navigateSection(next)}
          >
            {navItems.map(item => (
              <BottomNavigationAction key={item.key} value={item.key} label={item.label} icon={item.icon}/>
            ))}
          </BottomNavigation>
        </Paper>
      )}

      <PublicCinemaPlayerDialog
        open={playerOpen && Boolean(selectedPublicDetail)}
        movieId={selectedPublicDetail?.id ?? null}
        movieTitle={selectedPublicDetail?.title ?? ''}
        mediaFileId={selectedPlayFileId}
        onClose={() => setPlayerOpen(false)}
      />

      {/* Still Image Lightbox Preview */}
      <Dialog open={Boolean(stillPreviewUrl)} onClose={() => setStillPreviewUrl('')} maxWidth="lg">
        {stillPreviewUrl && (
          <Box sx={{ position: 'relative', bgcolor: '#000' }}>
            <IconButton
              size="small"
              aria-label="关闭大图预览"
              onClick={() => setStillPreviewUrl('')}
              sx={{ position: 'absolute', top: 8, right: 8, color: '#fff', bgcolor: 'rgba(0,0,0,0.55)' }}
            >
              <CloseRoundedIcon fontSize="small"/>
            </IconButton>
            <Box component="img" src={stillPreviewUrl} alt="剧照大图" sx={{ maxWidth: '90vw', maxHeight: '86vh', display: 'block' }}/>
          </Box>
        )}
      </Dialog>

      {/* Hidden 3-Click Password Unlock Dialog (generous top padding prevents OutlinedInput label clipping) */}
      <Dialog open={unlockOpen} onClose={() => { if (!busy) setUnlockOpen(false) }} fullWidth maxWidth="xs">
        <DialogTitle sx={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', py: 1.5 }}>
          <Typography variant="subtitle1" sx={{ fontWeight: 800 }}>
            {forgot ? '重置访问密码' : '输入访问密码'}
          </Typography>
          <IconButton size="small" disabled={busy} aria-label="关闭" onClick={() => setUnlockOpen(false)}>
            <CloseRoundedIcon fontSize="small"/>
          </IconButton>
        </DialogTitle>
        <DialogContent dividers sx={{ pt: 2.25 }}>
          <Stack spacing={1.75}>
            {!forgot ? (
              <>
                <TextField
                  autoFocus
                  fullWidth
                  type="password"
                  label="访问密码"
                  value={password}
                  onChange={event => setPassword(event.target.value)}
                  onKeyDown={event => { if (event.key === 'Enter' && !busy) void submitUnlock() }}
                  disabled={busy}
                />
                <Box>
                  <FormControlLabel
                    control={<Checkbox checked={remember} onChange={event => setRemember(event.target.checked)}/>}
                    label="在此设备记住 30 天"
                  />
                  <Typography variant="caption" color="text.secondary" sx={{ display: 'block', pl: 3.75, mt: -0.5 }}>
                    {remember
                      ? '关闭标签页重开无需重输；若开启「无操作自动锁定」，闲置 30 分钟仍会自动锁定。'
                      : '未勾选时，关闭标签页后重新打开需重新输入密码。'}
                  </Typography>
                </Box>
                {unlockError && <Alert severity="error">{unlockError}</Alert>}
                {status.retryAfterSeconds ? (
                  <Typography variant="caption" color="error.main">
                    请等待 {status.retryAfterSeconds} 秒后重试。
                  </Typography>
                ) : null}
                <Button variant="contained" size="large" onClick={() => void submitUnlock()} disabled={busy}>
                  {busy ? '验证中…' : '解锁'}
                </Button>
                <Button sx={{ alignSelf: 'center' }} onClick={() => { setForgot(true); setUnlockError('') }}>
                  忘记密码？
                </Button>
              </>
            ) : (
              <>
                <Typography variant="body2" color="text.secondary">
                  密保问题：{status.securityQuestion || '未设置'}
                </Typography>
                <TextField fullWidth label="密保答案" value={answer} onChange={event => setAnswer(event.target.value)} disabled={busy}/>
                <TextField fullWidth type="password" label="新访问密码" value={newPassword} onChange={event => setNewPassword(event.target.value)} disabled={busy}/>
                <TextField fullWidth type="password" label="确认新密码" value={confirmPassword} onChange={event => setConfirmPassword(event.target.value)} disabled={busy}/>
                {unlockError && <Alert severity="error">{unlockError}</Alert>}
                <Button variant="contained" onClick={() => void submitReset()} disabled={busy}>
                  {busy ? '重置中…' : '重置密码并解锁'}
                </Button>
                <Button sx={{ alignSelf: 'center' }} onClick={() => { setForgot(false); setUnlockError('') }}>
                  返回密码解锁
                </Button>
              </>
            )}
          </Stack>
        </DialogContent>
      </Dialog>
    </Box>
  )
}
