# Agent workflow checklist review

This review covers the 35 requested items. Implementation status describes the source checkout. Executed checks establish only the behavior exercised by their fixtures. The installed app and public release have not been replaced in this pass.

| Item | Status and evidence |
| --- | --- |
| 1. Baseline | Recorded the checkout and its existing uncommitted changes before editing. Installed and published versions were not independently reconciled in this pass. |
| 2. Ownership | LocDex owns tools and permissions, the backend supplies inference, and the lead owns acceptance. See [integration](INTEGRATION.md). |
| 3. Runtime guidance | Existing shared runtime guidance distinguishes historical routes. Shared helper execution failed with a gateway fetch error in this pass. |
| 4. Portability | Paths are resolved from local settings. Portability fixtures cover fresh configuration; a clean second PC remains unverified. |
| 5. Preflight | The supervised loop rejects invalid budgets before inference. The shared helper owns structured brief and artifact validation. |
| 6. Capabilities | `project_capabilities` discovers local tool and manifest presence without execution. A fixture covers Git worktree markers and missing tools. Presence alone does not establish tool readiness. |
| 7. Job states | Review, interruption and completion have distinct states. Flow checks cover the UI and review routing. |
| 8. Sequencing | Lead acceptance requires stable tracked changes and independent review for mutations. Command results and exact checks remain dependent on the selected workflow. |
| 9. Shared index | Desktop and specialist tools use the same retrieval interface. External candidates are filtered to the project. |
| 10. Freshness | Fixtures exercise edits, renames, deletion and restart catch-up. Large or inaccessible projects can return partial coverage. |
| 11. Index lifecycle | The built-in index keeps at most two projects and releases evicted watchers. External host lifecycle needs separate service validation. |
| 12. Retrieval scope | Index fixtures reject private directories and external paths. Permission gates apply before retrieval and file access. |
| 13. Discovery | Bounded listing, literal search and section reads are available. The project-tools fixture covers pagination beyond 750 entries. |
| 14. Instructions | Global, ancestor, nested and override instructions load within scope. Changed and removed instructions are refreshed. File actions request newly applicable guidance first. |
| 15. Memory | Scoped notes, shared transcripts and permitted historical evidence are available through recall. |
| 16. Memory controls | Temporary chats, paused recall and imported evidence permissions are checked. Existing flow fixtures cover learning and forgetting. |
| 17. Questions | Task tracking retains numbered requirements and avoids duplicating completed rows. Direct questions remain available. |
| 18. Permissions | Shared authorization gates cover project tools and Computer Use. The combined desktop fixture covers approval, denial and revocation. |
| 19. Editing | Exact replacements check current content. Mutating specialist work receives independent review and lead acceptance. |
| 20. Commands | Conversation-owned sessions support polling, input, stop and reconnection to a surviving host. Input remains pipe-based. |
| 21. Errors | Backend access, rate-limit and server errors give specific guidance. File and expired-window failures distinguish recoverable issues from denials. |
| 22. Recovery | Repeated failures stop; task recovery preserves outstanding work without replaying commands. |
| 23. Budgets | Configured action and time limits remain enforced with explicit handover. Unlimited execution is intentionally unavailable. |
| 24. Context | Desktop and supervised loops account for tool schemas, text and estimated image cost. Backend token usage remains authoritative when available. |
| 25. Compaction | Active requests and system instructions are retained. The supervised-loop fixture checks multiple active requests across compaction. |
| 26. Checkpoints | Interrupted work records a handover and requires current evidence on continuation. Lost processes cannot resume after reboot. |
| 27. Delegation | Bounded assignments and correction sessions are supported. Live specialist fixture exercised correction and lead acceptance. |
| 28. Specialist scope | Read-only and mutating roles receive different tools. The lead rejects changed private files before reviewer handoff. Arbitrary shell commands remain subject to the Windows sandbox. |
| 29. Runtime faults | Error reporting improved. The shared helper returned `fetch failed`; its underlying gateway failure remains unresolved. Historical authentication failures need a reproduction. |
| 30. Research | Existing research and browser permissions remain separate. Research fixtures cover approval and cancellation. |
| 31. Computer Use | Combined screenshot, action, expired target, denial and revocation fixture passed. Real third-party application behavior still depends on its accessibility support. |
| 32. External integrations | Blender/MCP and prior screenshot helpers remain optional external integrations. They are not bundled or silently enabled. |
| 33. Backend continuity | Existing backend and profile fixtures cover configuration and upgrades. Physical second-PC installation remains unverified. |
| 34. Telemetry | Backend token metrics and LocDex task counts represent different scopes. Hardware and cache parity require matched live measurements. |
| 35. ESP | Profile and restart fixtures cover supported behavior. No shared backend configuration was changed for this review. No speed improvement is claimed. |

## Executed checks

The Debug `FLOW_TEST` and Release builds succeeded with zero warnings and errors. The UI flow suite passed 495 checks across 665 button clicks. Project-tools, task-scope, follow-up, research permission, research, portability, path, backend-version, standalone, live memory and Node job-loop checks passed. The Release self-check also passed. Disposable live runs exercised a three-turn coding conversation and a coder/reviewer correction with lead acceptance. The conversation generated and passed four Python tests.

The local lead helper was attempted once and failed with `fetch failed`. Work continued directly. No independent local-helper review was established for this source pass. The live specialist fixture exercised the app's own review path.

## Remaining validation

Verify the packaged installer on a clean Windows profile or second PC, reproduce the shared gateway failure, and measure backend telemetry against matched requests. No installer, publication or installed-copy update was performed in this pass.

## 36. Complete workflow and 40-job run

The live combined fixture created and tested a two-file Python change and reloaded the saved chat. Interruption was recorded successfully. Follow-up specialist, research and recovery turns timed out in the combined run, so full end-to-end acceptance remains unverified. Individual specialist and research fixtures have separate results above.

The first 40-job live run passed 37 jobs and failed three during file-list validation. Listing now accepts an empty root name and returns correctable errors for invalid offsets. The targeted project-tools checks passed. The repeated live 40-job run passed all 40 jobs. These were sequential read-only project jobs, not 40 simultaneous specialist jobs.

The supervised read-only helper reached its review gate with 11 successful inference requests. Its result required supervisor review, and the source locations were checked directly. The gateway was started using its existing launcher without changing the shared model.
