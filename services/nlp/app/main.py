"""VoX NLP service.

A read-only analysis service. It holds no state, has no credentials, and is given no
access to the triple store -- the Core API is the only writer, and keeping this
service unable to write is how that rule is enforced structurally rather than by
convention.

It receives text blocks (already parsed out of HTML by the Core API) and returns
scored term candidates. It never fetches a URL itself.
"""

from __future__ import annotations

import logging
import os
import time

from fastapi import FastAPI, HTTPException
from pydantic import BaseModel, Field

from .pipeline import MAX_CHARS, MODELS, extract, model_status

logging.basicConfig(
    level=os.environ.get("VOX_LOG_LEVEL", "INFO"),
    format="%(asctime)s %(levelname)s %(name)s %(message)s",
)
logger = logging.getLogger("vox.nlp")

app = FastAPI(
    title="VoX NLP Service",
    version="0.2.0",
    description=(
        "Extracts candidate vocabulary terms from text blocks in English and "
        "Romanian. Stateless: it stores nothing and cannot reach the triple store."
    ),
)

MAX_BLOCKS = 5_000


class Block(BaseModel):
    text: str
    kind: str = "Paragraph"
    index: int = 0
    headingLevel: int | None = None


class ExtractRequest(BaseModel):
    blocks: list[Block] = Field(..., min_length=1)
    title: str | None = None
    declaredLanguage: str | None = Field(
        None, description="What the page claimed, e.g. its html lang attribute. A hint only."
    )
    language: str | None = Field(
        None, description="Force a language, overriding detection. 'en' or 'ro'."
    )
    limit: int = Field(50, ge=1, le=200)
    minScore: float = Field(0.0, ge=0.0, le=1.0)


@app.get("/health")
def health() -> dict:
    """Reports which models are actually loaded.

    A model that failed to load is reported as unavailable rather than silently
    substituted, because substituting English for Romanian produces plausible-looking
    nonsense that is hard to notice downstream.
    """
    models = model_status()
    everything_loaded = all(m["loaded"] for m in models.values())
    return {
        "status": "healthy" if everything_loaded else "degraded",
        "service": "vox-nlp",
        "version": app.version,
        "models": models,
        "supportedLanguages": sorted(MODELS),
        "maxCharacters": MAX_CHARS,
    }


@app.post("/api/v1/extract")
def extract_terms(request: ExtractRequest) -> dict:
    if len(request.blocks) > MAX_BLOCKS:
        raise HTTPException(
            status_code=413,
            detail=f"Too many blocks: {len(request.blocks)} (limit {MAX_BLOCKS}).",
        )

    if request.language and request.language not in MODELS:
        raise HTTPException(
            status_code=400,
            detail=f"Unsupported language '{request.language}'. "
                   f"Supported: {', '.join(sorted(MODELS))}.",
        )

    started = time.perf_counter()
    try:
        result = extract(
            blocks=[b.model_dump() for b in request.blocks],
            title=request.title,
            declared_language=request.declaredLanguage,
            requested_language=request.language,
            limit=request.limit,
            min_score=request.minScore,
        )
    except RuntimeError as exc:
        # A missing model is an operational fault, not a bad request: 503 tells the
        # caller to retry later rather than to change what it sent.
        raise HTTPException(status_code=503, detail=str(exc)) from exc

    logger.info(
        "Extracted %d term(s) in %s from %d block(s) in %.0f ms",
        len(result["terms"]), result["language"], len(request.blocks),
        (time.perf_counter() - started) * 1000,
    )
    return result
