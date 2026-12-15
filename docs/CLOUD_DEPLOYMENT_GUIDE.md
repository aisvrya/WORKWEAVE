# Independent ₹0 Cloud Deployment Guide (WORKWEAVE v1.1)

This architecture runs completely independently of any local MacBook or local Docker stack at **₹0 / month** (no credit/debit card or `.edu` email required) while preserving SQL Server, EF Core, ASP.NET Core 10, Angular 22, and Gemini.

## Architecture

| Layer | Free Provider | Key Notes |
| :--- | :--- | :--- |
| **Frontend SPA** | Render Free Static Site (`workweave-ui`) | Global CDN, never sleeps, `/* -> /index.html` rewrite, injects `WORKWEAVE_API_BASE_URL` at build time into `env-config.js`. |
| **Backend API** | Render Free Docker Web Service (`workweave-api`) | Binds dynamic `PORT`, trusts proxy `X-Forwarded-Proto` via `ForwardedHeaders`, enforces explicit CORS, disables Swagger/OpenAPI/Diagnostics (`OpenApi__Enabled=false`, `Diagnostics__Enabled=false`). Spins down after 15 min idle (~50–60s cold start). |
| **SQL Server DB** | MonsterASP.NET Free Plan (`1 GB` MS SQL) | Supports EF Core migrations, `RowVersion`, `WITH (UPDLOCK, HOLDLOCK)`, transactions, and indexes over TLS port `1433` once **Remote Access** is enabled. Archived only after 6 months zero activity. |
| **File Storage** | Supabase Free Storage (`1 GB` private bucket) | Persistent attachments over HTTPS port `443` (`Attachments__Provider=Supabase`), surviving Render sleep/redeploy cycles. Free projects pause after 7 days inactivity (resumable from dashboard). |
| **AI Generation** | Google Gemini Free Tier (`gemini-3.5-flash-lite`) | Protected behind `AdminOnly` (`WeaveAiController`) + `WeaveAi__AllowLocalFallback=true` (`LocalHeuristic` fallback if RPM/RPD quota is exhausted). |
| **Email Delivery** | Disabled (`Notifications__Enabled=false`) | Render Free blocks outbound SMTP ports (`25/465/587`), and ₹0 domainless email relays hit DMARC bounce/spam limits without an owned custom domain. Outbox rows remain inspectable via `/api/notifications/outbox`. |

---

## Dashboard Setup Steps (Do Not Share Secrets in Chat)

### Step 1 — MonsterASP.NET Free SQL Server
1. Sign in to **MonsterASP.NET**, create a Free website/database (`1 GB` MS SQL).
2. Open **Databases → `<your database>` → Users → Remote access** and toggle **Remote Access ON**.
3. Copy the public server hostname (e.g. `dbXXXX.public.databaseasp.net`), database name, and main DB user credentials into an ignored `.env.cloud.local` file (never commit `.env.cloud.local`).
4. Confirm target connection, then run existing EF Core migrations **only** against the cloud DB:
   ```bash
   dotnet ef database update --project backend/WorkWeave.API --connection "<MONSTERASP_CONNECTION_STRING>"
   ```

### Step 2 — Supabase Private Attachment Bucket
1. Open your Supabase project → **Storage → New bucket**.
2. Name the bucket `workweave-attachments` and leave **Public bucket UNCHECKED** (private bucket).
3. Go to **Project Settings → API** and note:
   - `Project URL` (`https://<project-ref>.supabase.co`)
   - `service_role` secret key (used **strictly** in Render backend env vars — never placed in Angular).

### Step 3 — Render Backend (`workweave-api`)
1. In Render Dashboard → **New + → Web Service** (or Blueprint via `render.yaml`) connected to your GitHub repo (`Dockerfile`: `./backend/WorkWeave.API/Dockerfile`, Context: `./backend/WorkWeave.API`, Plan: `Free`, Health Check Path: `/health`).
2. Add Environment Variables from `.env.cloud.example` (replacing `<...>` placeholders directly in Render's secret env UI):
   - `ASPNETCORE_ENVIRONMENT=Production`
   - `OpenApi__Enabled=false`, `Diagnostics__Enabled=false`, `Notifications__Enabled=false`
   - `ConnectionStrings__DefaultConnection` (MonsterASP connection string)
   - `Jwt__Issuer=WorkWeave.Cloud.API`, `Jwt__Audience=WorkWeave.Cloud.Client`, `Jwt__SigningKey` (64-char random secret)
   - `SeedAdmin__Email`, `SeedAdmin__Password`
   - `Attachments__Provider=Supabase`, `Attachments__SupabaseUrl`, `Attachments__SupabaseBucket=workweave-attachments`, `Attachments__SupabaseServiceKey`
   - `WeaveAi__Provider=Gemini`, `WeaveAi__Model=gemini-3.5-flash-lite`, `WeaveAi__ApiKey`, `WeaveAi__AllowLocalFallback=true`
   - Leave `Cors__AllowedOrigins__0` ready to update right after Step 4 gives you the exact static site HTTPS URL.

### Step 4 — Render Static Site (`workweave-ui`)
1. In Render Dashboard → **New + → Static Site**:
   - **Build Command:** `cd frontend && npm ci && node scripts/write-env-config.mjs && npm run build`
   - **Publish Directory:** `frontend/dist/workweave-ui/browser`
2. Add Environment Variable: `WORKWEAVE_API_BASE_URL=https://<your-workweave-api>.onrender.com`
3. Under **Redirects / Rewrites**, add: `Source: /*`, `Destination: /index.html`, `Action: Rewrite`.
4. Copy the generated Static Site URL (`https://<your-workweave-ui>.onrender.com`) back into `workweave-api` env var `Cors__AllowedOrigins__0` and trigger a restart/redeploy.

---

## Operational Limitations
- **Cold Starts & Background Jobs:** After 15 minutes of no requests, `workweave-api` spins down (~50–60s first response). While asleep, `SlaMonitorHostedService` and `AttachmentCleanupHostedService` are paused until traffic resumes.
- **Database & Storage Inactivity:** Supabase free tier pauses after 7 days of inactivity (manually resumable in dashboard); MonsterASP archives free databases only after 6 consecutive months of zero SQL activity.
- **No Automated Email Sending:** Outbound SMTP is blocked on Render Free; email templates are logged to `NotificationOutboxMessages` only.
