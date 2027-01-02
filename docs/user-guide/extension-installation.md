# Installing and using the VoX extension

The extension extracts vocabulary from the page you are reading and saves the terms you choose. It is not in the Chrome Web Store, so you install it from a local folder. It needs Chrome 116 or later.

## 1. Start the services

Follow [Start the services](dashboard.md#start-the-services) in the dashboard guide. The extension uses the API at `http://127.0.0.1:8081`, the only address it is allowed to contact. For a deployed VoX, skip this step.

## 2. Build the extension

From the repository root:

```bash
bash scripts/build-extension.sh
```

The result is in `dist/extension`.

For a deployed VoX, pass its address to the build. The API and the dashboard share one domain. For the project's server, <https://vox-wade.duckdns.org>:

```bash
bash scripts/build-extension.sh --api-url=https://vox-wade.duckdns.org --dashboard-url=https://vox-wade.duckdns.org
```

## 3. Load it in Chrome

1. Open `chrome://extensions`.
2. Turn on **Developer mode**.
3. Click **Load unpacked** and select the `dist/extension` folder.
4. Pin VoX from the extensions menu, so that its icon stays visible.

The extension appears as **VoX - Web Vocabulary Extractor**. If its card has an **Errors** button, open it to see the cause.

## 4. Sign in and choose a collection

1. Click the VoX icon and open **Settings**.
2. Enter your identifier and password, then click **Sign in**, or **Create account** if you do not have an account. The dashboard and the extension use the same account.
3. Choose a collection, or enter a name under **New collection name** and click **Create**.
4. Click **Save settings**.

Your identifier is a pseudonym, not an email address. The extension keeps the session token but never your password. After 12 hours it asks you to sign in again.

The dot next to **Settings** is green when the API is available. **Interface language** switches the popup between English and Romanian. Term explanations are still in English.

## 5. Extract terms

1. Open an article in English or Romanian, for example:
   - <https://en.wikipedia.org/wiki/Knowledge_graph>
   - <https://ro.wikipedia.org/wiki/Limbaj_de_programare>
2. Click the VoX icon, then **Extract from this page**.
3. Review the list. Each term has a score between 0 and 1, the reason for it, and the sentences where the term appears.
4. Select the terms to keep and save them.

To use only part of a page, select the text before you open the popup.

**Min. score** hides terms below a given score, and **Language** overrides the detected language. Both apply to the next extraction.

Saving the same page again updates its terms and does not create duplicates. The saved terms appear in the [dashboard](dashboard.md).

## Privacy

The extension reads a page only after you click **Extract from this page**, and only in the current tab. The page is sent to the VoX API, and only the terms you choose are saved, with short quotations and the address of the page.

## Troubleshooting

| Problem | What to do |
|---|---|
| The dot next to **Settings** is red | Check that the API is running on `127.0.0.1:8081`, or that the extension was built for the address of your deployment |
| Not signed in, or Session expired | Sign in under **Settings** |
| Identifier already taken | Sign in instead of creating an account, or choose another identifier |
| A service is unavailable | The language service is still starting or has stopped. See `docker compose logs nlp` |
| The page is too large | The limit is 2,000,000 characters of HTML. Select part of the page |
| Nothing happens after a click | Open the service worker console from the extension card in `chrome://extensions` |
