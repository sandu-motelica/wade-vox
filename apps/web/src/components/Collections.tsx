import { useEffect, useState } from "react";
import * as api from "../api/client";
import { useI18n, errorMessage, type UiLanguage, type MessageKey } from "../i18n";
import { ApiError, type CollectionSummary } from "../api/types";
import { Loading } from "./Loading";
import { Reveal } from "./Reveal";

/** What the screens inside a collection need to know about it. */
export type OpenCollection = { id: string; titleEn: string | null; titleRo: string | null };

/** The owner's title in the interface language, with the other language as fallback. */
export function collectionTitle(
  collection: { titleEn: string | null; titleRo: string | null },
  language: UiLanguage,
  t: (key: MessageKey) => string,
): string {
  const [preferred, other] =
    language === "ro"
      ? [collection.titleRo, collection.titleEn]
      : [collection.titleEn, collection.titleRo];
  return preferred ?? other ?? t("collections.untitled");
}

/** The collections this account owns, and a form to add one. */
export function Collections({ onOpen }: { onOpen: (collection: OpenCollection) => void }) {
  const { t, language } = useI18n();
  const [collections, setCollections] = useState<CollectionSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [confirmingDelete, setConfirmingDelete] = useState<string | null>(null);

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
      const made = await api.createCollection(title.trim(), description.trim(), language);
      setTitle("");
      setDescription("");
      await reload();
      onOpen({ id: made.id, titleEn: made.titles.en ?? null, titleRo: made.titles.ro ?? null });
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("collections.createFailed"));
    } finally {
      setCreating(false);
    }
  }

  async function remove(id: string) {
    // Closed first, so the button cannot be pressed a second time.
    setConfirmingDelete(null);
    try {
      await api.deleteCollection(id);
      await reload();
    } catch (failure) {
      setError(failure instanceof ApiError ? errorMessage(t, failure) : t("terms.deleteFailed"));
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
          <label className="stack small">
            {t("collections.title")}
            <input value={title} onChange={(e) => setTitle(e.target.value)} required maxLength={200} />
          </label>
          <label className="stack small">
            {t("collections.description")}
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
        <Reveal loading={collections === null}>
          {collections === null && <Loading />}
          {collections?.length === 0 && (
            <div className="empty">{t("collections.empty")}</div>
          )}
          {collections && collections.length > 0 && (
            <table className="collection-table">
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
                    // The click is handled by the row; the title is a button so that the
                    // keyboard can reach it, and its click bubbles up to the row.
                    <tr key={c.uri} onClick={() => onOpen({ id, titleEn: c.titleEn, titleRo: c.titleRo })}>
                      <td>
                        {/* The title the owner gave it. The identifier stays, in
                            smaller type: it is what appears in an exported IRI, so it is
                            worth being able to read, but it is not the name. */}
                        <div>
                          <button type="button" className="row-title">
                            {collectionTitle(c, language, t)}
                          </button>
                        </div>
                        <code className="small muted">{id}</code>
                      </td>
                      <td className="small muted">{c.created?.slice(0, 10) ?? "-"}</td>
                      {/* A click here is about deleting, not about opening the collection. */}
                      <td onClick={(e) => e.stopPropagation()}>
                        <span className="row term-actions">
                          {confirmingDelete === id ? (
                            <>
                              <span className="small">{t("collections.confirmDelete")}</span>
                              <button className="danger small" onClick={() => void remove(id)}>
                                {t("terms.delete")}
                              </button>
                              <button className="small" onClick={() => setConfirmingDelete(null)}>
                                {t("terms.keep")}
                              </button>
                            </>
                          ) : (
                            <button className="danger small" onClick={() => setConfirmingDelete(id)}>
                              {t("terms.delete")}
                            </button>
                          )}
                        </span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </Reveal>
      </div>
    </>
  );
}
