import { useState } from "react";
import * as api from "./api/client";
import { Collections } from "./components/Collections";
import { ProfileEditor } from "./components/ProfileEditor";
import { Recommendations } from "./components/Recommendations";
import { SignIn } from "./components/SignIn";
import { TermList } from "./components/TermList";

/**
 * The whole application is a handful of screens, so the "router" is two pieces of
 * state: which top-level screen, and which collection is open within it.
 *
 * A routing library would add a dependency and a build step's worth of weight to
 * express what a string union already says.
 */
type Screen = "collections" | "recommendations" | "profile";

export function App() {
  const [signedIn, setSignedIn] = useState(api.isSignedIn());
  const [screen, setScreen] = useState<Screen>("collections");
  const [collection, setCollection] = useState<string | null>(null);

  if (!signedIn) return <SignIn onSignedIn={() => setSignedIn(true)} />;

  return (
    <>
      <header className="app-header">
        <span className="brand">VoX</span>
        <span className="muted small">vocabulary dashboard</span>
        <nav>
          <button
            className={screen === "collections" ? "small active" : "small"}
            onClick={() => setScreen("collections")}
          >
            Collections
          </button>
          <button
            className={screen === "recommendations" ? "small active" : "small"}
            onClick={() => setScreen("recommendations")}
          >
            Recommendations
          </button>
          <button
            className={screen === "profile" ? "small active" : "small"}
            onClick={() => setScreen("profile")}
          >
            Profile
          </button>
        </nav>
        <span className="spacer" />
        <span className="who">
          signed in as <strong>{api.currentIdentifier()}</strong>
        </span>
        <button
          className="small"
          onClick={() => {
            api.signOut();
            setCollection(null);
            setScreen("collections");
            setSignedIn(false);
          }}
        >
          Sign out
        </button>
      </header>

      <main>
        {screen === "recommendations" && (
          <Recommendations onBack={() => setScreen("collections")} />
        )}
        {screen === "profile" && <ProfileEditor onBack={() => setScreen("collections")} />}
        {screen === "collections" &&
          (collection === null ? (
            <Collections onOpen={setCollection} />
          ) : (
            <TermList collectionId={collection} onBack={() => setCollection(null)} />
          ))}
      </main>
    </>
  );
}
