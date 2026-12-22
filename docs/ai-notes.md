# AI notes

## Tools and how I used them

- **Spec Kit with GitHub Copilot (VS Code):** wrote the constitution, spec, plan, tasks and checklists, then implemented the tasks one phase at a time (`/speckit.implement`, scoped to specific task IDs).
- **Claude (chat):** used as a requirements analyst and reviewer. It helped me work through the requirements in plain English, hand-check expected outcomes, review each spec step and each phase of Copilot's code, and keep a running list of assumptions and product-owner questions.
- **Context files:** `.github/copilot-instructions.md`, `.github/instructions/csharp.instructions.md`, and the Spec Kit constitution in `.specify/memory/`. Key prompts are in [`key-prompts.md`](key-prompts.md).

Workflow: constitution, specify, clarify, plan, checklist, tasks, analyze, then implement phase by phase. After each phase I reviewed the code against the written rules before committing. Where review found a problem, I committed the AI's version first and the fix in a separate commit, so the history shows what the AI produced and what changed.

## Where AI helped

- Turning a long assignment into a structured spec, plan and 30 tasks grouped by user story, with a checklist of 44 requirement-quality questions on concurrency, idempotency, cutoffs and updates.
- Drafting the full implementation: configuration loader, capacity resolver, DST-correct cutoff calculator, validator, decision engine, SQLite schema, transactional outbox, publishers, the processing transaction, both HTTP functions and about 90 tests.
- Surfacing design questions early (update handling, duplicate versus stale, version watermarks, repeated SKUs) that became explicit assumptions in the README.

## Where AI was wrong or incomplete, and how I caught it

| Stage | Problem | How it was caught | Outcome |
|---|---|---|---|
| Spec | Contradictory cutoff-minute rule; no rule for updates after a rejected first version; no bad-date API case; no cross-store update rule; a processing order that would publish a second event for a duplicate invalid message | Reading the spec against the assignment and working each sample message by hand | Spec edited; processing order fixed to parse, duplicate, validate, stale, decide |
| Checklist | Three gaps: event ID not in the spec, duplicate of a stale message, concurrent updates to one order | Reviewing the checklist items one by one instead of ticking in bulk | Spec edits; one item (requirement numbering) deliberately deferred |
| Analyze | The plan added a `POST /api/replay` endpoint nobody asked for, and a route prefix that contradicted the assignment's routes | `/speckit.analyze` cross-check | Endpoint removed everywhere; `routePrefix` set to empty |
| Phase 1 | `host.json` had the `extensions` block twice (invalid duplicate key); `Core.Tests` did not reference `Core` | Reading the files; the build and smoke tests still passed | Fixed in a separate commit |
| Phase 2 | A test named "shut-off takes precedence over override" used a date with no override, so it would pass with the wrong check order | Reading the test data against the real config (store 245 on 2026-11-24 has both) | Precedence is now also proven end to end by message m-008 in the acceptance test |
| User story 1 | After a shut-off the decision engine kept evaluating carrier and cutoff and could add extra reason codes; a missing `shipDate` or `sentAt` passed validation; a message with a readable ID but one malformed field was dead-lettered instead of getting a saved `INVALID_MESSAGE` decision | Reading the engine and processing service against the written rules while all tests were green | Committed as written, then fixed with new tests in a separate commit |

## A false alarm, and the lesson

During a manual smoke test the capacity API appeared to return local cutoff times in the wrong zone (`-06:00` instead of Detroit's `-05:00`). I and the reviewing assistant both took it for a bug. It was not: PowerShell's `Invoke-RestMethod` parses ISO timestamp strings into `DateTime` values and `ConvertTo-Json` re-serializes them in the machine's local zone. Temporary diagnostics inside the running host showed the service was already correct, and `curl.exe` confirmed the raw response. The only change was defensive (building local time from the zone's explicit offset) plus exact-string tests. The README now tells readers to inspect raw responses.

## How I verified AI output

- **Hand-worked expected outcomes** for all 16 sample messages (capacity, carrier, cutoff, daylight saving: Oct 30 is EDT, Nov 2 is EST) before implementation, then compared them to the acceptance test's printed table. All matched.
- **Read the code against the rules**, not just the tests. Green tests did not prove the rules were right, because the AI wrote tests that matched its own code.
- **Cross-checked state:** the burst and move tests compare the committed-load table with the sum of accepted orders, so a leak or double count fails.
- **Ran the real system:** started the Functions host, called both routes, repeated a POST to confirm the duplicate returns the same decision and the load does not change, and checked raw JSON output.
- **Checked data against code:** the loader's expected shape against the real `data/capacity-config.json`.
- **Commit discipline:** one commit per task; AI output first, fixes second.

## Limits and what I would do next

- I did not run the Azure design; it is a written target architecture only.
- A grace period for the cutoff, a separate `OrderInvalid` event and cancellation handling are open product-owner questions (see README), not implemented.
- With more time: per-decision structured logging with correlation IDs, alerts on dead-letter and pending-outbox counts, and a test using a full bucket for a rejected move.
