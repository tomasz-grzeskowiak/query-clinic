import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import type { Reply, Request } from '../lib/ai-protocol.ts'
import { PlainWords } from './PlainWords.tsx'

/** Stands in for the real worker, which would download 840 MB. */
class FakeWorker extends EventTarget {
  static last: FakeWorker
  sent: Request[] = []
  terminated = false
  constructor() {
    super()
    FakeWorker.last = this
  }
  postMessage(request: Request) {
    this.sent.push(request)
  }
  terminate() {
    this.terminated = true
  }
  answer(data: Reply) {
    act(() => void this.dispatchEvent(new MessageEvent('message', { data })))
  }
}

const gpu = (features: string[]) =>
  vi.stubGlobal('navigator', {
    ...navigator,
    gpu: { requestAdapter: async () => ({ features: new Set(features) }) },
  })

beforeEach(() => {
  localStorage.clear()
  vi.stubGlobal('Worker', FakeWorker)
})
afterEach(() => vi.unstubAllGlobals())

it('says what is missing when the browser cannot run the model', async () => {
  render(<PlainWords sql="SELECT 1;" readable />)
  expect(await screen.findByText(/needs WebGPU/)).toBeVisible()
  expect(screen.queryByRole('button')).toBeNull()
})

it('downloads only after a click, then reads the query back', async () => {
  gpu(['shader-f16'])
  const { rerender } = render(<PlainWords sql="SELECT 1;" readable />)
  await userEvent.click(await screen.findByRole('button', { name: 'Download the model (840 MB)' }))

  const worker = FakeWorker.last
  expect(worker.sent).toEqual([{ type: 'load' }])
  worker.answer({ type: 'progress', share: 0.42 })
  expect(screen.getByText('42%')).toBeVisible()

  worker.answer({ type: 'ready' })
  await userEvent.click(screen.getByRole('button', { name: 'Read it back to me' }))
  expect(worker.sent[1]).toMatchObject({ type: 'describe' })
  worker.answer({ type: 'text', text: 'Returns the number 1.' })
  worker.answer({ type: 'done' })
  expect(screen.getByText('Returns the number 1.')).toBeVisible()
  expect(screen.getByText(/It can be wrong/)).toBeVisible()

  rerender(<PlainWords sql="SELECT 2;" readable />)
  expect(screen.getByText('The query has changed since then.')).toBeVisible()
})

it('can stop the download and recover from an error', async () => {
  gpu(['shader-f16'])
  render(<PlainWords sql="SELECT 1;" readable />)
  await userEvent.click(await screen.findByRole('button', { name: /Download/ }))
  await userEvent.click(screen.getByRole('button', { name: 'Cancel' }))
  expect(FakeWorker.last.terminated).toBe(true)

  await userEvent.click(screen.getByRole('button', { name: /Download/ }))
  FakeWorker.last.answer({ type: 'error', message: 'No connection.' })
  expect(screen.getByRole('alert')).toHaveTextContent('No connection.')
  expect(screen.getByRole('button', { name: 'Try again' })).toBeVisible()
})
