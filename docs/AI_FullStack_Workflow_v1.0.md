# CHECKBOOK AI Full-Stack Workflow v1.0

## Overview
This document defines the unified AI-driven full-stack development workflow for CHECKBOOK ERP. It ensures that the system evolves correctly across all layers (UI, API, Backend, Database, Accounting, Inventory) while enforcing strict verification, credit efficiency, and code quality.

## Principles
- **Free-First**: Rely on existing project skills and free/open-source tools before using paid features.
- **Low-Credit**: Use Flash subagents for audits/reviews; reserve Premium reasoning for architecture, debugging, and final integration.
- **Evidence-First**: Never claim verified status without executing tests, builds, and live API verifications.
- **Full-Stack**: Frontend and backend evolve together. The UI must NEVER implement workarounds for missing or incorrect backend data.
- **Accounting-Safe**: Database mutations, FIFO rules, GST correctness, and transaction immutability are non-negotiable. No fake financial data. No unsupported domains.

## Installed Skills & Assets
- **External Skills**:
  - `ui-ux-pro-max`: Guidelines for top-tier enterprise UI/UX.
  - `flutter-expert`: Enforces Flutter best practices, Riverpod architecture, and component standards.
  - `ui-visual-validator`: Visual consistency checking tools.
- **Project-Specific Skills**:
  - `checkbook-design-system`: The single source of truth for CHECKBOOK's visual language (Deep navy/slate, 8-10px radii, no gradients).
  - `checkbook-flutter`: Rules for the Flutter client (feature-first, strict separation of business logic).
  - `checkbook-visual-qa`: Guidelines for visually validating the UI against the design system.

## AI Agents & Responsibilities
- **Main Agent (Premium)**:
  - Architecture and complex reasoning.
  - Full-stack feature implementation.
  - Backend/Frontend/Database corrections.
  - Final integration and decision-making.
- **Subagents (Flash - Sandbox - Read Only)**:
  - `checkbook-ui-reviewer`: Audits Flutter screens and themes for UX violations.
  - `checkbook-flutter-reviewer`: Audits widget architecture, Riverpod usage, and responsiveness.
  - `checkbook-backend-reviewer`: Inspects API contracts, DTOs, EF Core, transaction scopes, and accounting/inventory calculations.
  - `checkbook-test-reviewer`: Verifies `flutter test`, `flutter analyze`, `dotnet test`, and API coverage.

## The 9-Phase Development Workflow
For every significant feature, the following workflow MUST be observed:
1. **PHASE A — DISCOVER**: Main agent inspects requirements, UI, API, backend, and governance files.
2. **PHASE B — CONTRACT CHECK**: Identify if the frontend has the data it needs. If not, trace to the backend source-of-truth.
3. **PHASE C — DESIGN**: Define UI structure, state flow, API changes, and data contracts.
4. **PHASE D — REVIEW**: Deploy Flash reviewers (`ui-reviewer`, `flutter-reviewer`, `backend-reviewer`) to statically analyze the proposed approach.
5. **PHASE E — IMPLEMENT**: Main agent implements changes across Flutter, API, DTOs, EF Core, and tests.
6. **PHASE F — TEST**: Run `dotnet build`, `dotnet test`, `flutter analyze`, `flutter test`.
7. **PHASE G — LIVE VERIFICATION**: Start the backend and Flutter web, authenticate, and manually verify the feature/API workflow.
8. **PHASE H — VISUAL QA**: Validate spacing, colors, and tokens against `checkbook-visual-qa`.
9. **PHASE I — FINAL**: Main agent issues the final VERIFIED status based strictly on collected evidence.

## Unresolved Issues / Known Statuses
- **Dashboard Backend**: `DASHBOARD LIVE VERIFIED`. The `DateTime` serialization crash on the dashboard API was successfully fixed using explicit UTC bindings.
- **Figma/MCP**: Figma MCP is explicitly disabled at this stage to minimize unnecessary paid cloud workflows. 

## License Information
The CHECKBOOK project skills are proprietary. External upstream skills (`ui-ux-pro-max`, `flutter-expert`) are utilized under their respective open-source licenses as fetched from GitHub.
