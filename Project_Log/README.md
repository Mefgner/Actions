# Actions · Project log

## Current direction

Make Actions worth reopening for a recurring task. Follow the interaction through to the result and the return to work. The [brief](../ABSTRACT.md) explains how to judge trade-offs.

**Model migration.** Preserve existing commands and behavior before adding capabilities. Russian-developed models, including RuBERT, are [excluded](models.md#2026-12-21--model-origin). A [fine-tuned MiniLM](models.md#2026-12-22--fine-tuned-intent-model) replaces the frozen one. Granite is experimental. See [model decisions](models.md) before proposing a change.

## Latest changes

- **2026-12-26 · Accepted.** [Quality before savings](working-style.md).
- **2026-12-22 · Implemented.** The repository is [public under MIT, with releases](architecture.md#2026-12-22--public-repository-and-releases).
- **2026-12-22 · Implemented.** [Primary and secondary shortcut](product.md#2026-12-22--primary-and-secondary-shortcut), each with its own list in Settings.
- **2026-12-22 · Implemented.** Setup is [one file with .NET](architecture.md#2026-12-22--setup-is-one-file-with-net-inside) and [Python](architecture.md#2026-12-22--setup-brings-its-own-python) inside. Nothing else is needed.
- **2026-12-22 · Implemented.** [Harmless functions apply at once](product.md#2026-12-22--harmless-functions-apply-at-once), such as volume.
- **2026-12-22 · Implemented.** [Steady list with visible actions](product.md#2026-12-22--steady-list-with-visible-actions) and file search by name, with Recent, Frequent and Pinned on Home. Flowing cards were rejected. Tried live and packaged in Setup 0.4.0.
- **2026-12-22 · Accepted.** [Question the interaction first](product.md#2026-12-22--question-the-interaction-first): is typing the fastest way, and does it fit a palette?
- **2026-12-22 · Accepted.** [Fine-tuned intent model](models.md#2026-12-22--fine-tuned-intent-model). Tried live and packaged in Setup 0.3.0.
- **2026-12-22 · Implemented.** Search finds [app names with digits and transliterated names](models.md#2026-12-22--names-with-digits-and-transliterated-names).
- **2026-12-22 · Implemented.** [Portable Core](architecture.md#2026-12-22--portable-core) and a [generated module map](architecture.md#2026-12-22--module-contracts-and-generated-map).
- **2026-12-22 · Implemented.** [Voice input is left out of the default build](models.md#2026-12-22--voice-input-left-out-of-the-build) and published as a separate experimental installer. [Engine work stays paused](models.md#2026-12-22--voice-engine-work-paused).
- **2026-12-22 · Implemented.** [Three ways to record voice](product.md#2026-12-22--three-ways-to-record): automatic, toggle and hold.
- **2026-12-21 · Accepted.** [Keep Actions self-contained and track unfinished work](architecture.md#2026-12-21--self-contained-repository).
- **2026-12-21 · Adopted.** [Record decisions during discussion and track milestones by topic](architecture.md). See [log maintenance](../AGENTS.md#3-project-log).
- **2026-12-21 · Confirmed.** [Migration scope and RuBERT exclusion](models.md#migration-scope).

## Topics

| Log | Covers |
| --- | --- |
| [Product and interaction](product.md) | Everyday use, shortcuts, confirmation, home, volume, visual design |
| [Architecture and delivery](architecture.md) | Repository, Windows integration, localization, installation |
| [Search, models and speech](models.md) | Search behavior, model choices, rejected technologies, voice |
| [Ways of working](working-style.md) | Agent instructions |

Entries marked *Inherited* preserve earlier decisions whose exact dates were not recorded. The [pre-migration snapshot](archive/2026-12-21-decisions.md) retains the original detail.

See [current work](../CURRENT_WORK.md) for unfinished tasks, [open questions](../OPEN_QUESTIONS.md) for unresolved choices and [experiments](../EXPERIMENTS.md) for proposed tests. The [app documentation](../README.md) describes the working product.
