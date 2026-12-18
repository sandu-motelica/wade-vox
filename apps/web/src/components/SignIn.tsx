import { useState } from "react";
import * as api from "../api/client";
import { ApiError } from "../api/types";
import { LanguageSwitch, useI18n } from "../i18n";

/**
 * Sign-in and registration.
 *
 * The identifier is a pseudonym and the form says so, because the natural thing to
 * type into a box labelled "username" is an email address, and VoX stores no personal
 * data: the API refuses an identifier containing "@" rather than hashing an address
 * into an IRI.
 *
 * The language switch is here as well as in the signed-in header. It used to be in
 * the header alone, which meant the first screen a Romanian speaker saw was in
 * English and only became Romanian after they had signed in -- the one screen where
 * the choice cannot yet be read from an account is the one screen that offered no
 * way to make it.
 */
export function SignIn({ onSignedIn }: { onSignedIn: () => void }) {
  const { t } = useI18n();
  const [identifier, setIdentifier] = useState("");
  const [password, setPassword] = useState("");
  const [registering, setRegistering] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      if (registering) await api.register(identifier.trim(), password);
      else await api.signIn(identifier.trim(), password);
      onSignedIn();
    } catch (failure) {
      setError(
        failure instanceof ApiError
          ? `${failure.title}: ${failure.message}`
          : t("signin.unreachable"),
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <main style={{ maxWidth: 420 }}>
      <div className="card">
        <div className="row">
          <h1 style={{ margin: 0 }}>
            {registering ? t("signin.createAccount") : t("signin.signIn")}
          </h1>
          <span className="spacer" style={{ flex: 1 }} />
          <LanguageSwitch />
        </div>
        <p className="muted small">{t("signin.pseudonym")}</p>

        {error && <div className="notice error" role="alert">{error}</div>}

        <form className="stack" onSubmit={submit}>
          <label className="stack small">
            {t("signin.identifier")}
            <input
              value={identifier}
              onChange={(e) => setIdentifier(e.target.value)}
              autoComplete="username"
              required
              maxLength={100}
            />
          </label>

          <label className="stack small">
            {t("signin.password")}
            <input
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              autoComplete={registering ? "new-password" : "current-password"}
              required
              minLength={registering ? 12 : 1}
            />
          </label>

          {registering && (
            <p className="muted small" style={{ margin: 0 }}>
              {t("signin.passwordHint")}
            </p>
          )}

          <div className="row">
            <button className="primary" type="submit" disabled={busy}>
              {busy ? t("signin.working") : registering ? t("signin.createButton") : t("signin.signIn")}
            </button>
            <button
              type="button"
              onClick={() => {
                setRegistering(!registering);
                setError(null);
              }}
            >
              {registering ? t("signin.haveAccount") : t("signin.createAccount")}
            </button>
          </div>
        </form>
      </div>
    </main>
  );
}
