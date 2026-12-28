# Results

Model output only, no labels. Scoring against `labels/golden-set.json` is HZ-18.

- `results-20261223-213100.json`: `openai/gpt-oss-120b`, 2026-12-23. First full 40 run. No temperature set; latency included throttle waits. Prompt and rubric (v1) as committed.
- `results-20261223-231031.json`: `openai/gpt-oss-120b`, 2026-12-23. Re-run with temperature 0 and latency timing fixed. Prompt and rubric (v1) unchanged.
- `results-20261228-112815.json`: `openai/gpt-oss-120b`, 2026-12-28. Live run of the HZ-18 eval, temperature 0. Prompt and rubric (v1) as committed. Eval scores: category 39/40, priority 38/40, P0 recall 6/6, valid 40/40.
