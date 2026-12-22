# Architecture and delivery

[Project log](README.md) · [Architecture](../Architecture.md) · [Contributor guide](../ADDING_FEATURES.md)

## 2026-12-22 · Portable Core

**Accepted and implemented.** Search, the catalog, languages, inline tools, history and settings now live in the `Actions.Core` project. It targets plain .NET and cannot reference the app. This replaces the earlier position that no migration was planned. The user left the details to the implementer.

**Why.** Eight of 23 modules depended on each other in a circle, so an agent could not change one without reading the rest. The compiler now holds the boundary.

**Consequences.** Actions reach Windows through `IDesktop`, which also lets checks run every action without side effects. Settings are separate from languages. A UI string takes one edit in code instead of three. The [structure check](../tools/structure.py) covers what the compiler allows, such as cycles.

## 2026-12-22 · Module contracts and generated map

**Implemented.** Ideas adapted from GRACE 7, a method for keeping code readable to AI agents by Vladimir Ivanov. Each module states its purpose above its main type, and non-obvious constraints only where they exist. [MODULES.md](../MODULES.md) is generated from them. It replaces two handwritten file lists, one of which said to almost never edit a file that had changed in 9 of 15 commits.

**Not adopted.** Block anchors and a stored project graph, which the author has dropped too. A custom tag format, since C# already has XML comments. `AGENTS.md` in every folder, since Codex loads those only from the root down to its starting folder.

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
