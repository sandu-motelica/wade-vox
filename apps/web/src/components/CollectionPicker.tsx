import { useEffect, useRef, useState } from "react";
import type { CollectionSummary } from "../api/types";
import { useI18n } from "../i18n";
import { collectionTitle } from "./Collections";
import { Icon } from "./Icon";

/** A button that opens the list of collections; choosing one acts at once. */
export function CollectionPicker({
  collections,
  disabled,
  onPick,
  onCreate,
}: {
  collections: CollectionSummary[];
  disabled: boolean;
  onPick: (collection: CollectionSummary) => void;
  onCreate: () => void;
}) {
  const { t, language } = useI18n();
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const panel = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;

    panel.current?.scrollIntoView({ block: "nearest" });
    panel.current?.querySelector("button")?.focus({ preventScroll: true });

    const closeOutside = (event: Event) => {
      if (!box.current?.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener("pointerdown", closeOutside);
    document.addEventListener("focusin", closeOutside);
    return () => {
      document.removeEventListener("pointerdown", closeOutside);
      document.removeEventListener("focusin", closeOutside);
    };
  }, [open]);

  function choose(action: () => void) {
    setOpen(false);
    action();
  }

  return (
    <div
      ref={box}
      className="picker"
      onKeyDown={(event) => {
        if (event.key !== "Escape" || !open) return;
        setOpen(false);
        button.current?.focus();
      }}
    >
      <button
        ref={button}
        className="primary with-icon"
        disabled={disabled}
        aria-expanded={open}
        onClick={() => setOpen(!open)}
      >
        <Icon name="plus" />
        {t("rec.add")}
        <Icon name="chevron" />
      </button>

      {open && (
        <div ref={panel} className="picker-panel">
          <p className="muted small">
            {t(collections.length > 0 ? "rec.chooseCollection" : "rec.noCollections")}
          </p>
          {collections.length > 0 ? (
            <ul>
              {collections.map((collection) => (
                <li key={collection.uri}>
                  <button onClick={() => choose(() => onPick(collection))}>
                    {collectionTitle(collection, language, t)}
                  </button>
                </li>
              ))}
            </ul>
          ) : (
            <button onClick={() => choose(onCreate)}>{t("rec.createCollection")}</button>
          )}
        </div>
      )}
    </div>
  );
}
