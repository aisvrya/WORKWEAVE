# WORKWEAVE

**WORKWEAVE** is an enterprise workflow automation, dynamic intake, approval governance, and process intelligence platform built with **ASP.NET Core 10**, **Entity Framework Core 10**, **SQL Server 2022**, **Angular 22**, and **Docker**.

The platform enables administrators to design, generate, validate, and version structured business workflows, allows employees to submit and revise requests through schema-driven forms, empowers approvers to claim and adjudicate tasks under SLA monitoring, and surfaces live operational bottlenecks and Directly-Follows Graphs (DFG) through analytics.

---

## Core Capabilities

### 1. FORMATRIX (Dynamic Form Schema & Authoritative Validation)
- **Schema-Driven Intake:** Form fields, field types (`string`, `number`, `boolean`, `date`, `select`), defaults, options, and validation rules (`required`, `min`, `max`, `minLength`, `maxLength`, `pattern`) are stored in each workflow's `Start` step (`ConfigurationJson.formFields`).
- **Dynamic Angular Rendering & Fallback:** `EmployeeDashboardComponent` builds Angular `ReactiveFormsModule` controls from `Start.ConfigurationJson.formFields` (or infers fields from transition conditions when no explicit schema is configured).
- **Authoritative Backend Enforcement:** `FormPayloadValidator` enforces `formFields` rules server-side on both initial workflow start and employee resubmission before persisting or transitioning state.
- **Schema Preservation:** Draft updates and version clones in `AdminWorkflowEditorComponent` preserve `Start.ConfigurationJson` and step coordinates across edits.

### 2. NEXFLOW (Workflow Engine, Governance & Employee Revision)
- **Versioned Definitions & Graph Validation:** Workflows maintain immutable `Published` versions alongside editable `Draft` versions. `WorkflowGraphValidator` validates single `Start`, at least one `End`, unique `StepKey`s, valid transitions, role assignments for `HumanApproval` steps, and outgoing paths for `EmployeeRevision` steps.
- **Safe Execution & Conditional Routing:** `ConditionEvaluator` evaluates boolean, comparison, nested JSON path, and `AND`/`OR` rules safely against request JSON without executing arbitrary code. `TransitionResolver` resolves next steps by trigger type, priority, condition match, and default fallback while enforcing a configurable loop limit (`WorkflowEngine:MaxStepsPerExecution`).
- **Human Approval & SLA Monitoring:** `HumanTaskService` supports role-scoped task listing, claiming, approval, rejection (when `AllowRejection` is enabled), and resumption. `SlaMonitorHostedService` periodically checks overdue `WaitingForApproval` tasks, marks SLA breaches, logs `SlaBreached` events, and triggers `OnTimeout` transitions idempotently.
- **Employee Revision & Resubmission:** Rejections routed to an `EmployeeRevision` step pause the same `WorkflowInstance` in `WaitingForRevision`, restrict revision access strictly to the original submitter (`403 Forbidden` for all other users including Admin/Approver), validate updated inputs, redact raw sensitive payloads in `WorkflowEventLog` metadata (`changedFields` + `revisionComment` only), increment `AttemptNumber`, and create a fresh approval `HumanTask`.

### 3. PULSE (Process Intelligence & Operational Analytics)
- **Instance & SLA Telemetry:** Computes instance counts (`Total`, `Pending`, `Running`, `WaitingForApproval`, `WaitingForRevision`, `Completed`, `Rejected`, `Failed`, `Cancelled`), completion rate, average completion duration, SLA breach counts/percentages, and rework rates (`AttemptNumber > 1`) directly from SQL Server data via `EfProcessIntelligenceStore`.
- **Bottlenecks & Path Mining:** Ranks slowest steps (`avg`, `min`, `max` durations), calculates most frequent execution paths, and builds interactive **Directly-Follows Graph (DFG)** node/edge statistics filtered by workflow, date range, and instance status with strict role-based data scoping.

### 4. WEAVE AI (Natural-Language Workflow Draft Generator)
- **Provider Abstraction:** Isolates generation behind `IAiWorkflowProvider` with support for **Gemini** REST API (header-only `x-goog-api-key`), local **Ollama** REST API, and a deterministic **LocalHeuristic** rule-based generator.
- **Human-in-the-Loop Governance:** Clearly distinguishes `Generative AI` from `Rule-Based Generation`, exposes fallback warnings, validates generated drafts against `WorkflowGraphValidator`, allows Admin inline editing of steps/transitions/form schemas, never exposes API keys to Angular or logs, and saves drafts **only** upon explicit Admin confirmation (never auto-publishing).

