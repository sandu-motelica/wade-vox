import { useState } from "react";
import * as api from "./api/client";
import { Collections } from "./components/Collections";
import { SignIn } from "./components/SignIn";
import { TermList } from "./components/TermList";

/**
 * The whole application is three screens, so the "router" is one piece of state.
 *
 * A routing library would add a dependency and a build step's worth of weight to
 * express what `collection === null` already says.
 */
export function App() {
  const [signedIn, setSignedIn] = useState(api.isSignedIn());
  const [collection, setCollection] = useState<string | null>(null);

  if (!signedIn) return <SignIn onSignedIn={() => setSignedIn(true)} />;

  return (
    <>
      <header className="app-header">
        <span className="brand">VoX</span>
        <span className="muted small">vocabulary dashboard</span>
        <span className="spacer" />
        <span className="who">
          signed in as <strong>{api.currentIdentifier()}</strong>
        </span>
        <button
          className="small"
          onClick={() => {
            api.signOut();
            setCollection(null);
            setSignedIn(false);
          }}
        >
          Sign out
        </button>
      </header>

      <main>
        {collection === null ? (
          <Collections onOpen={setCollection} />
        ) : (
          <TermList collectionId={collection} onBack={() => setCollection(null)} />
        )}
      </main>
    </>
  );
}
