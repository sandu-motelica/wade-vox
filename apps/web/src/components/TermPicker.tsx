import { useEffect, useId, useState } from "react";
import * as api from "../api/client";
import type { SearchTermRow } from "../api/types";
import { useI18n } from "../i18n";
import { Loading } from "./Loading";

/** How many terms the list shows; typing narrows it down to the others. */
const SHOWN = 50;

/**
 * A field that finds a term of the collection by typing part of its name. The search is
 * the server's, so it ignores diacritics, looks in both languages and is not limited to
 * the terms already on the screen.
 *
 * The list lies over whatever is under the field.
 */
export function TermPicker({
  collectionId,
  language,
  excludeUri,
  selected,
  onSelect,
  label,
}: {
  collectionId: string;
  language: string;
  /** The term being related, which cannot be related to itself. */
  excludeUri: string;
  selected: SearchTermRow | null;
  onSelect: (term: SearchTermRow | null) => void;
  label: string;
}) {
  const { t } = useI18n();
  const listId = useId();
  const [text, setText] = useState("");
  const [open, setOpen] = useState(false);
  const [found, setFound] = useState<SearchTermRow[] | null>(null);
  const [failed, setFailed] = useState(false);
  const [active, setActive] = useState(0);

  // A chosen term stays in the field, and reopening the list then offers every term.
  const query = selected ? "" : text;
  const options = found?.slice(0, SHOWN) ?? [];

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    const timer = setTimeout(() => {
      api
        // Two extra: one for the excluded term, one to know that there are more.
        .searchTerms(collectionId, { q: query, lang: language, limit: SHOWN + 2 })
        .then((result) => {
          if (cancelled) return;
          setFound(result.terms.filter((term) => term.conceptUri !== excludeUri));
          setFailed(false);
          setActive(0);
        })
        .catch(() => {
          if (!cancelled) setFailed(true);
        });
    }, 200);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [open, query, collectionId, language, excludeUri]);

  useEffect(() => {
    document.getElementById(`${listId}-${active}`)?.scrollIntoView({ block: "nearest" });
  }, [listId, active]);

  function choose(term: SearchTermRow) {
    onSelect(term);
    setText("");
    setOpen(false);
  }

  return (
    <div className="combobox">
      <input
        role="combobox"
        aria-label={label}
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && options[active] ? `${listId}-${active}` : undefined}
        autoComplete="off"
        placeholder={t("rel.choose")}
        value={selected ? selected.label : text}
        onChange={(event) => {
          onSelect(null);
          setText(event.target.value);
          setFound(null);
          setOpen(true);
        }}
        onFocus={() => setOpen(true)}
        onClick={() => setOpen(true)}
        onBlur={() => setOpen(false)}
        onKeyDown={(event) => {
          if (event.key === "ArrowDown" || event.key === "ArrowUp") {
            event.preventDefault();
            const step = event.key === "ArrowDown" ? 1 : -1;
            if (!open) setOpen(true);
            else setActive(Math.max(0, Math.min(options.length - 1, active + step)));
          } else if (event.key === "Enter" && open && options[active]) {
            event.preventDefault();
            choose(options[active]);
          } else if (event.key === "Escape") {
            setOpen(false);
          }
        }}
      />
      {open && (
        // Keeps the focus in the field, which would otherwise close the list first.
        <div className="combobox-popup" onMouseDown={(event) => event.preventDefault()}>
          <ul id={listId} role="listbox" aria-label={label}>
            {options.map((term, index) => (
              <li
                key={term.conceptUri}
                id={`${listId}-${index}`}
                role="option"
                aria-selected={index === active}
                onClick={() => choose(term)}
              >
                {term.label}
              </li>
            ))}
          </ul>
          {failed ? (
            <p className="muted small">{t("terms.loadFailed")}</p>
          ) : found === null ? (
            <Loading />
          ) : found.length === 0 ? (
            <p className="muted small">{t("rel.noMatch")}</p>
          ) : (
            found.length > SHOWN && <p className="muted small">{t("rel.moreTerms")}</p>
          )}
        </div>
      )}
    </div>
  );
}
