import { useEffect, useState } from "react";
import * as api from "../api/client";
import { useI18n, errorMessage } from "../i18n";
import { ApiError, type CollectionSummary } from "../api/types";

/** The collections this account owns, and a form to add one. */
export function Collections({ onOpen }: { onOpen: (id: string) => void }) {
  const { t, language } = useI18n();
  const [collections, setCollections] = useState<CollectionSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [titleEn, setTitleEn] = useState("");
  const [titleRo, setTitleRo] = useState("");
  const [description, setDescription] = useState("");

  async function reload() {
    setError(null);
    try {
      setCollections(await api.listCollections());
    } catch (failure) {
      setCollections([]);
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("collections.loadFailed"));
    }
  }

  useEffect(() => {
    void reload();
  }, []);

  async function create(event: React.FormEvent) {
    event.preventDefault();
    setCreating(true);
    setError(null);
    try {
      const made = await api.createCollection(titleEn.trim(), titleRo.trim(), description.trim());
      setTitleEn("");
      setTitleRo("");
      setDescription("");
      await reload();
      onOpen(made.id);
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("collections.createFailed"));
    } finally {
      setCreating(false);
    }
  }

  return (
    <>
      <h1>{t("collections.heading")}</h1>

      {error && <div className="notice error" role="alert">{error}</div>}

      <div className="card">
        <h2>{t("collections.new")}</h2>
        <p className="muted small">{t("collections.newHint")}</p>
        <form className="stack" onSubmit={create}>
          <div className="row">
            <label className="stack small" style={{ flex: 1, minWidth: 220 }}>
              {t("collections.titleEn")}
              <input value={titleEn} onChange={(e) => setTitleEn(e.target.value)} required maxLength={200} />
            </label>
            <label className="stack small" style={{ flex: 1, minWidth: 220 }}>
              {t("collections.titleRo")}
              <input value={titleRo} onChange={(e) => setTitleRo(e.target.value)} required maxLength={200} />
            </label>
          </div>
          <label className="stack small">
            {t("collections.descriptionEn")}
            <input value={description} onChange={(e) => setDescription(e.target.value)} maxLength={1000} />
          </label>
          <div>
            <button className="primary" type="submit" disabled={creating}>
              {creating ? t("collections.creating") : t("collections.create")}
            </button>
          </div>
        </form>
      </div>

      <div className="card">
        <h2>{t("collections.yours")}</h2>
        {collections === null && <p className="muted">{t("common.loading")}</p>}
        {collections?.length === 0 && (
          <div className="empty">{t("collections.empty")}</div>
        )}
        {collections && collections.length > 0 && (
          <table>
            <thead>
              <tr>
                <th scope="col">{t("collections.colCollection")}</th>
                <th scope="col">{t("collections.colCreated")}</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {collections.map((c) => {
                const id = api.localName(c.uri);
                return (
                  <tr key={c.uri}>
                    <td>
                      {/* The title the owner gave it, in the interface language, with
                          the other language as the fallback. The identifier stays, in
                          smaller type: it is what appears in an exported IRI, so it is
                          worth being able to read, but it is not the name. */}
                      <div>
                        <strong>
                          {(language === "ro" ? c.titleRo : c.titleEn) ??
                            (language === "ro" ? c.titleEn : c.titleRo) ??
                            t("collections.untitled")}
                        </strong>
                      </div>
                      <code className="small muted">{id}</code>
                    </td>
                    <td className="small muted">{c.created?.slice(0, 10) ?? "—"}</td>
                    <td style={{ textAlign: "right" }}>
                      <button className="small" onClick={() => onOpen(id)}>
                        {t("collections.open")}
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>
    </>
  );
}
