# Using the VoX dashboard

The dashboard is where you review, edit, link and publish the vocabulary captured with the [browser extension](extension-installation.md).

## Start the services

1. Create the configuration file from the repository root (first time only):

   ```bash
   cp .env.example .env
   openssl rand -base64 48
   ```

2. Paste the generated value as `VOX_AUTH_SIGNING_KEY` in `.env`. The API uses this secret key to sign user sessions and does not start without a key.

3. Start the services and load the initial data:

   ```bash
   docker compose up -d
   bash scripts/load-semantic-assets.sh
   curl http://127.0.0.1:8081/health
   ```

   Continue when the response contains `"status":"healthy"`. The first start takes longer, because the language models must load.

4. Start the dashboard:

   ```bash
   cd apps/web
   npm install
   npm run dev
   ```

5. Open <http://127.0.0.1:5173>.

## First steps

1. **Choose the interface language.** The switch between English and Romanian is on the sign-in screen and in the page header.
2. **Create an account.** Use a pseudonym, not an email address, and a password of at least 12 characters. A lost password cannot be recovered.
3. **Create a collection.** Give it a title in English and in Romanian.
4. **Capture a page** with the browser extension, signed in with the same account.
5. **Open the collection** to review its terms.

## Work with terms

**Search** looks through the labels in both languages. It ignores capital letters and diacritics, so `baza` finds `bază`.

**Show** filters the terms:

| Filter | Shows |
|---|---|
| All terms | Every term |
| Not linked | Terms without a confirmed or manually entered link |
| Linked | Terms with a confirmed or manually entered link |
| Confirmed | Terms for which you accepted a suggestion |
| Rejected candidate | Terms for which you rejected a suggestion |

**Labels in** sets the language of the displayed labels. If a term has no label in that language, another label is shown with a small language badge.

Each term has these actions:

- **Graph** opens the knowledge graph around the term.
- **Link** connects the term to an entity in Wikidata, DBpedia or another source.
- **Edit** changes the labels and the definition. Mentions and confirmed links are kept.
- **Delete** removes the term with its mentions and links. It asks for confirmation and cannot be undone.

## Link a term to a known entity

Click **Link**. VoX searches Wikidata and DBpedia and ranks the results. The score of each candidate combines four signals:

| Signal | Weight | Meaning |
|---|---:|---|
| Label match | 0.50 | How closely the name matches the term |
| Page context | 0.30 | How well the description fits the other terms in the collection |
| Both sources | 0.12 | Wikidata and DBpedia proposed the same entity |
| Described | 0.08 | The source provides a description |

The context helps with ambiguous terms. In a collection that also contains "compiler" and "bytecode", "Java" the programming language ranks above "Java" the island.

Then choose one of these:

- **Confirm** links the term to the entity.
- **Reject** records that the candidate is wrong. Rejected links are not exported, and the suggestion is not offered again for that term.
- **Use this IRI** links the term to an address that you enter yourself, when none of the candidates is right.

A new decision about the same term and entity replaces the previous one.

If a source does not answer, a yellow message says so, and the ranking uses the other source. This happens most often with DBpedia, whose public service is not always available.

## Explore the knowledge graph

The graph shows the concepts related to the selected term and the pages where it was found. Select a neighboring concept to move to it, and use the trail above the graph to go back.

Solid lines are relations stated by a person. Dashed lines were derived by a reasoning rule. **Show** limits the view to concepts or to derived relations.

## Derive new relations

The **Reasoning** panel shows how many relations can be derived from the existing ones, for example that a broader concept has a narrower one. **Materialize entailments** adds them. After a change in the collection, VoX updates them automatically within a few minutes, or you can click **Run reasoning again**.

## Share a collection

Collections are private by default. In the **Sharing** panel, **Publish** makes the collection and all its concepts readable by anyone, without an account. **Make private** withdraws them.

The dashboard does not show the public address yet. In a local installation it is:

```
http://127.0.0.1:8081/id/<collection identifier>
```

The identifier is shown under the collection title. The page is also available as RDF, for example by adding `?format=turtle`. Your account name, your activity and your other collections are not included.

## Sign out

Closing the tab ends the session, and **Sign out** ends it immediately. A session lasts at most 12 hours.

## Troubleshooting

| Problem | What to check |
|---|---|
| The API could not be reached | Run `docker compose up -d` and check that the API uses port 8081 |
| The API stops at startup | `VOX_AUTH_SIGNING_KEY` is missing or shorter than 32 bytes. See `docker compose logs core-api` |
| Sign-in fails | The message is the same for a wrong password and for an unknown identifier |
| Too many failed attempts | Wait for the time shown, at most 5 minutes |
| A collection is missing | It belongs to another account |
| A collection has no terms | Capture a page into it with the extension |
| Suggestions take about 8 seconds | An external source is slow. The other results are shown after this limit |
