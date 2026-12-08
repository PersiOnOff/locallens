import { test } from 'node:test'
import assert from 'node:assert/strict'
import { findHighlightRanges } from '../client/src/pdfHighlight.ts'

test('citation highlights map back across PDF text runs and layout whitespace', () => {
  assert.deepEqual(
    findHighlightRanges(
      ['REFUND POLICY', 'Refunds are ', 'available within 30 days.'],
      'Refunds\nare available  within 30 days.',
    ),
    [
      { index: 1, start: 0, end: 11 },
      { index: 2, start: 0, end: 25 },
    ],
  )
})

test('Unicode ligatures retain original UTF-16 offsets when highlighted', () => {
  assert.deepEqual(findHighlightRanges(['An oﬃce policy'], 'office'), [
    { index: 0, start: 3, end: 7 },
  ])
  assert.deepEqual(findHighlightRanges(['An oﬃce policy'], 'FFI'), [{ index: 0, start: 4, end: 5 }])
})

test('unmatched and empty evidence cannot produce a fabricated highlight', () => {
  assert.deepEqual(findHighlightRanges(['Refunds within 30 days.'], 'Refunds within 60 days.'), [])
  assert.deepEqual(findHighlightRanges(['Unrelated page.'], ''), [])
})

test('canonical Unicode combining marks remain attached to the highlighted glyph', () => {
  assert.deepEqual(findHighlightRanges(['Cafe\u0301 policy'], 'CAFÉ'), [
    { index: 0, start: 0, end: 5 },
  ])
})