---

## Architecture & Technology Stack

| Layer | Technology | Key Files |
| :--- | :--- | :--- |
| **Backend API** | ASP.NET Core 10 Web API, C#, OpenAPI/Swagger UI | `backend/WorkWeave.API/Program.cs`, `Controllers/*.cs` |
| **Persistence** | EF Core 10, SQL Server 2022 (`WorkWeaveDb`) | `backend/WorkWeave.API/Data/WorkWeaveDbContext.cs`, `Data/Configurations/*.cs` |
| **Security** | JWT Bearer Auth, `IPasswordHasher<User>`, Policy RBAC | `backend/WorkWeave.API/Auth/`, `Middleware/GlobalExceptionHandler.cs` |
| **Workflow & AI** | NEXFLOW Engine, SLA BackgroundService, PULSE, WEAVE AI | `backend/WorkWeave.API/Workflows/` |
| **Frontend SPA** | Angular 22 (Standalone, Signals, Reactive Forms, Router) | `frontend/src/app/` |
| **Container Stack** | Multi-stage `.NET 10` & `Node 22` + `Nginx 1.27`, Compose | `docker-compose.yml`, `backend/WorkWeave.API/Dockerfile`, `frontend/Dockerfile` |
| **Testing** | xUnit, SQLite EF Tests, `WebApplicationFactory`, Coverlet, Vitest | `backend/WorkWeave.API.Tests/`, `frontend/src/app/**/*.spec.ts` |

---

## User Roles & Capabilities

| Role | Access Scope |
| :--- | :--- |
| **Admin** | Manage users (`POST /api/users`, `PATCH /api/users/{userId}/status`), configure/edit/version/publish workflows, generate editable drafts via WEAVE AI, view all workflow instances and analytics, and claim/adjudicate tasks (cannot bypass submitter ownership on Employee Revision endpoints). |
| **Employee** | View active published workflows, submit dynamic schema-validated requests, track personal request status/audit history, revise and resubmit personal `WaitingForRevision` requests, and view personal PULSE analytics. |
| **Approver** | View role-assigned/claimed tasks, claim `Pending` tasks, approve or reject with comments, view task-relevant instance details, and view relevant PULSE analytics. |

---

## Environment Variable Setup

Never commit `.env` or hardcode database passwords, JWT signing keys, or AI API keys. Start from the template:

```bash
cp .env.example .env
```

Update `.env` with secure local values before running the API or Docker Compose:

| Variable | Purpose |
| :--- | :--- |
| `MSSQL_SA_PASSWORD` | SQL Server `sa` password (strong complexity required by SQL Server) |
| `ConnectionStrings__DefaultConnection` | Local API SQL Server connection (`Server=localhost,1433;...`; Docker Compose overrides host to `Server=sqlserver,1433`) |
| `Jwt__Issuer`, `Jwt__Audience`, `Jwt__SigningKey`, `Jwt__AccessTokenExpirationMinutes` | JWT configuration (`Jwt__SigningKey` must be at least 32 UTF-8 bytes) |
| `SeedAdmin__Email`, `SeedAdmin__Password`, `SeedAdmin__FullName`, `SeedAdmin__Department` | Initial Admin bootstrap account (seeded idempotently if absent) |
| `WeaveAi__Provider`, `WeaveAi__Model`, `WeaveAi__ApiKey`, `WeaveAi__Endpoint`, `WeaveAi__AllowLocalFallback` | Backend-only WEAVE AI provider configuration (`Gemini`, `Ollama`, or `LocalHeuristic`) |
| `ASPNETCORE_ENVIRONMENT`, `BACKEND_PORT`, `FRONTEND_PORT` | Optional Docker runtime & port overrides (`Production`, `5124`, `4200` defaults) |

---

## Local Development Setup

### Prerequisites
- **.NET 10 SDK**
- **Node.js 22+** and npm 11+
- **Docker Desktop** (for SQL Server 2022 container, running on `linux/amd64` including Apple Silicon)

### 1. Start SQL Server Only
```bash
docker compose --env-file .env up -d sqlserver
```

### 2. Apply EF Core Migrations (if initializing a fresh database)
```bash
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
Open `http://localhost:4200`. Local development uses `frontend/src/environments/environment.ts` (`apiBaseUrl: 'http://localhost:5124'`).

---

## Docker Compose Full-Stack Deployment

