# Experiments log

Each entry records one change (chunking, top-k, model, prompt, ...) and its effect on the eval metrics.
Format: date, change, hypothesis, eval run id, metrics before → after, decision.

No measured experiments yet: the eval suite (retrieval hit rate, answer correctness, refusal correctness) is
built in step 4. Until then, settings below are unmeasured defaults, not tuned values.

## Current defaults (unmeasured)

| Setting | Value | Why this starting point |
| --- | --- | --- |
| Chunking strategy | `Paragraph` | Policy documents are written as short self-contained paragraphs |
| Chunk size / overlap | 800 / 100 characters | Fits 1–3 policy paragraphs per chunk |
| Embeddings | Ollama `bge-m3`, 1024 dims | Local and free, multilingual (Turkish corpus), 8K-token context; dimension fits pgvector's HNSW limit (2,000 for `vector`) |

## Candidate experiments

- Paragraph vs fixed-size chunking; chunk sizes 400 / 800 / 1200.
- Prefix each chunk with its document title and section heading before embedding.
- Character-based vs token-based chunk sizing.
- Heading-aware chunking: today a markdown heading can end one chunk while its body starts the next.
- Embedding model comparison (once a real provider is wired in).
