# Contributing

How to build, test and try out Say My Name from source. To just use the plugin, see the [README](README.md).

## Prerequisites

- The game, run under Dalamud at least once: [XIVLauncher](https://goatcorp.github.io/) on Windows, [XIVLauncher.Core](https://github.com/goatcorp/XIVLauncher.Core) on Linux
- .NET 10 SDK
- Git, and Python 3 for `revert-check` and `mutant-triage`

Every project uses the `Buildingway.Build` MSBuild SDK ([buildingway-build](https://github.com/Cellar-Mander/buildingway-build), pinned in `global.json`) for the shared build settings and code style. The dev and release commands are the `buildingway` .NET tool ([buildingway-tools](https://github.com/Cellar-Mander/buildingway-tools)), pinned in `.config/dotnet-tools.json` with Stryker. Both come from GitHub Packages, which needs a GitHub token with `read:packages` even for public packages (`nuget.config` uses that feed for `Buildingway.*` only). The SDK is needed to load any project, so set the token before building, formatting or opening the solution, then install the tools once per checkout; they run the same on Linux and Windows:

```bash
gh auth refresh -s read:packages   # once
export NuGetPackageSourceCredentials_buildingway="Username=token;Password=$(gh auth token)"
dotnet tool restore
```

The build finds Dalamud at the launcher's default dev path; set `DALAMUD_HOME` to point it elsewhere:

| OS | Default Dalamud path |
|---|---|
| Windows | `%AppData%\XIVLauncher\addon\Hooks\dev\` |
| Linux | `~/.xlcore/dalamud/Hooks/dev/` |
| macOS (XIV on Mac) | `~/Library/Application Support/XIV on Mac/dalamud/Hooks/dev/` |

## Building

```bash
dotnet build
```

Output: `SayMyName/bin/x64/Debug/SayMyName.dll`. Commands are the same on every OS.

Warnings are treated as errors in every project, and `dotnet format` enforces the code style; both come from the `Buildingway.Build` SDK. A local `.editorconfig` would override its style rules.

### Building in Plogon

The official repo (D17) builds the plugin with [Plogon](https://github.com/goatcorp/Plogon), which can't fetch `Buildingway.Build`, so each project skips the SDK when `IsPlogonBuild` is `True`. The SDK adds only checks, so the plugin is the same either way. Keep it that way: anything that changes the build output belongs in the project, not the SDK.

## Testing

Game-independent logic lives in `SayMyName.Core` (plain `net10.0`, no Dalamud reference), so it can be tested anywhere:

```bash
dotnet test SayMyName.Core.Tests
```

CI runs these tests on Linux for pushes and PRs to `main`.

Mutation testing checks whether those tests would catch plausible faults: [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) makes small changes to `SayMyName.Core` and reruns the tests against each one. It runs on every PR that touches `SayMyName.Core` or its tests, but only on mutants in the code the PR changed. A maintainer can run it in full: on `main` from Actions → Mutation → Run workflow, or on a PR by labelling it `mutation`, e.g. when it deletes or weakens tests. It is advisory, with no score threshold. On a PR, the check `mutation / mutation-check` shows red when a mutant on the changed lines survives or no test reaches it. That doesn't block the merge, and triaging what it finds (below) is the maintainer's job: you don't need to do it for your PR, though you're welcome to. Instead, a maintainer can let the survivors through with the label `mutation-followup` and a re-run of that job. To run Stryker locally, go through `dotnet buildingway stryker`, which caps its runners and memory to fit the machine so a runaway mutant can't freeze it, and takes the same arguments as `dotnet stryker`:

```bash
dotnet tool restore
cd SayMyName.Core.Tests && dotnet buildingway stryker --mutate "**/NameMatcher.cs"
```

`--since:main` limits a local run to the files you changed and the mutants your changed tests cover, but only in a regular clone: in a git worktree Stryker diffs the main checkout instead.

Before merging a Core PR, check the PR run's summary for surviving mutants, which are the faults the tests missed, and for "no coverage" ones, whose line no test reaches. The full HTML and JSON reports are under `StrykerOutput/`, or in the `mutation-report` artifact in CI. `dotnet buildingway mutant-triage` lists them and records what became of each one.

Take the before and after reports from CI: the before report from a full Mutation run on `main`, and the after report from the PR's run with the `mutation` label. Both need a maintainer to start them. The one full run to make locally is the run without the bail, for judging which tests to drop ([below](#when-to-add-or-drop-a-test)). Otherwise, locally, rerun one file at a time:

```bash
gh run download RUN_ID -n mutation-report -D ../mutation-before   # a full run on main, before your change
dotnet buildingway mutant-triage snapshot before ../mutation-before/mutation-report.json
dotnet buildingway mutant-triage list --context 3  # survivors and no-coverage mutants, each with a KEY
dotnet buildingway mutant-triage rerun SayMyName.Core/NameMatcher.cs   # one file's mutants, locally
dotnet buildingway mutant-triage record KEY killed # or suppressed, follow-up or spec, with --note
gh run download RUN_ID -n mutation-report -D ../mutation-after    # the PR's full run
dotnet buildingway mutant-triage snapshot after ../mutation-after/mutation-report.json
dotnet buildingway mutant-triage diff before after
dotnet buildingway mutant-triage summary before after   # outcome table for the PR description
```

It reads its commands from `.claude/checks` (key=value). That file isn't in the repository, so create it with:

```
mutation_run=cd SayMyName.Core.Tests && dotnet buildingway stryker
mutation_rerun=cd SayMyName.Core.Tests && dotnet buildingway stryker --mutate "**/{name}"
spec=docs/design.md
```

Triage each one:

1. **First ask whether the mutated code is needed.** If deleting or simplifying it (the mutant's own change, a removed branch, a dropped condition) still meets [the design](docs/design.md) and its callers, simplify the code instead of adding a test: less code beats a test that pins code nobody needs. Record it as `killed` if the mutant goes with the code, or `follow-up` with a link to an issue for it (`--note`) if the change is too big for this PR.
2. **Otherwise look for an input that tells the mutant apart from the code.** Read the mutant's change and think of an input on which the two give different results. Add it as a plain example test, as a new `InlineData` row where one fits; a throwaway script may try many inputs, but commit only the one that kills the mutant. For a no-coverage mutant, first write a test that reaches its line. Two pitfalls:
   - A shared static fixture is built before Stryker switches the mutant on, so a test of constructor defaults or initialisers needs a fresh instance.
   - A test that pins behaviour the code already had passes against the reverted product too, so mark it for revert-check: `revert-check: not revert-sensitive (kills a surviving mutant: pins existing behaviour)`.
3. **Confirm the kill** on that file alone: `dotnet buildingway mutant-triage rerun SayMyName.Core/NameMatcher.cs`, which names the test that killed each mutant. The new test should also kill something no other test kills, which a run with Stryker's bail can't show: it stops at the first killer of each mutant. So rerun the file without the bail (`cd SayMyName.Core.Tests && dotnet buildingway stryker --mutate "**/NameMatcher.cs" --disable-bail`), then `dotnet buildingway mutant-triage redundant --test NewTestName` on that report. If every mutant the test kills has another killer, fold its input into that test, or drop it.
4. **No such input means the mutant is probably equivalent.** That can't be proven in general, so say why in a suppression just before the code, naming only the mutator involved: `// Stryker disable once Equality : words are never empty, so space is never 0`. The reviewer confirms each reason.
5. **Check the behaviour against [the design](docs/design.md):**
   - stated there: a real gap, so the test stays;
   - not stated and not important, such as which way an exact rounding boundary falls: suppress it, or, where the mutant shows the code is redundant, simplify it (step 1) or open a follow-up issue;
   - not stated but maybe important: ask in a PR comment with a table of inputs and today's result, keep a test pinning today's behaviour meanwhile, and record it as `spec` with the comment's link.

A suppression covers every mutant of that kind in the code that follows it, so keep it narrow:

- Before a statement, it covers the whole statement, and for an `if`, a loop or a member, everything inside. Before a condition on its own line it covers only that condition (see `NameMatcher.Find`). It also covers the condition's other mutants of that kind, such as `<` turned into `>`; the tests still catch those faults, but Stryker no longer checks that they do.
- Diff a full run's report against one from before the change with `mutant-triage diff before after`: a suppression should turn only the intended survivors, and that condition's other mutants of the same kind, into Ignored. It lists every mutant the tests caught before that is now ignored; confirm a condition's own with `record KEY suppressed --note <why>`, and narrow the comment for any other.

`stryker-config.json` sets one ignore rule, for `NameMatcher.CountSteps`, whose count only measures work for `MatchScalingTests`. Otherwise Core has no logging, exceptions or message text, and its `ToString` calls save channels by name, so they have to be mutated like any other code.

### When to add or drop a test

Add a test only when it kills a mutant no existing test kills, or pins behaviour stated in [the design](docs/design.md). When a surviving mutant sits in code the design doesn't need, simplify the code instead of adding a test for it. Where a test is needed, prefer a row in an existing theory to a new method.

Drop a test when every mutant it kills is also killed by another test, and another test already pins the behaviour it names. Keep it, though, when it is the only check on an entry in a data table, such as one of the You words or a channel list: Stryker never removes single entries from a list, so no mutant shows such a row is needed.

Judge drops on a full run without Stryker's bail. With the bail, Stryker stops at the first test that kills each mutant, so the report lists only some of the tests that would:

```bash
cd SayMyName.Core.Tests && dotnet buildingway stryker --disable-bail
dotnet buildingway mutant-triage redundant   # tests that kill no mutant, or nothing another test doesn't
```

`redundant` reads the tests that killed each mutant (`killedBy`) from the run's JSON report under `StrykerOutput/`. CI's full runs keep the bail, so their reports can't show which tests are redundant; this full run is the one to make locally.

## Per-frame code

Code that runs on every frame, such as a window's `Draw` or an addon `PreDraw` listener, must not allocate: the garbage collector pauses to clean up after it, and the pauses show up as hitches in the game. LINQ, string interpolation, lambdas that capture variables, boxing and `new` of a class all allocate.

Keep the per-frame logic in `SayMyName.Core`, with the Dalamud side only passing values in and drawing the result, as `ConfigWindow` does with `SaveDebouncer` and `TabHighlighter` with `TabPulse`. There a test can check it allocates nothing on Linux CI: add a case to `PerFrameAllocationTests` that runs the method for many frames, as `SaveDebouncerDoesNotAllocatePerFrame` does. Run the frames through a path that reaches each branch, or an allocation in the branch it skips goes unnoticed. The test measures up to three runs and passes on the first that allocates nothing, so a stray allocation by the runtime doesn't fail it; the cost is that code which allocates only now and then (a buffer that grows by doubling, a cache that refills) can pass, so keep such code out of the per-frame path.

Chat matching (`NameMatcher`, which also backs `YouWords`) runs on the game thread for every chat line, so its work must grow no faster than the line's length and the number of names, nicknames and custom words. `MatchScalingTests` checks this by counting the characters the matchers read at a size and at double it. It only sees loops that report what they read through `CountSteps`, so any new loop over the text, or library call that scans it, needs a `CountSteps` call too. When a kind of line could make matching slow, add it to the test's `Pieces`.

## Checking workflows

Every PR runs the Workflow lint workflow: [actionlint](https://github.com/rhysd/actionlint) (with shellcheck on `run:` scripts) and [zizmor](https://docs.zizmor.sh) for security issues. To run them locally, install both (and shellcheck), then from the repo root:

```bash
actionlint && zizmor .
```

Pin each action to a full commit SHA with its version in a comment, as Dependabot updates them that way. Give each workflow a `permissions:` block, and a job that needs more its own. Check out with `persist-credentials: false` unless a later step pushes with git. The Tests, PR build, PR size and Workflow lint jobs (and the release's Dalamud install) come from [buildingway-ci](https://github.com/Cellar-Mander/buildingway-ci), pinned by SHA and bumped by Dependabot; change them there. A zizmor finding you accept goes in its `workflow-lint.yml` with the reason.

The PR size check fails any PR over 2000 changed lines (added plus deleted, lockfiles left out). There is no override: split the work into PRs that can each be reviewed on their own.

## Untrusted input

Chat lines come from other players, and settings text is whatever the user types. Matching on either must stay linear in the line's length, so no backtracking regex. New user-configurable lists and text fields need a cap. A PR that touches either says so under Risk in its description and says how those two points hold. The PR template asks the same, but agent-written PR bodies skip it.

## Testing in-game

Dalamud loads the plugin from one dev folder outside every checkout (override with `SAYMYNAME_DEV_DIR`):

- Windows: `%AppData%\XIVLauncher\devPlugins\SayMyName`
- Linux: `~/.xlcore/devPlugins/SayMyName`

Any checkout or worktree can deploy to it, but only one at a time: deploying claims the folder, and other checkouts are refused until the claim is released, so a build under test is never overwritten.

```bash
dotnet buildingway dev-plugin deploy [task-ref]   # build this checkout, claim the folder, copy the plugin in
dotnet buildingway dev-plugin status              # who holds the folder, on which branch and commit
dotnet buildingway dev-plugin release             # done testing: free the folder for other checkouts
```

`deploy` refuses code that hasn't been tested. Code that isn't pushed, or that CI hasn't run on, needs `--tested "<what you ran>"`; pushed code whose CI build or tests are still running or didn't pass needs `--without-ci`. Documentation-only changes need neither.

The checkout holding the claim can redeploy as often as it likes. A claim left behind by an abandoned session is cleared with `release --force`, which only you can run: a project hook blocks agents from it.

One-time setup:

1. `/xlsettings` → Experimental → add the dev folder's `SayMyName.dll` to Dev Plugin Locations (and remove any location inside a checkout). The game sees Windows paths; on Linux it runs under Wine, where `Z:` is the root of the Linux filesystem:
   - Windows: `%AppData%\XIVLauncher\devPlugins\SayMyName\SayMyName.dll`, with `%AppData%` replaced by what `echo %AppData%` prints in Command Prompt (usually `C:\Users\<you>\AppData\Roaming`, but the profile folder can differ from your account name)
   - Linux: `Z:\home\<you>\.xlcore\devPlugins\SayMyName\SayMyName.dll`
2. `/xlplugins` → Dev Tools → Installed Dev Plugins → enable Say My Name.

`/saymyname` (or the plugin installer's buttons) opens the settings window. `/xllog` shows the plugin log, which starts with the loaded build's commit, e.g. `Say My Name 0.0.0.1+60d7b0d… loaded`.

[docs/smoke-test.md](docs/smoke-test.md) is the in-game checklist, and describes `/saymyname inject`, which fakes chat lines from other players when loaded as a dev plugin.

## Translations

Say My Name is English-only for now, and translations are welcome. [Open an issue](https://github.com/Cellar-Mander/say-my-name/issues) naming the language you can help with. Two parts need it:

- **The text you see:** the settings window and the plugin's description in `/xlplugins`.
- **The You trigger's words:** the language's words for "you" that a player would write in chat, like the English list in `SayMyName.Core/YouWords.cs`. If the language has none, as in Japanese, say so too.

A native speaker's translation is best. Machine translations are fine as a start if they're marked as such, so a native speaker can correct them later.

## Releasing

Releasing is for maintainers, as it needs write access to the repository.

A release is the plugin's `<Version>` in `SayMyName/SayMyName.csproj` (four numbers, e.g. `0.1.2.0`), published from the tag `v<Version>`. Installs see it once `repo.json` on `main` points at it. `dotnet buildingway release` and `.github/workflows/release.yml` do the mechanical steps:

1. Check that `CHANGELOG.md`'s Unreleased section covers every user-facing change. The Changelog check flags PRs that change plugin code without an entry; label a PR `no-changelog` when users won't notice it.
2. From a clean checkout, with `gh` signed in:

   ```bash
   dotnet buildingway release prepare 0.1.2.0
   ```

   It makes branch `release-prep/v0.1.2.0` from `origin/main`, sets `<Version>`, dates the Unreleased entries, builds, runs the tests and opens the PR. In the PR, check the list of changes since the last release (⚠ marks plugin code changes with no CHANGELOG entry) and any note that your local Dalamud differs from the one CI builds against (see below).

   Add a settings file as this release saves it, so later releases are tested on loading it. On the `release-prep/v0.1.2.0` branch, run the command below, then add `0.1.2.0` to `Expected` in `SavedConfigTests`, with what its file should load as. Commit both to the PR:

   ```bash
   python3 SayMyName.Core.Tests/SavedConfigs/save_config.py 0.1.2.0 --ref HEAD
   ```

   Then merge it. Merging publishes nothing.
3. Optionally, put it out for testing first (see [Testing builds](#testing-builds)).
4. Publish it:

   ```bash
   dotnet buildingway release publish 0.1.2.0
   ```

   This runs the Release workflow on `main` (also under Actions → Release → Run workflow, channel `stable`). It runs the tests and stops if any fail, then tags `main` `v0.1.2.0`, builds, creates the GitHub release with the version's CHANGELOG section as its notes (also put as plain text in the manifest, for the plugin installer's Changelogs), and opens a PR titled "Update repo.json for v0.1.2.0". It refuses if `v0.1.2.0` exists or if Unreleased has entries, which would be left out of the notes: move them under the `## 0.1.2.0` heading in a PR first.
5. Check that PR's version and download links, then merge it. The workflow starts the required checks on it itself; the PR's own runs may wait under "Approve and run workflows", which merging doesn't need.
6. Check what installs get (raw.githubusercontent.com caches `repo.json` for a few minutes, so a just-merged PR can still show the old version):

   ```bash
   dotnet buildingway release verify 0.1.2.0
   ```

### Testing builds

A testing build is offered only to installs that opt in: in `/xlsettings` → Experimental, tick "Get plugin testing builds", then in the plugin installer's Installed Plugins tab (`/xlplugins`) right-click Say My Name and select "Receive plugin testing versions". Other installs stay on the stable release. Once `main`'s `<Version>` is above the last release (step 2):

```bash
dotnet buildingway release publish 0.1.2.0 --testing
```

The workflow (channel `testing`) also runs the tests first, then tags `main` `v0.1.2.0-rc1`, creates a prerelease and opens the `repo.json` PR. That PR sets only the testing fields (`TestingAssemblyVersion`, `TestingDalamudApiLevel`, `DownloadLinkTesting`, `TestingChangelog`); check that the stable fields are unchanged, then merge it and check it with `dotnet buildingway release verify 0.1.2.0-rc1`. Its notes are the version's CHANGELOG section with any Unreleased entries above it.

Dalamud updates an install only to a higher version than it has, so each testing build needs its own `<Version>`: one already out for testing is refused. To fix something found in testing, merge the fix to `main` as usual (its CHANGELOG entry goes under Unreleased), then bump the fourth number and publish that:

```bash
dotnet buildingway release prepare 0.1.2.1
dotnet buildingway release publish 0.1.2.1 --testing
```

As `0.1.2.0` was never released as stable, `prepare` renames its CHANGELOG section to `## 0.1.2.1` with today's date and moves the Unreleased entries into it, so the one section lists everything since the last stable release. Release the last testing build's version as stable (`dotnet buildingway release publish 0.1.2.1`); `0.1.2.0` itself is never released as stable. The stable release (step 4) removes the testing fields, so opted-in installs move to it too. A testing build is refused while an unmerged stable `repo.json` PR is open, since it would replace it.

### Other ways to publish

Pushing a tag by hand (`git tag v0.1.2.0 <commit> && git push origin v0.1.2.0`, or `v0.1.2.0-rc1` for a testing build) also publishes that commit, skipping the workflow's checks. A test tag such as `v0.1.2.0-test1` makes a prerelease and pushes `repo.json` to the `release-test` branch instead of opening a PR; delete both afterwards:

```bash
gh release delete v0.1.2.0-test1 --cleanup-tag --yes && git push origin --delete release-test
```

CI builds against a pinned Dalamud (`.github/dalamud.env`), while the launcher updates your local one by itself. When `prepare` notes that they differ and you've tested with the newer one, move the pin as that file's comment describes.

One-time repository settings the workflow needs:

- Settings → Actions → General: "Allow GitHub Actions to create and approve pull requests", for the `repo.json` PR.

## License

Say My Name is licensed under AGPL-3.0-or-later (see [LICENSE.md](LICENSE.md)). By contributing, you agree that your contributions are licensed the same way.