`docker-compose.yml` orchestrates `sqlserver`, `backend`, and `frontend` while preserving the existing `workweave_sqlserver_data_fresh` volume.

- Production builds use `frontend/src/environments/environment.prod.ts` (`apiBaseUrl: ''`), so browser requests use same-origin `/api/...` paths and **Nginx** (`frontend/nginx.conf`) proxies `/api/` and `/health` to `http://backend:8080`.
- Before starting containers on default ports `5124` and `4200`, stop any local `dotnet run` or `ng serve` processes bound to those ports (or customize `BACKEND_PORT` / `FRONTEND_PORT` in `.env`).

```bash
# Validate Compose syntax & environment variables
docker compose --env-file .env config --quiet

# Build backend and frontend images
docker compose --env-file .env build

# Start all services cleanly
docker compose --env-file .env up -d

# Inspect container status and logs
docker compose ps
docker compose logs -f backend frontend

# Stop containers without deleting database volumes (NEVER run `down -v`)
docker compose stop
```

---

## Testing & Verification

### Backend (.NET 10 + xUnit + Coverlet)
```bash
dotnet build WorkWeave.sln --no-restore
dotnet test WorkWeave.sln --no-build --verbosity normal

# Measure line & branch code coverage (>60% required)
dotnet test WorkWeave.sln --collect:"XPlat Code Coverage"
```
Latest verified baseline: **87 / 87 xUnit tests passing**, **64.57% line coverage**, **68.36% branch coverage**.

### Frontend (Angular 22 + TypeScript + Vitest)
```bash
npx --prefix frontend tsc --noEmit -p frontend/tsconfig.app.json
npm --prefix frontend run build
npm --prefix frontend test -- --watch=false
```
Latest verified baseline: **0 TypeScript errors**, **0 build warnings/errors**, **6 / 6 Vitest files (10 / 10 tests) passing**.

---

## Application URLs & API Reference

| Endpoint / Surface | Local Dev URL | Docker Compose URL |
| :--- | :--- | :--- |
| **Angular Web App** | `http://localhost:4200` | `http://localhost:4200` |
| **Backend Health Check** | `http://localhost:5124/health` | `http://localhost:4200/health` (or `http://localhost:5124/health`) |
| **OpenAPI Spec (`Development`)** | `http://localhost:5124/openapi/v1.json` | Enabled when `ASPNETCORE_ENVIRONMENT=Development` |
| **Swagger UI (`Development`)** | `http://localhost:5124/swagger` | Enabled when `ASPNETCORE_ENVIRONMENT=Development` |

### Core REST API Groups
- `POST /api/auth/login`, `GET /api/auth/me`, `GET /api/auth/roles`
- `GET /api/users`, `POST /api/users`, `PATCH /api/users/{userId}/status`
- `GET /api/workflows`, `GET /api/workflows/{id}`, `POST /api/workflows`, `POST /api/workflows/{id}/versions`, `PUT /api/workflows/{id}/versions/{versionId}`, `POST /api/workflows/{id}/versions/{versionId}/publish`
- `POST /api/instances`, `GET /api/instances`, `GET /api/instances/{id}`, `GET /api/instances/{id}/revision`, `POST /api/instances/{id}/revise`
- `GET /api/tasks`, `POST /api/tasks/{taskId}/claim`, `POST /api/tasks/{taskId}/approve`, `POST /api/tasks/{taskId}/reject`
- `GET /api/analytics/overview`, `GET /api/analytics/workflows/{workflowId}`, `GET /api/analytics/workflows/{workflowId}/bottlenecks`, `GET /api/analytics/workflows/{workflowId}/process-graph`, `GET /api/analytics/workflows/{workflowId}/rework`
- `POST /api/ai/workflows/generate`

---

## Git & Pull-Request Workflow

WORKWEAVE uses `main` as the protected stable branch, short-lived feature/fix/docs branches (`feature/<scope>`, `fix/<scope>`, `docs/<scope>`), Conventional Commit messages, and the pull-request template at [pull_request_template.md](file:///Users/aishwaryasoni/Desktop/WorkWeave/.github/pull_request_template.md).

See [docs/GIT_WORKFLOW.md](file:///Users/aishwaryasoni/Desktop/WorkWeave/docs/GIT_WORKFLOW.md) and [docs/HCL_WORKWEAVE_COMPLIANCE_MATRIX.md](file:///Users/aishwaryasoni/Desktop/WorkWeave/docs/HCL_WORKWEAVE_COMPLIANCE_MATRIX.md) for detailed branching conventions and training compliance tracking.
