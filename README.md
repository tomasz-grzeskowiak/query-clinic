# Query Clinic

[![CI](https://github.com/tomasz-grzeskowiak/query-clinic/actions/workflows/ci.yml/badge.svg)](https://github.com/tomasz-grzeskowiak/query-clinic/actions/workflows/ci.yml)
[![Deploy](https://github.com/tomasz-grzeskowiak/query-clinic/actions/workflows/deploy.yml/badge.svg)](https://tomasz-grzeskowiak.github.io/query-clinic/)

**Live demo: [tomasz-grzeskowiak.github.io/query-clinic](https://tomasz-grzeskowiak.github.io/query-clinic/)**

Paste a T-SQL query and see what is wrong with it, why it matters and how to fix it. 20 checks for
SQL Server run in the browser, so the query never leaves your computer.

![A query with six problems underlined, next to the score 14 of 20 and the explanation of each problem](docs/screenshots/diagnosis.webp)

| A fix, shown before it is used                                                               | Checking the answer of an AI chat                                                                            |
| -------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ |
| ![NOT IN replaced by NOT EXISTS, with the old and the new line](docs/screenshots/fixes.webp) | ![The check notices that the rewritten query lost the filter on Country](docs/screenshots/answer-check.webp) |

<img src="docs/screenshots/phone-dark.webp" alt="The diagnosis on a phone in the dark theme" width="260">

## What it does

- **Finds 20 common problems**: dangerous ones (a `DELETE` without `WHERE`, values pasted into dynamic
  SQL), wrong results (`NOT IN` with `NULL`, `BETWEEN` on dates with a time), slow ones (a function on
  a filtered column, cursors) and some that make a query hard to read.
- **Explains each one**: the place in the query, the reason, what to do and a link to Microsoft Learn.
  When the answer depends on something the text does not show, such as an index, it says so.
- **Offers ready-made fixes** for the simple cases, shown as before and after. Undo works.
- **Writes a prompt** for the AI chat you already use, with the findings and clear rules for the
  answer. Values and comments can be hidden first.
- **Checks the query that comes back**: same columns, tables, filters and values? Which problems are
  solved, and which are new?
- **Reads a query back in plain words** with a small language model in the browser (optional, an
  840 MB download, needs WebGPU).

## What it cannot do

The checks see the text only: no indexes, no row counts, no execution plan. 20/20 means that none of
the 20 patterns was found, not that the query is fast. Comparing two queries also works on their text
and is no proof that they return the same rows.

## Why the AI has such a small part

The first plan was to let a model in the browser rewrite queries. Two models that fit in a browser were
tried before anything was built around them:

| Task                                  | Qwen2.5-Coder 1.5B                 | Qwen3.5 2B          |
| ------------------------------------- | ---------------------------------- | ------------------- |
| Rewrite a query with known problems   | 7 of 10 pass the automatic check   | 7 of 10             |
| Say in plain words what a script does | 43 of 50 short ones, 2 of 5 longer | 18 of 25 short ones |

Some of the rewrites that passed were still wrong, and about one in five explanations of a problem
contained a mistake. So finding, explaining and fixing is done by tested rules, and the model got the
one task the rules cannot do. The answers were judged by hand, so the numbers are a guide and not a
benchmark.

The failed rewrites were useful in another way: they showed what the check of a rewritten query has to
notice, such as a filter that quietly disappears.

## How it is built

```
engine/QueryClinic.Rules   the rules, the fixes and the comparison (C#)
engine/QueryClinic.Wasm    the same code as WebAssembly for the browser
engine/QueryClinic.Tests   tests of every rule, every fix and 40 sample scripts
web/                       the page (React, TypeScript, CodeMirror)
```

- **Parsing**: [ScriptDom](https://github.com/microsoft/SqlScriptDOM), Microsoft's open-source T-SQL
  parser, compiled to WebAssembly with .NET 10. Of 40 sample scripts it read all 40 in the browser;
  the two JavaScript parsers that were tried read 31 and 16.
- **Rules**: each one walks the syntax tree, not the text, so a `NOLOCK` in a comment is not a finding.
  The bad and the good example on the page are also the rule's tests.
- **Page**: static files on GitHub Pages, with no server and no analytics.
- **Local AI**: [WebLLM](https://github.com/mlc-ai/web-llm) in a web worker.
- **Tests**: xUnit for the rules, Vitest for the page's logic, and Playwright for the whole page on
  desktop and phone, including accessibility checks and a test that nothing is sent anywhere.

## Getting started

Requires the .NET 10 SDK and Node.js 24 or newer.

```bash
cd web
npm install
npm run engine     # builds the C# rules into web/public/engine
npm run dev        # http://localhost:5173/query-clinic/
```

| Command                                | What it does                                     |
| -------------------------------------- | ------------------------------------------------ |
| `dotnet test engine/QueryClinic.Tests` | Test the rules (from the root of the repository) |
| `npm test`                             | Test the page's logic                            |
| `npm run e2e`                          | Build the page and test it in a browser          |
| `npm run lint`, `npm run format`       | Lint with oxlint, format with Prettier           |
| `npm run build`                        | Type-check and build to `web/dist`               |
| `npm run screenshots`                  | Take the pictures above again                    |

## Credits

Made by [Tomasz Grześkowiak](https://tomasz-grzeskowiak.github.io/)
([this project in my portfolio](https://tomasz-grzeskowiak.github.io/#/project/query-clinic)), with
AI-assisted development.

Built on ScriptDom (MIT), WebLLM (Apache 2.0), CodeMirror (MIT) and React (MIT). The optional model is
Qwen2.5-Coder 1.5B (Apache 2.0). Typefaces: Optician Sans and Atkinson Hyperlegible (SIL OFL 1.1).
Not connected with Microsoft.

Released under the [MIT License](LICENSE).
