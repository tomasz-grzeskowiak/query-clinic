// The language model runs in its own thread, so that typing stays smooth. The 6 MB library is
// downloaded together with this file, which happens only after a click.
import { CreateMLCEngine, deleteModelAllInfoInCache, type MLCEngine } from '@mlc-ai/web-llm'
import { model, type Reply, type Request } from './ai-protocol.ts'

let engine: MLCEngine | undefined
const reply = (message: Reply) => postMessage(message)

async function handle(request: Request) {
  switch (request.type) {
    case 'load':
      engine ??= await CreateMLCEngine(model.id, {
        initProgressCallback: ({ progress }) => reply({ type: 'progress', share: progress }),
      })
      return reply({ type: 'ready' })

    case 'describe': {
      const chunks = await engine!.chat.completions.create({
        messages: request.messages,
        temperature: 0,
        max_tokens: 160,
        stream: true,
      })
      let text = ''
      for await (const chunk of chunks) {
        text += chunk.choices[0]?.delta.content ?? ''
        reply({ type: 'text', text })
      }
      return reply({ type: 'done' })
    }

    case 'stop':
      return engine?.interruptGenerate()

    case 'remove':
      await engine?.unload()
      engine = undefined
      await deleteModelAllInfoInCache(model.id)
      await deleteRest()
      return reply({ type: 'removed' })
  }
}

/** The library leaves the list of the model's files behind. */
async function deleteRest() {
  const cache = await caches.open('webllm/model')
  const rest = (await cache.keys()).filter((r) => r.url.includes(model.id))
  await Promise.all(rest.map((r) => cache.delete(r)))
}

addEventListener('message', (event: MessageEvent<Request>) => {
  handle(event.data).catch((error: unknown) =>
    reply({ type: 'error', message: error instanceof Error ? error.message : String(error) }),
  )
})
