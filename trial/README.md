# The model trial

Two language models that fit in a browser were asked to rewrite SQL queries and to describe scripts in plain
words. [results.json](results.json) has every answer, a verdict and, for the wrong ones, what is wrong.

| Task                      | Qwen2.5-Coder 1.5B | Qwen3.5 2B |
| ------------------------- | ------------------ | ---------- |
| Rewrite: right            | 3 of 10            | 2 of 10    |
| Rewrite: passes the check | 6 of 10            | 3 of 10    |
| Describe a short script   | 38 of 50           | 14 of 25   |
| Describe the same 25      | 20 of 25           | 14 of 25   |
| Describe a longer script  | 1 of 5             | not asked  |

## What was asked

- **Rewrite**: the ten queries in [queries](queries), together with the problems that Query Clinic found.
- **Describe, short**: the same ten queries and the 40 [sample scripts](../engine/QueryClinic.Tests/Scripts)
  of the parser tests. Qwen3.5 got 25 of them.
- **Describe, longer**: the five [samples](../web/src/lib/samples.ts) of the page.

Both models ran in Chromium with WebLLM at temperature 0. The instructions for Qwen3.5 were worded a little
differently, because they were improved after it had dropped out.

## How it was judged

By hand, each answer read once:

- A **description** is wrong when it says something untrue, or leaves out something that changes what the
  script returns or does. Missing column names do not count.
- A **rewrite** is right when it runs, keeps the meaning and solves the reported problem.

"Passes the check" is the automatic comparison that the page also uses for answers of an AI chat. It compares
texts, so it lets some wrong rewrites through. A test keeps these results up to date.

A first, more lenient count was published as 43 of 50 and 2 of 5 descriptions, and 7 of 10 rewrites that passed
the check for both models. The verdicts here replace it, and the check has become stricter since then.

## Ask again

```bash
cd web
npm run engine
npm run build
npm run trial
```

This downloads the model that the page uses (840 MB), asks it to describe all 55 scripts and prints every answer
that differs from the saved one. The rewriting is not repeated, because the page no longer does it.

A repeat on 2026-12-31, on the same computer, gave the same 55 answers.
