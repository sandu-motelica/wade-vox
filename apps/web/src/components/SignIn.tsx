import { useState } from "react";
import * as api from "../api/client";
import { ApiError } from "../api/types";

/**
 * Sign-in and registration.
 *
 * The identifier is a pseudonym and the form says so, because the natural thing to
 * type into a box labelled "username" is an email address, and VoX stores no personal
 * data: the API refuses an identifier containing "@" rather than hashing an address
 * into an IRI.
 */
export function SignIn({ onSignedIn }: { onSignedIn: () => void }) {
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
          : "The API could not be reached. Is the Core API running?",
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <main style={{ maxWidth: 420 }}>
      <div className="card">
        <h1>{registering ? "Create an account" : "Sign in"}</h1>
        <p className="muted small">
          Your identifier is a pseudonym, not an email address. VoX stores no personal
          data, and an identifier containing “@” is refused.
        </p>

        {error && <div className="notice error" role="alert">{error}</div>}

        <form className="stack" onSubmit={submit}>
          <label className="stack small">
            Identifier
            <input
              value={identifier}
              onChange={(e) => setIdentifier(e.target.value)}
              autoComplete="username"
              required
              maxLength={100}
            />
          </label>

          <label className="stack small">
            Password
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
              At least 12 characters. It is hashed with PBKDF2 before it is stored and
              cannot be recovered, only reset.
            </p>
          )}

          <div className="row">
            <button className="primary" type="submit" disabled={busy}>
              {busy ? "Working…" : registering ? "Create account" : "Sign in"}
            </button>
            <button
              type="button"
              onClick={() => {
                setRegistering(!registering);
                setError(null);
              }}
            >
              {registering ? "I already have an account" : "Create an account"}
            </button>
          </div>
        </form>
      </div>
    </main>
  );
}
