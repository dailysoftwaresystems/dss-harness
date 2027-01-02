# Releasing DssHarness

`DssHarness` ships as a public .NET tool on nuget.org, under the Apache License 2.0:

```bash
dotnet tool install --global dssharness
```

## Security posture

This repository is public, so no secret is stored in it. The credentials the pipelines
use are the automatic `GITHUB_TOKEN`, a short-lived nuget.org key minted through OIDC at
publish time, and a short-lived token from the organisation's deploy GitHub App, minted for
the one push that promotes a release.

- **No stored NuGet key.** Publishing uses nuget.org [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing): the
  job that publishes exchanges the workflow's short-lived GitHub OIDC token for a
  temporary API key at publish time. There is no long-lived credential to leak,
  rotate, or accidentally commit.
- **The deploy app's token is minted for one push.** The organisation's rulesets protect
  `main` and the release branches and let its deploy GitHub App push to them. Deploy mints
  a token from that app only once every check has passed, for this repository alone and
  for its contents and workflow files alone, and hands it to the one `git push` that
  promotes: it is never written to the working copy, and it is revoked when the job ends.
  The app's private key is an organisation secret, not stored here. GitHub gives it to
  workflow runs from this repository's own branches, never to runs for a fork's pull
  request or for Dependabot, so who can push branches here decides who can reach it. The
  workflows are otherwise self-contained: they do not call the reusable workflows in the
  private DevOps repository, and never use `secrets: inherit`, which would hand every
  secret this repository can read to the workflow it calls.
- **Pull requests cannot reach a credential.** `pipeline-pr.yml`, and the `test.yml`
  matrix it calls, declare `permissions: contents: read`, use no secrets, and check out
  without leaving a credential in the working copy, so a pull request from a fork runs
  the full test matrix with nothing to steal. The one job with more is `ci-check`, which
  asks for `statuses: write` to post the status merging requires; it checks out nothing
  and runs none of the repository's code. `pull_request_target`, which would run
  fork code with repository permissions, is not used anywhere. The only other
  pull-request-triggered workflow, `cleanup-cache.yml`, asks for `actions: write` and is
  skipped outright for forks, which GitHub would issue a read-only token for regardless.
- **Each publishing job holds only what it needs.** Package Pipeline builds and verifies
  in a job with read-only permissions, so repository code never runs with a credential
  that can write. The tag and the GitHub release are created by jobs that run
  no repository code. Only the job that publishes to nuget.org runs in the `nuget`
  environment, which admits `release/stable` alone, and only it can request the OIDC
  token nuget.org trusts.
- **Actions are pinned to commits.** Every action a workflow uses is pinned to a full
  commit SHA, with its version in a comment. A tag can be moved to different code after
  the fact, and the publishing job can mint a key that publishes to nuget.org, so what runs
  there must be exactly what was reviewed. Dependabot (`.github/dependabot.yml`) proposes
  updates, the new SHA and version together.

The deploy app's credentials are organisation secrets and need nothing configured here.
The only other configuration required is one **variable** (not a secret), set on this
repository or inherited from the organisation:

| Kind | Name | Value |
|---|---|---|
| Variable | `NUGET_USER` | The nuget.org username (profile name, not email) of the account that created the trusted publishing policy |

## One-time setup

1. **On nuget.org**, add a trusted publishing policy, owned by the account or organisation
   that is to own the `DssHarness` package; the first publish creates the package under
   the policy's owner:
   - Scopes: push new packages and package versions, since the first publish creates the
     package; the glob can be `DssHarness` alone
   - Repository owner and name: this repository
   - Workflow file: `pipeline-pkg.yml`
   - Environment: `nuget`
2. **Set the variable `NUGET_USER`**, on this repository or on the organisation, to the
   nuget.org username of the account that created that policy.
3. **Create the `nuget` environment**, limited to the `release/stable` branch: only stable
   publishes to nuget.org, and the job that does runs in that environment. Add an approval
   if a publish should wait for one. Create it before the first stable publish: a run that
   names an environment which does not exist yet creates it, with no branch limit and no
   approval.
