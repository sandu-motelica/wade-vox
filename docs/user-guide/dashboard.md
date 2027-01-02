# Using the VoX dashboard

The dashboard is where you review, edit, link and publish the vocabulary captured with the [browser extension](extension-installation.md).

VoX is deployed at <https://vox-wade.duckdns.org>. To use it, open that address and skip the next section.

## Start the services

1. Create the configuration file from the repository root (first time only):

   ```bash
   cp .env.example .env
   openssl rand -base64 48
   ```

2. Paste the generated value as `VOX_AUTH_SIGNING_KEY` in `.env`. The API uses this secret key to sign user sessions and does not start without a key.

3. Start the services. This also loads the initial data:

   ```bash
   docker compose up -d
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
3. **Create a collection.** Give it a title, in the language of the interface.
4. **Capture a page** with the browser extension, signed in with the same account.
5. **Open the collection** to review its terms.

**Delete** in the list of collections removes a collection with all its terms, and its public link stops working. It asks for confirmation and cannot be undone.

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

**Linked to** names the sources in which the term has a link. **Link** shows the links themselves.

**Labels in** sets the language of the displayed labels. If a term has no label in that language, another label is shown with a small language badge.

Each term has these actions:

- **Graph** opens the knowledge graph around the term.
- **Link** shows the entities the term is linked to, in Wikidata, DBpedia or another source, and changes them.
- **Relations** shows how the term relates to the other terms of the collection, and changes it.
- **Edit** changes the labels and the definition. Mentions and confirmed links are kept.
- **Delete** removes the term with its mentions and links. It asks for confirmation and cannot be undone.

## Link a term to a known entity

Click **Link**. **Linked to** shows the current links: the name and the description of each entity, its source, and when you added it. Links made before VoX kept the names show only the identifier.

Under **Suggestions**, VoX searches Wikidata and DBpedia and ranks the results. The score of each candidate combines four signals:

| Signal | Weight | Meaning |
|---|---:|---|
| Label match | 0.50 | How closely the name matches the term |
| Page context | 0.30 | How well the description fits the other terms in the collection |
| Both sources | 0.12 | Wikidata and DBpedia proposed the same entity |
| Described | 0.08 | The source provides a description |

The context helps with ambiguous terms. In a collection that also contains "compiler" and "bytecode", "Java" the programming language ranks above "Java" the island.

Then choose one of these:

- **Confirm** links the term to the entity. The term also receives the entity's name and description, if it does not have them yet.
- **Reject** records that the candidate is wrong. Rejected links are not exported, and the suggestion is not offered again for that term. **Restore**, under **Rejected suggestions**, brings it back.
- **Add an IRI by hand** links the term to an address that you enter yourself, when none of the candidates is right.

A term can have one link in each of Wikidata, DBpedia and Schema.org, and any number of links in other sources. Once a source has a link, it offers no more suggestions. To choose another entity, click **Unlink** first. This also removes the name and the description that came with the link, and the entity can be suggested again.

If a source does not answer, a yellow message says so, and the ranking uses the other source. Both are public services and are not always available.

## Relate terms to each other

Click **Relations** to see the terms that are more general, more specific or related. Under **Add a relation**, choose the kind, then find the other term by typing part of its name. **Remove** deletes a relation. VoX refuses a relation that contradicts the existing ones, for example two terms that are each more general than the other.

If the public taxonomy or Wikidata relates two terms of your collection, VoX offers the relation in the **Relation suggestions** tab above the term list, which shows how many are waiting, and in the **Relations** section of each term:

- **Accept** adds the relation. Both the suggestion and the accepted relation are marked with their source, **from the public taxonomy** or **from Wikidata**.
- **Reject** hides the suggestion permanently. You can still add the relation yourself.
- **Accept all** adds every suggestion in the list.

VoX recognizes a term in the taxonomy by its confirmed Wikidata link. A term without such a link is recognized by its name, and the suggestion is marked **matched by name**: check that the meaning is the same.

Suggestions from Wikidata appear only between terms that are both linked to Wikidata, never by name. Linking more terms therefore brings more suggestions, and after a new link the **Link** section says how many there are for the term. If Wikidata does not respond, the **Relations** section and the **Relation suggestions** tab say so, and the other suggestions still work.

## Explore the knowledge graph

The graph shows the concepts related to the selected term and the pages where it was found. Select a neighboring concept to move to it, and use the trail above the graph to go back.

Solid lines are relations that you added or accepted. Dashed lines were derived by a reasoning rule. **Show** limits the view to concepts or to derived relations.

## Derive new relations

The **Reasoning** tab shows how many relations can be derived from the existing ones, for example that a broader concept has a narrower one. **Materialize entailments** adds them. VoX updates them immediately after a change of relations and within a few minutes after other changes, or you can click **Run reasoning again**.

## Share or export a collection

Both are in the **Sharing and export** tab.

**To share:** collections are private by default. **Publish** makes the collection and all its concepts readable by anyone, without an account, and shows the **Public link**. **Copy link** copies it, and **Open the public page** opens what other people see. **Make private** withdraws the collection, and the link stops working.

The same link also gives the whole vocabulary as RDF, for use in other applications: choose a format next to **Open as**. Your account name, your activity, the pages where you found the terms and your other collections are not included.

**To export:** under **Download the complete vocabulary**, choose a format. This works for private collections too. The file is meant for you: it also contains the pages where you found the terms and your pseudonymous identifier.

| Format | File | Typical use |
|---|---|---|
| Turtle | `.ttl` | Easiest to read |
| JSON-LD | `.jsonld` | Web applications |
| RDF/XML | `.rdf` | Ontology editors and older tools |
| N-Triples | `.nt` | Loading large amounts of data, one statement per line |

All four contain the same data.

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
