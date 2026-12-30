# CI setup — one file you commit yourself

The readiness station scores CI at 0/20 until a CI configuration exists
in the repo. The workflow file below cannot be pushed through the
GitHub connector used for other files (it lacks the `workflows`
permission), so this one file is created and committed locally by the
repo owner. Everything else in the readiness fix (AGENTS.md,
.editorconfig, LICENSE) lands through the normal push.

Expected readiness after those fixes: **80/100**. Adding this workflow
takes CI to full marks and the repo to **100/100**.

## The workflow file

Create `.github/workflows/ci.yml` with exactly this content:

```yaml
name: CI

on:
  push:
    branches: [main]
  pull_request:

jobs:
  build-and-selftest:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v4

      - name: Set up .NET 10
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "10.0.x"

      - name: Build CLI
        run: dotnet build src/SpindleHarness.Cli/SpindleHarness.Cli.csproj

      - name: Ticket work-order self-test
        run: dotnet run --project src/SpindleHarness.Cli -- ticket selftest .

      - name: Readiness self-test
        run: dotnet run --project src/SpindleHarness.Cli -- readiness selftest

      - name: Validate config registries
        run: python3 lab/validate_config.py
```

Notes:

- CI runs the deterministic self-tests only. Model evals (repair,
  review, injection) need the local SLM and GPU, so they stay on the
  owner's machine; CI decides build/self-test truth, the harness posts
  evidence.
- `validate_config.py` is zero-dependency Python 3 stdlib, so no pip
  install step is needed.

## Create and push it (PowerShell, repo root)

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
New-Item -ItemType Directory -Force .github\workflows
notepad .github\workflows\ci.yml
# paste the YAML above, save, close
git add .github\workflows\ci.yml
git status
git commit -m "CI: build + ticket/readiness self-tests + config validation"
git log --oneline -1
git push
```

Check `git status` shows only `.github/workflows/ci.yml` staged before
committing, and `git log --oneline -1` shows the CI commit before
pushing.

## Verify

1. GitHub repo → Actions tab: the CI run on the new commit should go
   green (build, both self-tests, config validation).
2. Locally, the readiness station should now report full marks:

```powershell
dotnet run --project src\SpindleHarness.Cli -- readiness .
```

Expected: `Readiness 100/100` with no gaps, once AGENTS.md,
.editorconfig, LICENSE, and this workflow are all in the tree.
