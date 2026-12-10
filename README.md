# dotnet-rag-service

A retrieval-augmented generation (RAG) service in .NET 10 that answers customer questions about bus-ticket
policies with citations, built to be measured: every quality claim is backed by an eval run
(see [`docs/experiments.md`](docs/experiments.md)).

> **Status:** steps 1-3 of 7 (ingestion, retrieval + grounded answers, tool-calling agent). The eval suite,
> observability and guardrails come next.

## What works

- **Ingestion** (`POST /ingest`): load documents → chunk → embed → store.
  - Configurable chunking: `Paragraph` (packs whole paragraphs up to a size) or `FixedSize` (sliding window with overlap).
  - Idempotent: each document has a fingerprint (content + chunking config + embedding model); unchanged documents are skipped, changed ones are replaced atomically.
  - Every chunk keeps its character offsets in the source document, so citations point at exact spans.
- **Grounded answers** (`POST /ask`): embed the question → top-k chunks from pgvector → the chat model answers from
  numbered sources and must reply with JSON `{"supported", "answer", "citations"}`.
  - The reply is validated, not trusted: every citation must name a source that was given; an invalid reply is retried once
    with the validation error, then refused.
  - Refuses instead of guessing when nothing relevant is retrieved (`Retrieval:MinScore`, off by default), when the model
    reports that the sources do not cover the question, or when its output stays invalid.
  - The response carries the citations (chunk id, document, offsets, text), every retrieved chunk with its score, and
    diagnostics: models, prompt version, token counts, retrieval and generation latency.
- **Tool-calling agent** (`POST /agent`): the model decides which tool to call; `FunctionInvokingChatClient` runs it and
  feeds the result back, up to `Agent:MaxToolIterations` rounds.
  - `SearchTrips(from, to, date)`, `GetTripStatus(pnr)`, `CalculateRefund(pnr)` and `GetRefundPolicy(question)`, which is
    the RAG retriever exposed as a tool.
  - Money is computed in code: `RefundCalculator` encodes the refund policy and the model only explains its result.
  - Fake data: a week of departures and PNRs `AYT1001`-`AYT1008`, each placed in a different refund window relative to
    start-up time (e.g. `AYT1002` always departs in ~6 h, `AYT1004` is cancelled by the company).
  - Every tool call (name, arguments, result, duration) is returned with the answer.
