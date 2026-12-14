# Security review

Scope: reported local WORKWEAVE implementation and regression results, not an independent penetration test or certification.

| Risk area | Reported controls and remaining considerations |
|---|---|
| Access control | Admin/Employee/Approver RBAC, owner-only revision access, active-user JWT validation, instance-scoped attachment authorization, Admin-only outbox visibility, and role-scoped SLA reporting |
| Authentication | JWT access tokens, SHA-256 hashed refresh tokens, rotation, replay-family revocation, logout and deactivation checks; use HTTPS and secure client token handling in production |
| Injection | EF Core data access, schema and graph validation, HTML-encoded email template rendering, and CSV spreadsheet formula neutralization (`=`, `+`, `-`, `@`, tab, CR prefixed); review any raw SQL separately |
| Data protection | Local ignored `.env` and `storage/` paths, non-public attachment storage outside `wwwroot`, magic-byte + OOXML `.docx` content validation, canonical root path-traversal checks, `X-Content-Type-Options: nosniff` downloads, no committed secrets reported; rotate exposed credentials and protect backups |
| Misconfiguration | Environment-based settings and Nginx proxy; review production CORS, TLS, SMTP/TLS settings (`Notifications__UseSsl` / `UseStartTls`), Swagger exposure (`OpenApi__Enabled`) and error responses |
| CSRF | Bearer-token API authentication differs from cookie-based authentication; MVC `[ValidateAntiForgeryToken]` / `asp-antiforgery="true"` is configured. Verify negative antiforgery cases and any cookie-based flows |
| Dependency integrity | Final NuGet audit reported zero vulnerable packages; frontend `npm audit` and broader supply-chain controls are not established by that result |
| Logging and errors | Serilog, `GlobalExceptionHandler` (`ProblemDetails`) and audit history; tested logs reportedly contained no sampled plaintext tokens/passwords. This is not exhaustive leakage assurance |
| Concurrency and abuse | SQL Server `RowVersion` and conflict handling (`409 Conflict`); refresh concurrency verified. Rate limiting and denial-of-service resistance require separate review |
| AI security | Graph validation, explicit publication, provider provenance and configured fallback; treat generated output as untrusted and avoid sensitive prompt content |

## Operational safeguards

Use least-privilege database credentials where practical, strong signing keys, TLS, restricted production diagnostics, protected backups and periodic dependency audits. Do not publish `.env`, raw tokens, API keys, database backups or real employee data. Review browser token storage and XSS defenses. A live SonarQube quality gate and independent security assessment remain unverified.
