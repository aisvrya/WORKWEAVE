# Project architecture

WORKWEAVE uses a modular monolith backend with separate frontend and database containers. Logical modules are not independently deployed microservices.

```mermaid
flowchart LR
 U[Admin / Employee / Approver] --> F[Angular / Nginx]
 F --> A[ASP.NET Core API]
 A --> B[AUTH]
 A --> N[NEXFLOW / FORMATRIX]
 A --> P[PULSE]
 A --> W[WEAVE AI]
 B --> D[(SQL Server)]
 N --> D
 P --> D
 W --> G[Gemini API]
 W --> N
```

The backend contains controllers, authentication, domain entities, EF configurations, workflow services, middleware and MVC/Razor diagnostics. The frontend separates core authentication/API services, layout, role-specific features and shared UI components.

## Execution and persistence

Published workflow versions preserve execution definitions. Graph validation checks reachability using BFS and rejects invalid configurations. Human tasks support claim and decision operations; conditional routing, automated steps, notification steps and timeout paths are supported by the engine. Outbound workflow and SLA emails use a persistent SQL Server outbox (`NotificationOutboxMessages`) dispatched asynchronously with bounded retries, idempotent `EventKey` deduplication, HTML/text templates, and MailKit SMTP delivery (default disabled unless configured or started with the optional Docker `mailpit` profile). Secure file attachments (`WorkflowAttachments`) support FORMATRIX `type: "file"` fields and instance uploads with storage outside `wwwroot` (`/app/storage/attachments` in Docker), magic-byte + OOXML `.docx` validation, canonical path containment, RBAC download/removal authorization, and cleanup of abandoned temporary uploads. EmployeeRevision permits the original submitter to change validated input (and add/remove attachments before resubmission) while retaining the instance and audit history. SQL Server `rowversion` protects concurrent task and instance changes; recognized conflicts return HTTP 409. SLA monitoring handles upcoming-deadline notifications and configured timeout transitions.

The schema comprises `Roles`, `Users`, `RefreshTokens`, `WorkflowDefinitions`, `WorkflowVersions`, `WorkflowSteps`, `WorkflowTransitions`, `WorkflowInstances`, `StepExecutions`, `HumanTasks`, `WorkflowEventLogs`, `NotificationOutboxMessages`, and `WorkflowAttachments` (`AddNotificationsAndAttachments` migration generated and pending controlled deployment). PULSE reads execution data for overview, workflow metrics, bottlenecks, process graphs, rework, and Advanced SLA compliance/trend/approver reporting (`WithinSla / FinalizedTrackedTasks` for `Approved | Rejected | Expired`).

## AI boundary

Gemini produces a proposed workflow, not an automatically published process. Generated graphs are validated and reviewed before explicit draft persistence and publication. Local heuristic fallback is distinguished from generative AI in provenance. Ollama is an optional provider, not live verified in the supplied reports. Do not send sensitive employee data or credentials in prompts.

## Deployment

Docker Compose runs SQL Server, backend and frontend (plus optional `mailpit` under `--profile email-test`), with `workweave_attachments_data` mounted at `/app/storage/attachments`. Nginx proxies API traffic. Reference Kubernetes manifests exist under [`k8s/`](../k8s/) alongside architectural context in [`docs/ARCHITECTURE_AND_KUBERNETES.md`](ARCHITECTURE_AND_KUBERNETES.md), but have not been schema-validated with `kubectl` or deployed to a live cluster. No cloud deployment is claimed. Independent scaling, messaging and gateways are possible future architecture decisions, not current capabilities.