- **Models behind `Microsoft.Extensions.AI`** (`IEmbeddingGenerator`, `IChatClient`), swappable by config. Defaults run
  locally in Ollama, no API key:
  - Embeddings: [`bge-m3`](https://ollama.com/library/bge-m3), multilingual (Turkish included), 1024 dimensions, wrapped in a
    validator that fails fast if the model's vector length differs from `Embeddings:Dimensions`.
  - Chat: [`qwen2.5:14b`](https://ollama.com/library/qwen2.5), temperature 0, JSON output, explicit 8K context window
    (Ollama silently drops the start of an over-long prompt, which is where the system prompt is).
  - `Hashing`: a deterministic offline embedding stand-in for tests.
- **Storage**: PostgreSQL + pgvector (HNSW index, cosine distance) via EF Core, or an in-memory store.
- **Sample corpus**: `data/documents/` holds 8 self-written policy documents for a *fictional* bus company (Turkish).

### Verified live, and what went wrong

Ran against Ollama (`bge-m3` + `qwen2.5:14b`, both on an RTX 5070 Ti) and PostgreSQL/pgvector in Docker Compose:

- The first `/ask` after start-up took ~51 s (loading the 9 GB model into GPU memory); later ones take 1-4 s with ~1.3K input tokens.
- "Ek bagaj ücreti kaç TL?" was correctly refused: the corpus mentions an excess-baggage fee but not its amount.
- **Wrong answer found:** "Kalkışa 2 saat kala biletimi iade edebilir miyim?" was answered "yes, with a 10% fee". The correct
  answer is no (under 3 hours, no refund). Retrieval was right and the model even cited the chunk with the 3-hour rule; it
  mis-applied the time windows. This is the kind of error the eval suite (step 4) is built to count.
- Without guardrails, a TC identity number in the question reached the model, and an injection-style question was
  refused only because the model judged it unsupported. Both are addressed in step 6.
- `/agent` live: "AYT1002 … ne kadar para alırım?" called `CalculateRefund` and reported 648 TL (90% of 720 TL);
  "Yarın İstanbul'dan Ankara'ya …" resolved "tomorrow" to the right date and called `SearchTrips`; "Biletimi iade etmek
  istiyorum" called no tool and asked for the PNR. ~0.5-2.2 s per request.
- A test-harness bug worth recording: a PowerShell 5.1 script saved as UTF-8 without BOM sent mojibake Turkish questions;
  the model still answered most of them, which is exactly why harness checks need to look at what was actually sent.

## Architecture

```
                 ┌───────────── POST /ingest ─────────────┐
data/documents ──► loader ──► chunker ──► IEmbeddingGenerator ──► IChunkStore (pgvector)
                                                                        │
                 ┌───────────── POST /ask ────────────────┐            │
question ──► IEmbeddingGenerator ──► IChunkRetriever (top-k, cosine) ◄──┘
                                        │
                                        ▼
                   AnswerPrompt (numbered <source> tags, JSON reply)
                                        │
                                        ▼
                     IChatClient ──► ModelAnswer validation ──► citations → source spans

POST /agent: message ──► FunctionInvokingChatClient ⇄ tools (SearchTrips, GetTripStatus,
                                                         CalculateRefund, GetRefundPolicy → IChunkRetriever)
```

| Project | Purpose |
| --- | --- |
| `src/RagService.Core` | Chunking, ingestion, retrieval, answering; provider-agnostic |
| `src/RagService.Infrastructure` | DI composition, Ollama clients, storage selection (shared by API and eval) |
| `src/RagService.Api` | ASP.NET Core minimal API |
| `tests/RagService.Tests` | xUnit tests (chunker properties, idempotency, prompt/JSON validation, retries, refusals) |

## Run

Prerequisites: .NET 10 SDK, Docker (an NVIDIA GPU is strongly recommended for the 14B chat model).

```bash
docker compose -f docker-compose.yml -f docker-compose.gpu.yml up -d   # Postgres+pgvector, Ollama with GPU
docker compose exec ollama ollama pull bge-m3                            # ~1.2 GB
docker compose exec ollama ollama pull qwen2.5:14b                       # ~9 GB
dotnet run --project src/RagService.Api                                  # http://localhost:5034
curl -X POST http://localhost:5034/ingest
curl -X POST http://localhost:5034/ask -H "Content-Type: application/json" \
     -d '{"question": "Kedimi otobüse götürebilir miyim?"}'
curl -X POST http://localhost:5034/agent -H "Content-Type: application/json" \
     -d '{"message": "AYT1002 numaralı biletimi iade edersem ne kadar alırım?"}'
```

Without a GPU, drop `-f docker-compose.gpu.yml` (expect much slower answers) or set `Chat:Model` to a smaller model.
Already running Ollama natively? Start only the database: `docker compose up -d postgres`.

Tests: `dotnet test` (no Docker needed: models are stubbed).

## Configuration

`src/RagService.Api/appsettings.json`, overridable with environment variables (`Section__Key`):

| Key | Default | Notes |
| --- | --- | --- |
| `Documents:Path` | `../../data/documents` | Relative to the API project folder |
| `Chunking:Strategy` | `Paragraph` | `Paragraph` or `FixedSize` |
| `Chunking:ChunkSize` / `ChunkOverlap` | `800` / `100` | Characters, not tokens |
| `Embeddings:Provider` / `Model` | `Ollama` / `bge-m3` | Or `Hashing` (offline) |
| `Embeddings:Dimensions` | `1024` | Must equal the model's output; fixes the `vector(N)` column |
| `Retrieval:TopK` / `MinScore` | `5` / `0` | `MinScore` 0 = no similarity floor |
| `Answer:Temperature` / `MaxOutputTokens` / `MaxAttempts` | `0` / `400` / `2` | Attempts = first reply + retries on invalid output |
| `Chat:Model` / `ContextWindow` | `qwen2.5:14b` / `8192` | Ollama `num_ctx` |
| `Storage:Provider` | `Postgres` | `Postgres` or `InMemory` |
| `ConnectionStrings:Rag` | dev value in `appsettings.Development.json` | Local Docker database only |

Secrets (API keys for hosted providers) go in `dotnet user-secrets` or an ignored `.env`, never in appsettings.

## Known gaps

- Documents removed from the folder are not pruned from the store.
- Schema is created with `EnsureCreated` in Development; EF migrations are still to do.
- No conversation history: `/ask` and `/agent` handle single messages.
- Trip data is fake and in memory; the agent cannot book or cancel, only look up and quote.

## Latest eval numbers

None yet: the eval suite is step 4.
