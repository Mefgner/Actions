# Product and interaction

[Project log](README.md) · [Current behavior](../UX.md) · [Visual specification](../UI.md)

## 2026-12-22 · Primary and secondary shortcut

**Accepted and implemented** in Setup 0.4.3, tried live. The user chooses a primary chord and a secondary double tap of Alt, Ctrl, AltGr or Shift, each from its own list. Either can be off.

- **Reason.** The user could not find the shortcut settings and wanted more keys.
- **Theme.** Switching it now keeps the palette open. It used to freeze for over a second, so a second press was lost and the window closed.

## 2026-12-22 · Harmless functions apply at once

**Accepted and implemented**. The user installed Setup 0.4.0 and reported that everything works. A change that destroys nothing and is easy to set back, such as volume, takes effect while the person moves the control. It has no confirmation and no rollback control on the card.

- **Reason.** After trying the sketch, the user found confirming a volume change unnecessary.
- **Consequence.** This replaces the inherited rule to adjust a relative volume before applying it. Typed or spoken text still waits for Enter, because `100` passes through `1` and `10`.
- **Rejected.** A strip under the card with the previous version and a rollback button.

## 2026-12-22 · Steady list with visible actions

**Accepted and implemented**. The user installed Setup 0.4.0 and reported that everything works. One vertical list. Each row names what Enter will do. Opening a file shows it above a list of its actions.

- **Reason.** Of two sketches, the user found the flowing one too liquid and unpleasant to use. The list gives a feeling of support.
- **Consequence.** Motion only explains where a thing went. The layout, rows and input stay in place.
- **Pin.** Confirmed: only inside an opened card, at its right edge. Rows and search results have none. `Ctrl + P` still works everywhere.
- **Files.** Search by part of a name covers Windows Recent, Downloads, the desktop and Documents. The last two were added during implementation, because the Recent list was empty on the user's PC.
- **Verified.** Automated checks and all 142 search scenarios pass. A scan of 215 real files took about 30 ms and a search under 2 ms.
- **Rejected.** A card grid, and one card that morphs from state to state. Do not bring them back as a mix.

## 2026-12-22 · One field, one card

**Layout superseded the same day by the steady list above.** These parts still hold:

- **Idea.** Files, system functions and programs live in one place. The person starts from a name or a wish, with no modes to learn.
- **Home.** Recent, Frequent and Pinned, at the user's request. A proposal to drop categories was rejected.
- **Files.** They must not disappear when typing starts. A change makes a new file, keeps the original and can be undone.
- **Artwork.** Thumbnails and icons come from Windows Explorer and the programs, as today. Sketch drawings are placeholders.
- **Unchanged.** Explicit execution, a preview before Enter and immediate typing during any motion.
- **Open.** See [questions](../OPEN_QUESTIONS.md).

## 2026-12-22 · Question the interaction first

**Accepted.** Every command must first pass one test: is typing the most convenient and fastest way, and does it fit a palette? The [brief](../ABSTRACT.md) holds the rule.

- **Reason.** To change the volume, the user scrolls the wheel over the tray icon without opening anything. None of their first 22 requests asked for volume.
- **Consequence.** Existing volume and lock commands stay, but improving them is not a goal. Ask this before considering a model for a new command.

## 2026-12-22 · File sets by description

**Deferred · Good idea, not now.** The user types something like "my files for the PAD exam prep", gets the matching documents as one group, and drags the whole group into another app, such as an AI chat. Expanding the group gives actions on single files.

- **Reason.** The user sees finding and dragging files as the strongest use of the palette, but expects too much design and tuning for now.
- **Consequence.** Do not start it. Smaller steps are in the [open questions](../OPEN_QUESTIONS.md).

## 2026-12-22 · Three ways to record

**Accepted and implemented**, later [left out of the build](models.md#2026-12-22--voice-input-left-out-of-the-build). Voice input starts automatically, by a press to start and another to finish, or by holding while speaking. `Ctrl + M` and the Voice pill serve both manual modes.

- **Reason.** Automatic stop cuts phrases at pauses and is unreliable in noise. Manual modes let the user decide.
- **Consequence.** A second press finishes the recording instead of discarding it. During a manual recording `Enter` finishes too.

## Milestones

- **2026-12-21 · Implemented.** Added the Graphite interface, pinned commands and the recent-file shelf on Home, and the double left Alt gesture (`52ed13b`).
- **2026-12-19 · Implemented.** Added inline tools, web search, app launching and settings (`d6772fb`), then history and theme selection (`8610a1c`).
- **2026-12-19 · Implemented.** Unified volume changes (`de04d6b`, `5aae2e7`).
- **2026-12-18 · Implemented.** First Windows palette and live preview of relative volume changes (`17583c5`, `833caea`).

## Inherited · Everyday use

- Prioritize a recurring task that earns repeat use. Compare the whole experience with the user's usual shortcut, including what happens after dismissal.
- Preserve normal Alt behavior and leave Win + Space to Windows for layout switching. Avoid low-level keyboard hooks.
- Require explicit execution through Enter, a command click or a file menu choice. Show brief feedback after copying and return focus to the previous task when appropriate.
- Use one volume action for absolute and relative changes. Preview the target. Its old adjustment step was [replaced](#2026-12-22--harmless-functions-apply-at-once).
- Keep query recall separate from Home. Preview file actions before execution.
- Adopt [Graphite](../UI.md) with an opaque interior, colorful previews, a stable row height and a single effect or shortcut footer. Keep text sharp by separating shadows from text rendering.
- Consolidate shortcut, language, theme, search, startup and voice settings. Support live theme changes and the system preference.
