# Deploying CheckBook ERP to Render (Docker) + Neon PostgreSQL 16

> **Service Classification:** This Free-plan blueprint provides a **cloud demo / pilot** environment, **not** guaranteed 24x7 high-availability production hosting.

---

## Architecture Overview

- **One Backend + One Database + One Public Web URL + Multiple Clients**
- **ASP.NET Core 10 LTS API** serves both `/api/*` endpoints and the compiled **Flutter Web** SPA from `/app/wwwroot`.
- **Neon PostgreSQL 16** stores all ERP data externally with TLS certificate validation enabled (`sslmode=require`).
- **Windows Desktop** and **Android** native clients connect to the same Render public URL (`https://<your-service>.onrender.com/api/`).

---

## Step-by-Step Deployment Guide

### 1. Create a Neon Project
1. Sign in to [Neon Console](https://console.neon.tech/) and create a new project (e.g., `checkbook-erp`).

### 2. Select PostgreSQL 16
2. Explicitly choose **PostgreSQL 16** during project creation to match CheckBook ERP's tested database engine.

### 3. Select the Appropriate Region
3. Choose the Neon region closest to your Render service region (e.g., `aws-ap-southeast-1` Singapore or `aws-us-east-1` Virginia) to minimize query latency.

### 4. Create Production Database Credentials
4. Create or use a dedicated non-default application role with strong credentials for the production database (e.g., `neondb`).

### 5. Obtain the Application & Direct Connection Strings
5. Copy both Neon PostgreSQL URIs (using strict TLS `sslmode=verify-full` as the recommended mode):
   - **Pooled (`DATABASE_URL`)**: `postgresql://<USER>:<PASSWORD>@<POOLER_HOST>/<DATABASE>?sslmode=verify-full`
   - **Direct / Unpooled (`DATABASE_URL_UNPOOLED`)**: `postgresql://<USER>:<PASSWORD>@<DIRECT_HOST>/<DATABASE>?sslmode=verify-full`

### 6. Pooled Connection for Application Traffic
6. For `DATABASE_URL` in Render, use Neon's **pooled** (`-pooler`) endpoint for normal application traffic.

### 7. Direct Unpooled Connection for Migrations & Administrative Operations
7. Configure `DATABASE_URL_UNPOOLED` with Neon's **direct** (non-pooler) connection string so startup EF Core migrations (`pg_advisory_lock`) and administrative `pg_dump` / `pg_restore` operations execute on a true PostgreSQL session rather than PgBouncer transaction pooling.

### 8. Configure `DATABASE_URL` and `DATABASE_URL_UNPOOLED` in Render
8. In the Render Dashboard for `checkbook-erp` -> **Environment**, add both `DATABASE_URL` and `DATABASE_URL_UNPOOLED` as secret environment variables using `sslmode=verify-full`.
   - Do **not** append `TrustServerCertificate=true`. Strict TLS certificate validation remains active.
   - `Attachments__StorageMode=Database` is set in `render.yaml` so document attachments persist in PostgreSQL rather than Render's ephemeral disk, alongside PostgreSQL-persisted ASP.NET Core Data Protection keys (`DataProtectionKeys`).

### 9. Configure JWT and Bootstrap Secrets
9. Verify or configure the required Render environment variables:
   - `ASPNETCORE_ENVIRONMENT=Production`
   - `RUN_MIGRATIONS_ON_STARTUP=true` (enables advisory-locked EF Core migrations at startup; take a verified Neon backup and review migration compatibility before deploying future schema changes)
   - `Jwt__Key`: Auto-generated 32+ character secret via `render.yaml` (`generateValue: true`)
   - `Jwt__AccessTokenExpiryHours=12` (configurable access token lifetime; defaults to `12` hours, with immediate `TokenVersion` revocation on deactivation, role change, or password reset)
   - `DATA_PROTECTION_KEY`: Auto-generated secret via `render.yaml` (`generateValue: true`, **required** in Production and >= 24 characters) used to derive an AES-256-GCM key for encrypting DataProtection XML keys at rest in PostgreSQL (`DataProtectionKeys`). In local Development or Testing, if unset, DataProtection falls back gracefully without encryption.
   - `Jwt__Issuer=CheckBookAPI`
   - `Jwt__Audience=CheckBookApp`
   - `BOOTSTRAP_ADMIN_ENABLED=false` by default in `render.yaml`. For a genuinely empty database, toggle `BOOTSTRAP_ADMIN_ENABLED=true` once for initial bootstrap, then immediately switch it back to `false` after first login.
   - `BOOTSTRAP_ADMIN_PASSWORD`: Enter a strong one-time secret password (**at least 24 characters**)
   - Optional: `BOOTSTRAP_ADMIN_USERNAME` (defaults to `superadmin`), `BOOTSTRAP_ADMIN_FULLNAME` (defaults to `System SuperAdmin`)
   - `Ai__AllowExternalProvider=false` and `Ai__AllowTenantOllamaEndpoint=false` by default in `render.yaml` (tenants cannot override Ollama to arbitrary URLs unless explicitly opted in).
   - `EInvoice__AllowSandboxInProduction=false` by default in `render.yaml` (sandbox NIC IRN generation is blocked in Production unless explicitly enabled for demo/pilot, and sandbox QR responses carry explicit `SANDBOX` watermark notices).

### 10. Deploy the Docker Service
10. Connect your repository in Render (Blueprint via `render.yaml`, or Docker Web Service pointing to `./Dockerfile`), then trigger **Manual Deploy / Create Web Service**.
    - Render dynamically injects `PORT`; the API binds to `0.0.0.0:$PORT` and processes `X-Forwarded-For` / `X-Forwarded-Proto` from Render's TLS reverse proxy.

### 11. Verify Health Endpoints
11. After deployment completes, verify both health endpoints:
    - `https://<your-app>.onrender.com/health/live` -> `200 OK` (`Healthy`)
    - `https://<your-app>.onrender.com/health/ready` -> `200 OK` (`Healthy`, confirms Neon PostgreSQL connectivity)

### 12. Verify Migrations and Database Connectivity
12. Check Render deployment logs to confirm:
    - Pending EF Core migrations applied under the PostgreSQL advisory lock (`Database migrations applied successfully.` or `Database migrations up to date.`)
    - Initial SuperAdmin account created without logging any password (`Bootstrapped initial SuperAdmin account 'superadmin'.`)

### 13. Perform First SuperAdmin Login
13. Open `https://<your-app>.onrender.com/` in a browser and log in as `superadmin` with your `BOOTSTRAP_ADMIN_PASSWORD`.

### 14. Change the Initial Password Immediately
14. **Mandatory Security Step:** Immediately after first login, change the bootstrap SuperAdmin password (via **Settings -> Change Password** in the app or `POST /api/User/change-password`).
    - Then in Render Dashboard, set `BOOTSTRAP_ADMIN_ENABLED=false` and remove `BOOTSTRAP_ADMIN_PASSWORD` (the bootstrap logic is idempotent and never overwrites existing users, but clearing one-time secrets reduces exposure).

### 15. Configure Windows Desktop API URL
15. Launch the Windows Desktop CheckBook app -> click the **gear icon** on the Login screen -> enter:
    `https://<your-app>.onrender.com/api/`
    -> click **Test Connection** -> click **Save**. The URL is persisted across restarts.

### 16. Configure Android API URL
16. Launch the Android CheckBook app on a physical device -> click the **gear icon** on the Login screen -> enter:
    `https://<your-app>.onrender.com/api/`
    -> click **Test Connection** -> click **Save**.
    - Physical Android devices will prompt explicitly until a valid central server URL is saved (they never silently assume `localhost`).
    - Android Emulators in local Debug mode automatically default to `http://10.0.2.2:5062/api/`.

### 17. Verify Flutter Web and API Share One URL
17. On `https://<your-app>.onrender.com/`:
    - Navigating to `/`, `/login`, or `/app` serves the Flutter Web app.
    - Browser API requests automatically resolve to same-origin `https://<your-app>.onrender.com/api/` (zero CORS preflight overhead).
    - Unknown `/api/*` routes return JSON `404` (never `index.html`), and missing static files return `404`.

---

## Free Plan Restrictions & Operational Limits

- **15-Minute Idle Spin-Down:** Render Free web services spin down after 15 minutes of inactivity.
- **Cold-Start Delay:** The first request after spin-down experiences a cold-start delay (typically 30-60 seconds) while the container starts and wakes Neon compute.
- **Ephemeral Filesystem:** Render container disk is wiped on every deploy, restart, or spin-down. **Do not** rely on container-local `Uploads/` or `Backups/` for permanent business documents, invoices, or database backups.
- **Free Plan Usage Limits:** Render Free tier and Neon Free tier enforce monthly compute hours, egress, and storage quotas. Upgrade to paid tiers before relying on 24x7 availability.

---

## Database Backup and Restore Procedures

> Always use Neon's **direct (non-pooled)** connection string for `pg_dump` and `pg_restore`. Do **not** use the `-pooler` endpoint for `pg_dump`/`pg_restore`.

### Creating a Backup (`pg_dump`)
#### Option A: 1-Click Verified ZIP Backup in the App (Recommended)
1. Sign in as **SuperAdmin** and open **Settings -> Database Backup & Restore** (full PostgreSQL backup/restore is strictly restricted to SuperAdmin; Tenant Admins can export a single-company JSON snapshot).
2. Click **Create & Download ZIP Backup**.
   - The server runs `pg_dump --format=custom` via `DATABASE_URL_UNPOOLED` (PostgreSQL 16 client in Docker), packages `database.dump`, `attachments/`, `manifest.json`, and `SHA256SUMS.txt`, verifies all SHA-256 checksums atomically, and streams the `.zip` archive directly to your PC/phone.
   - **Nightly 11:45 PM IST Scheduler (`Backup__AutoScheduleEnabled`)**: Enabled (`true`) by default for local/persistent-disk deployments, and explicitly disabled (`false`) in `render.yaml` (`Backup__AutoScheduleEnabled=false`) and `Testing` environments because Render's container filesystem is ephemeral. Always download a ZIP copy to your local device when running on Render Free tier.

#### Option B: Manual CLI (`pg_dump`)
Run from a trusted administrative machine with PostgreSQL 16 client tools installed:

```bash
pg_dump \
  --format=custom \
  --no-owner \
  --no-privileges \
  --dbname="postgresql://<USER>:<PASSWORD>@<DIRECT_HOST>/<DATABASE>?sslmode=verify-full" \
  --file="checkbook_neon_$(date +%Y%m%d_%H%M%S).dump"
```

### Restoring a Backup (`pg_restore`)
Before restoring or applying production schema migrations, verify your backup on a separate Neon branch or test database (`checkbook_db_test`):

```bash
pg_restore \
  --clean \
  --if-exists \
  --no-owner \
  --no-privileges \
  --dbname="postgresql://<USER>:<PASSWORD>@<DIRECT_HOST>/<TARGET_DATABASE>?sslmode=verify-full" \
  "checkbook_neon_YYYYMMDD_HHMMSS.dump"
```

### Safe Production Schema Migration Checklist
1. Take a fresh `pg_dump` using the **direct** Neon connection string (or create a Neon branch snapshot).
2. Test the migration against `checkbook_db_test` first.
3. Verify the migration has no destructive `DROP TABLE` / `DROP COLUMN` / `TRUNCATE` statements.
4. Deploy with `RUN_MIGRATIONS_ON_STARTUP=true` (protected by PostgreSQL advisory lock) and verify `/health/ready` returns `200 OK`.

---

### DataProtection Master-Key Rotation Runbook (`DATA_PROTECTION_KEY`)
`DATA_PROTECTION_KEY` encrypts ASP.NET Core DataProtection key rings stored in `DataProtectionKeys` (which in turn protect tenant BYOK AI API keys in `CompanyAiSettings.EncryptedApiKey`).
1. **Before rotating**: Record/archive current tenant BYOK API key values if needed (or notify tenant Admins that external AI keys will need re-entry if existing `DataProtectionKeys` rows cannot be unsealed with the new master key).
2. **Schedule maintenance window**: Take a fresh Neon branch snapshot or verified ZIP backup (`SuperAdmin -> Settings`).
3. **Clear sealed key ring (if rotating master key without re-wrapping)**: Remove obsolete rows from `"DataProtectionKeys"` so the application generates a clean new XML key sealed with the new `DATA_PROTECTION_KEY`, OR re-encrypt existing XML key elements offline using the old and new derived AES-256-GCM keys.
4. **Update `DATA_PROTECTION_KEY`** in Render/Docker environment (>= 24 random characters) and redeploy.
5. **Re-save tenant BYOK API keys**: Sign in as Tenant Admin (`Settings -> AI Settings`) and re-enter any external provider API keys if `"DataProtectionKeys"` was reset, then test an AI prompt to verify decryption succeeds.
