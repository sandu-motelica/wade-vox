# Installing the VoX extension for manual validation

The extension is not published to the Chrome Web Store. It is loaded unpacked, which
is the normal way to run an extension under development.

Automation cannot do this step: `chrome://extensions` is closed to extension and
DevTools automation, by design — an extension that could install extensions would be a
privilege-escalation path. So this page exists to be followed by hand, and ends with a
checklist of what a working install actually looks like.

Verified against Chrome 159 on Windows. The manifest declares
`"minimum_chrome_version": "116"`.

## 1. Start the backend

The extension talks to the Core API on `http://127.0.0.1:8081`, which is the only host
it is permitted to contact.

```bash
cd wade-vox
cp .env.example .env            # first time only
docker compose up -d
curl -s http://127.0.0.1:8081/health
```

Expected: `"status":"healthy"`, with `tripleStore.reachable` and `nlp.reachable` both
true and `nlp.languages` listing `["en","ro"]`. If `nlp` is unreachable the extension
still loads, but extraction returns `503` — the models take ~40 s to load on first
start, so give it a moment before concluding anything is wrong.

## 2. Build the unpacked extension

```bash
bash scripts/build-extension.sh
```

This writes `dist/extension/` (10 files, ~51 KB).

**Do not load `apps/extension/` directly.** It contains `dev/`, a preview harness with
~580 KB of captured pages used for screenshots. Chrome would load it, but the packaged
extension would be eleven times larger than it needs to be and would ship test
fixtures to users.

## 3. Load it in Chrome

1. Open `chrome://extensions`.
2. Turn on **Developer mode** (top right).
3. Click **Load unpacked**.
4. Select the `dist/extension` folder — the folder itself, not a file inside it.

The card should appear as **VoX — Web Vocabulary Extractor 0.2.0** with no "Errors"
button. If an "Errors" button is shown, open it: a missing file or a manifest typo is
reported there and nowhere else.

5. Pin it: click the puzzle-piece icon in the toolbar, then the pin next to VoX.

## 4. Sign in

Click the VoX icon, then **Settings**. Enter an identifier and password and press
**Sign in**, or **Create account** if you do not have one yet. If you already made an
account in the dashboard, use the same one — it is the same API and the same
collections.

Your identifier is a **pseudonym, not an email address**. The API refuses any
identifier containing `@`, because an email is personal data and this project keeps
personal data out of the graph entirely. Pick a handle, not a name.

The extension stores the token the API issues and **never stores your password**.
Tokens expire after 12 hours by default; when yours does, the popup says so and asks
you to sign in again rather than failing a save halfway through.

> Through P2 the extension sent the identifier in a header that the server believed on
> sight. That separated users but proved nothing about who they were. Since P3 the
> server issues a signed token after checking a password, so an identifier cannot be
> claimed by typing it.

The dot beside **Settings** turns green once the API answers. It checks `/health`,
which needs no sign-in — a health check that required a credential could not be used
by whatever restarts the service.

## 5. Validate it works

Open a content-heavy article in either language, for example:

- <https://en.wikipedia.org/wiki/Knowledge_graph>
- <https://ro.wikipedia.org/wiki/Limbaj_de_programare>

Click the VoX icon, then **Extract from this page**.

### What a correct run looks like

| Check | Expected |
|---|---|
| Language | Detected automatically; `ro` on the Romanian page even though it is not declared per-paragraph |
| Parsing line | Something like `content from <main> · 90 element(s) removed · 2.34% of the HTML kept as text` |
| Terms | Multi-word phrases present (`limbaj de programare`, `knowledge graph`), not only single words |
| Scores | Between 0 and 1, highest first, each with a plain-language reason |
| Contexts | Expanding a term shows real sentences from the page with the term highlighted |
| Diacritics | `limbaj mașină` renders with `ș`, not `s` or a mojibake box |
| Navigation | No menu items, cookie-banner text, "Jump to content", or footer text among the terms |

### Extracting part of a page

Select a few paragraphs first, then open the popup. The button changes to reflect that
a selection exists, and the result header says `selection` rather than `whole page`.

### Saving

Tick the terms worth keeping and press **Save N terms**. The result says how many
triples were written. Saving the same page twice is deliberately safe: it replaces what
that page contributed rather than duplicating it.

Confirm the terms really reached the triple store:

```bash
curl -s "http://127.0.0.1:8081/api/v1/collections" -H "X-Vox-User: student-01"
curl -s "http://127.0.0.1:8081/api/v1/collections/<id>/terms" -H "X-Vox-User: student-01"
```

## 6. If something fails

| Symptom | Cause |
|---|---|
| Red dot beside Settings | API not running, or not on `127.0.0.1:8081`. The extension may only contact that host |
| "Not signed in" | Press Sign in under Settings |
| "Session expired" | Your token is over 12 hours old; sign in again |
| "Identifier already taken" | That pseudonym has an account — sign in instead of creating one |
| `503` on extract | NLP service still loading its models, or down. `docker compose logs nlp` |
| `400` with a character count | The page is over the 2,000,000-character capture limit. Select part of it instead |
| Terms full of menu text | The page puts its article in an unusual container. Worth reporting — the parser's selector list is in `HtmlDocumentParser.ContentSelectors` |
| Nothing happens on click | Open the service worker console from the extension card on `chrome://extensions` |

## What this install does *not* grant

The extension requests `activeTab`, `scripting` and `storage`, and one host permission
for the local API.

`activeTab` is granted by your click, for that tab, at that moment — it is not standing
access to the sites you visit. There is no content script that runs automatically; the
capture script is injected only when you press the button. Nothing is sent anywhere
except to `127.0.0.1:8081`.
