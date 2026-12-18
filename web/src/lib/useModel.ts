import { useCallback, useEffect, useRef, useState } from 'react'
import type { Reply, Request } from './ai-protocol.ts'
import { describeMessages } from './prompt.ts'

export type ModelState =
  | { step: 'checking' }
  | { step: 'unsupported' }
  | { step: 'off'; downloaded: boolean }
  | { step: 'loading'; share: number }
  | { step: 'ready' }
  | { step: 'writing' }
  | { step: 'failed'; message: string }

const downloadedKey = 'query-clinic-model'

/** Remembers that the model is here. Private windows can refuse storage, and then it's just not remembered. */
const memory = {
  get: () => {
    try {
      return localStorage.getItem(downloadedKey) !== null
    } catch {
      return false
    }
  },
  set: (downloaded: boolean) => {
    try {
      if (downloaded) localStorage.setItem(downloadedKey, 'yes')
      else localStorage.removeItem(downloadedKey)
    } catch {
      // Nothing depends on it.
    }
  },
}

async function canRunModel(): Promise<boolean> {
  try {
    const gpu = (
      navigator as { gpu?: { requestAdapter(): Promise<{ features: Set<string> } | null> } }
    ).gpu
    const adapter = await gpu?.requestAdapter()
    return adapter?.features.has('shader-f16') ?? false
  } catch {
    return false
  }
}

/** The language model in the browser: download, ask, stop, remove. */
export function useModel() {
  const [state, setState] = useState<ModelState>({ step: 'checking' })
  const [answer, setAnswer] = useState<{ sql: string; text: string }>()
  const worker = useRef<Worker>(null)

  useEffect(() => {
    let current = true
    void canRunModel().then((can) => {
      if (current)
        setState(can ? { step: 'off', downloaded: memory.get() } : { step: 'unsupported' })
    })
    return () => {
      current = false
      worker.current?.terminate()
      worker.current = null
    }
  }, [])

  const send = useCallback((request: Request) => {
    if (!worker.current) {
      worker.current = new Worker(new URL('./ai.worker.ts', import.meta.url), { type: 'module' })
      worker.current.addEventListener('message', ({ data }: MessageEvent<Reply>) => {
        switch (data.type) {
          case 'progress':
            return setState({ step: 'loading', share: data.share })
          case 'ready':
            memory.set(true)
            return setState({ step: 'ready' })
          case 'text':
            return setAnswer((a) => a && { ...a, text: data.text })
          case 'done':
            return setState({ step: 'ready' })
          case 'removed':
            memory.set(false)
            setAnswer(undefined)
            return setState({ step: 'off', downloaded: false })
          case 'error':
            return setState({ step: 'failed', message: data.message })
        }
      })
      worker.current.addEventListener('error', () =>
        setState({ step: 'failed', message: 'The model could not be started.' }),
      )
    }
    worker.current.postMessage(request)
  }, [])

  return {
    state,
    answer,
    load() {
      setState({ step: 'loading', share: 0 })
      send({ type: 'load' })
    },
    describe(sql: string) {
      setAnswer({ sql, text: '' })
      setState({ step: 'writing' })
      send({ type: 'describe', messages: describeMessages(sql) })
    },
    stop: () => send({ type: 'stop' }),
    remove: () => send({ type: 'remove' }),
    cancel() {
      // A download cannot be stopped from inside. The finished parts stay in the browser's cache.
      worker.current?.terminate()
      worker.current = null
      setState({ step: 'off', downloaded: false })
    },
  }
}
