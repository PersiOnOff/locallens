export interface HighlightRange {
  index: number
  start: number
  end: number
}
const normalized = (text: string) =>
  text
    .normalize('NFKC')
    .toLowerCase()
    .replace(/\p{White_Space}|\u00ad|\u200b|\u200c|\u200d|\ufeff/gu, '')

/** Map an exact normalized citation back to original PDF text-run offsets. */
export function findHighlightRanges(items: string[], quote: string): HighlightRange[] {
  const needle = normalized(quote)
  if (!needle) return []
  let haystack = ''
  const positions: { index: number; start: number; end: number }[] = []
  const graphemes = new Intl.Segmenter(undefined, { granularity: 'grapheme' })
  items.forEach((item, index) => {
    for (const { segment, index: offset } of graphemes.segment(item)) {
      const value = normalized(segment)
      haystack += value
      for (let i = 0; i < value.length; i++)
        positions.push({ index, start: offset, end: offset + segment.length })
    }
  })
  const start = haystack.indexOf(needle)
  if (start < 0) return []
  const ranges: HighlightRange[] = []
  for (const position of positions.slice(start, start + needle.length)) {
    const last = ranges.at(-1)
    if (last?.index === position.index) last.end = position.end
    else ranges.push({ ...position })
  }
  return ranges
}
