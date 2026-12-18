import { useState } from "react";
import * as api from "../api/client";
import { ApiError, type SearchTermRow } from "../api/types";
import { useI18n, errorMessage } from "../i18n";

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
  const { t } = useI18n();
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
      setError(t("error.no_label"));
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
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("error.unknown"));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="stack" onSubmit={save}>
      {error && <div className="notice error" role="alert">{error}</div>}
      <div className="row">
        <label className="stack small" style={{ flex: 1, minWidth: 200 }}>
          {t("editor.labelEn")}
          <input value={english} onChange={(e) => setEnglish(e.target.value)} maxLength={300} />
        </label>
        <label className="stack small" style={{ flex: 1, minWidth: 200 }}>
          {t("editor.labelRo")}
          <input value={romanian} onChange={(e) => setRomanian(e.target.value)} maxLength={300} />
        </label>
      </div>
      <label className="stack small">
        {t("editor.definition")}
        <input value={definition} onChange={(e) => setDefinition(e.target.value)} maxLength={1000} />
      </label>
      <p className="muted small" style={{ margin: 0 }}>
        {t("editor.note")}
      </p>
      <div className="row">
        <button className="primary small" type="submit" disabled={busy}>
          {busy ? t("editor.saving") : t("editor.save")}
        </button>
        <button className="small" type="button" onClick={onCancel}>
          {t("editor.cancel")}
        </button>
      </div>
    </form>
  );
}