4. **Give the deploy app the `workflows` permission.** A promotion carries every change to
   `.github/workflows` made since the last one, Dependabot's included, and GitHub lets an
   app push those only with the `workflows` permission, so Deploy's token asks for
   `contents` and `workflows`. An app that lacks either cannot mint that token, and Deploy
   stops before anything moves.

Until step 1 exists on nuget.org, a stable publish stops at the nuget.org login, after its
tag is created and before anything reaches nuget.org. Once the policy exists, start Package
Pipeline again for `release/stable`, and it resumes from that tag.

## Channels

`DssHarness` ships as an **app**: people install the released tool rather than build on
it, so it uses two channels.

```
main  ──deploy beta──▶  release/beta  ──deploy stable──▶  release/stable
                             │                                   │
                 GitHub prerelease 0.2.0-beta      nuget.org and GitHub release 0.2.0
```

`beta` releases each new version on GitHub alone, as a prerelease, `<version>-beta`, with
the package attached; nothing goes to nuget.org. `stable` publishes a version `beta` has
already released, as the bare version, to nuget.org and as a GitHub release with the
package attached: it is refused unless that version's beta tag names exactly the commit
being published and its prerelease exists. Tags and GitHub releases carry a `v` prefix:
`v0.2.0-beta`, `v0.2.0`.

To try a beta, download its `.nupkg` from the prerelease into a folder, then install it
from there:

```bash
dotnet tool install --global dssharness --version 0.2.0-beta --add-source ./folder
```

WSL distributions and ssh hosts install DssHarness from nuget.org alone, so a beta build
cannot bring a host to its version: legs on other hosts need a stable build.

A beta needs no build number to be new. Every beta deploy bumps `<Version>` first, and a
version that is already tagged is refused before the bump is committed, so the same
version is never published twice.

## Cutting a release

Run the **Deploy** workflow from the Actions tab.

| Channel | Run from | What it does |
|---|---|---|
| `beta` | `main` | Bumps `<Version>` on `main`'s current commit (committed as `v<version>`), then moves `main` and `release/beta` to it in one atomic push |
| `stable` | anywhere | Checks that beta released that version from `release/beta`'s current commit, moves `release/stable` to it |

`beta` accepts an optional explicit version; without one it bumps the patch. A
major or minor change is always a deliberate decision, so it must be passed
explicitly. `stable` refuses an explicit version: it promotes exactly what `beta`
already released.

Deploy runs as two jobs:

1. **plan** validates the request and pins the source branch's current commit.
2. **promote** first runs every check that can refuse the release: that no publish of the
   release branch, or for stable of `release/beta`, is still running; that the release
   branch can fast-forward to the pinned commit and its last publish finished; for beta,
   that no release tag already contains the pinned commit; and for stable, that beta
   released it. Only then does it commit the beta bump, mint the deploy app's token and
   push, `main` and `release/beta` together for beta, and start **Package Pipeline** for
   that branch, naming the exact commit it promoted.

Deploy runs no test suite. What it promotes passed the full matrix before it reached
`main`: merging a pull request waits for the required check, which runs it (see The
required check). For beta, the bump differs from that commit only in `<Version>`; stable
promotes the commit beta released. A commit pushed to `main` past the ruleset, which only
a bypass allows, is promoted with nothing gating it: that push's own run of
`pipeline-pr.yml` tests it, but Deploy neither waits for that run nor reads its result.

Package Pipeline runs as four jobs:

1. **package** checks, for stable, that beta released the commit, and refuses to publish a
   version again. It then builds, packs, and verifies that the packed tool installs from the
   local package alone and reports the version it was packed as. It holds read-only permissions.
2. **tag** creates the immutable tag.
3. **nuget**, for stable only, publishes to nuget.org from the `nuget` environment.
4. **release** creates the GitHub release at the promoted commit, a prerelease for beta,
   with the `.nupkg` attached.

Deploy starts Package Pipeline by dispatch, naming the commit it promoted, which Package
Pipeline refuses to substitute. A release branch moving publishes nothing by itself, so a
stray push to one can never ship. Package Pipeline can also be started by hand for a
release branch, for example to finish a publish that stopped.

