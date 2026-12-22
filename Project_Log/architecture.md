# Architecture and delivery

[Project log](README.md) · [Architecture](../Architecture.md) · [Contributor guide](../ADDING_FEATURES.md)

## 2026-12-22 · Public repository and releases

**Accepted and implemented.** The user opened this repository with its whole history under the MIT License. Installers are GitHub releases, starting with pre-release 0.4.3.

- **Reason.** One link serves friends and later versions.
- **Rejected.** A separate public copy that hides the author's email, because the address is already public.
- **Consequence.** Everything pushed is public, including this log and unfinished branches. Setup carries the [licences of its components](../THIRD-PARTY-NOTICES.md). A build needs no folder outside this repository. Each release also offers the language model as `intent-model.zip`.
- **Windows 10.** Version 1903 or later should work: it includes .NET Framework 4.8, and the code needs nothing from Windows 11. The layout holds with the older Segoe UI font. No Windows 10 computer has been tried.

## 2026-12-22 · Setup is one file with .NET inside

**Accepted and implemented** in Setup 0.4.2. Actions ships with its own .NET 10. Setup itself runs on .NET Framework 4.8, which Windows 10 and 11 include, so the runtime is packed once and `ActionsSetup.exe` needs nothing beside it.

- **Reason.** Friends had to install the .NET 10 Desktop Runtime before even Setup would open.
- **Consequence.** The file is 145 MB, and 325 MB unpacked. Windows no longer updates this .NET, so security fixes arrive only with a new Setup. Packaging downloads the runtime from nuget.org. The app still has no NuGet packages.
- **Verified.** The unpacked app passed its checks with every .NET library from the package. A real update and a computer without .NET are untested.

## 2026-12-22 · Setup brings its own Python

**Accepted and implemented** in Setup 0.4.1. The package contains the official embeddable Python 3.14.7, NumPy 2.5.3 and the Microsoft Visual C++ libraries that ONNX Runtime needs.

- **Reason.** On a computer without Python the language model stayed silent and gave no error, so friends would not have seen it work.
- **Consequence.** The installer grew from 59 to 81 MB, and 171 MB unpacked. The app prefers this Python over an installed one. [prepare_python.py](../prepare_python.py) pins versions and hashes.
- **Verified.** With `PATH` reduced to Windows, the worker answered from a folder with a Cyrillic name, and every library came from the package or Windows. A computer without Python is untested.

## 2026-12-22 · Portable Core

**Accepted and implemented.** Search, the catalog, languages, inline tools, history and settings now live in the `Actions.Core` project. It targets plain .NET and cannot reference the app. This replaces the earlier position that no migration was planned. The user left the details to the implementer.

**Why.** Eight of 23 modules depended on each other in a circle, so an agent could not change one without reading the rest. The compiler now holds the boundary.

**Consequences.** Actions reach Windows through `IDesktop`, which also lets checks run every action without side effects. Settings are separate from languages. A UI string takes one edit in code instead of three. The [structure check](../tools/structure.py) covers what the compiler allows, such as cycles.

## 2026-12-22 · Module contracts and generated map

**Implemented.** Ideas adapted from GRACE 7, a method for keeping code readable to AI agents by Vladimir Ivanov. Each module states its purpose above its main type, and non-obvious constraints only where they exist. [MODULES.md](../MODULES.md) is generated from them. It replaces two handwritten file lists, one of which said to almost never edit a file that had changed in 9 of 15 commits.

**Not adopted.** Block anchors and a stored project graph, which the author has dropped too. A custom tag format, since C# already has XML comments. `AGENTS.md` in every folder, since Codex loads those only from the root down to its starting folder.

## 2026-12-22 · Agent trial of the new structure

**Verified, no measured gain.** Claude Sonnet 5.6 at medium effort built the same feature in copies of the old and new structures. Hidden tests scored each result.

| Task | Old structure | Contracts and map only | Contracts, map and Core |
|---|---|---|---|
| Number words, 37 tests | 37 (1 run) | 37, 37 (2 runs) | 37 (1 run) |
| Command chains, 93 tests | 93 (1 run) | not run | 92 (1 run) |

Token use was similar on the harder task and lowest for the old structure on the easier one. The missed test was a real bug: a Russian letter was read as a comma in the other keyboard layout.

**Consequences.** At about 7,000 lines the old structure does not hold this model back. One or two runs per cell cannot show small differences. Core is justified by the compiler boundary and by checks without side effects, not by better agent results. Do not add more structure for agents until they start failing on real changes. The trial features were not merged.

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
