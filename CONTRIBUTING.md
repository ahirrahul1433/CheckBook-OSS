# Contributing to CheckBook

Thank you for helping improve **CheckBook**! Whether you are fixing a GST edge case, adding a report, refining keyboard-first UX, or improving AI extraction, we welcome clean, well-tested pull requests.

## Development Environment

- **Backend**: .NET 10 SDK + PostgreSQL 17 (`pgvector/pgvector:pg17` or PostgreSQL 16+)
- **Frontend**: Flutter 3.x (Desktop / Web / Android)
- **IDE**: VS Code, Visual Studio, or JetBrains Rider

## Safety & Secret Hygiene

1. **Never commit** `.env`, `appsettings.Development.json`, `appsettings.Production.json`, API keys, JWT secrets, or real business data / database dumps. Copy `.env.example` to `.env` or `src/CheckBook.API/appsettings.Example.json` to `src/CheckBook.API/appsettings.Development.json` for local development.
2. **Never run destructive tests against a production database.** All backend integration tests use `PostgreSQLIntegrationTestBase`, which enforces an isolated loopback `checkbook_db_test` database.
3. **Always keep EF Core migrations & snapshot in sync.** When modifying entities or `ApplicationDbContext`, include both the migration file and the updated `ApplicationDbContextModelSnapshot.cs` (`ModelSnapshotSyncTests` enforces zero pending model changes).

## Coding Standards

- **Accounting Invariants**: Every financial posting must enforce double-entry (`SUM(Debit) == SUM(Credit)`), tenant isolation (`ITenantEntity`), period locks, and immutable posted journals (amendments via reversal only).
- **Clean UI & Keyboard-First UX**: Register new shortcuts in `AppShortcuts` (`frontend/checkbook/lib/core/shortcuts/app_shortcuts.dart`). Wrap action buttons in `ShortcutTooltip.fromId(...)`.
- **Tests Required**:
  - Backend: Add xUnit unit/integration tests under `tests/CheckBook.Tests/`.
  - Frontend: Add widget/unit tests under `frontend/checkbook/test/`.

## Pull Request Checklist

Before opening a PR, run and verify:

```bash
# Backend build & tests (required)
dotnet build CheckBook.sln -c Release --nologo
dotnet test CheckBook.sln -c Release --no-build --nologo --filter "FullyQualifiedName~CheckBook.Tests.Unit"

# Optional PostgreSQL integration suite (with isolated local checkbook_db_test)
# CHECKBOOK_TEST_CONNECTION="Host=127.0.0.1;Port=5432;Database=checkbook_db_test;Username=postgres;Password=<pw>" dotnet test CheckBook.sln -c Release --no-build --nologo --filter "FullyQualifiedName!~CheckBook.Tests.Unit"

# Frontend static analysis & tests
cd frontend/checkbook
flutter analyze --no-pub
flutter test --no-pub
```

## AGPLv3 Contribution Terms

By submitting a pull request or other contribution to this repository, you agree that your contributions will be licensed under the **GNU Affero General Public License v3.0 (AGPL-3.0)**. See [LICENSE](LICENSE).
