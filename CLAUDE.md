# dotnet-rag-service

## Purpose
Portfolio project for AI Engineer applications (target: Obilet, .NET-based travel platform).
It must demonstrate production-minded LLM work in .NET, not just a demo:
"what I built, what went wrong, how I measured it."

## Owner context
- Backend developer (.NET/C#), 5+ years: HFT order hot path at BtcTurk, SDET at Trendyol, QA automation at Netaş.
- Strong on performance, correctness, testing; new to LLM/RAG. Explain LLM-specific concepts briefly when introducing them.

## Stack
- .NET 10, ASP.NET Core Web API
- Semantic Kernel (or Microsoft.Extensions.AI) for LLM calls, embeddings, tool calling
- PostgreSQL + pgvector for vector search (via Docker Compose)
- EF Core for relational data
- xUnit for tests
- LLM provider behind an abstraction so models can be swapped (OpenAI / Claude / Gemini / local)

## Scope (build in this order)
1. **Ingestion**: load a real document set (e.g. travel/bus-ticket policies, FAQ, terms), chunk it, embed it, store it in pgvector. Keep chunking strategy configurable.
2. **Retrieval + answer**: `POST /ask` embeds the question, retrieves top-k chunks, answers with citations to source chunks. Refuses when the context does not support an answer.
3. **Agent with tools**: e.g. `GetTripStatus`, `GetRefundPolicy`, `SearchTrips` against fake data; model decides which tool to call.
4. **Evaluation suite**: a fixed question set with expected answers/sources; metrics: retrieval hit rate, answer correctness (LLM-as-judge), refusal correctness. Runnable from CLI and CI; results stored so runs can be compared.
5. **Observability**: per-request log of latency, token usage, estimated cost, model, retrieved chunk ids (OpenTelemetry where practical).
6. **Guardrails**: prompt-injection checks on retrieved content and user input, PII masking before sending to the model, output format validation.
7. **Experiments log**: `docs/experiments.md` recording each change (chunk size, top-k, model, prompt) and its effect on eval metrics. This is the story for interviews.

## Conventions
- Measure before optimizing; every quality claim backed by an eval run.
- Small, reviewable commits with clear messages.
- Config via appsettings + environment variables; never commit API keys (use user-secrets / .env ignored by git).
- README kept current: what it does, architecture diagram, how to run, latest eval numbers.
