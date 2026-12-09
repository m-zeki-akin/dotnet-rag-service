# dotnet-rag-service

A retrieval-augmented generation (RAG) service in .NET 10 that answers customer questions about bus-ticket
policies with citations, built to be measured: every quality claim is backed by an eval run
(see [`docs/experiments.md`](docs/experiments.md)).

> **Status:** step 1 of 7 (ingestion) in progress. `/ask`, the tool-calling agent, the eval suite,
> observability and guardrails are not built yet.

## What works today

- **Ingestion pipeline** (`POST /ingest`): load documents → chunk → embed → store.
  - Configurable chunking: `Paragraph` (packs whole paragraphs up to a size) or `FixedSize` (sliding window with overlap).
  - Idempotent: each document has a fingerprint (content + chunking config + embedding model); unchanged documents are skipped, changed ones are replaced atomically.
  - Every chunk keeps its character offsets in the source document, for precise citations later.
- **Storage**: PostgreSQL + pgvector (HNSW index, cosine distance) via EF Core, or an in-memory store for running without a database.
- **Embeddings** behind `Microsoft.Extensions.AI`'s `IEmbeddingGenerator`, so providers can be swapped by config:
  - `Ollama` (default): local [`bge-m3`](https://ollama.com/library/bge-m3), a multilingual model (Turkish included), 1024 dimensions, no API key.
  - `Hashing`: deterministic offline stand-in (lexical overlap only) for tests and running without a model server.
  - Every provider is wrapped in `ValidatingEmbeddingGenerator`, which fails fast if the model's vector length differs from
    `Embeddings:Dimensions` instead of letting a mismatch reach the database.
- **Verification status:** ran end-to-end against live Ollama `bge-m3` + PostgreSQL/pgvector (Docker Compose):
  4 documents → 13 chunks, all stored as unit-length 1024-dim vectors with the HNSW index; first ingest ~3.4 s
  (includes loading the model), a repeat run skips everything in ~5 ms. A manual nearest-neighbour check of three
  questions returned the right paragraph first each time; that is a smoke test, not a metric (the eval suite is step 4).
- **Sample corpus**: `data/documents/` holds self-written policies for a *fictional* bus company (Turkish).

## Architecture

```
data/documents/*.md ──► FileSystemDocumentLoader
                              │
                              ▼
                        ITextChunker (Paragraph | FixedSize)
                              │  TextChunk(index, text, start/end offsets)
                              ▼
               IEmbeddingGenerator<string, Embedding<float>>   (batched)
                              │
                              ▼
                 IChunkStore ── PgVectorChunkStore (documents, chunks: vector(N) + HNSW)
                            └─ InMemoryChunkStore
```

| Project | Purpose |
| --- | --- |
| `src/RagService.Core` | Chunking, document loading, embeddings, ingestion pipeline, storage |
| `src/RagService.Api` | ASP.NET Core minimal API, configuration and DI |
| `tests/RagService.Tests` | xUnit tests (chunker properties, pipeline idempotency, embeddings) |

## Run

Prerequisites: .NET 10 SDK, Docker.

```bash
docker compose up -d                              # PostgreSQL 17 + pgvector (:5432), Ollama (:11434)
docker compose exec ollama ollama pull bge-m3     # one-time model download (~1.2 GB)
dotnet run --project src/RagService.Api           # Development: creates the schema on first /ingest
curl -X POST http://localhost:5034/ingest         # http profile in launchSettings.json
```

Already running Ollama natively? Start only the database (`docker compose up -d postgres`) and run `ollama pull bge-m3`.

Without Docker or a model, use the in-memory store and the hashing embedder:

```bash
Storage__Provider=InMemory Embeddings__Provider=Hashing dotnet run --project src/RagService.Api
```

Tests:

```bash
dotnet test
```

## Configuration

`src/RagService.Api/appsettings.json`, overridable with environment variables (`Section__Key`):

| Key | Default | Notes |
| --- | --- | --- |
| `Documents:Path` | `../../data/documents` | Relative to the API project folder |
| `Chunking:Strategy` | `Paragraph` | `Paragraph` or `FixedSize` |
| `Chunking:ChunkSize` / `ChunkOverlap` | `800` / `100` | Characters, not tokens |
| `Ingestion:EmbeddingBatchSize` | `32` | Chunks per embedding request |
| `Embeddings:Provider` | `Ollama` | `Ollama` or `Hashing` |
| `Embeddings:Model` / `Endpoint` | `bge-m3` / `http://localhost:11434` | Ollama only |
| `Embeddings:Dimensions` | `1024` | Must equal the model's output; fixes the `vector(N)` column |
| `Storage:Provider` | `Postgres` | `Postgres` or `InMemory` |
| `ConnectionStrings:Rag` | dev value in `appsettings.Development.json` | Local Docker database only |

Secrets (API keys) go in `dotnet user-secrets` or an ignored `.env`, never in appsettings; see `.env.example`.

## Known gaps

- Documents removed from the folder are not pruned from the store yet.
- Schema is created with `EnsureCreated` in Development; EF migrations are next now that the embedding model (and so the vector dimension) is chosen.
- The sample corpus (4 documents, 13 chunks) is too small for meaningful retrieval metrics; it grows before the eval suite.

## Latest eval numbers

None yet: the eval suite is step 4.
