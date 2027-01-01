# Recommendations and your profile

VoX suggests concepts that you have not worked with yet and explains each suggestion. Open **Recommendations** in the [dashboard](dashboard.md) to see them.

The suggestions come from a public taxonomy of 717 computer science concepts, in English and Romanian. The terms in your collections show VoX what interests you: a term that is also in the taxonomy brings suggestions related to it, and is not suggested itself. Terms from other domains have no effect. Other users' collections are never used.

## Set your interests

1. Open **Profile**.
2. Move the slider of each topic that interests you. A higher value has more influence, and zero removes the topic.
3. Choose the language for labels. If a concept has no label in that language, another label is shown with a **fallback** badge.
4. Click **Save preferences**.

## Act on a suggestion

Each suggestion has three buttons. After each action, a confirmation appears at the top of the window.

| Button | Effect |
|---|---|
| **Add to collection** | Opens the list of your collections. Choosing one saves the concept there, with its English and Romanian labels, relates it to the terms there that the taxonomy connects to it through a Wikidata link, and brings more related concepts |
| **More like this** | Brings more related concepts, with half the influence of a saved one, without saving it |
| **Not interested** | Hides the concept. Other suggestions are not affected |

The concept leaves the list in all three cases. A saved concept can be suggested again if you delete it from your collections; the other two choices are permanent.

## Read a score

Each score is between 0 and 1 and combines three signals:

| Signal | Weight | Meaning |
|---|---:|---|
| Content | 0.50 | Similarity to concepts you have saved or liked: how closely they are connected in the taxonomy |
| Profile | 0.30 | Match with your declared topics and language |
| Behavior | 0.20 | Match with your recent activity. The influence of an action halves every 30 days |

Expand **Why these numbers** to see the calculation, for example:

```
content    0.545 × 0.50 = 0.273
profile    0.250 × 0.30 = 0.075
behaviour  0.500 × 0.20 = 0.100
total                     0.448
```

If a signal has no data, its weight is shared among the others. A new account is therefore not penalized.

## New accounts

Without interests, activity or matching terms, VoX shows **Popular starting points**: the main concepts of each topic, starting with the best connected ones. Save terms, set an interest or choose **More like this** on a few concepts to make the list personal.

## Your data

Your profile contains only topics, a language and your actions in VoX, stored under a pseudonym. The recommendation service can read this data and your collections but cannot change them.

The [recommendation method](../architecture/recommendation-method.md) describes the algorithm in detail.
