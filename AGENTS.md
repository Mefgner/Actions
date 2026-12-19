# Actions · Agent Instructions

This file is shared across coding harnesses (Codex, Antigravity, and others) so every session works from the same ground truth.

## 1. Read First
- [DECISIONS.md](DECISIONS.md) — settled product, UX, architecture, and ML choices (do not undo without asking).
- [ADDING_FEATURES.md](ADDING_FEATURES.md) — file map, hard invariants, step-by-step recipes, and verification commands.
- [Architecture.md](Architecture.md), [UX.md](UX.md), [UI.md](UI.md), [ML.md](ML.md) — concise system specs.

## 2. Core Rules
- **Chat language:** Code, comments, and docs are **English-first**, but **always reply to the user in the language they write in** (never slip into English in chat when the user writes in another language).
- **English core, overlays for other languages:** Non-English UI strings, aliases, search grammar, layouts, and ML `scriptChars` belong exclusively in `locales/*.json`.
- **Single source of truth:** Define actions declaratively in `ActionCatalog.cs`; avoid scattered `switch (item.Id)` blocks.
- **No unrequested dependencies:** Keep the C# app zero-NuGet and keep RAM/CPU overhead minimal.

## 3. Documentation Sync Policy (Rare & Intentional)
Multiple harnesses work on this repo over time. Keep docs accurate without creating noise:
- **Do NOT edit docs** for tiny bug fixes, internal refactors, or intermediate work-in-progress.
- **DO update docs** (briefly and factually) whenever a completed change alters:
  - a product, UX, ML, or architecture decision → [DECISIONS.md](DECISIONS.md)
  - user-facing interactions, shortcuts, or visual behavior → [UX.md](UX.md) / [UI.md](UI.md) / [README.md](README.md)
  - module structure, new files, or contributor recipes → [Architecture.md](Architecture.md) / [ADDING_FEATURES.md](ADDING_FEATURES.md)
  - ML/voice models, thresholds, or RAM/latency profile → [ML.md](ML.md)

## 4. Verification Before Finishing
From `apps/Actions`:
```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\Actions.exe --check-model .check | Out-Null; Get-Content .\.check\check.txt
.\bin\Release\net10.0-windows\Actions.exe --check-scenarios .check | Out-Null; Get-Content .\.check\scenarios.txt
```
