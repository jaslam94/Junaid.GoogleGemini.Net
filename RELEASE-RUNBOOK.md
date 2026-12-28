# Release runbook

> This runbook is for the maintainer who cuts a release. It is not customer-facing. For the
> customer-facing notes, see `<PackageReleaseNotes>` in each project file.

This file exists because of `v6.4.2`. Its first tag push looked fine by every visible signal. CI
was green. But it actually published nothing. NuGet Trusted Publishing's login step reported
success. It handed back an empty API key under the wrong output name. Nothing in the process at
the time would have caught that without reading the raw log. Step 6 below is the one that matters
most.

## Steps

1. Run the tests that catch regressions first.
   - Unit suite: `dotnet test tests/Junaid.GoogleGemini.Net.Tests/Junaid.GoogleGemini.Net.Tests.csproj -c Release`
   - Unit suite on .NET Framework 4.8 (Windows only): `dotnet test tests/Junaid.GoogleGemini.Net.Tests/Junaid.GoogleGemini.Net.Tests.csproj -c Release -f net48`.
     CI runs this too, in the `Test on .NET Framework (netstandard2.0)` job. The `netstandard2.0`
     build is the one that .NET Framework runs, and a compile alone does not prove that it works.
   - Live suite, against a real key: `GeminiApiKey=<key> dotnet test tests/Junaid.GoogleGemini.Net.IntegrationTests/Junaid.GoogleGemini.Net.IntegrationTests.csproj -c Release --filter "FullyQualifiedName!~Batch"`
   - Add `GeminiPaidTier=1` to the same command if the key is billing-enabled. This also covers
     image generation and context caching. Do not guess the key's tier from a self-skip. A skipped
     paid-tier test only means this flag was not set. It does not mean the key is free-tier. Add
     `--filter "FullyQualifiedName~Batch"` separately to cover Batch. It has a real per-job cost and
     takes about 90 seconds to poll.
   - You can also run the live suite on GitHub, with the keys in the repo secrets. Run
     `gh workflow run integration.yml --ref <branch> -f full=true -f paid=true`. Start only one run at
     a time. The TTS models allow 10 requests per minute on Tier 1, so two overlapping runs on one
     key fail with HTTP 429.
   - `GEMINI_API_KEY` holds a key with no billing. `GEMINI_API_KEY_PAID` holds the billed key. Only
     `-f paid=true` uses the billed one. The schedule and every other run use the free one.
   - The Monday 06:00 UTC schedule runs only the tests marked `[Trait("Suite", "Smoke")]`, one per
     area. A manual run with no inputs does the same. `-f paid=true` runs everything except Batch.
     `-f full=true -f paid=true` runs everything.
   - Do not run the whole suite on the free key. On 2026-12-07 the free tier allowed
     `gemini-4-hydrogen` 5 requests a minute and 20 a day. The workflow refuses `full` without
     `paid`.
   - If every failed test hit a quota, billing, load or timeout error, the run opens "Live tests
     blocked by quota, billing or load" with the label `live-test-quota`. Google may not have changed
     anything. Run it again later before you look for an API change.
   - `dotnet build -c Release` on all three targets should show 0 warnings. `TreatWarningsAsErrors`
     is on for the core package.

2. Bump the version and write real release notes. Do not leave a stub.
   - Update `<Version>` in `Junaid.GoogleGemini.Net/Junaid.GoogleGemini.Net.csproj`.
   - Add a new entry to that file's `<PackageReleaseNotes>`. This is what NuGet.org shows, so it is
     the customer-facing changelog.
   - nuget.org rejects notes longer than 35,000 characters, and only at push time. Remove the
     oldest entries when you need room. `ROADMAP.md` and git history keep them. The unit test
     `PackageReleaseNotesTests` fails when the notes are too long.
   - Bump `Junaid.GoogleGemini.Net.Extensions.AI` when its code, dependencies or target frameworks
     change. Update its `<Version>` and add a `PackageReleaseNotes` entry. CI pushes with
     `--skip-duplicate`, so an old version is skipped without an error, and users never receive the
     new build.
   - Add a matching entry to `ROADMAP.md` under "Phase 4." This is the fuller, maintainer-facing
     account: what broke, how it was found, how it was verified. This repo's habit is to
     over-document here, not under-document.

3. Open a PR and get it merged. Branch protection needs one approving review. That is by
   design. Do not try to route around it, and do not ask an agent to do so.

4. Tag it and push the tag:
   ```
   git checkout master && git pull --ff-only origin master
   git tag -a vX.Y.Z -m "..."
   git push origin vX.Y.Z
   ```

5. Watch CI. Check every job, not just the summary.
   Run `gh run list --workflow=ci.yml --limit 2` to find the tag-triggered run. Run
   `gh run view <id>` until `Build & Test`, `Test on .NET Framework (netstandard2.0)`, and
   `Publish to NuGet` all show a checkmark. `Publish to NuGet` waits for the other two.

