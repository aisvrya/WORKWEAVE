# Release checklist

- [x] Compare supplied documentation against existing repository documentation; merge rather than overwrite setup, API, and compliance reports.
- [ ] Review all modified/untracked files and confirm no unrelated changes, QA exports, backups or credentials are staged.
- [ ] Confirm `.env` is ignored and inspect staged diff for secrets.
- [ ] Create a feature branch from the current working tree after confirming branch status.
- [ ] Stage reviewed files explicitly; inspect `git diff --cached --stat` and `git diff --cached`.
- [ ] Commit and push only after owner approval.
- [ ] Open PR against `main`; describe refresh migration, security fixes, runtime results and limitations.
- [ ] Verify GitHub Actions results before merge. Do not claim CI passed before the remote run completes.
- [ ] Preserve database volume and verified backup; never commit backups.
- [ ] Rehearse live demo and prepare fallback workflow.

Suggested PR title: `Finalize WORKWEAVE security, workflow reliability and deployment documentation`

Reported local baseline: 140 automated tests passed (113 backend xUnit + 27 frontend Vitest), 3 healthy containers, 91.87% filtered and 54.56% unfiltered backend line coverage. Remote CI, SonarQube and live Kubernetes remain unverified.
