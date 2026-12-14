# Testing and validation report

Status as reported on 14 December 2026 across final deployment and closure verification.

| Check | Result |
|---|---|
| Backend xUnit | 113/113 passed |
| Frontend Vitest | 27/27 passed across 16 files |
| Backend Release build | 0 warnings, 0 errors |
| Frontend TypeScript/build | 0 errors; initial bundle 527.66 kB, above 500 kB warning budget |
| NuGet vulnerability audit | 0 reported vulnerable packages |
| Docker health | 3/3 healthy (`workweave-sqlserver`, `workweave-backend`, `workweave-frontend`) |
| Filtered line / branch coverage | 91.87% / 79.05% (`./coverlet.runsettings`) |
| Unfiltered line / branch coverage | 54.56% / 72.63% |

Filtered coverage excludes generated EF migrations/snapshot and `[GeneratedCodeAttribute]`; `[CompilerGeneratedAttribute]` was removed from exclusions so async business code remains included in coverage measurement. Both figures must be retained transparently.

## Runtime evidence

- Refresh token migration (`20261214085140_AddRefreshTokens`) applied after `WITH CHECKSUM` + `RESTORE VERIFYONLY` backup verification; pre-existing business row counts remained unchanged.
- Refresh rotation, replay rejection, family revocation, expiry, logout and inactive-user checks passed. Five parallel refresh requests produced one `200 OK` and four `401 Unauthorized` responses.
- Legacy `/api/*` and `/api/v1/*` routes, `X-Api-Version: 1.0`, unsupported `X-Api-Version: 2.0` (`400`), and role guards passed.
- Earlier live tests covered parallel task claim/approve/reject/revise with one success and `409 Conflict` responses, SLA timeout routing, employee revision and scoped analytics.
- Final workflow lifecycle and PULSE checks passed; MVC Diagnostics (`/mvc/Diagnostics`) and Bootstrap Lab (`/admin/bootstrap-lab`) browser smoke checks passed (followed by Shadow DOM `:host` CSS variable contrast polish redeployed to `workweave-frontend`).
- SQL views, functions, stored procedures and joins (`database/01..03*.sql`) plus Assessment 2 (`assessments/WorkWeave.SqlConsoleCheckpoint`) executed against an isolated SQL Server database copy (`WorkWeaveSqlVerifyDb`), which was dropped afterward.
- Earlier live Gemini generation and complete AI-generated workflow execution passed; final deployment preserved provider configuration without consuming additional Gemini quota.

## Limitations

Live browser token recovery was blocked by `webview_browser` `evaluate`/`localStorage` restrictions; interceptor behavior was verified in Vitest (`auth.interceptor.spec.ts`). Ollama live integration, live Kubernetes cluster deployment, live SonarQube scan and remote CI run for updated `.github/workflows/ci.yml` are not verified. Correlation keys are non-unique (`IX_WorkflowInstances_CorrelationKey`); do not claim submission idempotency. A visual drag-and-drop designer and standalone manual schema builder are not implemented. No independent penetration test or production load test is claimed.

Retain original verification logs and redacted screenshots separately without raw tokens, passwords, or API keys.
