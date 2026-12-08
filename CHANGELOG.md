# Changelog

## [Unreleased]

### v0.2 workspace improvements

- Durable conversations with rename, Unicode title/message search, Markdown export and continuation using server-owned history.
- Persisted source snapshots and partial/error states, including interrupted-generation recovery after restart.
- Collections with scoped retrieval, upload/import assignment and non-destructive removal.
- Stored original PDFs and a local PDF.js page viewer with selectable text and exact normalized citation highlights.
- Matching-original attachment for legacy PDFs, preserving document IDs and embeddings.
- Additive SQLite migration and coverage for old databases, scope isolation and original-file range requests.

### Initial v0.1 feature set

### Added

- Private PDF, Markdown, UTF-8 text and source-code ingestion.
- SQLite-backed documents, overlapping text chunks and local Ollama embeddings.
- Streaming RAG chat with retrieved passages, source citations and code highlighting.
- Document selection, indexing progress, retry, source preview and deletion.
- Read-only local repository imports and a graph of resolved relative links/imports.
- Light and dark themes with a saved browser preference.
- Docker Compose startup, persistent volumes, fictional samples and automated checks.

### Initial boundaries

Single-user localhost deployment without authentication. No OCR, remote repository
cloning, autonomous tools or cloud inference by default. Exact vector retrieval is
intended for small personal libraries. Citations require human verification.

See [README](README.md#supported-inputs-and-limits) for supported formats, resource
requirements and limits. Release publication is tracked on
[GitHub Releases](https://github.com/PersiOnOff/locallens/releases).