The tag is created **before** publishing: a tag is cheap to delete, a published NuGet
version is permanent. A run that stops part way resumes when it is started again for the
same commit: a tag already naming that commit is reused, a version nuget.org already has
is neither rebuilt nor pushed again, and the GitHub release, created last and carrying the
package nuget.org has, is what marks a version published. nuget.org lists a version only
minutes after accepting it, so a run started again within those minutes stops and says so;
start it again a little later. Runs of either workflow wait in the order they started rather
than cancelling a run that waits.

Package Pipeline runs no test suite either. A run Deploy started publishes the commit Deploy
promoted. A run a person starts publishes its release branch as it stands, with nothing run
against it there: start one for a commit Deploy promoted, as when finishing a publish that
stopped.

## A release that needs a newer .NET

The tool is built for one .NET (`TargetFramework`, `global.json`, `ToolPackage.MinimumSdkMajor`, the
workflows' `dotnet-version`), and moves to the next in one commit. `dotnet tool update` with an older
SDK changes nothing: it ends 1 and keeps the installed version, but says only that
`DotnetToolSettings.xml` was not found in the package. An installed version cannot say more than
was built into it, so the release notes of such a release open with what to do. For the first on .NET 11:

> **Needs .NET 11.** Install the .NET 11 SDK with your system's installer, here and on every host,
> before you update. With .NET 10 alone the update is refused with "Settings file
> 'DotnetToolSettings.xml' was not found in the package", and your installed version stays and still
> runs. Run the update where no `global.json` names an SDK 10, with this line:
> `dotnet tool exec DssHarness --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --wait`.
> The one 0.8.0 and the versions before it print has no `--no-http-cache`, and with the .NET 11 SDK it runs
> the newest version already downloaded, not the newest there is. In CI, ask for `11.0.x` beside the
> versions your repository builds with. A repository on .NET 8, 9 or 10 whose `global.json` keeps its
> SDK builds as before; one that lets the SDK roll forward to the newest major, or has no `global.json`,
> is built by the .NET 11 SDK from then on. That SDK takes the older framework's packs
> (`Microsoft.NETCore.App.Ref`, `Microsoft.AspNetCore.App.Ref`, `Microsoft.NETCore.App.Host.<rid>`)
> from beside it where the very version it asks for is installed there, and from your package sources
> otherwise: offline, or with sources that do not have them, the restore fails with NU1100 or NU1101.
> Restore once online, or pin the SDK. The codebase graph restores offline where the repository has no
> `nuget.config`, so there it needs that restore too: until then it names the pack it lacks and the command
> to run, and every test of that project runs.

## Refusals worth knowing

The pipelines fail loudly rather than reporting a green run that shipped nothing, or a
Deploy that shipped a tree `main` never held:

- **Nothing new to publish.** `beta` refuses a commit that a release tag already contains,
  and `stable` a version that is already tagged. Tags record what was published, not where
  the branches point: a release branch moved by hand publishes nothing, and Deploy
  promotes from wherever it was left.
- **A publish that has not finished.** Deploy refuses while Package Pipeline has a run
  that has not finished for the release branch, or for stable, for `release/beta`. It also
  refuses to move a release branch whose newest tag for that channel was never released:
  moving on would leave that publish unable to finish. Start Package Pipeline again to
  finish a publish from the branch's head. A tag the branch has already moved past is
  released by hand, and a publish nuget.org never received is abandoned by deleting its
  tag.
- **Release branch diverged.** A release branch only ever fast-forwards, to a commit its
  source branch holds. One holding commits the pinned commit lacks is refused, because
  merging would put a tree on it that was never on `main`, so no check ever ran on it; a
  person reconciles it. Every check runs before the beta bump is committed, so a refusal
  leaves `main` as it was.
- **The branch moved during the release.** Nothing is force-pushed, and beta pushes `main`
  and `release/beta` atomically, so if `main` moved while Deploy ran, git rejects the
  whole push and nothing is promoted. A Package Pipeline run publishes the commit its
  branch held when the run started, and refuses one that is not the commit Deploy promoted.
- **Beta never released.** `stable` refuses a version whose beta tag is missing, names a
  commit other than the one being published, or has no GitHub prerelease. Deploy checks
  this before it promotes, and Package Pipeline again before it publishes, however it was
  started.
- **The deploy app lacks a permission.** Deploy's token asks for `contents` and
  `workflows`; an app without either cannot mint it, and Deploy stops with nothing moved.
  See One-time setup.
- **Not a release branch.** Package Pipeline publishes from `release/beta` and
  `release/stable` only.
- **Version already published.** A published version is never rewritten: a GitHub release
  that exists, a tag that names another commit, a version on nuget.org that no tag at the
  commit names, or, when beta bumps, a version that is already tagged, is refused. A check
  that gets no clear answer refuses too: "could not tell" is not "does not exist".
- **Version unchanged.** A bump that changes nothing is refused before it commits.
- **Wrong branch.** `beta` is cut from `main` only.
- **Version moves backwards.** A lower version publishes successfully but sorts below
  what is already released, so nobody can resolve it — a green run that shipped
  nothing installable. Refused before the bump commits.
- **Nothing was cleaned.** A cache cleanup where every deletion failed fails the job
  rather than reporting a successful cleanup of nothing.

## The required check

Merging into `main` waits for one result: the `Pipeline / ci-check result` commit status,
which the organisation's ruleset requires on every pull request. A status, unlike a job's
check, exists only once something posts it. The `ci-check` job in `pipeline-pr.yml` posts
it once the test matrix and the package check have finished: `success` when both
succeeded, and `failure` otherwise, including when either was skipped or cancelled.
Every release stands on this check: neither Deploy nor Package Pipeline runs a suite.

- **The job agrees with the status.** `ci-check` fails whenever the status it posts is a
  failure. Ending on the successful post would show a green job beside a red status, and
  people read the job first.
- **A pull request from a fork cannot post it.** GitHub gives a fork's pull request a
  read-only token whatever the workflow asks for, so `ci-check` fails there and says why.
  A maintainer runs the change from a branch in this repository.
- **Read required checks from rulesets.** The requirement is defined in a ruleset, so
  `branches/main/protection` answers that `main` is not protected at all. Ask
  `gh api repos/<owner>/<repo>/rules/branches/main` instead.

## Pipelines

| Workflow | Fires on | Does |
|---|---|---|
| `pipeline-pr.yml` | pull request, push to `main` | Runs `test.yml`; packs, installs and runs the tool; uploads the package, kept for the repository's artifact retention period; posts the `Pipeline / ci-check result` status |
| `test.yml` | called by `pipeline-pr.yml` | Builds and tests on Linux, Windows and macOS, each on x86_64 and arm64; the solution built once a runner by that runner's `build` job (*How the suite is built* below); the suite split into shards, dealt once for the run by its `deal` job before any shard starts (*How the suite is dealt* below); its `times` job, after the shards, keeps what each class took for the next run's deal and fails where a test the suite lists was not reported once |
| `deploy.yml` | manual | Checks, bumps the version, promotes with the deploy app's token, starts `pipeline-pkg.yml`; runs no suite |
| `pipeline-pkg.yml` | dispatched by `deploy.yml`, or manual | Checks, builds, packs, verifies and tags; publishes stable to nuget.org; releases on GitHub, as a prerelease for beta; resumes a run that stopped part way |
| `cleanup-cache.yml` | pull request closed | Evicts that pull request's caches |

Both pipelines verify a package through one composite action,
`.github/actions/verify-tool-package`, so a pull request and a release check a package
in exactly the same way: installed from that package alone, the tool must report the version it was
packed as, list the exit codes (`help exit-codes`) and list the C# language (`help graph-languages`),
whose assembly (`DssHarness.CSharp`) sits beside the core's, and the program MSBuild is asked C#'s projects
through (`DssHarness.BuildTool`), beside it too, must start. Packages are written to `build/package`, inside the `build/`
directory every build writes to and git ignores.

### How the suite is built

- **Once a runner.** A `build` job a runner restores and builds the solution on each of the six runners - a warning or a known
  advisory fails it there - and hands on the suite, the CLI it runs and the solution as it is restored, as the artifact
  `test-build-<runner>`, of some 165 MB. The deal and every shard take it by one action,
  `.github/actions/take-test-build`, and build and restore nothing.
- **In a tar**, for an artifact keeps no file's mode, and on Linux and macOS a program starts by its own.
- **It runs wherever a checkout stands.** The suite finds the repository from where it lies itself and the CLI from there too,
  so a shard on another image of its runner than the build had, with another place for checkouts, runs it as well.
- **The solution is handed on restored**: what its restore wrote of each project (`build/obj`), and the packages it names, put
  where NuGet keeps the machine's. The tests of the codebase graph over this repository itself bind its own projects, which
  the graph restores from the machine's packages alone. A test that really builds another project of packages restores them itself, from
  nuget.org: `DSSHARNESS_TESTS_REQUIRE_BUILD_TOOLS`, which every shard sets, says it may. A restore that fails there fails the test.
- **A runner's shards wait for the deal and for their own runner's build**, and the deal for the Linux x86_64 build alone,
  whose suite it lists: an Intel Mac builds some four times as long, and no other runner's shards wait for it. So each runner has a
  build job and a test job of its own; the first of each holds the steps, and the others take them by a YAML anchor.
- **Where a build fails, that runner's shards do not run and the run fails**; those of the other runners run and say what they
  find - but where the Linux x86_64 build fails, for then nothing is dealt and no shard runs. *Re-run failed jobs* builds on that
  runner alone and goes on to what waited for it. A failed shard run
  again takes the build and the deal of the attempt before it, while the repository keeps the run's artifacts (see
  *Artifact and log retention* in its settings); once they are gone, *Re-run all jobs* makes them again.

