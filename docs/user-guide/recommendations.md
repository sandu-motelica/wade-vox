# Recommendations and your profile

VoX suggests concepts you have not seen yet, and tells you why it suggested each one.
This page explains what it uses, what it does with your feedback, and how to read a
score.

## Getting recommendations

Sign in to the dashboard and open **Recommendations**. You will get results
immediately, even on your first visit — see *Starting from nothing* below.

Three things shape what you see:

1. **What is in the pool.** Your own collections, plus a shared public taxonomy of
   twenty well-known web and data concepts. You never see another user's collection,
   and they never see yours.
2. **What you declare** under **Profile**.
3. **What you do** — saving, liking, dismissing, accepting a mapping.

## Setting your interests

Open **Profile**. Each topic has a slider from "not interested" to 1.0.

The weight matters. It is not a checkbox: a topic at 0.9 outranks one at 0.3, which
is how you say that you are *mildly* curious about something without having it crowd
out what you actually care about. Dragging a slider back to zero removes the topic.

The language setting picks which labels you see. Only one language can be set, because
the underlying model allows one. Where a concept has no label in your language, you
get another one with a **fallback** badge — marked rather than silently substituted,
since an English label shown under a Romanian setting would otherwise look like a
translation that does not exist.

Preferences are stored as RDF in a graph of your own. They contain topics and a
language, and no personal data.

## Giving feedback

Each recommendation has three buttons:

| Button | What it records | Effect |
|---|---|---|
| **Useful** | a like | Strong positive signal. The concept itself stops being offered. |
| **Not for me** | a dismissal | The concept is **removed** from future recommendations, not merely ranked lower. |
| **Mark as seen** | a view | Weak positive signal. |

Two things are worth knowing:

**Anything you act on stops being recommended.** That includes things you liked. A
recommendation is meant to be something new; a concept you have already judged is not
new, however much you liked it. Your judgement still counts — it shapes what else you
are shown.

**A dismissal is kept, not deleted.** It is stored so the system can keep *not*
offering that concept. Nothing you dismiss comes back next week.

## Reading a score

A score is between 0 and 1, and it is always the sum of its parts. Expand
**Why these numbers** to see them:

```
content    0.545 × weight 0.50 = 0.273
  Shares 1 semantic feature(s) with concepts you have engaged with.
profile    0.250 × weight 0.30 = 0.075
  Outside the topics you declared; labelled in en.
behaviour  0.500 × weight 0.20 = 0.100
  100% of your recorded activity involves one of its features.
                                 ───────
                                   0.448
```

The three signals:

- **content** — how similar the concept is to things you have engaged with, measured
  over shared semantic structure: concept scheme, `skos:broader`/`narrower`/`related`
  neighbours, and confirmed Wikidata or DBpedia identifiers.
- **profile** — how well it matches the interests you declared, and whether it has a
  label in your language.
- **behaviour** — how much of your recent activity involves the same structure. Older
  activity counts for less; one interaction is worth half as much after 30 days.

If a signal has nothing to go on, its weight is **removed** and the others are rescaled
rather than it being counted as a zero. That is why a brand-new user's scores are not
all crushed toward zero: they are not being penalised for being new. The weights that
were actually applied are the ones shown.

The banner above the list says which signals were combined, so a cold-start list is
never dressed up as a personal one.

## Starting from nothing

A new account has declared nothing and done nothing. Rather than show an empty screen,
VoX ranks by how widely attested each concept is in the pool, and says so:

> **Popular starting points** — cold-start: ranked by how widely attested each concept is

Every personalised signal is shown with weight 0, so the screen is not pretending.
Set an interest, or like or dismiss a few concepts, and the ranking becomes personal
on the next load.

## Why two concepts are never offered twice

If two concepts carry the same confirmed `skos:exactMatch` target, they refer to the
same entity, and only the higher-scoring one is shown. Merely sharing a topic or a
neighbour does not merge anything — two concepts in the same scheme are two concepts.

## What the system does not know about you

The profile holds topics and a language. No email address, no name, no telephone
number: the SHACL shapes refuse those outright on a person, and an identifier
containing `@` is rejected at registration.

The recommendation service is read-only. It can rank from your data; it cannot change
it. Everything that writes goes through the Core API.

## How it ranks, in detail

The method, the weights, the paper it adapts (arXiv:1203.0332) and every place it
diverges from that paper are set out in
[`docs/architecture/recommendation-method.md`](../architecture/recommendation-method.md).

The live parameters are public at `GET /api/v1/recommendations/method`, so you can
check any score against the weights that produced it without an account.
