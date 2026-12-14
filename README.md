# WORKWEAVE

**WORKWEAVE** is an enterprise workflow automation, dynamic intake, approval governance, and process intelligence platform built with **ASP.NET Core 10**, **Entity Framework Core 10**, **SQL Server 2022**, **Angular 22**, and **Docker**.

Administrators design, AI-generate, validate, and publish versioned workflows; employees submit schema-validated requests and revisions; approvers claim and adjudicate tasks under SLA monitoring; and analytics expose execution bottlenecks, rework metrics, and Directly-Follows Graphs (DFG).

---

## Core Modules & Capabilities

| Module | Responsibility |
| :--- | :--- |
| **AUTH** | JWT access tokens, SHA-256 hashed refresh-token rotation with reuse/family revocation, active-user JWT validation (`IsActive`), `IPasswordHasher<User>`, and policy-based RBAC |
| **FORMATRIX** | Schema-driven intake forms (`Start.ConfigurationJson.formFields`, including `file` upload fields), dynamic Angular `ReactiveFormsModule` rendering (with condition-based fallback), and authoritative backend `FormPayloadValidator` enforcement |
| **NEXFLOW** | Versioned definitions (`Draft` / `Published`), queue-based BFS reachability validation (`WorkflowGraphValidator`), conditional routing, persistent transactional Email Notifications outbox (`NotificationOutboxMessages`, MailKit SMTP), secure File Attachments (`WorkflowAttachments`), SLA `BackgroundService` monitoring (with upcoming-deadline warnings & breach escalation), SQL Server `RowVersion` optimistic concurrency (`409 Conflict`), and `EmployeeRevision` resubmission |
| **PULSE** | Real SQL Server analytics (`Total`, `Pending`, `Running`, `WaitingForApproval`, `WaitingForRevision`, `Completed`, `Rejected`, `Failed`, `Cancelled`), completion rate/duration, SLA breach rate, `AttemptNumber > 1` rework, bottlenecks, frequent paths, DFG, and Advanced SLA Reporting (`GET /api/analytics/sla-report` & formula-safe CSV `/export`) |
| **WEAVE AI** | `IAiWorkflowProvider` abstraction supporting **Gemini** REST API (header-only `x-goog-api-key`), optional **Ollama**, and **LocalHeuristic** fallback with explicit provenance, graph validation, and human-in-the-loop draft saving (never auto-publishing) |
| **Diagnostics & Demos** | Server-rendered ASP.NET Core MVC/Razor portal (`/mvc/Diagnostics`) and isolated Shadow DOM Bootstrap 5 Lab (`/admin/bootstrap-lab`) |

---

## Architecture & Technology Stack

| Layer | Technology | Key Paths |
| :--- | :--- | :--- |
| **Backend API & MVC** | ASP.NET Core 10 (`net10.0`), `Asp.Versioning.Mvc`, Serilog, OpenAPI/Swagger UI, MVC/Razor | `backend/WorkWeave.API/Program.cs`, `Controllers/*.cs`, `Views/` |
| **Persistence** | EF Core 10.0.15, SQL Server 2022 (`WorkWeaveDb` — 13 tables after pending `AddNotificationsAndAttachments`, `RowVersion`, Views/SPs/UDFs) | `backend/WorkWeave.API/Data/`, `database/*.sql` |
| **Security & Errors** | JWT + `RefreshTokens`, RBAC policies, `GlobalExceptionHandler` (`ProblemDetails`) | `backend/WorkWeave.API/Auth/`, `Middleware/` |
| **Workflow & AI** | NEXFLOW Engine, SLA Monitor, MailKit Outbox Notifications, Secure File Attachments, PULSE Analytics & SLA Reporting, WEAVE AI (`Gemini` / `Ollama` / `LocalHeuristic`) | `backend/WorkWeave.API/Workflows/` |
| **Frontend SPA** | Angular 22 (Standalone, Signals, `OnPush`, Reactive Forms, single-flight refresh interceptor), Bootstrap 5 Lab | `frontend/src/app/` |
| **Container Stack** | Multi-stage `.NET 10` & `Node 22` + `Nginx 1.27-alpine`, optional `mailpit` profile (`--profile email-test`), Docker Compose | `docker-compose.yml`, `backend/WorkWeave.API/Dockerfile`, `frontend/Dockerfile` |
| **Testing & Quality** | xUnit, Moq, `WebApplicationFactory`, SQLite EF tests, Coverlet, Vitest + `@vitest/coverage-v8`, SonarQube config | `backend/WorkWeave.API.Tests/`, `frontend/src/app/**/*.spec.ts`, `sonar-project.properties` |

