import type { SuggestedMovieCode } from '@/types/media'

export const ANTI_CENSORSHIP_PREFIX_MAP: Record<string, string> = {
  STRS: 'STARS',
  STRT: 'START',
  STR: 'STAR',
  CWD: 'CAWD',
  KWD: 'KAWD',
  WNZ: 'WANZ',
  VEM: 'VEMA',
  DSD: 'DASD',
  DSS: 'DASS',
  TID: 'ATID',
  LDN: 'ALDN',
  NCR: 'NACR',
  SME: 'SAME',
  DVJ: 'DVAJ',
  SDB: 'SDAB',
  SDM: 'SDAM',
  MTLL: 'MTALL',
  HVD: 'HAVD',
  TFB: 'ATFB',
  PKH: 'APKH',
  PGH: 'APGH',
  PNS: 'APNS',
  SVSH: 'SVSHA',
  MYB: 'MYBA',
  SOR: 'SORA',
  HOM: 'HOMA',
  MIB: 'MIAB',
  REL: 'REAL',
  CDV: 'CADV',
  MBI: 'AMBI',
  BF: 'ABF',
  BW: 'ABW',
  BP: 'ABP',
  BS: 'ABS',
  DN: 'ADN',
  MID: 'MIDA',
  MI: 'MIAA',
  PK: 'APAK',
  GN: 'GANA',
  MN: 'MAAN',
  RM: 'AARM',
  JC: 'JAC',
  SG: 'SGA',
  GH: 'GAH',
  NIM: 'NIMA',
  OCS: 'FOCS',
  SDSS: 'FSDSS',
  PRE: 'FPRE',
  SET: 'FSET',
  NS: 'FNS',
}

const IGNORED_FILENAME_PREFIXES = new Set([
  'COM', 'NET', 'ORG', 'XYZ', 'VIP', 'TOP', 'CC', 'ME', 'TV', 'CN', 'JP', 'TW', 'HK',
  'MP4', 'MKV', 'AVI', 'WMV', 'MOV', 'HEVC', 'X264', 'X265', 'H264', 'H265',
  'HD', 'FHD', 'UHD', 'FPS', 'PART', 'DISC', 'CD', 'CH', 'SUB', '1080P', '2160P',
])

const DOMAIN_PREFIX_RE = /(?:https?:\/\/)?(?:www\.)?[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|net|org|xyz|vip|top|cc|me|tv|cn|jp|tw|hk|io|co|la|pw|gg|to|sx|info|site|app|club|pro|one|live|fun|icu|win|bid|stream|online|space|store|tech|wiki|work|moe)(?:[/@_\-\s.]+|(?=$))/gi
const FILENAME_TOKEN_RE = /(?<![A-Z0-9])(?:FC2[\s._-]*(?:PPV[\s._-]*)?\d{5,9}|FC[\s._-]*(?:PPV[\s._-]*)?\d{6,8}|(?:\d{2,4})?[A-Z]{2,10}[-_. ]+\d{2,7}|(?:\d{2,4})?[A-Z]{2,10}\d{3,6})(?![A-Z0-9])/gi

function tryRestoreAntiCensorship(code: string, fromFilename: boolean): SuggestedMovieCode | undefined {
  const match = code.trim().toUpperCase().match(/^([A-Z]{2,6})-(\d{2,7})$/)
  if (!match) return undefined
  const prefix = match[1]
  const digits = match[2]
  const restored = ANTI_CENSORSHIP_PREFIX_MAP[prefix]
  if (!restored) return undefined
  const restoredCode = `${restored}-${digits}`
  const missingAOnly = restored.replace(/A/g, '').toUpperCase() === prefix
  return {
    code: restoredCode,
    kind: missingAOnly ? (fromFilename ? '文件名+补 A' : '补 A') : (fromFilename ? '文件名+防和谐' : '防和谐'),
    reason: `防和谐还原：${prefix} → ${restored}`,
  }
}

