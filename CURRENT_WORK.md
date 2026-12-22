# Actions · Current work

Unfinished work only. Follow the [update rules](AGENTS.md#4-current-work). Last updated 2026-12-22.

- **One live trial.** Branch `trial-build`, local only, joins `main` (Core split), `fix-search-misses` and `e18a-intent` ([E23 model](Project_Log/models.md#2026-12-22--fine-tuned-intent-model)). `--check-window` was not run because the installed app is open. Next: the user tries this build live.
- **After the trial.** Move the installer to `.model/intent`, delete `models/full_attention_741.npz` and the packing code in `pack_model.py`, then merge into `main`. Until then `build-installer.ps1` on this branch would package a worker without its model.
- **Try live.** Press and hold recording with `Ctrl + M` and the Voice pill passed automated checks only. Check a hold, a toggle and `Enter` in the open window.
- **Paused.** Do not continue the `voice-input` branch until the user [reopens voice work](Project_Log/models.md#2026-12-22--voice-engine-work-paused).