---

## User Roles & Capabilities

| Role | Access Scope |
| :--- | :--- |
| **Admin** | Manage users (`POST /api/users`, `PATCH /api/users/{userId}/status`), configure/edit/version/publish workflows, generate editable drafts via WEAVE AI, view all workflow instances and PULSE analytics, access `/admin/bootstrap-lab`, and adjudicate tasks (cannot bypass submitter ownership on Employee Revision endpoints). |
| **Employee** | View active published workflows, submit dynamic schema-validated requests, track personal request status/audit history, revise and resubmit personal `WaitingForRevision` requests, and view personal PULSE analytics. |
| **Approver** | View role-assigned/claimed tasks, claim `Pending` tasks, approve or reject with comments, view task-relevant instance details, and view relevant PULSE analytics. |

---

## Environment Variable Setup

Never commit `.env` or hardcode database passwords, JWT signing keys, or AI API keys. From the repository root:

```bash
cp .env.example .env
```

Update `.env` with secure local values before running the API or Docker Compose:

| Variable | Purpose |
| :--- | :--- |
| `MSSQL_SA_PASSWORD` | SQL Server `sa` password (strong complexity required by SQL Server) |
| `ConnectionStrings__DefaultConnection` | Local API SQL Server connection (`Server=localhost,1433;...`; Docker Compose overrides host to `Server=sqlserver,1433`) |
| `Jwt__Issuer`, `Jwt__Audience`, `Jwt__SigningKey`, `Jwt__AccessTokenExpirationMinutes` | JWT configuration (`Jwt__SigningKey` must be at least 32 UTF-8 bytes) |
| `SeedAdmin__Email`, `SeedAdmin__Password`, `SeedAdmin__FullName`, `SeedAdmin__Department` | Initial Admin bootstrap account (seeded idempotently if absent; no default password published in repository) |
| `WeaveAi__Provider`, `WeaveAi__Model`, `WeaveAi__ApiKey`, `WeaveAi__Endpoint`, `WeaveAi__TimeoutSeconds`, `WeaveAi__AllowLocalFallback` | Backend-only WEAVE AI configuration (for live Gemini: `Provider=Gemini`, `Model=gemini-3.5-flash-lite`, `AllowLocalFallback=false`) |
| `Notifications__Enabled`, `Notifications__SmtpHost`, `Notifications__SmtpPort`, `Notifications__UseSsl`, `Notifications__UseStartTls`, `Notifications__Username`, `Notifications__Password`, `Notifications__SenderEmail`, `Notifications__SenderName`, `Notifications__UpcomingSlaWarningMinutes` | Backend-only SMTP notification settings (`Enabled=false` by default; optional Mailpit capture in Docker via `--profile email-test`) |
| `Attachments__StorageRootPath`, `Attachments__MaxFileSizeBytes`, `Attachments__MaxFilesPerRequest` | Backend attachment storage root outside `wwwroot` (`./storage/attachments` locally, `/app/storage/attachments` volume in Docker), max size (`10485760` = 10 MB), max files per instance (`5`) |
| `ASPNETCORE_ENVIRONMENT`, `OpenApi__Enabled`, `BACKEND_PORT`, `FRONTEND_PORT`, `MAILPIT_SMTP_PORT`, `MAILPIT_UI_PORT` | Runtime, OpenAPI/Swagger exposure (`true` in Compose), and host port overrides (`5124`, `4200`, `1025`, `8025` defaults) |