6. Verify the actual push. Do not trust the checkmark alone. This is the step `v6.4.2` skipped,
   and the one that would have caught the bug right away:
   ```
   gh run view <id> --log | grep -E "Pushing|Created|Conflict|error"
   ```
   Look for the literal `Created https://www.nuget.org/api/v2/package/ ...` line and the
   `Your package was pushed.` line, for the package you are releasing. A sibling package that
   already exists will correctly show `Conflict` and "already exists," under `--skip-duplicate`.
   That is success, not failure. A green job with no `Created` line for your package is the exact
   failure this step exists to catch.

7. Poll nuget.org until the package is actually downloadable. A successful push and a
   propagated, downloadable package are two different facts. NuGet's CDN and search index can lag
   the raw upload by a few minutes:
   ```
   until curl -s -o /dev/null -w "%{http_code}" \
     "https://api.nuget.org/v3-flatcontainer/junaid.googlegemini.net/X.Y.Z/junaid.googlegemini.net.x.y.z.nupkg" \
     | grep -q "^200$"; do sleep 15; done
   ```
   Use lowercase for the version in the URL. Do not call the release done before this returns 200.

8. Create the GitHub Release. Match the style of prior releases. Run `gh release view vPREV` to
   see it: numbered highlights, a build and test line, a note on the sibling package, and a link to
   `ROADMAP.md`.
   ```
   gh release create vX.Y.Z --title "vX.Y.Z" --notes-file <path>
   ```
   It is marked "Latest" automatically, since it is the newest non-prerelease release.

9. Move the package validation baselines. Package validation compares each build with the last
   published package, so the baseline must point at the version you just published. Open a small
   PR that changes two properties:
   - `Junaid.GoogleGemini.Net/Junaid.GoogleGemini.Net.csproj`: set
     `PackageValidationBaselineVersion` to `X.Y.Z`.
   - `Junaid.GoogleGemini.Net.Extensions.AI/Junaid.GoogleGemini.Net.Extensions.AI.csproj`: set
     `PackageValidationBaselineVersion` to the version of the Extensions.AI package you just
     published. It has its own version.
   Do this before the next release. If you skip it, the next build validates against an older
   package and can miss a break.

10. Update the demo package versions. After nuget.org serves the new version, open a small PR that
    bumps the two package references in `samples/GeminiDemo/GeminiDemo.csproj`:
    - `Junaid.GoogleGemini.Net` to `X.Y.Z`.
    - `Junaid.GoogleGemini.Net.Extensions.AI` to the version of the Extensions.AI package you just
      published.
    Do not bump them before the package is on nuget.org. The restore fails, and the docs deploy
    fails with it.

11. Clean up. Delete the merged branch, on your machine and on GitHub:
   ```
   git branch -d <branch> && git push origin --delete <branch>
   ```

## What this runbook does not cover

- Bypassing branch-protection review. This is not automatable by design. If someone asks an agent
  to "just merge it," the agent should refuse and explain why. It should not look for a workaround.
- A staging or test NuGet feed. There is not one. `--skip-duplicate` plus step 6 above are the
  safety net instead.
- Rotating or storing a NuGet API key. Trusted Publishing (OIDC, through `NuGet/login@v1.2.0`
  in `ci.yml`) means there is nothing to rotate. But read the next point too.
- Catching a break in Trusted Publishing before it blocks a real release. `ci.yml`'s `publish`
  job also runs a dry-run version of itself on the first of every month, and whenever you dispatch
  it by hand. The dry run does not pack or push anything, and is controlled by `IS_DRY_RUN`. If
  NuGet's policy changes, or `NuGet/login` changes its output again, this fails loudly and files or
  reuses a GitHub issue, within a month instead of at the next real release. See `ROADMAP.md`'s
  `6.4.3` entry for why this check has to live inside `ci.yml` itself, not a separate workflow file.
  NuGet's Trusted Publishing policy is scoped to the exact workflow filename.
- Catching a change on Google's side between releases. `google-drift-watch.yml` runs every Tuesday
  and needs no API key. It compares four public sources with snapshots in `.github/drift/`: the
  deprecations page, the pricing page, the release notes changelog from 2026-10-01 onward, and the
  discovery document. It does not read the model pages or the guides, such as the caching page.
  When they differ, it opens an issue with the label `google-drift`. Read the report, change the
  library if it needs a change, and then run
  `python3 .github/scripts/google_drift_watch.py --update` and commit the new snapshots. Do this
  before a release, so that an open drift issue does not hide a deadline. When a source is broken,
  the script exits 2 or 3. The job stays red and opens or updates an issue with the label
  `drift-watch-broken`. The report names each broken source and the reason. The other sources are
  still checked. A broken source is a download error, a new page format or a missing snapshot. Exit
  code 3 also opens or updates the `google-drift` issue for the changed source. The script writes no
  snapshot on `--update` when any source is broken. See the header of the script. `ROADMAP.md`'s
  `6.8.1` entry explains why the check exists.
