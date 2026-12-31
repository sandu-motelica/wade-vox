import { useState } from "react";
import * as api from "./api/client";
import { Collections, type OpenCollection } from "./components/Collections";
import { Icon } from "./components/Icon";
import { KnowledgeGraph } from "./components/KnowledgeGraph";
import { ProfileEditor } from "./components/ProfileEditor";
import { Recommendations } from "./components/Recommendations";
import { SignIn } from "./components/SignIn";
import { TermList } from "./components/TermList";
import { LanguageSwitch, useI18n } from "./i18n";

/**
 * The whole application is a handful of screens, so the "router" is two pieces of
 * state: which top-level screen, and which collection is open within it.
 *
 * A routing library would add a dependency and a build step's worth of weight to
 * express what a string union already says.
 */
type Screen = "collections" | "recommendations" | "profile";

/** The concept the graph view is centred on, or null when it is closed. */
type GraphTarget = { collectionId: string; concept: { uri: string; label: string } } | null;

export function App() {
  const { t } = useI18n();
  const [signedIn, setSignedIn] = useState(api.isSignedIn());
  const [screen, setScreen] = useState<Screen>("collections");
  const [collection, setCollection] = useState<OpenCollection | null>(null);
  const [graph, setGraph] = useState<GraphTarget>(null);

  if (!signedIn) return <SignIn onSignedIn={() => setSignedIn(true)} />;

  const tabs: { id: Screen; label: string }[] = [
    { id: "collections", label: t("nav.collections") },
    { id: "recommendations", label: t("nav.recommendations") },
    { id: "profile", label: t("nav.profile") },
  ];

  return (
    <>
      <header className="app-header">
        <span className="brand">VoX</span>
        <nav>
          {tabs.map((tab) => (
            <button
              key={tab.id}
              className={screen === tab.id ? "small active" : "small"}
              // The active tab was styled but not announced: a screen reader read
              // four identical buttons with no indication of where the user was.
              aria-current={screen === tab.id ? "page" : undefined}
              onClick={() => {
                setScreen(tab.id);
                setGraph(null);
              }}
            >
              {tab.label}
            </button>
          ))}
        </nav>
        <span className="spacer" />
        <LanguageSwitch />
        <span className="who">
          {t("app.signedInAs")} <strong>{api.currentIdentifier()}</strong>
        </span>
        <button
          className="small with-icon"
          onClick={() => {
            api.signOut();
            setCollection(null);
            setGraph(null);
            setScreen("collections");
            setSignedIn(false);
          }}
        >
          <Icon name="signOut" />
          {t("app.signOut")}
        </button>
      </header>

      <main>
        {screen === "recommendations" && (
          <Recommendations onBack={() => setScreen("collections")} />
        )}
        {screen === "profile" && <ProfileEditor onBack={() => setScreen("collections")} />}
        {screen === "collections" &&
          (graph !== null ? (
            <KnowledgeGraph
              collectionId={graph.collectionId}
              startConcept={graph.concept}
              onBack={() => setGraph(null)}
            />
          ) : collection === null ? (
            <Collections onOpen={setCollection} />
          ) : (
            <TermList
              collection={collection}
              onBack={() => setCollection(null)}
              onOpenGraph={(concept) => setGraph({ collectionId: collection.id, concept })}
            />
          ))}
      </main>
    </>
  );
}
