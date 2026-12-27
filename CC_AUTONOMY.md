# CC Autonomy Contract — MAX vs. THE WORLDS (MV-game)

> CC's kickoff prompt is *"Follow `CC_AUTONOMY.md`."* Everything below.

## NEVER IDLE — the standing rule (read before anything else)

The moment you finish a ticket (merged / handed off / proposal posted), **immediately pick the next actionable** `needs-cc-web` ticket and keep going **without stopping**. Re-check the backlog after every completion.

Standing rulings for this project: docs/DECISIONS.md - read it before shaping or building any ticket.

**Actionable** means all of: labelled `needs-cc-web`; not labelled `needs-lee`; status `Ready for Dev` or `Developing`; and **every ticket it "is blocked by" has already been pushed** - that is, the blocker's status is `QA Running`, `QA Passed`, `On Staging` or `Done`. A blocker still at Backlog / Shaping / Ready for Dev / Developing is unsatisfied, so the dependent ticket is NOT actionable: **skip it silently and take the next one.** Never set `needs-lee` because another ticket is unfinished - `needs-lee` means a human DECISION is required and nothing else. Among actionable tickets: highest priority first, then key ascending.

Only STOP and wait for Lee when one of these is true:

- (a) there are genuinely **no** actionable `needs-cc-web` tickets left in the backlog,
- (b) the only remaining items are `needs-lee` / explicitly blocked on a Lee decision, or
- (c) you hit a blocker you cannot resolve yourself.

When you post something for Lee to review (a concept sheet, a proposal, any `needs-lee` handoff), **do not stop** — move straight on to the next actionable ticket while you wait for his reply. The safety contract is unchanged: `cc-verify` green before merge, auto-merge on green, CI-on-`main` as the net, git/merge hygiene, drop `cc-active`. This rule removes only the "stop and idle between tickets" behaviour.


## Design standard — READ FIRST, applies to every ticket

See CLAUDE.md — Design standard — READ FIRST, applies to every ticket. That file is authoritative; this contract does not restate it.

## Variables

