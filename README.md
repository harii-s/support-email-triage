# support-email-triage
Classifies and prioritizes support emails with an LLM, using .NET and measured eval gates.

## POC results

The POC reads a support email and returns a category, priority, title, summary, extracted fields and a confidence in one LLM call. The question: can it label emails accurately enough, on a labelled set, to pass fixed gates?

| Metric | Gate | Result |
|---|---|---|
| Category | ≥ 85% | 97.5% (39/40) |
| Priority | ≥ 70% | 95% (38/40) |
| P0 recall | ≥ 95% | 100% (6/6) |
| Valid output | 100% | 100% (40/40) |

Model `openai/gpt-oss-120b` (Groq), run on 2026-12-28 (`results/results-20261228-112815.json`). False P0s: 0. Average latency 883 ms. Cost about $0.00078 per email.

**Limits:** 40 synthetic emails, likely too easy. Answers vary slightly between runs. Title and summary are not scored. This is a proof of concept, not a production-ready system.

## How to run the eval

Score a saved results file (no model calls). This reproduces the table above:

```
dotnet test tests/SupportTriage.Evaluation -e Eval__ResultsFile=results-20261228-112815.json
```

Without `-e`, it scores the file named in `tests/SupportTriage.Evaluation/appsettings.json`.

Run the live model (needs `Llm:ApiKey` in user-secrets; saves a new file in `results/`):

```
dotnet test tests/SupportTriage.Evaluation -e Eval__Live=true
```

The test fails if any gate fails.