- **A download the network failed is tried again.** Every job of `test.yml` takes an artifact by one action,
  `.github/actions/take-artifact`, which tries a second and a third time, after 15 seconds and a minute: the action of GitHub's
  it takes them by asks again where GitHub answers with an error, and gives up at once where it finds no connection. An artifact the
  run does not hold fails at once, by its name. The two jobs of `pipeline-pkg.yml` that take the package check out nothing, so they
  have no action of this repository's and take it by GitHub's own; that pipeline started again goes on where it stopped.
- **An upload that failed is tried once more.** Every job of `test.yml` hands an artifact on by one action,
  `.github/actions/hand-on-artifact`, a minute later where the first try failed, for GitHub's own gives up at once where it finds
  no connection, and the job's own work was done. Where both fail the job does: the `times` job needs every shard's report.

### How the suite is dealt

- **By seconds, heaviest first.** Each class goes to the shard of its runner that is lightest so far, by the seconds it takes
  on that runner: half of what each run took and half of the time it had before, for a runner's machines are not alike and
  one run's times are its machines' as much as the tests'. What a whole shard took more than the runner's middle shard, against
  the times its tests had, is its machine's, and is taken out first: in December 2026 one or two macOS machines a run took
  two to three and a half times as long over everything they ran. Where the Actions cache holds no run's times they are read from `.github/test-times`; a
  class timed in neither weighs its tests at what a timed test took on average, and with no times at all the tests are
  counted. A shard lost with its report leaves the times of what it was dealt as they were.