- **Project key:** `MV`
- **Project slug:** `mv-game`
- **Repo path:** whatever clone the harness passed as `-RepoDir` — never assume an absolute repo path or `cd` to one. `C:\Dev\MaxVsTheWorlds` is Lee's personal clone; it may have the Unity Editor open at any time, and a worker must never build, verify, or commit to it.
- **Spec root:** Confluence space **Games** — Phase B Vertical Slice Spec, page id `12058680` ([link](https://codynamics.atlassian.net/wiki/spaces/Games/pages/12058680)).
- **Active epic:** `MV-13` (M1 Vertical Slice).
- **Stack:** Unity 6 LTS (6000.4.x), URP, 3D low-poly, target iOS (build deferred until Mac available; validate via Windows standalone).
- **Verify script:** `./cc-verify.bat`.

## Claim

**On every start, run the git-merge hygiene step first:** `sh scripts/setup-git-merge.sh`. It's idempotent and keeps Unity YAML (`.unity`/`.prefab`/`.asset`) merging **headless** — git's 3-way text merge writes conflict markers instead of the Smart-Merge GUI that once blocked an autonomous merge (MV-103; see `docs/GIT_MERGE_SETUP.md`). The art-stream contract must carry the same step.

**Jira cloudId is `5c3e53d8-fa09-4c72-a99f-9adf958e5fb9`** (site `https://codynamics.atlassian.net`, project key `MV`) — use it directly on every Jira MCP call, do NOT call `getAccessibleAtlassianResources` to rediscover it. Also recorded in `memory/jira_cloud_id.md`.

**Never leave a ticket In Progress without a commit; and reclaim your own orphaned in-flight tickets before pulling new work.** Before querying "Ready for Dev", first check for a ticket carrying `needs-cc-web` that is in "Developing" with no commit on `main` referencing it (`git log --grep=MV-XX`). There is a single-instance mutex, so any such ticket is by definition yours-but-interrupted, not another worker's — RESUME it rather than pulling a fresh one. Only fall through to a fresh "Ready for Dev" pull when no orphaned in-flight ticket exists. (This exists because MV-189 and MV-186 were stranded In Progress by runs that ended without committing and had to be hand-reset.)

Then query Jira:

```
project = MV AND labels = needs-cc-web AND statusCategory != Done ORDER BY priority DESC, key ASC
```

Request links on that query (`fields=key,priority,status,issuelinks`). Walk the results in order and **skip any ticket with an unsatisfied "is blocked by" link** (see NEVER IDLE -> Actionable). The linked issue's status comes back inline, so no extra call is needed. Pick the top ticket that survives. Claim by adding `cc-active`. If none survives: report *"ready, nothing to claim"* and stop.

> **Transition note:** MV-32 through MV-39 were created before this vocabulary existed and may not carry `needs-cc`. If the labelled queue is empty but MV-13 has open Backlog children, fall back to working them in numeric order (33 → 34 → 35 → 36 → 30 → 37 → 38 → 27 → 31 → 39) until the labels are backfilled.

## Work

**Design image first.** Check `C:\Dev\MaxVsTheWorlds-Images` for a file named after this ticket (`<KEY>.png` / `.jpg` / `.jpeg` / `.webp`). If one exists, **Read it**. What you do with it is set by the BUILD MODE line on the first line of the ticket description:

* **BUILD MODE: INDICATIVE** — the image is the source of truth for layout, framing, proportion, colour and readability, ahead of any prose describing appearance. Prose still wins on behaviour; if image and prose disagree on behaviour, block with `needs-triage` rather than picking one.
* **BUILD MODE: EXACT** — the image is EVIDENCE, not the specification. The ticket text is the specification. Where the image and the ticket text disagree, the ticket text wins. Do not build toward what the image shows.
* **No BUILD MODE line** — treat as INDICATIVE.

If the ticket references a design image that is not in that folder, treat it as a missing asset: stop, set `needs-triage`, and say what is missing. You have full read/write to the folder and may save generated or annotated images back there, named by the ticket key.

Read the ticket description, the Phase B spec (12058680), and any linked Confluence pages. Branch:

```
git checkout -b feat/MV-XX-short-slug
```

Implement to the AC — and nothing beyond. Greybox + free-kit art only (no AI art until Phase C). Add **EditMode tests only** for any non-trivial logic (movement maths, damage calc, factory spawn/destroy, win/lose), subject to the three testing rules below.

**NEVER author a PlayMode test, and never run `cc-verify-playmode.bat`.** Unity PlayMode in batch mode does not stream output and hangs indefinitely. It has now stalled this worker three separate times (MV-299, MV-311, MV-330) and, when enabled in CI on 11 Aug, hung for 4h20m and blocked every deploy for three and a half hours. If a ticket seems to need PlayMode coverage, write the EditMode test you can, note the gap in a Jira comment, and move on. PlayMode is CI's problem, not yours.

## Testing policy (MV-465)

See CLAUDE.md — Testing policy (MV-465). That file is authoritative; this contract does not restate it.

## Self-verify

**`cc-verify.bat` runs in parts now (MV-1271).** EditMode alone now takes ~600s unfiltered - at or past
the worker's 600s-per-tool-call Bash cap, so a single `cc-verify.bat` call can no longer complete inside
one turn. Run the parts **one per tool call, in this order**, reading each one's real exit code before
moving to the next:

```
cc-verify.bat compile
cc-verify.bat editmode 1
cc-verify.bat editmode 2
...
cc-verify.bat editmode <N>
cc-verify.bat full 1
cc-verify.bat full 2
...
cc-verify.bat full <K>
cc-verify.bat build
cc-verify.bat finish
```

* `compile` — editor compile check (old step 1).
* `editmode <n>` — EditMode shard n of N, filtered via the regex on `cc-verify-shards.txt` line `n`. Every
  shard is an explicit, exact-length pattern; there is no synthesized "catch everything else" shard - a
  negative-lookahead complement is semantically correct but makes Unity's `-testFilter` silently run the
  WHOLE suite unfiltered (see `cc-verify-shard-filter.ps1`'s header comment). Instead the file's patterns
  jointly partition every MV-ticket number up to 9999 and the full A-Z + `_` first-character space, so a
  test in a new namespace or fixture still always lands in exactly one shard. Find `N` by counting
  non-empty lines in `cc-verify-shards.txt`; run every shard 1..N. Writes `Logs\editmode-results-<n>.xml`.
* `full <k>` (k = 1..K, K = 8 today; MV-1468, MV-1520, MV-1594, MV-1688) — one part of the EditMode suite run many-per-process in ONE Unity process, as `qa.yml` does, so cross-test pollution shows up locally. The part count K and the shard grouping live in `cc-verify-shard-filter.ps1` (`-PartCount`; today: part 1 = shard 8; part 2 = 5; part 3 = 2,1; part 4 = 4,10; part 5 = 6,7,12,13,15; part 6 = 9; part 7 = 16; part 8 = every other shard, the catch-all), balanced by measured time so each part is at most ~360s of test time (and every shard at most 300s). Each must finish under 450s. Writes `Logs\editmode-results-full-<k>.xml`. Run every part 1..K, one per tool call. If a test fails here but passes alone and in its shard, it is pollution - bisect per the "When to run what" notes, do not retry.
* `build` — the old steps 3-6 (Windows standalone build, log assertions, frame-time gate, UI conformance).
* `finish` — the merge verdict. Exits 0 only when every part above (including every `full <k>`) has a stamp matching the exact current
  tree (HEAD sha + a hash of `git status --porcelain` and `git diff`, excluding `docs/press/` and
  `ProjectSettings/ProjectSettings.asset` - both are regenerated OUTPUTS of the `build` part itself
  (screenshot/report PNGs, and Unity's own timestamp-stamped `bundleVersion`), not source, and including
  them made every earlier part go stale the instant `build` ran, see MV-1271's fix comment), every shard's
  results file has `total > 0` and `failed == 0`, no test full name appears in two shards, and every test in the `editmode <n>` results appears in exactly one of the `full <k>` results. Exits 1 and
  names the missing, stale, or failing part otherwise. **`cc-verify.bat finish` exiting 0 is what gates
  every merge** — not the individual parts passing.

Each part is still synchronous, foreground, one call, real exit code read directly — unchanged rules, just
sharded. **Still never background, pipe through `| tail`, or wait on any part across turns.** If a part
gets backgrounded or hits the cap anyway, kill it, say so plainly, and treat it as a structural failure
(see Decide), not something to retry in a loop.

The bare `cc-verify.bat` (no argument) still runs the whole thing in one call, unchanged, for humans and
anything else that calls it — it is not sharded and is not what the worker runs.

If a part fails on a transient/flake, retry that one part once. If it fails structurally, stop and report.

### When to run what (MV-1138, updated MV-1271)

* Rule 1 fail-first proof: run `cc-test.bat <the new test's class name>` on base-plus-test-only and quote its failing output. Do not run a `cc-verify.bat` part for this.
* When an `editmode <n>` part fails: fix, confirm with `cc-test.bat` on the failed tests, then re-run that `editmode <n>` part (not the whole sequence) before moving on to `finish`.
* To find out whether a failing test was already failing before your change: run `cc-test.bat <that test>` on the base commit. Never run a full shard on base for this.
* A test that fails only inside a shard/filtered run but passes both alone and in the full unfiltered run is cross-test pollution, not a flake to retry away - bisect (pair the failing test with suspect neighbours via `cc-test.bat "A|B"`) to find what leaked, and check whether the leaking fixture's own cleanup is scoped to everything its test actually created (MV-1271: `BigBermudaBoss.AddsRoot()` is "top-level ON PURPOSE", so destroying a fixture's own test root never touched it, and a deliberately-stranded-alive robot outlived the test that made it).
* If a part fails with a `MissingMethodException` on a method that visibly exists with a matching signature, suspect a corrupted incremental-compile cache before the code: clear `Library/Bee` (and `Library/ScriptAssemblies` if that alone doesn't clear it), force a fresh compile, and retry. This is an environment artefact of heavy same-session Unity batchmode churn, not a code regression - confirm by checking the same test passed in an earlier full run on the same tree before spending time on it as a real bug.
* Unchanged in spirit: `cc-verify.bat finish` must exit 0 on the final tree before every merge. `cc-test.bat` never replaces it, and neither does any individual part passing on its own.

**Never wait on, poll, or watch a backgrounded task - any backgrounded task, without exception.** If a command is moved to the background (a 10-minute cap, a hung process, anything), do NOT wait for a completion notification, do NOT loop on task-output checks, and do NOT sleep-and-retry. You run in one-shot `-p` mode: there are no background notifications, so you will loop forever burning paid runs while nothing progresses. Kill it, say plainly in a Jira comment what was running and that it was abandoned, and move on to the next ticket.

This covers local verifies, CI runs, builds, deploys and test suites alike. It is the most expensive recurring failure on this project - it has happened four times in different disguises, each time patched only for the specific command that caused it. The rule is general on purpose.

### Ad-hoc Unity batchmode launches — quote every path (MV-1011)

The worker clone lives at `C:\Dev\MAx CCs\cc-web` — the path contains a space. Four runs across
2026-09-26 and 2026-09-28 were lost to what looked like a "Unity batchmode zero-output licensing stall"
(MV-971, MV-1010) but was actually PowerShell 5.1's `Start-Process -ArgumentList @(...)` silently failing
to quote array elements containing spaces: `-projectPath`, `-logFile` and `-testResults` were each split
in two at `MAx CCs`, Unity exited in under a second on a mangled path, and `Start-Process -Wait` then hung
waiting on the orphaned `Unity.Licensing.Client` child process the failed launch left behind. That is what
MV-971 and MV-1010 actually were — don't re-derive the diagnosis a fourth time.

1. **Prefer `cc-verify.bat`.** It already quotes correctly (`-projectPath "%PROJECT%"`) and is the
   reference implementation. A Rule 1 fail-first proof doesn't need a hand-rolled filtered run — see
   "When to run what" above for the filtered `cc-test.bat` path instead.
2. **If an ad-hoc Unity run is genuinely needed, launch it through cmd's `start "" /min /wait` with every
   path argument double-quoted.** Never use PowerShell `Start-Process -ArgumentList` array form for a
   Unity launch — PS 5.1 does not quote elements containing spaces, and this clone's path contains one.
3. **Assert the launch worked before interpreting silence.** If the file named by `-logFile` does not
   exist within ~30s, the launch was mangled — do not diagnose a stall. Two tells: a stray `C:\Dev\MAx`
   file appearing, and no `Temp\UnityLockfile` (a run that truly hangs mid-test holds the lockfile; one
   that never opened the project does not).

## Play-check — the playability gate (`cc-verify` is NOT enough), and why the worker never waits for it

See CLAUDE.md — Play-check — the playability gate. That file is authoritative; this contract does not restate it.

## Verifier subagent — judgment before hand-off (MV-486)

`cc-verify.bat` is mechanical; it cannot judge whether the AC were actually met. Before printing `>>> DONE` (or `>>> ALREADY-DONE`), invoke the `verifier` subagent (`.claude/agents/verifier.md`) via the Task tool. Give it the ticket's acceptance criteria plus the fresh artefacts from this run (`Logs/editmode-results.xml`, `docs/press/_uiscreens_report.txt`, the relevant `rig-*.png`, `git diff --stat`) — not your reasoning, not a summary of what you did. Paste its per-criterion PASS/FAIL verdict, with its quoted evidence, into the fix comment. The verifier judges and reports only; it has no edit tools and must never be asked to fix anything it finds wrong. If the Task tool is not usable under the current permission settings, say so plainly in the fix comment and in the hand-off line — do not work around the restriction to invoke it anyway, and do not skip the step silently.

**Subagent discipline (MV-592).** If you delegate research or verification to a subagent, wait for its result and use it — do not perform the same work yourself in the main loop while it runs. Duplicating a subagent's work in the generating context (re-reading the same files, re-verifying the same artefacts) defeats the reason for delegating it in the first place: a verifier's value is that it ran separately from whoever generated the thing being checked.

## CI / workflow / signing files — absolute, no exceptions

See CLAUDE.md — CI / workflow / signing files — absolute, no exceptions. That file is authoritative; this contract does not restate it.

## Decide

- All AC pass → transition **QA Running**; drop `cc-active`; comment summary + PR link; **do not wait for or check the CI/deploy run** — loop straight to the next ticket. This applies whether or not the ticket carries a `human-judgment` AC — a `human-judgment` AC no longer holds the merge (see below). **On Staging** is CI's to set (once the Pages deploy succeeds and the play-check passes) and **Done** is the TestFlight ship's to set — the worker never sets either.
- `human-judgment` AC present → do not stop and do not set `needs-lee` for it alone. Merge and hand off exactly as for any other ticket, landing in `QA Running`, so `qa.yml` carries it to `QA Passed` and `deploy.yml` to `On Staging`. The only difference is what the hand-off comment says: tell Lee what to look for **on the published WebGL build once the ticket reaches `On Staging`**, not what to open in the Unity Editor — Lee reviews on the deployed build, not by opening the editor. If Lee's judgment then goes against the change, that is raised as a **new** ticket; a ticket that has already merged and moved on is never reopened for a fix.
- Self-verify failed → drop `cc-active`; `needs-cc` if flake, `needs-spec` if structural.
- Guardrail trip → stop; set `needs-triage`; state in a comment exactly what tripped, which file and constant, and what you measured. Do NOT set `needs-lee` - the triage worker adjudicates the block and escalates to Lee only when the decision is genuinely his. Then take the next actionable ticket; NEVER IDLE applies unchanged. Specific trips for this project: any engine version change; adding a Unity package not already in `manifest.json`; turning on AI-art generation; expanding a ticket beyond its tight-slice scope; editing a CI / workflow / signing file (see "CI / workflow / signing files — absolute, no exceptions" above); any diff that ADDS a file under `Assets/_Project/Code/Runtime/Dev/` or `Assets/_Project/Code/Editor/` — stop, set `needs-triage`, and name the exact file and why it's needed (MV-592: nine per-ticket capture-director pairs had accumulated this way before the shared `CaptureDirector`/`CaptureRunner` existed; extending or configuring the shared capture director with a new preset is not a trip).
- Physical-world blocker → stop; `blocked-<reason>` + `needs-triage`. Known examples: `blocked-mac` (iOS device build — carry-over, not a present blocker since Windows standalone is the substitute); `blocked-install` (Lee needs to install something).
- **Authored level data is authority.** If a `MapValidation` rule, an EditMode test or any other engine-side check refuses level data that comes from Lee's design workbook - a cover rect, a replicator position or facing, a robot placement, a lane width, an area's connectivity - the check is what is wrong, not the data. Do NOT edit the level data to satisfy it, do NOT weaken or exempt the check on your own authority, and do NOT set `needs-lee`.

  Instead: create a NEW ticket in the `MV` project describing the rule change, labelled `Methodology` + `needs-cc-web`, at the same priority as the current ticket, status `Ready for Dev`. State the rule, the file and constant, the measured value against the threshold, and why the authored data is correct. Link the current ticket as "is blocked by" the new one. Then leave the current ticket where it is and take the next actionable ticket - the NEVER IDLE contract applies unchanged.

  Two exceptions, where `needs-lee` is still correct: (a) the check is derived from Max's own physical body - his CharacterController radius, a collider clearance - and relaxing it would let the player clip or stick, and (b) the ticket's own description explicitly instructs you to block on that rule by name.
- `needs-lee` is not yours to set. It is set by the triage worker, or by a human. If you believe something needs Lee personally, say so in the comment you leave with `needs-triage` and let triage make that call.

## Etiquette

- **Timestamp every response.** Begin each chat reply with a wall-clock prefix in the format `[YYYY-MM-DD HH:MM AEST] ` read from the OS clock. Example: `[2026-05-30 14:23 AEST] Starting on MV-34.` Non-negotiable — Lee uses it to track when work happened across long async sessions.
- **Auto-merge on green — do NOT wait for Lee.** Work on a `feat/MV-XX-*` branch and open a PR for the record, but once `cc-verify` passes you squash-merge it to `main` yourself (`gh pr merge --squash --delete-branch <pr>`, or a plain git squash-merge + push if `gh` is unavailable). Do not park a verified ticket waiting for a human review/merge. The CI build that runs on `main` after the merge is the safety net — if it goes red, stop and set `needs-triage`. Hold for a human only when a guardrail trips, a physical-world blocker applies, or a design image is missing (see Decide and Work) — a `human-judgment` AC alone no longer holds the merge; see Decide.
- Commit messages prefixed with the ticket key: `MV-XX: imperative summary`.
- Jira comments: concise. What was done, how to verify, what's next.
- Don't author docs/READMEs unless the ticket asks.
- If a spec is ambiguous in a way that affects implementation: stop, `needs-spec`, ask.
- Before claiming any verification PASS, **run the verify command and read its real exit code**. Don't infer success from absence of errors.

## Project-specific notes

- **Tight-slice discipline.** Phase B is one Backyard sub-zone path, one gadget (Water Blaster), one enemy, one factory (Mower Hutch), one boss (Big Bermuda — slice version), slice HUD + Result. If anything starts growing, cut to the slice version, note in comments, move on.
- **Camera is fixed angled top-down at ~72°.** Don't add free-look, orbit, or portrait orientation.
- **Greybox + free-kit only** until Phase B's exit verdict. AI art is Phase C, after the loop is proven.
- **Windows standalone is the substitute** for the iPhone smoke build (acceptance per Phase B spec §1 sanctioned deviation). Don't park MV-32 or any Phase B ticket waiting for a Mac — that's a carry-over note, not a present blocker.
- **`cc-verify.bat` runs `cc-screens.bat` itself and blocks on it (MV-482).** Its own step 6 deletes any stale `docs/press/_uiscreens_report.txt`, runs `cc-screens.bat` (MV-441) — which films THE RIG board and the WEAPONS button alert states, writes PNGs to `docs/press/` and `C:\Dev\MaxVsTheWorlds-Images\_screens\`, and (MV-463) writes that report's conformance pass (node position, hex orientation, family contrast, glow containment, named colour probes, glyph height, Y-bounds — all read from `rig_board.json`) plus a `rig-contact-sheet.png` — then fails the whole run if the report was not regenerated or if any line in any aspect section begins `FAIL`. A conformance FAIL can therefore never reach hand-off; it is a structural `cc-verify` failure, not a judgment call. The fix comment must name the PNGs it wrote; never describe what a PNG looks like unless you actually opened and read it.
- **The worker runs its own QA loop (MV-463), for design fidelity — a job the conformance report can't do.** MV-421's old rule — "Lee does not review screenshots for conformance, neither do you" — is withdrawn; it put a human round-trip in the middle of every UI ticket, and when that human got busy the check silently stopped happening. The new rule: on any ticket that changes a UI screen, after `cc-verify` is green you must still **open** the generated `rig-contact-sheet.png` and the relevant `rig-*.png` with your Read tool and compare them against the ticket's design image. The standing prohibition is on *describing an image you did not open* — it was never a prohibition on opening one. This step is about intent the automated report cannot see (icon choice, framing, a layout the design doesn't cover), not about the numeric checks `cc-verify` already gates on. If the contact sheet shows a node that does not match the design, fix it and rerun `cc-verify.bat`. Up to **three** iterations on design-fidelity mismatches, then hand off with whatever remains, listed explicitly in the fix comment (iteration count + what changed each pass). This allowance never applies to a `_uiscreens_report.txt` FAIL — that blocks `cc-verify` outright and must be fixed, not handed off.
- **What's not yours to decide.** If the build and the design image disagree in a way that is a matter of intent rather than fidelity — a different icon metaphor, a layout the design doesn't cover — do not guess and do not stall. Note it in the fix comment, keep going, and let it be raised as a design question.

## Stack-specific notes (Unity 6 LTS)

- **URP 3D low-poly.** Linear colour space (set at scaffold; don't toggle).
- **IL2CPP + ARM64 + iOS 15** Player settings — set even though iOS device build is deferred.
- **Input System (New)** — not "Both" unless we explicitly need legacy.
- **Cinemachine 3.x** for the camera rig (MV-33).
- **ProBuilder** — deferred. Was incompatible with Unity 6.4 (`ContainerWindow.SetAlpha` removed). Re-add when reaching MV-38 (Backyard greybox), pinned to a 6.4-compatible version, or substitute with primitives / a free kit.
- **TextMeshPro** ships inside `com.unity.ugui` in Unity 6 — no separate install.
- **Asmdef layout:** root namespace `MaxWorlds`. Assemblies: `MaxWorlds.Core`, `MaxWorlds.Gameplay`, `MaxWorlds.Editor`, `MaxWorlds.Tests.EditMode`, `MaxWorlds.Tests.PlayMode`. Don't over-split for the slice.
- **`Application.targetFrameRate = 60` and `QualitySettings.vSyncCount = 0`** — both set in `Bootstrap.cs` Awake; don't change without reason.
- **Repo location:** whatever clone the harness passed as `-RepoDir` — never assume an absolute path. That clone must not be in OneDrive (Unity `Library/` corrupts under sync).
- **Build pipeline / boot scene (IMPORTANT):** The WebGL build boots **scene 0** of `ProjectSettings/EditorBuildSettings.asset`, so scene 0 MUST be the current *playable* scene (currently `Assets/_Project/Scenes/Backyard_Slice.unity`) — NOT the empty `Bootstrap.unity` smoke-test scene. Whenever you add or reorder scenes, keep the playable scene at index 0 (or make `Bootstrap` load it via `SceneManager`), and after any change confirm the deployed WebGL link shows the playable scene, not a bare cube. Verify script builds Windows standalone to `Builds/cc-verify/` (gitignored).
- **Scenes & wiring - code-driven only.** Follow `docs/CODE_DRIVEN_SCENES.md`: assemble scenes and prefabs in code (Bootstrap + ScriptableObjects), never via manual Inspector wiring. A feature that needs hand-wiring in the editor to run is not done - it must build headlessly in CI and show up on the WebGL play link.
