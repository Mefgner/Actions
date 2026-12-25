# Actions · Agent Instructions

This file is shared across coding harnesses (Codex, Antigravity, and others) so every session works from the same ground truth.

## 1. Read First
- [CURRENT_WORK.md](CURRENT_WORK.md) — unfinished work and the next step. Check it against `git status` before starting.
- [ABSTRACT.md](ABSTRACT.md) — product intent and principles for trade-offs. Rewrite it freely, including in full, when the confirmed product direction changes substantially.
- [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md) and [EXPERIMENTS.md](EXPERIMENTS.md) — consult when evaluating proposals or planning a trial.
- [Project log](Project_Log/README.md) and the relevant topic before recommending changes. Respect settled choices and exclusions until the user reopens them. Archived entries are historical.
- [MODULES.md](MODULES.md) — generated map of every module. Use it to find the file, then read the `<remarks>` above its main type.
- [ADDING_FEATURES.md](ADDING_FEATURES.md) — where to edit, hard invariants, step-by-step recipes, and verification commands.
- [Architecture.md](Architecture.md), [UX.md](UX.md), [UI.md](UI.md), [ML.md](ML.md) — concise system specs.

## 2. Core Rules
- **Chat language:** Code, comments, and docs are **English-first**, but **always reply to the user in the language they write in** (never slip into English in chat when the user writes in another language).
- **AI-to-AI language:** Write everything one AI writes for another in concise English to save tokens: task briefs, handoffs, thread messages, reviews and reports. Keep quotes, transcripts and test phrases in the original language.
- **English core, overlays for other languages:** Non-English UI strings, aliases, search grammar and layouts belong exclusively in `locales/*.json`.
- **Single source of truth:** Define actions declaratively in `Core/ActionCatalog.cs`; avoid scattered `switch (item.Id)` blocks.
- **Core stays portable:** Put logic without WPF or Windows APIs in `Core/`. It never depends on the app. See [Architecture](Architecture.md#layers).
- **Self-contained repository:** Actions must make sense when cloned alone. Never link to files outside it or require them. Summarize outside evidence here instead.
- **Commit and push:** Commit, merge into `main` and push without asking once the work is checked and you can resolve any conflict yourself (user, 2026-12-22). Ask when a check fails, a conflict needs a decision, or history would be rewritten. Commit only your own changes, because other agents may be working here.
- **No unrequested dependencies:** Keep the C# app zero-NuGet and keep RAM/CPU overhead minimal.
- **Link role & scope:** If a person writes to you with no assigned role, you are the first link: talk, decide, write contracts, delegate heavy work (features, builds, long debugging, broad reading), and do quick fact-checks, docs, commits, and ~5 min fixes yourself. If another agent started you, do the work yourself and start no agents. Before giving step-by-step instructions, reopen the file describing them.
- **Reply style & honesty:** Name in one line each meaningful choice you made for the user; a sketch stays a sketch until kept. Aim for ~150 words and one question at a time unless the user asks for more. At the second compaction, offer to close with ≤3 lessons, decisions saved, and a handoff.
- **Research, facts & stopping:** For a new feature others already built, first spend up to 20 min reading how mature systems handle it and their known faults (not for small changes). Read real facts/names before writing contracts or stand-ins. Repair now only data loss, secret leaks, or blockers of the main scenario; list the rest. Call a critic once for non-trivial tasks, uncertainty, or security/data-loss risks, agreeing on a step/round compromise upfront (default: one critic, one repair round). Stop and ask if a second round or 2× planned time is needed.

## 3. Project log

- **During discussion.** As soon as a choice is confirmed, record it in the same turn, even without code changes. Include additions, changes of direction, reversals and rejected technologies. When edits are prohibited, report the pending entry. Proposals, tests and silence alone never establish acceptance.
- **During development.** Record verified milestones that add or change capabilities, behavior, architecture or constraints. Link delivery to the earlier decision. Keep work in progress in [CURRENT_WORK.md](CURRENT_WORK.md). Skip routine fixes and refactors. Include only exceptional fixes with lasting impact, such as preventing data loss or restoring a critical workflow.
- **One record per event.** In the relevant topic, put new entries first. Give the date, status, outcome, known rationale and consequence. Link evidence where useful. When a decision changes, mark the old entry superseded and link its replacement. Refresh the [overview](Project_Log/README.md) with a short pointer and remove resolved questions.
- **Limits.** Count whitespace-separated words including headings. Keep the overview at **400 words** maximum and each active topic at **1,000 words** maximum. Check after each edit. If either exceeds its limit, compact it in the same turn.
- **Compaction.** Keep current direction, exclusions, latest milestones and links in the overview. Move older detail into topics. Save replaced history under `Project_Log/archive/YYYY-MM-DD-<topic>.md` with a unique suffix if needed. Link it from the active file and repair relative links. Retain all binding decisions in active topics, splitting by subject if needed. Never overwrite an archive or treat it as current guidance.

### Document ownership

- [Brief](ABSTRACT.md) covers purpose and trade-offs. [Open questions](OPEN_QUESTIONS.md) holds unresolved choices. [Experiments](EXPERIMENTS.md) describes proposed tests. Link to the log for decisions and milestones.
- Update [UX](UX.md), [UI](UI.md), [README](README.md), [architecture](Architecture.md), [contributor guide](ADDING_FEATURES.md) and [ML](ML.md) only where their subject changes. Describe implemented behavior accurately. Keep benchmarks in their reports and reference them from the log.

## 4. Current work

A session can stop without warning when a usage limit is reached. Keep [CURRENT_WORK.md](CURRENT_WORK.md) good enough for another model to continue.

- Write the goal, branch and next step when starting a task that changes files. Skip one-step edits.
- Update it after each completed step, before long operations and when the plan changes. Never leave it for the end.
- Separate what is written from what is verified. Remove finished work after recording any milestone in the [project log](Project_Log/README.md).
- Maximum **200 words**.

## 5. Verification Before Finishing

Run the [required checks](ADDING_FEATURES.md#8-mandatory-verification-definition-of-done) and report their actual results.
