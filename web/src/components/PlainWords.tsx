import { model } from '../lib/ai-protocol.ts'
import { longestForModel } from '../lib/prompt.ts'
import { useModel } from '../lib/useModel.ts'
import { trial } from '../lib/trial.ts'

/** A small language model that says what the query does, for comparing with what it was meant to do. */
export function PlainWords({ sql, readable }: { sql: string; readable: boolean }) {
  const ai = useModel()
  const { state, answer } = ai
  const tooLong = sql.length > longestForModel

  return (
    <section className="sheet opinion" aria-labelledby="plain-words">
      <h3 id="plain-words">Does it do what you meant?</h3>
      <p>
        A small AI model reads the query back to you in plain words. If that is not what you had in
        mind, look at the query again.
      </p>

      {state.step === 'unsupported' && (
        <p className="depends">
          This browser or graphics card cannot run the model. It needs WebGPU, which works in
          current Chrome and Edge on most computers. Everything else on this page works without it.
        </p>
      )}

      {state.step === 'off' && (
        <>
          <div className="row">
            <button type="button" className="button" onClick={ai.load}>
              {state.downloaded ? 'Start the model' : `Download the model (${model.size})`}
            </button>
          </div>
          {!state.downloaded && (
            <p className="depends">
              {model.name} comes from Hugging Face once and then stays in this browser. Your query
              is not sent anywhere.
            </p>
          )}
        </>
      )}

      {state.step === 'loading' && (
        <div className="row">
          <progress value={state.share} max={1} aria-label="Getting the model ready" />
          <span>{Math.round(state.share * 100)}%</span>
          <button type="button" className="button quiet" onClick={ai.cancel}>
            Cancel
          </button>
        </div>
      )}

      {(state.step === 'ready' || state.step === 'writing') && (
        <div className="row">
          {state.step === 'writing' ? (
            <button type="button" className="button" onClick={ai.stop}>
              Stop
            </button>
          ) : (
            <button
              type="button"
              className="button"
              disabled={!readable || tooLong}
              onClick={() => ai.describe(sql)}
            >
              Read it back to me
            </button>
          )}
          {state.step === 'ready' && (
            <button type="button" className="button quiet" onClick={ai.remove}>
              Remove the model
            </button>
          )}
        </div>
      )}
      {state.step === 'ready' && tooLong && (
        <p className="depends">
          This script is too long for the model. Try one statement at a time.
        </p>
      )}

      {state.step === 'failed' && (
        <>
          <p role="alert">The model stopped working: {state.message}</p>
          <div className="row">
            <button type="button" className="button" onClick={ai.load}>
              Try again
            </button>
          </div>
        </>
      )}

      {answer && (
        <div className="answer" aria-live="polite" aria-busy={state.step === 'writing'}>
          <p>{answer.text || 'Reading…'}</p>
          {answer.sql !== sql && <p className="depends">The query has changed since then.</p>}
          <p className="depends">
            It can be wrong. In a trial it described {trial.short.right} of {trial.short.of} short
            scripts correctly, but only {trial.longer.right} of {trial.longer.of} longer ones.
          </p>
        </div>
      )}
    </section>
  )
}
