# SupportTriage

POC: triages support emails with one structured-output LLM call.
Output: category, priority, title, summary, extracted fields, confidence.

## Stack
- C#, .NET 11, console app
- Microsoft.Extensions.AI (`IChatClient`)
- Provider: Groq, `openai/gpt-oss-120b`, chosen by configuration

## Layout
- `SupportTriage.slnx`
- `src/SupportTriage.Poc`
- `labels/golden-set.json` (test data, added by the user)

## Rules
- Never edit labels to make an eval pass.
- Terse answers.
- Ask before consequential changes.
- Secrets in user-secrets only.
- Public repo: no personal data.
- No clean architecture yet.
