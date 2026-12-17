import { useEffect, useState } from "react";
import * as api from "../api/client";
import { ApiError, type CollectionSummary } from "../api/types";

/** The collections this account owns, and a form to add one. */
export function Collections({ onOpen }: { onOpen: (id: string) => void }) {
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
      setError(failure instanceof ApiError ? failure.message : "Could not load collections.");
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
      setError(failure instanceof ApiError ? `${failure.title}: ${failure.message}` : "Could not create it.");
    } finally {
      setCreating(false);
    }
  }

  return (
    <>
      <h1>Collections</h1>

      {error && <div className="notice error" role="alert">{error}</div>}

      <div className="card">
        <h2>New collection</h2>
        <p className="muted small">
          A collection needs a title in both languages: it becomes a
          <code> skos:ConceptScheme</code>, and the model requires a label in each.
        </p>
        <form className="stack" onSubmit={create}>
          <div className="row">
            <label className="stack small" style={{ flex: 1, minWidth: 220 }}>
              Title (English)
              <input value={titleEn} onChange={(e) => setTitleEn(e.target.value)} required maxLength={200} />
            </label>
            <label className="stack small" style={{ flex: 1, minWidth: 220 }}>
              Title (Romanian)
              <input value={titleRo} onChange={(e) => setTitleRo(e.target.value)} required maxLength={200} />
            </label>
          </div>
          <label className="stack small">
            Description (English)
            <input value={description} onChange={(e) => setDescription(e.target.value)} maxLength={1000} />
          </label>
          <div>
            <button className="primary" type="submit" disabled={creating}>
              {creating ? "Creating…" : "Create collection"}
            </button>
          </div>
        </form>
      </div>

      <div className="card">
        <h2>Your collections</h2>
        {collections === null && <p className="muted">Loading…</p>}
        {collections?.length === 0 && (
          <div className="empty">
            Nothing here yet. Create a collection above, then capture a page with the
            browser extension to fill it.
          </div>
        )}
        {collections && collections.length > 0 && (
          <table>
            <thead>
              <tr>
                <th scope="col">Collection</th>
                <th scope="col">Created</th>
                <th scope="col" />
              </tr>
            </thead>
            <tbody>
              {collections.map((c) => {
                const id = api.localName(c.uri);
                return (
                  <tr key={c.uri}>
                    <td>
                      <code className="small">{id}</code>
                    </td>
                    <td className="small muted">{c.created?.slice(0, 10) ?? "—"}</td>
                    <td style={{ textAlign: "right" }}>
                      <button className="small" onClick={() => onOpen(id)}>
                        Open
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
