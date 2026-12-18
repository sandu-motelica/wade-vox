# Manual test procedure — the VoX browser extension

## Why this is a manual procedure

The extension was **not** exercised inside Chrome during P6, and this document exists
because of that rather than instead of it.

Installing an unpacked extension needs `chrome://extensions`, Developer mode, and a
native "Load unpacked" file dialog. The browser automation available in this project
refuses `chrome://` addresses outright — the attempt and its refusal are recorded in
the P6 run — and cannot drive a native file dialog. Nothing about the extension is
hard to test; it simply cannot be installed by a process that is not a person.

So the split is:

- **Automated** (`tests/integration/check_extension.py`, 26 checks, all passing): the
  manifest's shape and permissions, the content security policy, locale parity for
  both `_locales/` and the popup's own dictionary, every message key the markup asks
  for, that both languages fill the same placeholders in every message, the absence of
  inline and remote script, and that the API client calls only the host the manifest
  permits.
- **Automated** (`tests/integration/e2e_journeys.py`, journey 2): the HTTP exchange the
  extension performs — `POST /api/v1/extract` with captured HTML, then
  `POST /api/v1/collections/{id}/terms` with the chosen terms — driven with the same
  payloads and in the same order as `src/api.js`.
- **Browser-verified in P6.1, without installing the extension**: the popup's own
  markup and modules were served over `http://127.0.0.1:5191` and loaded into a
  same-origin frame with the five `chrome.*` APIs it uses replaced by stubs
  (`storage.sync`, `i18n.getUILanguage`, `runtime.sendMessage`, `tabs.query`,
  `scripting.executeScript`). The popup's real code then ran: `loadLanguage` read the
  stored preference, `apply()` translated every `data-i18n` node, the in-popup language
  switch flipped the whole panel live, and `document.documentElement.lang` followed.
  Every `report.*` message was rendered with its placeholders filled. This is recorded
  in `P6.1-verification-run.md` with a screenshot, and it covers the popup's rendering
  and localization — **not** the content script, the service worker, or the message
  passing between them, none of which exist outside a real extension host.
- **Manual** (below): that the extension installs, that the content script reaches a
  real page, that the service worker relays the capture, and that the three meet.

The automated parts mean a person running this procedure is checking the browser
integration, not the vocabulary logic.

## Before you start

```bash
docker compose up -d                 # Fuseki, NLP, Core API, Recommendation API
curl -s http://127.0.0.1:8081/health # expect {"status":"ok",...}
bash scripts/build-extension.sh      # writes dist/extension, 13 files, ~73 K
```

The extension talks to `http://127.0.0.1:8081` and the manifest permits that host and
no other. If you run the Core API on a different port, change `CORE_API_HOST_PORT`
**and** `host_permissions` in `apps/extension/manifest.json`, then rebuild: Chrome
enforces the manifest, so a mismatch shows up as a network failure in the popup with
nothing in the API's log.

## Install

1. Open `chrome://extensions`.
2. Turn on **Developer mode** (top right).
3. **Load unpacked** → select `dist/extension`.
4. The card should read **VoX** with no error banner. An error here is almost always a
   manifest typo; `python tests/integration/check_extension.py` catches the ones that
   are checkable from the file.
5. Pin the extension so its icon is on the toolbar.

**Expected:** no "Errors" button on the extension card, and no entry in the card's
service-worker console.

## T1 — The popup opens and settings persist

1. Click the VoX icon on any ordinary web page.
2. Open **Settings**.
3. Confirm the API address field shows `http://127.0.0.1:8081`.
4. Switch the language selector to **Română**.

**Expected:** every visible string changes language immediately — the popup carries its
own dictionary precisely so this works regardless of Chrome's UI language. Close and
reopen the popup: the choice survives, because it is stored in `chrome.storage.sync`.

**If it fails:** a string that stays English is a missing key in `src/i18n.js`.
`check_extension.py` compares the two dictionaries and would normally have caught it,
so a failure here means the markup asked for a key by a route the checker does not
read.

## T2 — Register and sign in from the popup

1. In Settings, enter an identifier (a pseudonym; an address containing `@` is
   refused by the API on purpose) and a password of at least 12 characters.
2. Click **Create account**.

**Expected:** the popup reports success and switches to the signed-in state showing the
identifier. The password is not stored — only the token the API returns. Confirm this:
open the service-worker console from the extension card and run
`chrome.storage.local.get(console.log)`; you should see a token and no password.

3. Click **Sign out**, then **Sign in** with the same credentials.

**Expected:** signed in again. Try a wrong password at least eleven times: from the
eleventh the popup should report a wait in seconds rather than a failed sign-in — that
is the per-identifier throttle, and it is counted per identifier rather than per
address.

