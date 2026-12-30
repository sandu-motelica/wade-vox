# Manual test of the browser extension

This procedure checks the extension installed in Chrome. **It has not been run yet.**

`tests/integration/check_extension.py` already checks the extension files, and `tests/integration/e2e_journeys.py` checks the API calls. This procedure covers the rest: installation, reading a real page, and communication between the parts of the extension.

## Preparation

1. Start the services and build the extension:

   ```bash
   docker compose up -d
   curl -s http://127.0.0.1:8081/health    # expect "status":"healthy"
   bash scripts/build-extension.sh
   ```

2. Install `dist/extension` as described in the [installation guide](user-guide/extension-installation.md#3-load-it-in-chrome).
3. Start the dashboard, as described in the [dashboard guide](user-guide/dashboard.md), to check the saved terms.

**Expected:** the extension card shows no **Errors** button.

## T1. Popup and language

1. Click the VoX icon on an ordinary web page and open **Settings**.
2. Check that the API address is `http://127.0.0.1:8081`.
3. Change **Interface language** to **Română**.
4. Close the popup and open it again.

**Expected:** the labels and buttons change to Romanian immediately, and the choice is kept.

## T2. Account

1. Enter an identifier without `@` and a password of at least 12 characters, then click **Create account**.
2. Click **Sign out**, then sign in with the same details.
3. Open the service worker console from the extension card and run `chrome.storage.local.get(console.log)`.
4. Sign out and try a wrong password 11 times.

**Expected:**

- Creating the account and signing in both succeed.
- The stored data contains an access token but no password.
- After 10 failed attempts, the popup reports that there were too many attempts instead of a wrong password.

Use a separate identifier for step 4, because that identifier stays blocked for up to 5 minutes.

## T3. Collection

1. Enter a name under **New collection name** and click **Create**.
2. Open the dashboard with the same account.

**Expected:** the new collection is selected in the popup and appears in the dashboard. The popup lists collections by identifier, not by title.

## T4. Extraction in English

1. Open <https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Overview>.
2. Open the popup and click **Extract from this page**.
3. Expand the contexts of one term.
4. Set **Min. score** to a higher value and extract again.

**Expected:**

- The popup shows the page title, the detected language and a summary of what was kept from the page.
- Terms are listed with scores between 0 and 1, highest first.
- The contexts are sentences from the page, with the term highlighted.
- With the higher minimum score, fewer terms are listed.

## T5. Selection

1. Select a paragraph on the page, open the popup and extract.

**Expected:** the summary says `selection` instead of `whole page`, and the terms come only from that paragraph.

## T6. Saving

1. Use **Clear**, then select a few terms and save them.
2. Open the collection in the dashboard.
3. Extract the same page again and save the same terms.

**Expected:** the popup reports how many terms were saved, the dashboard lists them, and saving again creates no duplicates.

## T7. Romanian

1. Set the popup to Romanian and extract terms from <https://ro.wikipedia.org/wiki/Limbaj_de_programare>.
2. Save the terms and find them in the dashboard.
3. Set **Scor minim** to 1 and extract again.

**Expected:**

- The detected language is `ro`, and `ă`, `â`, `î`, `ș` and `ț` are displayed correctly in the popup and in the dashboard.
- The extraction summary is in Romanian and contains no empty places where a number should be.
- If no term reaches the minimum score, the popup says **Niciun termen găsit**.

**Known gap:** some messages are still only in English, including API errors, **Signed in as**, **Save N terms** and the selection counter.

## T8. API unavailable

1. Run `docker compose stop core-api` and click **Extract from this page**.
2. Run `docker compose start core-api`, wait until the API is healthy, and extract again.

**Expected:** the popup first reports **Cannot reach the VoX API**, then works again without a new sign-in.

## T9. No access without a click

1. Open several pages without clicking the VoX icon.
2. Run `docker compose logs --since 2m core-api`.

**Expected:** the log contains no extraction requests. The extension reads a page only after a click.

## Recording the result

Add the result here, then update V01 in [requirements.md](requirements.md).

| Date | Chrome version | Tester | Passed | Failed |
|---|---|---|---|---|
| | | | | |
