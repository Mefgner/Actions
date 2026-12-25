# Actions · Experiments

These are proposed tests. See [UX](UX.md) for what the palette does today and [open questions](OPEN_QUESTIONS.md) for the choices these tests could inform.

## Everyday use

For a week, note tasks that arise naturally, especially when the user remembers Actions and still chooses another tool. Follow one recurring task from invocation to the result and return to work. A narrow set of supported phrasings is enough to test the interaction.

| Task | Usual method | What I chose today and why | Where I paused or corrected the result |
|---|---|---|---|
| | | | |

Check whether the field is ready for the first keystroke, controls stay in place as results arrive, and parameters are easy to correct by keyboard or mouse. If the choice matters and the request is ambiguous, try one specific clarification. Remove a point of friction and observe what the user chooses next time. Search alone may prove more useful than generating workflows.

Past observations inform these tests. One volume action can preview both absolute and relative values. *(Earlier two-step flow — Enter to edit, adjust, Enter to apply — was replaced on 2026-12-22 by immediate apply on Enter; see [product log](Project_Log/product.md).)* See [UX](UX.md), [language overlays and installation](README.md) and [local model, memory and voice measurements](ML.md).

## Composing actions

**Future idea · editable capsules.** Preview a multi-step plan as an ordinary sentence with typed, replaceable parts. In “Compress [Photo.png] to [2 MB] and send via [Telegram]”, each bracketed part could offer a compatible file, value or destination. Test whether someone can correct one argument without rewriting the request. Simple commands should stay simple. This is a design sketch, with no commitment to these operations or a planner.

Photo preparation is an example to discuss. Prefer a more frequent task if one emerges. Today the user would find photos, select them, open a compression tool and choose where to save copies.

| User input | Proposed preview or result |
|---|---|
| “Recent photos” | Thumbnails and source location |
| “Compress the last 10 photos to 2 MB each” | Selected files, per-file limit, destination and assurance that originals are preserved |
| Change 10 to 6 in the preview | Updated selection without retyping |
| Confirm | Copies, a link to their folder and any files that missed the limit |
| Save as “Prepare to send” | Reuse the steps with other files without calling the model again |

Can the user tell when search becomes a proposed change, what Enter will do and what can be undone? Try building the same plan manually and in natural language. Each operation would declare inputs, outputs, permissions and effects. The user could inspect, edit and replay a plan. A worker could finish it after the field closes.

## When to revisit the model

Follow the [migration scope](Project_Log/models.md#migration-scope) before extending the command set. Compare the candidate with the current worker on the same [scenarios](tests/scenarios.json).

Separate a missing command from misunderstood intent and missing arguments. For a reminder, check the catalog, the date and the note text independently. If misunderstandings recur, compare the existing system with a retrained classifier and argument extraction on the same encoder. Test both familiar and new commands. Record object, action and parameter errors even when execution succeeds.

For later trials, test token-level extraction of arguments in “compress last 6 photos to 2 MB”. Compare a bi-encoder and cross-attention against catalog descriptions for new actions without retraining. Measure whether routing only multi-step requests to a planner preserves single-command speed.

Possible scope for a later comparison is 20–30 actions across files, images, system controls and text, with 100–200 requests. Track false positives, time to the first useful result, peak memory and CPU latency.

## Planning with a small decoder

Keep the existing single-command path. Once there is a useful sequence, try a plan such as find images in Downloads and count them.

1. Encode the query once and retain token vectors. Use frozen MiniLM as a baseline. See the [planner research](Project_Log/models.md#milestones) for experimental variants.
2. Let a small autoregressive decoder attend to those vectors and the plan so far. Predict operations, arguments and references to prior outputs until `STOP`.
3. Filter incompatible inputs using the catalog. Validate links, arguments and permissions locally. Both counting images and summing their byte sizes fit `Image[] → int`. Show the intended effect for correction or confirmation before running.

The same plan format could later be tested with a cloud model if the user explicitly chooses it.

### Decoder test-time compute

Train one decoder with varying numbers of internal steps. Each step updates a hidden vector without adding an operation. With weights, encoder vectors and catalog fixed, compare 0, 1, 2 and 4 updates before each operation or `STOP`.

Measure fully correct plans, including arguments and references, false positives and CPU latency (median and p95) separately on simple and compound requests. If only complex requests benefit, test selective extra computation. Investigate tokenization separately. Early Qwen trials used more tokens on average for Russian queries without a consistent accuracy gain.