## T3 — Create a collection from the popup

1. Click **Create collection**, give it a title.
2. Click **Refresh** beside the collection selector.

**Expected:** the new collection appears in the selector and in the dashboard at
`http://127.0.0.1:5173` under the same account.

## T4 — Extract from a real page

Use a page with substantial prose. Two that the project has already annotated:

- `https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Overview` (English)
- any Romanian technical article, for the diacritic check in T6

1. Navigate to the page in a normal tab.
2. Open the VoX popup and click **Extract**.

**Expected:**
- The page title and URL shown in the popup match the tab.
- A parsing report appears, naming what the page offered — RDFa, JSON-LD,
  microdata, or none of them.
- A ranked list of term candidates appears, each with a score.
- Scores are between 0 and 1 and the list is ordered by them.

**What this is actually testing:** `activeTab` plus `scripting` means the content
script runs only on the tab you had open when you clicked, and only then. If
extraction returns nothing, check the service-worker console before suspecting the
NLP service — an injection failure and an empty extraction look identical in the popup.

## T5 — Review and save

1. Deselect a few candidates; use **Select all** / **Select none**.
2. Choose the collection from T3.
3. Adjust the minimum score and confirm the list filters.
4. Click **Save terms**.

**Expected:** the popup confirms how many terms were saved. Open the dashboard,
open that collection, and confirm the same terms are listed with their mention counts.

5. Click **Extract** and **Save terms** again on the same page without changing
   anything.

**Expected:** the collection does **not** double. Saving the same page twice adds
occurrences, not duplicate concepts; `SaveIdempotencyTests` covers this at the API, and
this step confirms the extension sends what those tests assume.

## T6 — Romanian, including diacritics

1. Repeat T4 and T5 on a Romanian page containing ș, ț, ă, î and â.
2. In the dashboard, set the content language to Romanian and look at the saved terms.

**Expected:** the diacritics are intact, in the dashboard and in a Turtle export
(`/api/v1/collections/{id}/export?format=turtle`). A term shown with `?` or `�` is a
real defect; the same characters rendered wrongly in a Windows console are not, which
is why this step says to look in the browser.

**Known gap:** search is diacritic-sensitive. Searching `stocare` will not match
`stocáre`-style variants, and this is a limitation rather than a bug to file.

## T6b — The strings P6.1 localized (new)

Before P6.1 the popup's status line and extraction report were hard-coded English even
with the panel set to Romanian. These are the ones to look at, because they are the
only strings a person sees that are built in code rather than marked in the markup.

1. With the popup in **Română**, press **Extrage din această pagină** on a real page.
2. While it works, the button must read **Se captează…** and then **Se analizează…**,
   never "Capturing…" or "Analysing page…".
3. When it finishes, the line under the page title must read, in Romanian:
   `toată pagina · limbă: ro` — or `selecție · limbă: ro` if you selected text first.
4. The parsing report below it must read in Romanian as well, for example
   `conținut din <article> · 37 element(e) eliminate · 82% din HTML păstrat ca text ·
   14 bloc(uri) · 96→31 după deduplicare`. Every number must be present; a sentence
   with a number missing means a placeholder was dropped in translation.
5. If the language detection is unsure, the extra note must read
   **detecție nesigură — alege limba mai sus și extrage din nou**.
6. Lower **Scor minim** to 0.99 and extract again. The empty state must read
   **Niciun termen găsit** with **Nimic nu a trecut de scorul minim. Coboară-l și
   încearcă din nou.**
7. Sign out and press **Extrage** with no account: **Autentifică-te pentru a începe**.

Any English string appearing in steps 2–7 is a regression; note which one.

## T7 — Failure behaviour

1. Stop the API: `docker compose stop core-api`.
2. Click **Extract**.

**Expected:** a readable message saying the API could not be reached, not a silent
failure and not a stack trace. The popup should stay usable.

3. `docker compose start core-api`, wait for health, and retry.

**Expected:** it recovers without reinstalling the extension or signing in again — the
token outlives the outage.

## T8 — The extension sees only what it should

1. Open a page on a site unrelated to anything you extracted.
2. Without clicking the VoX icon, check the Core API log:
   `docker compose logs --tail 50 core-api`.

**Expected:** nothing new. The extension has no content script registered to run on
page load; it reaches a page only through `activeTab`, which Chrome grants for one tab
at the moment you click the icon.

## Recording the result

A run of this procedure should be recorded in `docs/requirements-matrix.md` as the
evidence for the extension requirement, with the date, the Chrome version and which
steps passed. Until then the matrix records the extension as PARTIAL: built, statically
checked and exercised through its API surface, but not run in a browser.