function normalizeToken(raw: string): string {
  const clean = raw.trim().toUpperCase()
  const fc2 = clean.match(/^FC2[\s._-]*(?:PPV[\s._-]*)?(\d{5,9})$/)
  if (fc2) return `FC2-PPV-${fc2[1]}`
  const fcShort = clean.match(/^FC[\s._-]*(?:PPV[\s._-]*)?(\d{6,8})$/)
  if (fcShort) return `FC2-PPV-${fcShort[1]}`
  const separated = clean.match(/^(\d{2,4})?([A-Z]{2,10})[-_. ]+(\d{2,7})$/)
  if (separated) {
    const prefix = separated[2]
    if (IGNORED_FILENAME_PREFIXES.has(prefix)) return ''
    return `${separated[1] || ''}${prefix}-${separated[3]}`
  }
  const compact = clean.match(/^(\d{2,4})?([A-Z]{2,10})(\d{3,6})$/)
  if (compact) {
    const prefix = compact[2]
    if (IGNORED_FILENAME_PREFIXES.has(prefix)) return ''
    let digits = compact[3]
    if (digits.length === 5 && digits.startsWith('00')) digits = digits.slice(2)
    return `${compact[1] || ''}${prefix}-${digits}`
  }
  return ''
}

function extractFilenameTokens(fileName?: string): string[] {
  if (!fileName?.trim()) return []
  const base = fileName.trim().split(/[/\\]/).pop() ?? fileName.trim()
  const stem = base.replace(/\.[a-z0-9]{2,5}$/i, '')
  const scrubbed = stem.replace(DOMAIN_PREFIX_RE, ' ')
  const tokens: string[] = []
  for (const match of scrubbed.matchAll(FILENAME_TOKEN_RE)) {
    const normalized = normalizeToken(match[0])
    if (normalized) tokens.push(normalized)
  }
  return tokens
}

function addNumericSimplifications(code: string, add: (item: SuggestedMovieCode) => void) {
  const trimmed = code.trim().toUpperCase()
  const m = trimmed.match(/^(\d{2,4})([A-Z]{2,12}-\d{2,12})$/)
  if (m) {
    const noStudio = m[2]
    add({ code: noStudio, kind: '简化', reason: '去除数字前缀或前导零' })
    const restored = tryRestoreAntiCensorship(noStudio, false)
    if (restored) add(restored)
  }
}

export function buildCandidateCodeSuggestions({
  currentCode,
  queryCode,
  originalFileName,
  serverSuggestions,
}: {
  currentCode?: string
  queryCode?: string
  originalFileName?: string
  serverSuggestions?: SuggestedMovieCode[]
}): SuggestedMovieCode[] {
  const currentUpper = (currentCode || '').trim().toUpperCase()
  const queryUpper = (queryCode || '').trim().toUpperCase()
  const seen = new Set<string>()
  const result: SuggestedMovieCode[] = []

  const add = (item?: SuggestedMovieCode) => {
    if (!item?.code?.trim()) return
    const key = item.code.trim().toUpperCase()
    if (currentUpper && key === currentUpper) return
    if (seen.has(key)) return
    seen.add(key)
    result.push({ ...item, code: key })
  }

  for (const target of [queryUpper, currentUpper]) {
    if (!target) continue
    add(tryRestoreAntiCensorship(target, false))
  }

  for (const s of serverSuggestions ?? []) add(s)

  for (const token of extractFilenameTokens(originalFileName)) {
    add(tryRestoreAntiCensorship(token, true))
    if (token !== currentUpper && token !== queryUpper) {
      add({ code: token, kind: '文件名', reason: '从原始文件名提取的其他疑似番号' })
    }
  }

  for (const target of [queryUpper, currentUpper]) {
    if (!target) continue
    addNumericSimplifications(target, add)
  }

  return result.slice(0, 8)
}