---

## Local Development Setup

### Prerequisites
- **.NET 10 SDK**
- **Node.js 24+** (or 22+) and **npm 11+**
- **Docker Desktop** with Compose (SQL Server 2022 runs on `linux/amd64`, including Apple Silicon)

### 1. Start SQL Server Only
```bash
docker compose --env-file .env up -d sqlserver
```

### 2. Review & Apply EF Core Migrations (Only After Backup on Existing DBs)
```bash
# Inspect pending migrations before applying
dotnet ef migrations list --project backend/WorkWeave.API

# Apply migrations to local/target database
dotnet ef database update --project backend/WorkWeave.API
```

### 3. Run the Backend API
```bash
# Optional: reset admin@workweave.local password interactively via masked prompt
dotnet run --project backend/WorkWeave.API -- --reset-admin-password

# Start ASP.NET Core API (listens on http://localhost:5124 by default in Development)
dotnet run --project backend/WorkWeave.API
```

### 4. Run the Angular Frontend
```bash
npm --prefix frontend ci
npm --prefix frontend start
```
Open `http://localhost:4200`. Local development uses `frontend/src/environments/environment.ts` (`apiBaseUrl: 'http://localhost:5124'`) or `frontend/proxy.conf.json`.

---

## Docker Compose Full-Stack Deployment

`docker-compose.yml` orchestrates `sqlserver`, `backend`, and `frontend` while preserving the existing `workweave_sqlserver_data_fresh` volume, mounts `workweave_attachments_data:/app/storage/attachments` for uploaded files, and defines an optional `mailpit` container under `profiles: ["email-test"]` for local SMTP capture.

- **Database preservation rule:** Always back up `WorkWeaveDb` and verify pending EF migrations (such as `20261214105907_AddNotificationsAndAttachments`) before applying updates (`dotnet ef database update`). Startup does not auto-migrate SQL Server. **Never run `docker compose down -v`** on a database you intend to retain.
- Production Angular builds use `frontend/src/environments/environment.prod.ts` (`apiBaseUrl: ''`), so browser requests use same-origin `/api/...` paths and **Nginx** (`frontend/nginx.conf`) proxies `/api/` and `/health` to `http://backend:8080`.
- Stop local `dotnet run` or `ng serve` processes bound to ports `5124` / `4200` first (or override `BACKEND_PORT` / `FRONTEND_PORT` in `.env`).

```bash
# Validate Compose syntax & environment variables
docker compose --env-file .env config --quiet

# Build and start containers cleanly (add `--profile email-test` to enable Mailpit on :8025)
docker compose --env-file .env up -d --build

# Inspect container status and logs
docker compose ps
docker compose logs -f backend frontend

# Stop containers without deleting volumes
docker compose stop
```

---

## Testing & Verification

### Backend (.NET 10 + xUnit + Moq + Coverlet)
```bash
dotnet build WorkWeave.sln --configuration Release
dotnet test WorkWeave.sln --configuration Release --no-build
dotnet test WorkWeave.sln --configuration Release --no-build --collect:"XPlat Code Coverage" --settings ./coverlet.runsettings
```
Reported local v1.1 verification: **0 warnings / 0 errors**, **0 NuGet `NU1903` advisories**, **121 / 121 xUnit tests passing**, **90.96% filtered line coverage** (`76.76%` branch; excludes generated EF migrations/snapshot only) / **53.37% unfiltered line coverage** (`72.24%` branch).

