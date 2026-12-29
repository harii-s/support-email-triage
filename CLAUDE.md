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

## Design ownership (mandatory)
Hari designs; you teach, question, review and build. Follow the "Design ownership
protocol" (section 2a of the Horizon AI Context page in Confluence).
- Never propose architecture, solution structure or an LLD before Hari's draft exists.
- Respect the mode word at the start of a prompt: LEARN / QUESTION / REVIEW / BUILD.
- In BUILD mode, implement exactly the approved design and Hari's test cases.
  If the design looks wrong or incomplete, STOP and flag it. Never change it silently.
- Never modify Hari's tests to make code pass.
- Before a merge, be ready to quiz Hari on the code (explain-back).
