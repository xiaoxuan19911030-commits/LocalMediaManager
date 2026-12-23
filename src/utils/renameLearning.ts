import type { OrganizerLearnRule } from '@/types/media'
import type { RenameAliasRule } from '@/types/settings'

export interface RenameEditSample {
  rawSourceName: string
  draftName: string
  editedName: string
}

function stripExt(name: string): string {
  const trimmed = name.trim()
  const idx = trimmed.lastIndexOf('.')
  return idx > 0 ? trimmed.slice(0, idx) : trimmed
}

function stripMatchingTagSuffix(draftStem: string, editedStem: string): [string, string] {
  const draftParts = draftStem.split('+')
  const editedParts = editedStem.split('+')
  let sharedTail = 0
  while (
    draftParts.length - sharedTail > 1 &&
    editedParts.length - sharedTail > 1 &&
    draftParts[draftParts.length - 1 - sharedTail] === editedParts[editedParts.length - 1 - sharedTail]
  ) {
    sharedTail++
  }
  if (sharedTail === 0) return [draftStem, editedStem]
  return [
    draftParts.slice(0, draftParts.length - sharedTail).join('+'),
    editedParts.slice(0, editedParts.length - sharedTail).join('+'),
  ]
}

function cleanPhrase(value: string): string {
  return value.replace(/^[\s\-_·,，+]+|[\s\-_·,，+]+$/g, '').trim()
}

export function suggestLearnRules(
  edits: RenameEditSample[],
  existingNoise: string[] = [],
  existingAliases: RenameAliasRule[] = [],
): OrganizerLearnRule[] {
  const knownNoise = new Set(existingNoise.map(item => item.trim().toLowerCase()).filter(Boolean))
  const knownAlias = new Set(existingAliases.map(item => item.from.trim().toLowerCase()).filter(Boolean))
  const suggestions: OrganizerLearnRule[] = []
  const seenKeys = new Set<string>()
  const deletionCounts = new Map<string, number>()

  const pushRule = (rule: OrganizerLearnRule) => {
    const from = rule.from.trim()
    if (from.length < 2 || from.length > 32) return
    if (rule.kind === 'noise') {
      if (knownNoise.has(from.toLowerCase())) return
      const key = `noise:${from.toLowerCase()}`
      if (!seenKeys.has(key)) {
        seenKeys.add(key)
        suggestions.push({ kind: 'noise', from })
      }
      return
    }
    const to = (rule.to ?? '').trim()
    if (to.length < 1 || to.length > 20 || to.length >= from.length) return
    if (knownAlias.has(from.toLowerCase())) return
    const key = `alias:${from.toLowerCase()}->${to.toLowerCase()}`
    if (!seenKeys.has(key)) {
      seenKeys.add(key)
      suggestions.push({ kind: 'alias', from, to })
    }
  }

  for (const edit of edits) {
    const rawDraft = stripExt(edit.draftName)
    const rawEdited = stripExt(edit.editedName)
    const rawSource = stripExt(edit.rawSourceName)
    if (!rawEdited || rawDraft === rawEdited) continue

    const [draft, edited] = stripMatchingTagSuffix(rawDraft, rawEdited)
    if (!edited || draft === edited) continue

    // 1. Check bracketed tags removed cleanly (e.g. 【高清重制】 or [蓝光收藏版])
    const brackets = draft.match(/[【\[「『〖][^】\]」』〗]{2,20}[】\]」』〗]/g) ?? []
    for (const bracket of brackets) {
      if (!edited.includes(bracket) && (rawSource.includes(bracket) || draft.includes(bracket))) {
        pushRule({ kind: 'noise', from: bracket })
      }
    }

    // 2. Check alias rewrite when suffix after '-' or ' ' matches identically:
    //    e.g. "名侦探柯南剧场版-世纪末的魔术师" -> "柯南剧场版-世纪末的魔术师"
    for (const delim of ['-', ' - ', ' ']) {
      const dIdx = draft.indexOf(delim)
      const eIdx = edited.indexOf(delim)
      if (dIdx > 2 && eIdx > 1) {
        const dRest = draft.slice(dIdx)
        const eRest = edited.slice(eIdx)
        if (dRest === eRest && dRest.length >= 3) {
          const fromPrefix = cleanPhrase(draft.slice(0, dIdx))
          const toPrefix = cleanPhrase(edited.slice(0, eIdx))
          const bracketStrippedFrom = brackets.reduce((acc, item) => acc.replace(item, ''), fromPrefix).trim()
          if (bracketStrippedFrom !== toPrefix && fromPrefix.length >= 3 && fromPrefix.length <= 24 && toPrefix.length >= 2 && toPrefix.length < fromPrefix.length) {
            pushRule({ kind: 'alias', from: fromPrefix, to: toPrefix })
          }
        }
      }
    }

    // 3. Check clean contiguous prefix/suffix deletion (delimited by boundary or repeated across edits)
    const matchPos = draft.indexOf(edited)
    if (matchPos >= 0) {
      const removedPrefix = cleanPhrase(draft.slice(0, matchPos))
      const removedSuffix = cleanPhrase(draft.slice(matchPos + edited.length))
      if (removedPrefix.length >= 2 && removedPrefix.length <= 24) {
        const nextBoundary = draft[matchPos] === '-' || draft[matchPos] === ' ' || draft[matchPos - 1] === ' ' || draft[matchPos - 1] === '】' || draft[matchPos - 1] === ']'
        const isRepeated = edits.length > 1
        if (nextBoundary || isRepeated) {
          deletionCounts.set(removedPrefix, (deletionCounts.get(removedPrefix) ?? 0) + 1)
          if (nextBoundary || (deletionCounts.get(removedPrefix) ?? 0) >= 2) {
            pushRule({ kind: 'noise', from: removedPrefix })
          }
        }
      }
      if (removedSuffix.length >= 2 && removedSuffix.length <= 24) {
        const suffixStart = matchPos + edited.length
        const prevBoundary = draft[suffixStart] === '-' || draft[suffixStart] === ' ' || draft[suffixStart] === '_'
        const isRepeated = edits.length > 1
        if (prevBoundary || isRepeated) {
          deletionCounts.set(removedSuffix, (deletionCounts.get(removedSuffix) ?? 0) + 1)
          if (prevBoundary || (deletionCounts.get(removedSuffix) ?? 0) >= 2) {
            pushRule({ kind: 'noise', from: removedSuffix })
          }
        }
      }
    }
  }

  return suggestions.slice(0, 6)
}
