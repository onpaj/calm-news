# Scores and keywords in the event detail — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01. The owner chose the placement (scores to the
right of the verification label, keywords in a row below) and asked for pictograms. The rest are the
author's calls.

## Intent

The detail should show how an event was scored and which keywords it was given. Assumed reason, not
confirmed by the owner: to see at a glance why an event was picked and what it is about.

## Goals

- Significance, sensationalism and negativity, each with a pictogram, its value and a short word.
- All keywords of the event, each with a pictogram of its kind: topic, person, organisation, place.

## Non-goals

- Nothing new in the overview, the e-mail or RSS.
- Keywords are not links and do not filter anything.
- No change of the prompt, the scoring or the database, and no new model calls.

## Anti-goal

- A dashboard. The headline and the summary stay the most prominent things on the page.

## Approaches

- **A. Scores beside the verification label, keywords in a row below. Chosen by the owner.** Everything is
  visible at once; costs a line or two above the summary.
- **B. Both beside the label, keywords folded.** The most compact, but keywords need a tap every time.
- **C. Scores beside the label, keywords at the end.** The calmest top, but keywords are far from the headline.

## Design

```
○  Neověřeno · 1 zdroj                 ◆ 6,2     ◖ 3      ☁ 5
   Událost zatím neprošla ověřením.    význam   senzace  negativita

(person) Donald Trump  (org) DSA  (place) USA  (topic) komunismus
```

**Scores.** Values are on the existing 0–10 scale, in Czech format with at most one decimal. Words:
`význam`, `senzace`, `negativita`. Screen readers get the full meaning, such as "Významnost 6,2 z 10".
No colour coding: a high number is not a warning. On a narrow screen the scores move to their own line
below the label.

**Keywords.** Small wrapping labels. The kind is also available to screen readers. An event without
keywords has no row.

**Pictograms.** Inline SVG line icons in the style of the moon, in the current text colour. No icon
library and no emoji.

**Merging.** One pure function in Core takes the keywords of the event's articles. It ignores blank ones,
trims, and joins those that differ only in letter case. The most shared come first; ties keep the order in
which the articles and the model gave them. Each keeps its most frequent spelling and kind, the earliest
on a tie. Different words for the same thing stay separate.

**API.** `EventDetailDto` gets `keywords`, a list of `{ text, kind }`. They are read from the stored article
scores, because `article_keywords` holds them in lower case. The three scores are already sent; the web
only needs their types. MCP `GetEvent` uses the same DTO, so it returns the keywords too.

**Photos.** The planned event photo goes below the keywords and above the summary.

**Tests.** Unit tests for merging; an integration test that the detail returns merged keywords in their
original spelling; web tests for the scores, the keywords and an event without keywords.

## Left to the builder

- The exact icons, sizes and spacing within the existing style.
