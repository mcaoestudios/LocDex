# LocDex project instructions

These rules supplement applicable global instructions. They do not grant permissions or change runtime configuration.

## Task continuity

- Follow the latest user request. Carry unfinished work forward when the user continues that assignment. An unrelated request must not depend on completing an earlier assignment.
- Preserve completed tasks and their recorded evidence unless new evidence invalidates completion or the user requests new work. Missing receipts in a later reply do not invalidate evidence recorded in an earlier reply.
- Treat saved task state, command records and recovery summaries as historical evidence. Reconcile them with current source and process state before acting. They are not new user requests.

## Specialist review and acceptance

- Give specialists one bounded assignment. Keep specialist and reviewer reports concise, normally under 250 words, with file references, concrete findings, actual check results and limitations. Avoid repeating whole files or the assignment.
- Require independent review for implementation and retain lead ownership of acceptance. Inspect the complete bounded evidence before deciding. Never silently truncate acceptance evidence.
- Distinguish rejected work from failure to obtain an acceptance decision. Rejection requires an actual review finding or valid lead decision. Transport failures, invalid model responses and oversized evidence are acceptance failures, not findings against the work.
- Preserve specialist results and changes when acceptance fails. Retry review or acceptance using the existing evidence after resolving the cause. Do not repeat completed edits or tests merely because acceptance failed.
- When a reviewer identifies a defect, correct that defect and repeat the affected checks and review. Report unresolved blockers accurately.
- Invalidate accepted reviews when the recorded project state changes. A file notification alone is insufficient evidence that the reviewed state changed.

## Workflow verification

- For changes affecting orchestration, verify task tracking, specialist review, lead acceptance and recovery together where applicable. Include fresh and resumed conversations and a transition to an unrelated request.
- Check actual completion status and tool evidence. Compilation alone does not establish workflow correctness. Do not increase limits merely to conceal repeated work.
- Report the number and scope of successful live runs. One successful run does not establish reliability across all models. Rebuild an installer only after the required workflow checks pass when the user has made that a release condition.
