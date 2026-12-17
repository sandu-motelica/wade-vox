# Running the VoX dashboard

The dashboard is where you review, edit and link the vocabulary the browser extension
captures. It is a React + TypeScript application built with Vite, in `apps/web/`.

## Before you start

The backend has to be running, because the dashboard stores nothing of its own:

```bash
cd <repo root>
cp .env.example .env            # first time only
```

Then set a signing key in `.env`. **There is no default and the API will refuse to
start without one** — a default signing key committed to a repository would let anyone
who has read it mint a token for any account, which is worse than having no
authentication at all, because it looks like security.

```bash
openssl rand -base64 48          # paste the result as VOX_AUTH_SIGNING_KEY
docker compose up -d
curl http://127.0.0.1:8081/health
```

Wait for `"status":"healthy"`. The NLP container loads two spaCy models and takes
about 40 seconds on a cold start; until then health reports it as unreachable, which
is correct rather than alarming.

## Starting the dashboard

```bash
cd apps/web
npm install                      # first time only
npm run dev
```

Open <http://127.0.0.1:5173>.

The dev server proxies `/api` to `http://127.0.0.1:8081`, so the browser sees a single
origin. That is not only convenience: with a same-origin API the token never has to
survive a cross-origin preflight, and a CORS misconfiguration cannot quietly become
the thing that makes the dashboard work. Point it elsewhere with `VOX_API_URL`:

```bash
VOX_API_URL=http://127.0.0.1:9000 npm run dev
```

For a production build:

```bash
npm run build                    # type-checks, then writes dist/
npm run preview
```

## First run

1. **Create an account.** Choose an identifier and a password of at least 12
   characters.

   Your identifier is a **pseudonym, not an email address**. The API refuses one
   containing `@` outright rather than storing it, because an address is personal data
   and VoX keeps none. The identifier is hashed into an opaque IRI before anything is
   written, so it never appears in the RDF graph itself.

   The password is hashed with PBKDF2-HMAC-SHA256 and cannot be recovered, only reset.
   Nothing in VoX will ever email it to you, because VoX has no address to email.

2. **Create a collection.** It needs a title in both English and Romanian: a
   collection becomes a `skos:ConceptScheme`, and the model requires a label in each
   language.

3. **Capture a page.** Collections start empty. Use the browser extension — see
   [extension-installation.md](extension-installation.md) — to capture a page into the
   collection you just made. Sign in to the extension with the same account.

4. **Come back and review.** The terms appear in the dashboard, with the number of
   times each was mentioned.

## The terms screen

**Search** matches every label a term carries, not only the one on screen, so
searching in Romanian finds a term whose displayed label fell back to English.

> **Known limitation.** Matching folds case but not diacritics, because SPARQL 1.1 has
> no normalization function. Typing `baza` will not find `bază`. Type the diacritics,
> or search a distinctive fragment that has none.

**Show** filters by linking state:

| Filter | Means |
|---|---|
| All terms | no filter |
| Not linked | no confirmed or manual mapping |
| Linked | confirmed **or** manually entered |
| Confirmed | you accepted a proposed candidate |
| Rejected candidate | you refused one — the term is still unlinked |

**Labels in** switches the display language. A term with no label in the chosen
language is shown with the language it *does* have, marked with a small badge. That is
deliberate: you are never shown a label in a language you did not ask for without
being told.

**Edit** replaces a term's labels. Both language fields are shown at once, because the
usual reason to open this form is that a term has an English label and no Romanian one
— exactly the field a one-language form would hide. Its mentions and any confirmed
mapping are kept.

**Delete** removes the term together with its occurrences and mappings. It asks first,
inline, and cannot be undone.

## Linking a term to Wikidata or DBpedia

Press **Link**. VoX asks both knowledge bases at once and ranks what comes back.

The ranking is **context-aware**: candidates are scored partly on how much their
description shares with the rest of this collection's vocabulary. On label alone,
"Java" the island and "Java" the programming language are both exact matches; in a
collection that also contains "compiler" and "bytecode", only one of them agrees with
the page.

Every candidate shows its score broken into the signals that produced it:

| Signal | Weight | What it measures |
|---|---:|---|
| label match | 0.50 | how closely the source matched the term to its label |
| page context | 0.30 | agreement with the other terms in this collection |
| both sources | 0.12 | Wikidata and DBpedia proposed the same entity |
| described | 0.08 | the source gives a description at all |

The bars show each signal's **contribution** — value × weight — on one shared scale,
so a signal that scored well under a small weight does not look like the one that
carried the candidate.

Then decide:

- **Confirm** — the term is linked. The source's label and description are stored with
  it, so a Romanian reader gets the Romanian label the knowledge base knows. The term
  also gets `skos:exactMatch`, so a plain SKOS consumer that knows nothing about VoX
  still sees the alignment.
- **Reject** — recorded, not forgotten. A rejection is **stored** so the same wrong
  candidate is not proposed to you again. Rejected mappings never appear in an export.
- **Use this IRI** — enter the correct entity yourself. A hand-entered mapping is
  recorded as *manual*, carries no machine confidence (there is none behind something
  a person typed), and exports with your decision attached.

Deciding again about the same term and target replaces the earlier decision rather
than sitting beside it.

### When a knowledge base is unavailable

You will sometimes see a yellow banner saying a source did not answer. DBpedia's
public endpoint in particular is often up but slow.

This is reported rather than hidden, and the ranking is still shown from whichever
source did answer. **"No candidates" and "no answer" are different statements**, and a
tool that showed them the same way would be telling you something false about the
world. The whole ranking is bounded by an 8-second budget, configurable with
`Vox__External__RankingBudgetSeconds`.

## Signing out

Your token is held in `sessionStorage`, so closing the tab ends the session. **Sign
out** clears it immediately. Tokens expire after 12 hours by default
(`VOX_AUTH_TOKEN_LIFETIME_MINUTES`); when one does, the dashboard returns you to the
sign-in form rather than letting a screen fail mysteriously.

## If something does not work

| Symptom | Likely cause |
|---|---|
| "The API could not be reached" on sign-in | `docker compose up -d` not run, or the API is on another port |
| The API container exits at startup | `VOX_AUTH_SIGNING_KEY` is unset or under 32 bytes — check `docker compose logs core-api` |
| Sign-in fails for an identifier you are sure of | a wrong password and an unknown identifier give the same answer on purpose, so this tells you nothing — try registering it |
| A collection you created is not listed | you are signed in as a different account; collections are visible only to their owner |
| Your collection shows no terms | the extension has not captured a page into it yet |
| Candidate review hangs for ~8 seconds | an external knowledge base is slow; the budget expires and the ranking is shown without it |