### Frontend (Angular 22 + TypeScript + Vitest)
```bash
cd frontend
npm ci
npx tsc --noEmit -p tsconfig.app.json
npm run build
npx ng test --watch=false --coverage
```
Reported local v1.1 verification: **0 TypeScript errors**, **0 build errors** (`552.38 kB` initial bundle, `52.38 kB` above `500.00 kB` warning budget), **21 / 21 Vitest files (39 / 39 tests) passing**, and **@vitest/coverage-v8 coverage**: **84.64% statements (`4196/4957`), 73.35% branches (`1360/1854`), 66.96% functions (`375/560`), 84.87% lines (`3019/3557`)**. See [docs/TESTING_AND_VALIDATION_REPORT.md](docs/TESTING_AND_VALIDATION_REPORT.md) for detailed results and limitations.

---

## Application URLs & API Reference

| Interface / Surface | Local Dev URL | Docker Compose URL |
| :--- | :--- | :--- |
| **Angular Web App** | `http://localhost:4200/` | `http://localhost:4200/` |
| **Backend Health Check** | `http://localhost:5124/health` | `http://localhost:4200/health` (or `http://localhost:5124/health`) |
| **Swagger UI** *(requires `Development` or `OpenApi__Enabled=true`)* | `http://localhost:5124/swagger/index.html` | `http://localhost:5124/swagger/index.html` |
| **OpenAPI 3.0 Spec** *(requires `Development` or `OpenApi__Enabled=true`)* | `http://localhost:5124/openapi/v1.json` | `http://localhost:5124/openapi/v1.json` |
| **MVC Diagnostics Portal** | `http://localhost:5124/mvc/Diagnostics` | `http://localhost:5124/mvc/Diagnostics` |

### Core REST API Groups (Backward-Compatible `/api/*` & Versioned `/api/v1/*`, `X-Api-Version: 1.0`)
- `POST /api/auth/login`, `POST /api/auth/refresh`, `POST /api/auth/logout`, `GET /api/auth/me`, `GET /api/auth/roles`
- `GET /api/users`, `POST /api/users`, `PATCH /api/users/{userId}/status`
- `GET /api/workflows`, `GET /api/workflows/{id}`, `POST /api/workflows`, `POST /api/workflows/{id}/versions`, `PUT /api/workflows/{id}/versions/{versionId}`, `POST /api/workflows/{id}/versions/{versionId}/publish`
- `POST /api/instances`, `GET /api/instances`, `GET /api/instances/{id}`, `GET /api/instances/{id}/revision`, `POST /api/instances/{id}/revise`
- `GET /api/tasks`, `POST /api/tasks/{taskId}/claim`, `POST /api/tasks/{taskId}/approve`, `POST /api/tasks/{taskId}/reject`
- `GET /api/analytics/overview`, `GET /api/analytics/workflows/{workflowId}`, `GET /api/analytics/workflows/{workflowId}/bottlenecks`, `GET /api/analytics/workflows/{workflowId}/process-graph`, `GET /api/analytics/workflows/{workflowId}/rework`, `GET /api/analytics/sla-report`, `GET /api/analytics/sla-report/export`
- `GET /api/notifications/outbox`
- `POST /api/attachments/upload`, `GET /api/attachments/instances/{instanceId}`, `GET /api/attachments/{attachmentId}/download`, `DELETE /api/attachments/{attachmentId}`
- `POST /api/ai/workflows/generate`

---

## Documentation Index

- [Project Architecture](docs/PROJECT_ARCHITECTURE.md) & [Architecture & Kubernetes Reference](docs/ARCHITECTURE_AND_KUBERNETES.md)
- [Security Review](docs/SECURITY_REVIEW.md)
- [Testing & Validation Report](docs/TESTING_AND_VALIDATION_REPORT.md)
- [Live Demo Script](docs/CAPSTONE_DEMO_SCRIPT.md)
- [Release Checklist](docs/RELEASE_CHECKLIST.md)
- [Git Workflow](docs/GIT_WORKFLOW.md) (`main` stable branch, `feature/<scope>` PRs via [pull_request_template.md](.github/pull_request_template.md))
- [HCL Syllabus Compliance Matrix](docs/HCL_WORKWEAVE_COMPLIANCE_MATRIX.md)
