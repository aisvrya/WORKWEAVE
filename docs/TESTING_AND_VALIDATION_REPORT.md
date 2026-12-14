# Testing and validation report

Status as updated on 14 December 2026 across WORKWEAVE v1.1 enhancement and live Docker/SQL Server runtime verification.

| Check | Result |
|---|---|
| Backend xUnit | 121/121 passed (`Release`, SQLite/InMemory/WebApplicationFactory + mocked `IEmailSender`) |
| Frontend Vitest | 39/39 passed across 21 files |
| Backend Release build | 0 warnings, 0 errors |
| Frontend TypeScript/build | 0 errors; initial bundle 552.38 kB (`52.38 kB` above 500 kB warning budget) |
| Frontend V8 coverage (`@vitest/coverage-v8`) | 84.64% statements (`4196/4957`), 73.35% branches (`1360/1854`), 66.96% functions (`375/560`), 84.87% lines (`3019/3557`) |
| NuGet & npm audits | 0 reported vulnerable packages (`dotnet list ... --vulnerable` & online `npm audit`: `0` total) |
| Docker health | 3/3 healthy (`workweave-sqlserver`, `workweave-backend`, `workweave-frontend`); `--profile email-test` (`mailpit`) also verified |
| Filtered line / branch coverage | 90.96% / 76.76% (`./coverlet.runsettings`: `7339/8068` lines, `1811/2359` branches) |
| Unfiltered line / branch coverage | 53.37% / 72.24% (`7802/14617` lines, `2038/2821` branches) |

Filtered coverage excludes generated EF migrations/snapshot and `[GeneratedCodeAttribute]`; `[CompilerGeneratedAttribute]` was removed from exclusions so async business code remains included in coverage measurement. Both figures must be retained transparently.

## Runtime & v1.1 verification notes

- `20261214105907_AddNotificationsAndAttachments` (`CREATE TABLE [NotificationOutboxMessages]`, `CREATE TABLE [WorkflowAttachments]`, additive FKs and indexes) applied to `WorkWeaveDb` after `WITH CHECKSUM` + `RESTORE VERIFYONLY` backup verification (`WorkWeaveDb_pre_v11.bak`); all 11 pre-existing business table row counts remained identical.
- Live Mailpit (`--profile email-test`) runtime test verified `187` unique `EventKey` outbox deliveries (`0` failed) spanning all 7 trigger types (`HumanTaskAssigned`, `WorkflowNotificationStep`, `SlaUpcomingWarning`, `RevisionRequested`, `WorkflowCompleted`, `WorkflowRejected`, `SlaBreachedTimeout`) with escaped HTML rendering (`HTML_ESCAPED=True`). Mailpit was stopped afterward and default 3-container config (`Notifications__Enabled=false`) restored.
- Live Nginx `/api/*` attachment runtime tests verified disguised executable magic-byte rejection (`400`), `.sh` rejection (`400`), `../` path-traversal rejection (`400`), PDF/PNG/OOXML DOCX uploads stored under `/app/storage/attachments` (`app:app`), `X-Content-Type-Options: nosniff` download headers, RBAC `403`, revision attachment add/remove (`AttachmentAdded`/`AttachmentRemoved` audit logs), and completed-instance deletion lock (`400`).
- Live `GET /api/analytics/sla-report` and `/export` verified workflow/status filters, invalid date range (`400`), `/api/v1` parity, and CSV download (`text/csv`).
- Live Docker container restart persistence verified (`workweave-backend` recreated cleanly with `workweave_attachments_data` intact; SHA-256 download matched), plus 6 parallel uploads rejecting binding `6 > 5` (`400`).
- Live browser UI smoke test across `http://localhost:4200` passed (`Admin` Email Outbox summary `20 / 0 / 0`, `PULSE` Advanced SLA Reporting + CSV download, `Employee` `sample-receipt.pdf` upload & submission, `Approver` attachment download & task completion with zero UI error banners).
- v1.1 automated xUnit coverage (`NotificationsAndAttachmentsTests.cs`, `SlaReportingTests.cs`, `V11EndToEndApiTests.cs`) verified notification templates/retries, attachment validation/cleanup, SLA calculations, and CSV formula sanitization.
- Refresh rotation, replay rejection, family revocation, expiry, logout and inactive-user checks passed. Five parallel refresh requests produced one `200 OK` and four `401 Unauthorized` responses.
- Legacy `/api/*` and `/api/v1/*` routes, `X-Api-Version: 1.0`, unsupported `X-Api-Version: 2.0` (`400`), and role guards passed.
- Earlier live tests covered parallel task claim/approve/reject/revise with one success and `409 Conflict` responses, SLA timeout routing, employee revision and scoped analytics.
- Final workflow lifecycle and PULSE checks passed; MVC Diagnostics (`/mvc/Diagnostics`) and Bootstrap Lab (`/admin/bootstrap-lab`) browser smoke checks passed (followed by Shadow DOM `:host` CSS variable contrast polish redeployed to `workweave-frontend`).
- SQL views, functions, stored procedures and joins (`database/01..03*.sql`) executed against an isolated SQL Server database copy (`WorkWeaveSqlVerifyDb`), which was dropped afterward.
- Earlier live Gemini generation and complete AI-generated workflow execution passed; final deployment preserved provider configuration without consuming additional Gemini quota.

## Limitations

Live browser token recovery was blocked by `webview_browser` `evaluate`/`localStorage` restrictions; interceptor behavior was verified in Vitest (`auth.interceptor.spec.ts`). Live Ollama integration, live Kubernetes cluster deployment, live SonarQube scan and remote CI run for `.github/workflows/ci.yml` are not verified locally. Correlation keys are non-unique (`IX_WorkflowInstances_CorrelationKey`); do not claim submission idempotency. A visual drag-and-drop designer and standalone manual schema builder are not implemented. No independent penetration test or production load test is claimed.

Retain original verification logs and redacted screenshots separately without raw tokens, passwords, or API keys.
