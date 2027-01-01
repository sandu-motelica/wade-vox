import { useState } from "react";
import * as api from "../api/client";
import { ApiError } from "../api/types";
import { useI18n, errorMessage } from "../i18n";

/** The RDF serializations the API produces. The names are standards, so not translated. */
const FORMATS = [
  { id: "turtle", name: "Turtle", extension: "ttl" },
  { id: "jsonld", name: "JSON-LD", extension: "jsonld" },
  { id: "rdfxml", name: "RDF/XML", extension: "rdf" },
  { id: "ntriples", name: "N-Triples", extension: "nt" },
] as const;

type Format = (typeof FORMATS)[number];

/** The address anyone can open, and the same address in each RDF format. */
export function PublicLink({ collectionId }: { collectionId: string }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);
  const url = api.publicUrlFor(collectionId);

  async function copy() {
    await navigator.clipboard.writeText(url);
    setCopied(true);
  }

  return (
    <div className="stack share-block">
      <h3>{t("share.publicLink")}</h3>
      <code className="small">{url}</code>
      <div className="row small">
        <button className="small" onClick={() => void copy()}>
          <span aria-live="polite">{copied ? t("share.copied") : t("share.copy")}</span>
        </button>
        <a href={url} target="_blank" rel="noreferrer">
          {t("share.openPublicPage")}
        </a>
      </div>
      <p className="row small muted">
        {t("share.viewAs")}
        {FORMATS.map((format) => (
          <a key={format.id} href={`${url}?format=${format.id}`} target="_blank" rel="noreferrer">
            {format.name}
          </a>
        ))}
      </p>
    </div>
  );
}

/** Downloads of the owner's own export, which needs no publication. */
export function ExportDownloads({ collectionId }: { collectionId: string }) {
  const { t } = useI18n();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function download(format: Format) {
    setBusy(true);
    setError(null);
    try {
      // Fetched rather than linked to, because a link cannot carry the access token.
      const file = URL.createObjectURL(await api.exportCollection(collectionId, format.id));
      const link = document.createElement("a");
      link.href = file;
      link.download = `${collectionId}.${format.extension}`;
      link.click();
      URL.revokeObjectURL(file);
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("error.unknown"));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="stack share-block">
      <h3>{t("share.download")}</h3>
      <p className="muted small">{t("share.downloadHint")}</p>
      <div className="row">
        {FORMATS.map((format) => (
          <button key={format.id} className="small" disabled={busy} onClick={() => void download(format)}>
            {format.name}
          </button>
        ))}
      </div>
      {error !== null && (
        <div className="notice error small" role="alert">
          {error}
        </div>
      )}
    </div>
  );
}
