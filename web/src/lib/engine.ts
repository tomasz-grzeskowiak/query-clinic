import type { Engine } from './engine-types.ts'

/** What engine/QueryClinic.Wasm exports: text in, JSON out. */
interface RawEngine {
  Catalog(): string
  Diagnose(sql: string): string
  Compare(original: string, rewritten: string): string
  HideValues(sql: string): string
}

/** Loads the C# rule engine. The browser keeps the files, so this is slow only on the first visit. */
export async function loadEngine(): Promise<Engine> {
  // A full address, because the dev server refuses to import its own static files by path.
  const url = new URL(`${import.meta.env.BASE_URL}engine/engine.js`, location.href).href
  const { engine } = (await import(/* @vite-ignore */ url)) as { engine: RawEngine }
  return {
    catalog: () => JSON.parse(engine.Catalog()),
    diagnose: (sql) => JSON.parse(engine.Diagnose(sql)),
    compare: (original, rewritten) => JSON.parse(engine.Compare(original, rewritten)),
    hideValues: (sql) => engine.HideValues(sql),
  }
}