- **A class too heavy for one shard is dealt by its methods.** A class runs its tests one after another, so one heavier than
  a fourth of an even shard would hold its shard back: its methods are packed into pieces no heavier, in the order the suite
  lists them, and each piece is dealt as a class is, no shard taking a second of one class while another has none. A method is never cut, whatever its cases: one that takes longer than a
  shard is to take is made several methods.
- **A class whose tests share what the first of them makes is dealt whole**, however heavy: one with a class fixture, which each
  shard that ran a piece of it would make anew. In December 2026 the graph of this repository was made in three shards of every
  runner, for the three tests asked of it. `.github/tests-whole.txt` names those classes for the deal, and a test holds the file to the suite.
- **A class nothing runs beside weighs three times its seconds**, for it holds its shard's other tests back as long as it runs, and some three run at once:
  one of a collection that does not run in parallel, as every class that takes gigabytes is made
  (`[Collection(MemoryMeasured.Name)]`), so no two such meet in the memory of one runner. `.github/tests-alone.txt` names them
  for the deal, and a test holds the file to the suite.
- **Tests that put gigabytes through the disk are dealt apart**: each by itself, by its own time on that runner, and no shard
  takes a second one while another has none. Such a test takes what its machine's disk gives it: in one run of December 2026 the three
  of them met in one Windows shard, whose machine took 29 minutes over what had been 7. `.github/tests-disk.txt` names them, and a test
  holds each to a test of the suite that runs alone.
