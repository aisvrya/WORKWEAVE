# WORKWEAVE — Remaining HCL Syllabus Implementation Roadmap

**Created:** 2026-12-14 (Phase 8A Audit Output)  
**Basis:** [HCL_WORKWEAVE_COMPLIANCE_REAUDIT_PHASE8A.md](file:///Users/aishwaryasoni/Desktop/WorkWeave/docs/HCL_WORKWEAVE_COMPLIANCE_REAUDIT_PHASE8A.md)  
**Scope Rule:** Focus strictly on **remaining mandatory HCL syllabus items (`P0`/`P1`)** and **evidence/demo deliverables (`P2`)** without altering working WORKWEAVE business logic or breaking Angular/API contracts.

---

## Mandatory vs Non-Mandatory Scope Boundary

- **Mandatory / High-Priority (`P0` & `P1`):**
  - Restore backend Cobertura line coverage above `60%` (`#61 Assessment 3`, `#103 CI/CD`, `#115 Capstone`).
  - Commit and PR local Phase 4–7B changes cleanly + demonstrate `git rebase` & SSH hygiene (`#22`, `#23`).
  - Close the remaining 4 `P1` `MISSING` technologies: **Moq (`#54`)**, **API Versioning (`#42`)**, **SonarQube (`#59`)**, and **Bootstrap 5 (`#67`)**, plus **`P1` partial items**: **Serilog (`#62`)**, **Refresh Tokens (`#50`)**, **`Queue<T>` graph reachability (`#8`)**, **SQL Views/SPs/UDFs/Joins (`#30`, `#33`, `#34`)**, **Assessment 2 Console CRUD + LINQ (`#36`)**, **Assessment 1 kata/mapping (`#13`)**, and remaining Angular specs/pipe (`#81`, `#90`, `#91`).
  - Complete the **Capstone & Evidence Documentation Pack (`#116`, `#26`, `#104`–`#112`)**.
- **Explicitly Deferred (NOT Mandatory Under HCL Syllabus):**
  - **Visual drag-and-drop workflow canvas** (`AdminWorkflowEditorComponent`) and **Manual FORMATRIX GUI schema builder** (assessed in Phase 7B Task 9): already satisfied architecturally under `#86`/`#92` via `employee-dashboard.component.ts`, `admin-ai-workflow.component.ts`, and `admin-workflow-editor.component.ts`. Treat strictly as post-capstone product backlog.

---

## Dependency-Ordered Implementation Waves

### Wave 1 — Restore CI / Assessment 3 Gate & Stabilize Working Tree (`P0` · Urgent)
*Why first:* Currently, unfiltered Coverlet Release line coverage is **`58.80%`** (`5,848 / 9,945` lines), which breaks `#61 Assessment 3 (>60%)` and would fail `.github/workflows/ci.yml` if Phase 4–7B commits were pushed right now.

| Task | Syllabus IDs | Exact Target Files | Acceptance & Verification Criteria |
|---|---|---|---|
| **1.1 Exclude generated EF Migrations/Snapshots cleanly & boost real unit test coverage** | `#58`, `#61`, `#103`, `#115` | Create `coverlet.runsettings` (exclude `*.Data.Migrations.*` / `[GeneratedCode]`), update `.github/workflows/ci.yml` (`--settings coverlet.runsettings`), AND add targeted tests in `backend/WorkWeave.API.Tests/` for `AdminPasswordResetCli`, `FormPayloadValidator`, `EfProcessIntelligenceStore` (`GetInstanceAggregateStatsAsync`), `GeminiAiWorkflowProvider`, and `Program` health/middleware paths | `dotnet test WorkWeave.sln --configuration Release --collect:"XPlat Code Coverage"` passes `104+` tests with **>65–75% measured line coverage** (well above `60%` both with and without migration filtering where possible) |
| **1.2 Trim minor CSS budget warning (`6 B`)** | `#66`, `#115` | [dashboard-shell.component.css](file:///Users/aishwaryasoni/Desktop/WorkWeave/frontend/src/app/layout/dashboard-shell/dashboard-shell.component.css) (reduce `4.01 kB` -> `< 3.95 kB`) | `npm run build` produces **0 component style budget warnings** |
| **1.3 Commit & PR Phase 4–7B baseline onto `main`** | `#22`, `#23`, `#111` | Feature branch from `origin/main` (`6ce9921`), PR & merge (`git rebase` demo on top of `main`, SSH verification `ssh -T git@github.com`) | GitHub Actions CI passes all backend & frontend checks cleanly on PR |

---

### Wave 2 — Close Missing & Core Backend Syllabus Items (`P1`)
*Estimated effort: 1–2 focused phases. Zero breaking API changes to Angular SPA.*

| Task | Syllabus IDs | Exact Target Files | Implementation Summary & Verification |
|---|---|---|---|
| **2.1 `Moq` Unit Tests** | `#54` | `backend/WorkWeave.API.Tests/WorkWeave.API.Tests.csproj` (add `Moq`), new `MoqVerificationTests.cs` | Demonstrate `Mock<T>`, `Setup().ReturnsAsync()`, `Verify(..., Times.Once)`, `Callback()`, and `It.Is<T>()` against service interfaces (`IWorkflowExecutionStore`, `IAiWorkflowProvider`); verify via `dotnet test` |
| **2.2 Non-Breaking API Versioning** | `#42` | `backend/WorkWeave.API/WorkWeave.API.csproj` (`Asp.Versioning.Mvc`, `Asp.Versioning.Mvc.ApiExplorer`), `Program.cs`, `Controllers/*.cs` | Keep existing `/api/...` routes functioning for Angular while adding `/api/v1/...` and `X-Api-Version: 1.0` header negotiation; add integration test in `ApiWebApplicationFactoryTests.cs` |
| **2.3 Structured Logging with Serilog** | `#62`, `#115` | `backend/WorkWeave.API/WorkWeave.API.csproj` (`Serilog.AspNetCore`), `Program.cs` (`UseSerilog`), `appsettings.json` | Configure Serilog request/console structured logging with strict secret/PII exclusion matching existing redaction tests |
| **2.4 Refresh Token Rotation** | `#50` | New `Domain/Entities/RefreshToken.cs`, additive EF migration, `AuthService.cs`, `AuthController.cs` (`POST /api/auth/refresh`, `POST /api/auth/revoke`), optional Angular `authInterceptor` hook | Issue & rotate opaque refresh tokens in SQL Server, reject revoked/expired tokens cleanly with `401`, test via `WebApplicationFactory` |
| **2.5 BFS Reachability Validation (`Queue<T>`) & Abstract Provider Base** | `#5`, `#8`, `#1` | `WorkflowGraphValidator.cs` (non-breaking reachability validation using `Queue<string>` / `HashSet<string>`), optional `AiWorkflowProviderBase.cs` (`abstract class`) | Unit tests in `WorkflowGraphValidatorTests.cs` & `WeaveAiWorkflowGeneratorTests.cs` |
| **2.6 SonarQube Configuration & CI Scan** | `#59`, `#103`, `#115` | New `sonar-project.properties`, `.github/workflows/ci.yml` (`scan` awareness/job or local `dotnet-sonarscanner` report) | Verified scanner config & exported quality-gate metrics artifact (`0` critical vulnerabilities / code smells baseline) |

---

### Wave 3 — SQL Server Scripts & Console Checkpoints (`P1`)
*Non-destructive SQL artifacts in empty `database/` and standalone checkpoint project in `assessments/`.*

| Task | Syllabus IDs | Exact Target Files | Implementation Summary & Verification |
|---|---|---|---|
| **3.1 SQL Server Views, Stored Procedures, UDFs & Join Pack** | `#29`, `#30`, `#31`, `#33`, `#34` | `database/01_workweave_views.sql`, `database/02_workweave_procs_and_udfs.sql`, `database/03_workweave_joins_and_perf.sql`, `docs/SQL_PERFORMANCE_REPORT.md` | Non-destructive views (`vw_WorkflowOverviewMetrics`, `vw_PendingHumanTasks`), stored procedure (`usp_GetWorkflowLatencySummary`), scalar/TVF UDF, `INNER`/`LEFT`/`RIGHT`/`FULL OUTER JOIN` + `GROUP BY ... HAVING`, plus `SET SHOWPLAN_ALL` / execution plan notes |
| **3.2 Assessment 2: C# + SQL LINQ Console App** | `#36`, `#13` | `assessments/WorkWeave.SqlConsoleCheckpoint/WorkWeave.SqlConsoleCheckpoint.csproj` & `Program.cs` (connected to `WorkWeaveDbContext` or isolated demo queries) | Demonstrates C# console Create/Read/Update/Delete + LINQ aggregations (`Where`, `GroupBy`, `OrderBy`, `Select`) plus Assessment 1 delegate/event/collections kata (`#10`, `#13`) |

---

### Wave 4 — Frontend Syllabus Alignment & Bootstrap 5 Decision (`P1` / `P2`)

| Task | Syllabus IDs | Exact Target Files | Implementation Summary & Verification |
|---|---|---|---|
| **4.1 Isolated Bootstrap 5 Demonstration** | `#67` | Either add isolated Bootstrap 5 view `/mvc/Diagnostics/BootstrapLab` (in Razor MVC Views using Bootstrap 5 grid/cards/utilities — zero impact on Angular's `514 kB` bundle budget!) OR scoped utility layout if trainer requires Angular integration | Visually demonstrates Bootstrap 5 12-column responsive grid, cards, navbar, form validation styling, and utility classes without breaking WORKWEAVE's navy/blue Angular SPA |
| **4.2 Angular Pipes, Directives, Content Projection & Remaining Specs** | `#80`, `#81`, `#84`, `#88`, `#91`, `#93` | New `shared/pipes/duration.pipe.ts` (replacing `PulseDashboardComponent.formatDuration`), `shared/directives/highlight-status.directive.ts`, `<ng-content>` card wrapper or modal slot, `ChangeDetectionStrategy.OnPush` on signal components, `frontend/proxy.conf.json`, plus specs for `AdminWorkflowsComponent`, `AdminOverviewComponent`, `authInterceptor` | `tsc --noEmit`, `npm run build`, and expanded Vitest suite passing (`25+` tests) |
| **4.3 C# / TypeScript Language Parity Polish (Optional `P2`)** | `#3`, `#6`, `#9`, `#10`, `#19`, `#20`, `#53`, `#75`, `#76`, `#77` | `backend/WorkWeave.API/WorkWeave.API.csproj` (`UserSecretsId`), `WorkflowExportService` (stream + XML export demo `#19`), `IClassFixture` in `ApiWebApplicationFactoryTests.cs` (`#53`), TS `enum` / `BaseApiService` abstract class (`#75`–`#77`) | Covered cleanly by xUnit & `tsc --noEmit` without modifying core API contracts |

---

### Wave 5 — Architecture, Security, AI SDLC & Capstone Presentation Pack (`P0` / `P2`)
*Closes all remaining `17` `EVIDENCE REQUIRED` items, `#104 Kubernetes`, `#105 Cloud`, `#106 OWASP`, and `#116 Presentation & Review`.*

| Artifact | Syllabus IDs Covered | Key Contents |
|---|---|---|
| `docs/AI_ASSISTED_DEV_EVIDENCE.md` | `#12`, `#21`, `#27`, `#35`, `#48`, `#52`, `#60`, `#74`, `#89`, `#98`, `#107`, `#109` | Concrete Copilot prompts, generated outputs, bugs/security flaws caught (async/RxJS leaks, JWT/API key handling, SQL null-joins), and **AI vs Agents vs Agentic AI** comparison |
| `docs/SECURITY_REVIEW.md` | `#51`, `#106` | OWASP Top 10 (`A01–A10`) mapped directly to WORKWEAVE C# & Angular code (EF SQLi prevention, active-user JWT check, strict ownership, `ConditionEvaluator` safe parser, AI SSRF/JWT storage tradeoffs) |
| `docs/ARCHITECTURE_AND_MICROSERVICES.md` + `k8s/` | `#99`, `#100`, `#101`, `#104`, `#105` | Modular monolith vs microservices rationale, YARP/Nginx gateway, `WorkflowEventLog` → Outbox/RabbitMQ path, Azure/AWS PaaS mapping, and conceptual `k8s/` (`Deployment`, `Service`, `ConfigMap`) YAML manifests |
| `docs/AGILE_AND_PROJECT_GUIDE.md` | `#110`, `#111`, `#112` | Sprint cadence, backlog/user stories across Phases 1–8, Definition of Done, and PR/code-review checklist |
| `docs/CAPSTONE_DEMO_SCRIPT.md` + `.vscode/launch.json` | `#26`, `#113`, `#116` | End-to-end live demo runbook (Docker stack up → Gemini WEAVE AI draft → Review/Publish → Employee submit → Approver reject → Employee revise → Approver approve → PULSE DFG → MVC `/mvc/Diagnostics` → live VS Code breakpoint debugging inside `WorkflowEngineService`) |

---

## Recommended Immediate Next Action (Phase 8B Approval)

Approve **Wave 1 (`P0`)** first so the repository restores `>= 60%` backend line coverage, clears the CSS budget warning, and commits/merges Phase 4–7B cleanly before implementing Waves 2–5.
