import { useI18n } from "../i18n";

/** A spinner with its explanation, announced to screen readers. */
export function Loading({ label }: { label?: string }) {
  const { t } = useI18n();

  return (
    <p className="loading muted" role="status">
      <span className="spinner" aria-hidden="true" />
      {label ?? t("common.loading")}
    </p>
  );
}