- **Nothing is left out.** What is dealt is what the built suite lists, so a new test is dealt though no times name it. The
  deal fails where a method would run twice or never, and the `times` job fails, naming them, where the reports of a runner's
  shards together do not hold every listed test once - after a shard its limit cut off, that is the list of what never ran.
- **An explicit test is no shard's.** One written with `Explicit = true` runs only where a person asks for it by
  `--explicit on`. The suite itself says which those are when the deal lists it, so no list of them is kept: the deal gives
  them to no shard and weighs them as nothing, and the `times` job fails where a report holds one.
- **Each shard says what memory it took at its most** as it ends, on Linux and macOS: a runner that runs out of memory is lost
  to GitHub with its log, so the shards that did end are what tells how near they were.
- **A failed shard run again runs what it was dealt.**
- **The repository's own times** are a run's `test-times` artifact, committed:
  `gh run download <run> --name test-times --dir .github/test-times`. A deal reads them only where the cache is empty, as
  it is once no run read it for a week.
- **The number of shards** is a runner's number in the `Deal` step's `RUNNERS`. A shard is planned for some 35 minutes and 45
  at most, its setup among them, for one runner's machines are not alike: in one run some took a third longer than the middle one. When one nears its limit there are too few: add shards, never a longer limit.
  Windows on x86_64 has eight: dealt evenly over six, one run of December 2026 took 23 to 38 minutes a shard, and a sixth more
  test time than the run before. Windows on arm64 has twelve: over ten, its longest shard went from 27 to 37 minutes within three runs, as the suite grew.
- **macOS on Intel is macOS 15** (`macos-15-intel`); macOS 26 is tested on arm64, by `macos-latest`. In December 2026 GitHub lost
  contact with 14 of this repository's 248 `macos-26-intel` jobs, and with 14 of 1,118 jobs of other public repositories there,
  against none of 975 on `macos-15-intel` (see
  [actions/runner-images#13882](https://github.com/actions/runner-images/issues/13882)). GitHub removes `macos-15-intel` on
  29 November 2027, after days of that month on which its jobs fail
  ([#15456](https://github.com/actions/runner-images/issues/15456)), so this runner is changed before that November.
- **A runner is changed with its times.** Its label in `RUNNERS` names its file in `.github/test-times`, so a new label takes
  the file of the runner it replaces, renamed; without one its first deal is by counts.
- **GitHub runs only so many of an organisation's jobs at once** - 500 on the Enterprise plan, 50 of them on macOS; 20 and 5
  on the free plan. A job past that number waits for one to end, whichever repository's that is, so the two macOS runners are
  given 44 shards at most between them, which leaves the organisation's other repositories theirs. The number
  answers for the slowest machine, not for the middle one, and those of macOS on arm64 wander the most: over seven runs of
  December 2026 one took three and a half times as long as the middle one.
- **On .NET 11 the macOS shards take less than half the time they took**: the suite's first run on it had a middle shard of 13 minutes on both
  macOS runners, where the run before, on .NET 10, had 32 on Intel and 26 on arm64, and Linux took as long as before. The likely cause, not measured by itself:
  .NET 10 starts each program on macOS by `fork`, which copies the map of the whole process's memory, and .NET 11 by
  `posix_spawn`. Over the first three runs on it no macOS shard took more than 30 minutes, and the slowest machine took 2.3 times as long as the middle
  one on Intel and 2.2 times on arm64. The shards stay as many: with a tenth more tests on such a machine one takes about 40 minutes on Intel and 34 on
  arm64, within the 45, and the fewest that would hold it are 25 and 14.
