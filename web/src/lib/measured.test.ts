import { expect, it } from 'vitest'
import { gain, measuredLine, time, type Measurement } from './measured.ts'

const measured = (pages: [number, number], ms: [number, number]) =>
  ({
    before: { pages: pages[0], ms: ms[0] },
    after: { pages: pages[1], ms: ms[1] },
  }) as Measurement

it('names the bigger gain and leaves out noise', () => {
  expect(gain(measured([6366, 179], [80, 40]))).toBe('36× fewer pages')
  expect(gain(measured([100, 100], [2984, 737]))).toBe('4× faster')
  expect(gain(measured([8330, 8330], [198, 201]))).toBeUndefined()
  expect(gain(measured([3, 19], [1, 1.9]))).toBeUndefined()
})

it('writes short times in a readable unit', () => {
  expect([time(21254.8), time(301.6), time(3.8)]).toEqual(['21.3 s', '302 ms', '3.8 ms'])
})

it('says nothing about a rule that was not measured', () => {
  expect(measuredLine('order-by-number')).toBeUndefined()
  expect(measuredLine('not-in-null')).toMatch(/returned 0 rows/)
  expect(measuredLine('count-instead-of-exists')).toMatch(/no difference/)
})
