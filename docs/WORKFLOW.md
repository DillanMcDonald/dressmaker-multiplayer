# How work is planned

Every bug, idea and loose end lives as a GitHub issue. Work moves through four steps.

## 1. Log

Anything noticed (in a match, in testing, in a chat) becomes an issue straight away, labelled
`triage`. One issue per problem. The title says what's wrong or wanted in plain words; the body
says what was seen, when, and anything already decided.

## 2. Triage

From time to time the `triage` pile is sorted. Each issue gets:

- **a priority**
  - `P0: critical`: breaks a match, crashes, or risks a save. Drop everything.
  - `P1: high`: hurts every match. Goes in the next release.
  - `P2: medium`: noticeable. Soon.
  - `P3: low`: nice to have. When there's room.
- **an area** (`area: lobby`, `brief`, `sewing`, `voting`, `notebook`, `network`, `minigame`)
- **flags where they apply**: `needs design` (decide before building), `needs test` (built,
  not yet proven in a real match), `blocked` (waiting on something; say what in a comment)
- **a milestone** if it's going in the next release

Duplicates are closed with a link; things we won't do are closed as `wontfix` with the reason.
Then `triage` comes off.

## 3. Work

Issues are worked one at a time, highest priority first (within a priority: oldest first,
unless something is blocked or another fix unlocks it).

1. Label it `in progress`.
2. If it's `needs design`, agree the design first and write the decision in the issue.
3. Build it. Test it in the game; anything that can't be tested solo gets `needs test`.
4. Commit with `Fixes #N` (or `Refs #N` for partial work) so the commit links to the issue.
5. Close it with a short note: what changed and how it was tested. If it still needs a real
   match to confirm, leave it open with `needs test` instead.

Big or speculative work goes on a long-lived branch (for example `feature/steeping-minigame`)
and the issue links to it.

## 4. Release

A release is cut from `main` when its milestone is done (or when asked). The changelog lists
what shipped; the milestone is closed.
