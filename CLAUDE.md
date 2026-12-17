# CLAUDE.md — VoX (Web Vocabulary Extractor)

Working agreement for AI-assisted development on this repository.

## Source of truth
- `VoX_Implementation_Plan.md` is the working plan (phases P0–P9, feature IDs F01–F15).
- `docs/requirements-matrix.md` is the binding traceability matrix (V01–V06, G01–G11).
- The official course requirements are the only mandatory specification. The plan's
  product decisions, stack choices and numeric targets are proposals, not requirements.

## Non-negotiables
- RDF is the source of truth for all domain data. No SQL store for domain data.
- SPARQL must drive real product features, not only demos.
- Recommendations live in a separate, independently deployable microservice.
- The Core API is the only writer to the triple store. All other services read only.
- Never fabricate external entities (QIDs, DBpedia URIs), benchmark numbers, test
  results, commit history or contributor work.
- Never commit secrets. `.env` is ignored; `.env.example` holds placeholders only.
- Treat captured HTML as untrusted: parse inert, never execute, sanitize on output.

## Phase discipline
Work one phase at a time. For every phase: implement, test, run the tests, update
`docs/requirements-matrix.md` with evidence, and report DONE / PARTIAL / NOT DONE.
Do not start the next phase without explicit approval.

## Code style
- Small, scoped diffs. Reuse existing patterns in the local area being changed.
- C# (Core API, Recommendation API), Python/FastAPI (NLP), TypeScript/React (clients).
- No over-engineering: no Kubernetes, no message broker, no abstraction without a
  second caller.

## Evidence rules
A requirement is DONE only with a referenced test, a recorded command output, or a
reachable URL. "Implemented" without evidence is PARTIAL.
