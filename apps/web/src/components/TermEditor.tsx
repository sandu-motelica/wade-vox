import { useState } from "react";
import * as api from "../api/client";
import { ApiError, type SearchTermRow } from "../api/types";

/**
 * Edits a term's labels in both languages.
 *
 * Both languages are shown at once rather than one at a time, because the common
 * reason to open this form is that a term has an English label and no Romanian one —
 * the list marks that with a "fallback" badge — and a one-language form would hide
 * exactly the field the user came to fill in.
 */
export function TermEditor({
  collectionId,
  term,
  onDone,
  onCancel,
}: {
  collectionId: string;
  term: SearchTermRow;
  onDone: () => void;
  onCancel: () => void;
}) {
  const [english, setEnglish] = useState(term.labelLanguage === "en" ? term.label : "");
  const [romanian, setRomanian] = useState(term.labelLanguage === "ro" ? term.label : "");
  const [definition, setDefinition] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save(event: React.FormEvent) {
    event.preventDefault();

    const labels = [
      { value: english.trim(), language: "en" },
      { value: romanian.trim(), language: "ro" },
    ].filter((l) => l.value.length > 0);

    if (labels.length === 0) {
      setError("A term needs at least one label.");
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await api.editConcept(
        collectionId,
        api.localName(term.conceptUri),
        labels,
        definition.trim() ? [{ value: definition.trim(), language: "en" }] : [],
      );
      onDone();
    } catch (failure) {
      setError(failure instanceof ApiError ? `${failure.title}: ${failure.message}` : "Could not save.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="stack" onSubmit={save}>
      {error && <div className="notice error" role="alert">{error}</div>}
      <div className="row">
        <label className="stack small" style={{ flex: 1, minWidth: 200 }}>
          Label (English)
          <input value={english} onChange={(e) => setEnglish(e.target.value)} maxLength={300} />
        </label>
        <label className="stack small" style={{ flex: 1, minWidth: 200 }}>
          Label (Romanian)
          <input value={romanian} onChange={(e) => setRomanian(e.target.value)} maxLength={300} />
        </label>
      </div>
      <label className="stack small">
        Definition (English, optional)
        <input value={definition} onChange={(e) => setDefinition(e.target.value)} maxLength={1000} />
      </label>
      <p className="muted small" style={{ margin: 0 }}>
        Saving replaces this term’s labels. Its mentions and any confirmed mapping are
        kept.
      </p>
      <div className="row">
        <button className="primary small" type="submit" disabled={busy}>
          {busy ? "Saving…" : "Save"}
        </button>
        <button className="small" type="button" onClick={onCancel}>
          Cancel
        </button>
      </div>
    </form>
  );
}
