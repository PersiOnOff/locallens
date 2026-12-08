# v0.2 verification — 2026-12-08

## Automated checks

- .NET build: passed with zero warnings/errors.
- Original core suite: four checks covering chunking, vectors, paths and SQLite persistence/model isolation.
- Original API integration suite: passed against the real API/SQLite and a local Ollama protocol fixture.
- New `tests/workspace_smoke.py`: passed against a pre-seeded v0.1 database, verifying additive initialization, collection isolation, original bytes and ranges, attachment mismatch rejection, Unicode chat search, continuation from server history, export, restart, historical evidence retention, failure, cancellation and membership locking during an active answer.
- Client suite: seven checks, including streamed UTF-8/errors and citation mapping across PDF runs, ligatures and combining marks, with no fabricated match for absent text.
- Frontend production build and oxlint: passed.
- Production Docker image built and started as a separate Compose project at localhost:8082, with a new knowledge volume and the existing model cache.

## Actual browser paths

Using only fictional fixtures:

- Created a collection, uploaded and indexed a two-page PDF using real local Ollama models.
- Asked a real question, reloaded and restored the saved conversation.
- Renamed and searched a chat, downloaded and inspected its Markdown export.
- Resumed the chat in its stored collection and received another cited answer.
- Opened a PDF citation on its correct original page with the exact source highlighted.
- Checked page navigation, repeated rapid next/previous operations, close/reopen and both themes.
- Moved a document between collections and confirmed the old collection became empty.
- Attached a matching original to a separately seeded v0.1 PDF through the file chooser; its old document ID and text were retained.
- Checked a 390px-wide viewport: no document horizontal overflow, PDF dialog stayed within the viewport, and Escape closed it.

A browser regression exposed a render cancellation rejection before its promise
handler was attached. After fixing the ordering, the repeated-navigation and
close/reopen checks produced no page errors. A label lookup also exposed an
ambiguous collection label; the control now has an explicit accessible name and
the assignment scenario passed.

## Review and deployment boundary

Independent review found a collection-membership race during generation. A
transactional guard and SQL scope check fixed it; a failing-then-passing regression
pins the behavior. No remaining material source finding was established.

After the user's explicit authorization on 2026-12-08, the primary localhost:8080
deployment was upgraded to v0.2. A consistent pre-upgrade archive was saved under
the ignored .tools/backups directory and passed SQLite integrity verification.
Comparison with the post-upgrade snapshot confirmed that both existing documents
and both ready-source chunks, including embeddings, were unchanged. The new
workspace tables are present; health reports local models ready, and the document,
collection and conversation APIs respond successfully. The isolated review
containers were stopped; their volumes were retained.

These are focused local checks, not a full accessibility audit, broad PDF compatibility
certification, model-quality evaluation or a claim that the new GitHub CI run passed.
