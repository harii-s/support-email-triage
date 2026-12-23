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
- Golden set is the eval answer key: only `subject` and `body` may be sent to the model.
- Never use golden emails as prompt examples.
- Change labels only with the user's approval.
- Terse answers.
- Ask before consequential changes.
- Secrets in user-secrets only.
- Public repo: no personal data.
- No clean architecture yet.
