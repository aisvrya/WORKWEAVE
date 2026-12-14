# WORKWEAVE Architecture, Cloud & Kubernetes Reference

## 1. Current Architecture: Modular Monolith on Docker Compose

WORKWEAVE runs locally as a containerized three-tier application via `docker-compose.yml`:
- **`frontend` (`workweave-frontend`)**: Angular 22 SPA served by Nginx on port `4200` (container port `80`).
- **`backend` (`workweave-backend`)**: ASP.NET Core 10 REST API + server-rendered MVC Diagnostics (`/mvc/Diagnostics`) + Serilog + NEXFLOW Engine + PULSE Analytics + WEAVE AI on port `5124` (container port `8080`).
- **`sqlserver` (`workweave-sqlserver`)**: SQL Server 2022 (`WorkWeaveDb`) persisted in the `workweave_sqlserver_data_fresh` Docker volume on port `1433`.

## 2. Kubernetes Awareness Reference (`k8s/`)

> **Scope Note:** The manifests in `k8s/` are **reference manifests** for the HCL Kubernetes Awareness requirement (`#104`) and have been schema/YAML validated offline; no live Kubernetes cluster was provisioned for WORKWEAVE.

| Manifest | Kubernetes Concepts Demonstrated |
|---|---|
| `k8s/00-namespace-configmap.yaml` | **Namespace** isolation (`workweave`) and non-secret **ConfigMap** environment configuration |
| `k8s/01-sqlserver.yaml` | **StatefulSet**, persistent `volumeClaimTemplates`, TCP `readinessProbe`, and internal **ClusterIP Service** (`sqlserver:1433`) |
| `k8s/02-backend.yaml` | **Deployment** (2 stateless API **Pods**), `readinessProbe`/`livenessProbe` on `/health`, resource requests/limits, **Secret** references (`secretKeyRef`), and internal **ClusterIP Service** |
| `k8s/03-frontend.yaml` | **Deployment** (2 Nginx SPA **Pods**) and **LoadBalancer Service** exposing HTTP port `80` |

### Core Kubernetes Concepts Mapped to WORKWEAVE
- **Pod**: Smallest deployable compute unit wrapping a container (e.g., one `workweave-backend` instance or one `workweave-frontend` Nginx pod).
- **Deployment**: Manages stateless replicated Pods (`workweave-backend`, `workweave-frontend`), rolling updates, and self-healing restarts.
- **StatefulSet**: Manages stateful Pods with stable network identity and persistent storage (`workweave-sqlserver`).
- **Service**: Provides stable DNS and load balancing across Pod IPs (`ClusterIP` for internal backend/SQL communication, `LoadBalancer` or `Ingress` for external frontend entry).
- **ConfigMap & Secret**: Decouple environment configuration (`ConfigMap`) from sensitive values (`MSSQL_SA_PASSWORD`, `JWT_SIGNING_KEY`, `WEAVE_AI_API_KEY` supplied out-of-band via `kubectl create secret generic workweave-secrets ...`).

## 3. Microservices Evolution Path (Conceptual)
If WORKWEAVE scales beyond a single team or deployment unit, natural bounded contexts exist around:
1. **Identity & Access Service** (`/api/auth`, `/api/users`, `RefreshTokens`)
2. **Workflow Execution & Tasks Service** (NEXFLOW Engine, Human Approval, SLA Worker)
3. **PULSE Process Intelligence Service** (Event consumer & read-optimized analytics store)
4. **WEAVE AI Gateway** (Isolated Gemini/Ollama proxy & quota circuit breaker)
5. **API Gateway (e.g., YARP)** routing `/api/v1/*` and enforcing edge rate limits.
