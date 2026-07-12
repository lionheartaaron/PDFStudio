# Releasing

PDFStudio uses a two-branch Gitflow: `develop` is where work lands day to day, `main` is
always the latest released state, and a release is nothing more than a tag pushed on `main`.
This document is the checklist for cutting one.

## Branches

| Branch | Purpose |
|---|---|
| `develop` | Default branch. All feature/fix branches merge here via PR. Always green (CI runs on every push, see [`.github/workflows/ci.yml`](.github/workflows/ci.yml)), but not necessarily release-ready. |
| `main` | Always matches the most recent release. Nothing is pushed here except a merge from `develop` (or a hotfix branch) immediately followed by a tag. |
| `feature/*`, `fix/*` | Cut from `develop`, merged back into `develop` via PR. Short-lived. |
| `hotfix/*` | Cut from `main` for an urgent fix that can't wait for `develop` to be release-ready. See [Hotfixes](#hotfixes). |

```
feature/x ──┐
            ├──► develop ──► (release PR) ──► main ──► tag vX.Y.Z ──► GitHub Release
fix/y ──────┘                                  ▲
                                    hotfix/z ───┘ (then back-merged into develop)
```

## Cutting a normal release

1. **Confirm `develop` is ready.** Every push to `develop` runs the full test suite
   ([`ci.yml`](.github/workflows/ci.yml)); make sure the latest run is green.

2. **Merge `develop` into `main`.** Open a PR `develop` → `main` (preferred, gives you a
   final review + a green CI check on the merge itself) or merge locally:
   ```bash
   git checkout main
   git pull origin main
   git merge --ff-only develop   # fails loudly if main has diverged — see below if it does
   git push origin main
   ```

3. **Bump the version.** Update `<Version>` in [`PDFStudio.csproj`](PDFStudio.csproj) to
   match the release you're about to tag, commit it on `main` (or include it in the release
   PR from step 2). `release.yml` also passes `-p:Version=` at publish time, so the shipped
   binaries get the right version even if this is missed, but keep the checked-in value in
   sync so local builds and `pdfstudio --version` agree.

4. **Tag `main` and push the tag:**
   ```bash
   git checkout main
   git pull origin main
   git tag -a v1.3.0 -m "v1.3.0"
   git push origin v1.3.0
   ```
   Pushing the tag triggers [`release.yml`](.github/workflows/release.yml), which builds
   Windows (MSI + portable zip), Linux (.deb + AppImage) and macOS (arm64 + x64 .dmg)
   installers and publishes them as a GitHub Release.

5. **Merge `main` back into `develop`** so the version bump (and anything else that landed
   directly on `main`) isn't lost:
   ```bash
   git checkout develop
   git merge main
   git push origin develop
   ```

### Why the tag has to be on `main`

Git tags aren't tied to a branch — pushing `v1.3.0` from `develop` or a stray feature branch
would trigger `release.yml` just as well as tagging `main`. Rather than rely on everyone
remembering the convention, `release.yml` has a `verify-tag-on-main` job that runs first and
checks the tagged commit is actually an ancestor of `origin/main`; every other job (`windows`,
`linux`, `macos`, `release`) `needs` it and won't start if it fails. Tag the wrong branch and
the workflow fails fast with a clear error instead of quietly shipping a release built from
unreviewed code.

## Hotfixes

For a fix that can't wait for `develop` to reach release-ready state:

```bash
git checkout -b hotfix/short-description main
# fix, commit
git checkout main
git merge --no-ff hotfix/short-description
git push origin main
git tag -a v1.3.1 -m "v1.3.1"
git push origin v1.3.1
git checkout develop
git merge main
git push origin develop
```

Same shape as a normal release (merge into `main`, tag, back-merge into `develop`) — the only
difference is the fix branches from `main` instead of `develop`, so it ships without pulling
in whatever else is mid-flight on `develop`.

## Versioning

Tags follow [SemVer](https://semver.org/): `vMAJOR.MINOR.PATCH` (e.g. `v1.3.0`). The `v*` tag
pattern in `release.yml` matches any tag starting with `v`, so pre-releases like `v1.3.0-rc.1`
also trigger a build — GitHub Release notes are auto-generated (`--generate-notes`), so tag
message and version bump are still worth getting right, but nothing bespoke is needed to
support them.

## Quick reference

| I want to... | Do this |
|---|---|
| Ship what's on `develop` | Merge `develop` → `main`, bump version, tag `main`, push tag |
| Ship an urgent fix now | Branch `hotfix/*` from `main`, merge to `main`, tag, back-merge to `develop` |
| Run tests without releasing | Just push — [`ci.yml`](.github/workflows/ci.yml) runs on every push/PR, any branch |
| Re-run a release | Delete the tag locally and remotely, fix the problem, re-tag, re-push |
