// Publishes the C# rule engine as WebAssembly and puts it where Vite serves static files.
import { execFileSync } from 'node:child_process'
import { cpSync, mkdtempSync, readdirSync, rmSync, statSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const root = join(import.meta.dirname, '../..')
const target = join(import.meta.dirname, '../public/engine')
const out = mkdtempSync(join(tmpdir(), 'query-clinic-'))

execFileSync(
  'dotnet',
  [
    'publish',
    join(root, 'engine/QueryClinic.Wasm'),
    '-c',
    'Release',
    '-o',
    out,
    '--nologo',
    '-v',
    'q',
  ],
  { stdio: 'inherit' },
)

rmSync(target, { recursive: true, force: true })
// GitHub Pages compresses files itself and does not use the ready-made .gz and .br copies.
cpSync(join(out, 'wwwroot'), target, { recursive: true, filter: (f) => !/\.(gz|br)$/.test(f) })
rmSync(out, { recursive: true, force: true })

const size = (dir: string): number =>
  readdirSync(dir, { withFileTypes: true }).reduce(
    (sum, e) =>
      sum + (e.isDirectory() ? size(join(dir, e.name)) : statSync(join(dir, e.name)).size),
    0,
  )
console.log(
  `Engine ready in public/engine, ${(size(target) / 1048576).toFixed(1)} MB before compression`,
)
