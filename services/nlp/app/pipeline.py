"""The extraction pipeline: text and blocks in, scored terms out.

spaCy models are loaded once per process and reused. Loading is lazy so the service
starts even when one model is missing, and the health endpoint reports which models
are actually loaded -- a service that silently falls back to the wrong language is far
worse than one that says it cannot do Romanian today.
"""

from __future__ import annotations

import logging
import threading
import time
from typing import Any

import spacy
from spacy.tokens import Span

from .language import detect, normalize_romanian
from .scoring import deduplicate, explain, score_terms
from .terms import extract_candidates

logger = logging.getLogger("vox.nlp")

MODELS = {"en": "en_core_web_sm", "ro": "ro_core_news_sm"}

# Pages can be large and spaCy's parser is quadratic in some components; this caps
# the work one request can cause. Text beyond the cap is truncated, and the response
# says so rather than pretending the whole page was read.
MAX_CHARS = 200_000

_loaded: dict[str, Any] = {}
_errors: dict[str, str] = {}
_lock = threading.Lock()

# Lets a sentence report which page block it came from, so a term found in an <h2>
# can be scored differently from the same term in a footnote.
if not Span.has_extension("block_index"):
    Span.set_extension("block_index", default=0)


def load_model(language: str):
    """Returns the model for a language, loading it once.

    The NER component is enabled. It was disabled through P2, on the reasoning that
    entity recognition is not what produces vocabulary -- which measurement
    contradicted: on the knowledge-graph article the extractor found one of the
    seventeen annotated entities, missing DBpedia, Freebase, WordNet and the rest.
    Those are precisely the terms that can be linked to Wikidata and DBpedia, so
    losing them costs the feature the whole vocabulary exists to support.
    """
    if language in _loaded:
        return _loaded[language]
    if language in _errors:
        raise RuntimeError(_errors[language])

    with _lock:
        if language in _loaded:
            return _loaded[language]

        name = MODELS.get(language)
        if name is None:
            raise RuntimeError(f"No model configured for language '{language}'.")

        try:
            started = time.perf_counter()
            nlp = spacy.load(name)
            if "senter" not in nlp.pipe_names and "parser" not in nlp.pipe_names:
                nlp.add_pipe("sentencizer")
            _loaded[language] = nlp
            logger.info("Loaded %s in %.2fs", name, time.perf_counter() - started)
            return nlp
        except OSError as exc:
            _errors[language] = (
                f"spaCy model '{name}' is not installed. "
                f"Install it with: python -m spacy download {name}"
            )
            logger.error("%s (%s)", _errors[language], exc)
            raise RuntimeError(_errors[language]) from exc


def model_status() -> dict[str, Any]:
    """What the health endpoint reports: which models load, and why one does not."""
    status = {}
    for language, name in MODELS.items():
        try:
            load_model(language)
            status[language] = {"model": name, "loaded": True, "error": None}
        except RuntimeError as exc:
            status[language] = {"model": name, "loaded": False, "error": str(exc)}
    return status


def _blocks_to_text(blocks: list[dict]) -> tuple[str, list[tuple[int, int, int]]]:
    """Joins blocks into one document, recording where each block starts and ends.

    One spaCy pass over the whole document rather than one per block: sentence
    boundaries and lemmas are better with surrounding context, and it is far faster.
    """
    pieces: list[str] = []
    spans: list[tuple[int, int, int]] = []
    cursor = 0

    for block in blocks:
        text = (block.get("text") or "").strip()
        if not text:
            continue
        # A full stop is appended to headings so the sentencizer does not glue a
        # heading to the paragraph beneath it, which would merge their contexts.
        if not text[-1] in ".!?:;":
            text += "."
        pieces.append(text)
        spans.append((cursor, cursor + len(text), block.get("index", len(spans))))
        cursor += len(text) + 1

    return "\n".join(pieces), spans


def extract(
    blocks: list[dict],
    title: str | None,
    declared_language: str | None,
    requested_language: str | None,
    limit: int,
    min_score: float,
) -> dict[str, Any]:
    """Runs the full pipeline and returns a JSON-ready result."""
    started = time.perf_counter()

    text, spans = _blocks_to_text(blocks)
    truncated = False
    if len(text) > MAX_CHARS:
        text = text[:MAX_CHARS]
        truncated = True

    sample = f"{title or ''} {text[:5000]}"
    verdict = detect(sample, declared_language)

    # An explicit request wins over detection -- a user who says "this is Romanian"
    # has information we do not -- but the detector's own verdict is still reported,
    # so a disagreement is visible rather than hidden.
    language = requested_language or verdict.language
    if language not in MODELS:
        language = "en"

    nlp = load_model(language)

    parse_started = time.perf_counter()
    doc = nlp(text)
    parse_ms = (time.perf_counter() - parse_started) * 1000

    block_lookup = {index: block for block in blocks for index in [block.get("index", 0)]}
    for sent in doc.sents:
        sent._.block_index = _block_for_offset(sent.start_char, spans)

    normalized_blocks = [
        {
            "index": block.get("index", i),
            "kind": block.get("kind", "Paragraph"),
            "headingLevel": block.get("headingLevel"),
        }
        for i, block in enumerate(blocks)
    ]
    indexed = {b["index"]: b for b in normalized_blocks}
    ordered = [indexed.get(i, {"index": i, "kind": "Paragraph", "headingLevel": None})
               for i in range(max(indexed) + 1)] if indexed else []

    candidates = extract_candidates(doc, ordered, language, title)
    before_dedup = len(candidates)
    terms = deduplicate(candidates)

    score_terms(terms, block_count=len(ordered) or 1, title=title)

    selected = sorted(terms.values(), key=lambda t: (-t.score, -t.frequency, t.normalized))
    selected = [t for t in selected if t.score >= min_score][:limit]

    elapsed_ms = (time.perf_counter() - started) * 1000

    return {
        "language": language,
        "languageDetection": verdict.as_dict(),
        "declaredLanguage": declared_language,
        "terms": [_term_to_dict(t) for t in selected],
        "statistics": {
            "charactersAnalysed": len(text),
            "truncated": truncated,
            "blocks": len(ordered),
            "sentences": sum(1 for _ in doc.sents),
            "candidatesBeforeDeduplication": before_dedup,
            "termsAfterDeduplication": len(terms),
            "termsReturned": len(selected),
            "parseMilliseconds": round(parse_ms, 1),
            "totalMilliseconds": round(elapsed_ms, 1),
        },
    }


def _block_for_offset(offset: int, spans: list[tuple[int, int, int]]) -> int:
    for start, end, index in spans:
        if start <= offset <= end:
            return index
    return spans[-1][2] if spans else 0


def _term_to_dict(term) -> dict[str, Any]:
    # Occurrences are capped per term: a term appearing 200 times does not need 200
    # contexts to be reviewable, and the response would be enormous.
    occurrences = term.occurrences[:5]
    return {
        "label": normalize_romanian(term.display),
        "lemma": term.lemma,
        "normalized": term.normalized,
        "language": term.language,
        "score": term.score,
        "scoreParts": term.score_parts,
        "explanation": explain(term),
        "frequency": term.frequency,
        "wordCount": term.word_count,
        "inTitle": term.in_title,
        "inHeading": term.in_heading,
        "isEntity": term.is_entity,
        "surfaceForms": sorted(term.surfaces, key=term.surfaces.get, reverse=True)[:5],
        "occurrences": [
            {
                "surfaceForm": o.surface,
                "context": o.context,
                "blockIndex": o.block_index,
                "blockKind": o.block_kind,
            }
            for o in occurrences
        ],
    }
