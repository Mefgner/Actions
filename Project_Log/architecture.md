# Architecture and delivery

[Project log](README.md) · [Architecture](../Architecture.md) · [Contributor guide](../ADDING_FEATURES.md)

## 2026-12-21 · Self-contained repository

**Accepted.** Actions stands on its own as a project, so its documentation never links outside the repository. A surrounding workspace may link to Actions. [Current work](../CURRENT_WORK.md) preserves unfinished tasks when a session stops early.

## 2026-12-21 · Project history

**Adopted.** Capture settled choices, including rejected technologies, during discussion so they survive across sessions. Track verified milestones separately. The [topic log](README.md) replaces the [single-file record](archive/2026-12-21-decisions.md). Follow the [maintenance rules](../AGENTS.md#3-project-log).

## Inherited · Project boundaries

- Keep Actions independently buildable and versioned in its own repository. Keep Windows integration at the edges so reusable logic can be tested independently.
- Use a single declarative action registry and keep the C# app free of NuGet dependencies. This keeps changes localized and makes adding features easier for contributors and small coding models.
- Keep the English core functional on its own. Supply other languages through locale packs, including UI strings, aliases, grammar, layout maps and vocabulary characters. Write project documentation in English and reply in the user's language.

## Inherited · Delivery

- Install per user. Support optional sign-in startup in the background and self-uninstall. Keep speech resources selectable at install time. See [voice choices](models.md) and [installation](../README.md).
