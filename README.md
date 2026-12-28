# Query Clinic

[![CI](https://github.com/tomasz-grzeskowiak/query-clinic/actions/workflows/ci.yml/badge.svg)](https://github.com/tomasz-grzeskowiak/query-clinic/actions/workflows/ci.yml)
[![Deploy](https://github.com/tomasz-grzeskowiak/query-clinic/actions/workflows/deploy.yml/badge.svg)](https://tomasz-grzeskowiak.github.io/query-clinic/)

**Live demo: [tomasz-grzeskowiak.github.io/query-clinic](https://tomasz-grzeskowiak.github.io/query-clinic/)**

Paste a T-SQL query and see what is wrong with it, why it matters and how to fix it. 20 checks for
SQL Server run in the browser, so the query never leaves your computer.

![A query is pasted, six problems are underlined and scored 14 of 20, and one click fixes two of them](docs/screenshots/animation.webp)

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

## Does it make a difference?

Ten of the 20 checks were measured on SQL Server 2025, with a made-up shop of 2,000,000 orders. Each
query ran before and after the fix.

![Table of the measurements: pages read, time and rows before and after each fix](docs/screenshots/measured.webp)

- **Slow queries**: a calculation on a date column read 6,366 pages, and 179 after the fix. A cursor over
  20,000 rows took 21 seconds, and one `UPDATE` did the same in 0.3 seconds.
- **Wrong results**: `NOT IN` found none of the 5,045 customers without an order, because some orders had no
  customer. `BETWEEN` lost 1,821 orders of the last day.
- **No gain**: SQL Server turned `COUNT(*) > 0` into the same work as `EXISTS`. SQL Server 2025 also solves
  optional parameters on its own, and there `OPTION (RECOMPILE)` even cost a little more.

These are middle values of 7 runs on one computer with the data in memory. Other data, indexes or hardware
give other numbers. For six of the checks the fix is the ready-made one of Query Clinic, for the others
its advice was followed by hand. The queries are in
[Cases.cs](engine/QueryClinic.Measure/Cases.cs), the results in
[measurements.json](web/src/lib/measurements.json).

## What it cannot do

The checks see the text only: no indexes, no row counts, no execution plan. 20/20 means that none of
the 20 patterns was found, not that the query is fast. Comparing two queries also works on their text
and is no proof that they return the same rows.

## Why the AI has such a small part

The first plan was to let a model in the browser rewrite queries. Two models that fit in a browser were
tried before anything was built around them:

| Task                                  | Qwen2.5-Coder 1.5B                 | Qwen3.5 2B          |
| ------------------------------------- | ---------------------------------- | ------------------- |
| Rewrite a query with known problems   | 3 of 10 right                      | 2 of 10 right       |
| Say in plain words what a script does | 38 of 50 short ones, 1 of 5 longer | 14 of 25 short ones |

So finding, explaining and fixing is done by tested rules, and the model got the one task the rules
cannot do. The answers were judged by hand, so the numbers are a guide and not a benchmark. Every
question, answer and verdict is in [trial](trial/README.md).

The failed rewrites were useful in another way: they showed what the check of a rewritten query has to
notice, such as a filter that quietly disappears.

## How it is built

```
engine/QueryClinic.Rules   the rules, the fixes and the comparison (C#)
engine/QueryClinic.Wasm    the same code as WebAssembly for the browser
engine/QueryClinic.Tests   tests of every rule, every fix and 40 sample scripts
engine/QueryClinic.Measure runs the queries on a real SQL Server, before and after the fix
trial/                     what the language models were asked, what they answered and what was wrong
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
| `npm run animation`                    | Record the animation again                       |
| `npm run trial`                        | Ask the model again (downloads 840 MB)           |

To measure again you need a SQL Server that you may fill with test data. It creates a database named
`QueryClinicShop` and replaces it if it exists. With Docker, where `ACCEPT_EULA=Y` accepts Microsoft's
licence:

```bash
docker run -d --rm --name query-clinic-sql --cpus 4 --memory 4g -p 127.0.0.1:14399:1433 \
  -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<password>' mcr.microsoft.com/mssql/server:2025-latest
export QUERY_CLINIC_SQL='Server=127.0.0.1,14399;User ID=sa;Password=<password>;TrustServerCertificate=true'
dotnet run -c Release --project engine/QueryClinic.Measure
```

It takes about five minutes and writes the results into the page.

## Credits

**Author: Tomasz Grześkowiak** · [Portfolio](https://tomasz-grzeskowiak.github.io/) ([this project in my portfolio](https://tomasz-grzeskowiak.github.io/#/project/query-clinic)) · [LinkedIn](https://www.linkedin.com/in/tomasz-grzeskowiak)<br>
Concept, design and code, with AI support in coding.

Built on ScriptDom (MIT), WebLLM (Apache 2.0), CodeMirror (MIT) and React (MIT). The optional model is
Qwen2.5-Coder 1.5B (Apache 2.0). Typefaces: Optician Sans and Atkinson Hyperlegible (SIL OFL 1.1).
Not connected with Microsoft.

Released under the [MIT License](LICENSE).
