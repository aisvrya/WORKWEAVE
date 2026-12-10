# WORKWEAVE Git Branching & Pull-Request Workflow

This document defines the version-control conventions for **WORKWEAVE** to maintain a clean, auditable history on `main` across all remaining syllabus and capstone implementation phases.

---

## 1. Branch Strategy

| Branch | Purpose | Rules |
| :--- | :--- | :--- |
| `main` | Always-buildable, verified baseline branch | No direct experimental commits once remote protection is active; merge only after build & tests pass. |
| `feature/<topic>` | New modules, API capabilities, UI features, or syllabus tasks | Branch from `main` (e.g., `feature/ci-github-actions`, `feature/concurrency-rowversion`). |
| `fix/<topic>` | Targeted bug fixes and regression remediations | Branch from `main` (e.g., `fix/editor-schema-preservation`). |
| `docs/<topic>` | README, architecture, compliance matrix, or demo scripts | Branch from `main` (e.g., `docs/readme-and-pr-template`). |
| `test/<topic>` | Test suite & coverage expansions | Branch from `main` (e.g., `test/moq-and-admin-specs`). |

---

## 2. Commit Message Conventions

Use clear **Conventional Commit** headers (`<type>(<scope>): <imperative summary>`):

- `feat(engine): ...` — new backend or frontend functionality
- `fix(editor): ...` — bug fix or defect resolution
- `test(analytics): ...` — unit, integration, or frontend tests
- `docs(compliance): ...` — documentation updates
- `ci(github): ...` — CI/CD workflow changes
- `build(docker): ...` — Dockerfiles, dependencies, or build configuration
- `refactor(auth): ...` — non-functional cleanup preserving behavior

Keep commits scoped to a single logical task. Never stage `.env`, certificates, `bin/`, `obj/`, `node_modules/`, or `dist/`.

---

## 3. Pull-Request Process

1. Branch from up-to-date `main`: `git checkout -b feature/<topic>`.
2. Implement changes cleanly without altering unrelated code or database data.
3. Run full backend & frontend verification checks before opening the PR.
4. Inspect `git status` and `git diff` to confirm `.env` and secrets remain excluded.
5. Open a PR targeting `main` using `.github/pull_request_template.md` and complete all checklist items.
6. Merge after review/CI checks pass (`git merge --no-ff` or Squash & Merge) and delete the merged topic branch.
