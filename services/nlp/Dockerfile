# Models are baked into the image, not downloaded at start-up: a container that
# needs the network to become healthy fails in exactly the situation where you most
# need it to work.
FROM python:3.12-slim-bookworm

ENV PYTHONUNBUFFERED=1 \
    PYTHONDONTWRITEBYTECODE=1 \
    PIP_NO_CACHE_DIR=1

WORKDIR /app

COPY services/nlp/requirements.txt ./requirements.txt
RUN pip install --no-cache-dir -r requirements.txt \
 && python -m spacy download en_core_web_sm \
 && python -m spacy download ro_core_news_sm

COPY services/nlp/app ./app

# Runs unprivileged. The service has no secrets and no store access, but a process
# that cannot write outside its own directory is one less thing to reason about.
RUN useradd --create-home --uid 10001 app && chown -R app:app /app
USER app

EXPOSE 8000

HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
    CMD python -c "import urllib.request,sys; sys.exit(0 if urllib.request.urlopen('http://127.0.0.1:8000/health',timeout=4).status==200 else 1)"

CMD ["uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "8000"]
