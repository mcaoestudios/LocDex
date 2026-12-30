# Agent workflow integration

For the latest implementation review and executed checks, see [Checklist review](CHECKLIST-REVIEW.md). The handover details below describe the earlier preparation pass.

This document describes the implementation prepared for the next build. These changes have not been compiled, installed or exercised. Final integration testing is assigned to the user after the build.

## Execution ownership

LocDex is the desktop interface and tool executor. Basalt or Strata supplies inference and its configured model catalog. The lead owns delegation, review, correction and acceptance. Permission approvals remain separate from accepting a specialist report.

The optional shared supervisor can execute through the packaged `scripts/LocDexJobLoop.mjs`. Its queue, role policy, receipts and audited acceptance remain supervisor-owned. That supervisor is an existing separately configured installation, not an additional service bundled by LocDex.

## Source and memory

Code chats and specialists can query a configured existing live source index. Without an external index connection, a bounded built-in source index discovers eligible project files on demand and watches changes. It excludes private and generated directories, refuses redirected reads and reports partial coverage when limits are reached. At most two project indexes are retained in memory. Searches return candidate paths, and current source must be read before acting.

Local notes, learned preferences, shared transcripts and approved imported-project evidence remain available under their existing controls. A compatible external durable-memory reader can supply verified project notes and repository-bound historical checkpoints. Temporary chats and paused recall retain their exclusions. Imported scopes use their category-specific evidence permissions.

Configure external reader programs and global instructions in **Settings → Local AI → Project knowledge connections**. These connections use local paths chosen on each PC. They do not install Node, Python, an external index or a supervisor. Existing external index connections take precedence over the built-in fallback.

## Instructions and tools

Global instructions load before ancestor, project and nested `AGENTS.md` files. External instruction reads use the configured access policy. New or changed scoped instructions are delivered before an edit proceeds. Instructions cannot grant permissions.

Source tools support paginated directory listing, project-index lookup, literal per-file text search, numbered section reads and unique exact text replacements. Targeted edits compare the current complete UTF-8 file against the version read and preserve a UTF-8 BOM when present.

## Delegation and acceptance

The lead can delegate to a coding, test-running, troubleshooting or read-only specialist. Mutating assignments capture working-file hashes before and after work, including changes made by commands. Git internal metadata is excluded. Redirected or oversized scopes are refused explicitly rather than accepted with incomplete tracking.

A separate read-only reviewer inspects mutating assignments, reports, observed tool-result excerpts and changed source. The lead reviews read-only assignments directly and makes the acceptance decision for every assignment. Rejection returns findings for correction. `continue_agent` preserves conversation-local identity, the original assignment and bounded previous report context. Each revision requires a fresh review. This reconstructs context and does not restore hidden model state.

Change tracking caches small-file hashes using size and modification time. Files over 1 MiB and redirected entries are tracked by metadata without reading their contents or traversing links. Up to 200,000 working-file records are supported. Binary and large-file acceptance relies on the lead evaluating appropriate command evidence, not a claim that every byte was independently inspected. Git internal metadata and changes outside the selected project are outside that working-tree comparison.

There are no per-report user Accept buttons. Successful delegation receipts require lead acceptance. File changes invalidate accepted source review. Review notifications and fingerprint work run outside UI rendering.

## Commands and recovery

Commands have conversation/project identities and run in separate LocDex command-host processes. Hosts retain their original sandbox permissions and timeout. List, poll, standard input and explicit stop operations work across replies. GUI restarts can reconnect to a surviving authenticated host using its persisted process identity. Missing hosts and reused process IDs are not assumed safe to control. Missing processes do not imply a successful exit.

Standard input is pipe-based. PTY support is deferred. Rebooted or terminated processes cannot have their memory restored. Command records and final output can still be inspected. Running hosts can keep application files in use, so commands should finish or be stopped before installing a replacement build.

Interrupted tasks save continuation metadata in the ordinary workspace, including requests, outstanding requirements and recent activity. The user explicitly continues interrupted work. Previously completed requirements require current evidence after recovery, and commands are not automatically replayed. **Settings → Agent tools → Command sessions** provides direct list, poll, input and stop controls without asking the model to manage them.

## Context and task lifecycle

Desktop and optional supervised loops compact older history using bounded local-model summaries. Active instructions, current requests and recent tool-call/result pairs are retained. Earlier images are replaced by explicit omission notices. Image costs are estimates, while backend-reported usage supplies measured prompt counts. Irreducible or failed compaction returns a handover rather than claiming completion.

Action budgets, task timeouts and existing permission restrictions remain enforced. Correctable tool failures are distinguished from permission denials. Identical repeated failures stop repetition. Closing research removes web tools while authorised local work continues. Incomplete tasks pause queued follow-ups.

The app records bounded diagnostic events containing stage, outcome and exception type. Commands, prompts, credentials, headers and environment dumps are excluded from that diagnostic log.

## Retained integrations

The prepared source includes the existing backend-update/version work from the Basalt update branch. Core operation does not require the separate monitor or the shared supervisor. Hardware readings remain detected on the user's PC, with missing sensors shown as unavailable. Backend inference metrics and LocDex task totals describe different scopes.

External integrations previously hosted by other applications, including Blender MCP and Open WebUI screenshot helpers, remain optional external integrations. They are not silently installed or represented as built-in LocDex tools.

The existing Browser automation preference is enforced by Computer Use for input actions targeting supported browser processes. The setting is checked before approval and again at dispatch, including after a request has already been approved. Disabling it leaves passive window inspection, separately permitted public web research and non-browser desktop actions available. Computer Use approval and sensitive-action restrictions remain in force. This application-level check does not restrict arbitrary external commands or identify every embedded webview. See the supported target list in [Build handover](BUILD-HANDOVER.md).

## Build and user validation

The next build version is 0.25.10. No build or tests were run during this implementation pass. To prepare an installer without running the release script's optional app self-check, use `scripts/Build-Release.ps1 -SkipChecks -PublishDirectory bin\publish-0.25.10` at the authorised build stage. The output directory must not already exist. Compilation and packaging can still identify defects that source review cannot establish.

After the build, the user validates fresh and continued conversations, source-index freshness and scoping, memory exclusions, instruction precedence, source edits, failed commands, command controls and GUI reconnection, specialist correction/acceptance, compaction, screenshots, permissions, browser handoff, backend lifecycle and telemetry. Clean-PC operation also requires user validation. Historical authentication/request failures cannot be declared permanently resolved without reproducing and validating their causes.

The implementation follows the visible Codex workflow. Exact equivalence to private Codex internals and identical local-model performance are not established.
