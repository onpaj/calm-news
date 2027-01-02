# "More of this" and "less of this" — topic preferences learned from the reader

Date: 2027-01-01. Status: behaviour agreed with the owner in conversation on 2027-01-01; the items
under "Calls made while writing" are the author's and still need the owner's confirmation.

## Intent

Every reader's overview should adapt to what that reader cares about. Today the only personal
controls are set by hand in Settings: three thresholds and a weight per category. The owner wants the
reader to teach the overview while reading: swipe an event right, choose "see more of this" or "see
less of this", and the next overview leans a little that way for similar news.

"Similar" means the same topic, not the same category: less of a hockey transfer means less hockey,
not less sport.

## What exists today

- Triage gives every article 3–8 Czech keywords in base form, each of a kind: `topic`, `person`,
  `org` or `place`. They are stored lower-cased in `article_keywords` and are used only by the text
  search.
- `Thresholds.Accepts` shows an event when `significance × category weight ≥ MinSignificance`
  (5 by default). Category weights are 0–2, default 1, set in Settings. `ImportantFrom = 6.5` already
  marks the point from which an event is shown in spite of the negativity limit.
- `EventQuery.FindAsync` is the one place that lists events for the web, the e-mail digest and MCP;
  RSS repeats the digests.
- Two designs are approved and being built on their own branches: marking events as read (swipe
  left, a hand-written `SwipeLeft` component, a text button on every item) and category sections
  (top 3 events per category in the reader's order).

## Goals

- On the overview, swiping an event right reveals two actions: "Více takových" and "Méně takových".
  The same two actions are reachable with a button, for mouse and keyboard and for readers who
  cannot make the gesture.
- An action moves the reader's preference for the event's topics by one small step. Steps add up
  over several levels in both directions; there is no single large jump.
- "Less" raises the bar an event of that topic has to clear; "more" lowers it. The effect shows the
  next time the overview is loaded.
- Important news is shown whatever the reader's topic preferences are. The Czech team winning the
  world championship in hockey still appears for a reader who asked for less hockey; a third-league
  result does not.
- Every reader starts neutral: no topic preferences, all categories equal, as today.
- The reader can see what was learned and forget any of it in Settings.
- Preferences belong to the profile and are stored on the server, so they are the same on every
  device. They apply wherever the thresholds apply: the web, the e-mail digest, RSS and MCP.

## Non-goals

- No learning from anything but the two explicit actions: not from opening a detail, not from
  marking as read, not from reading time.
- Category weights stay a manual setting. The actions never change them.
- No choosing individual keywords in the swipe menu, and no adding topics by typing.
- No fading of preferences over time.
- No merging of differently worded keywords ("hokej" and "lední hokej" are two topics). If this
  proves too patchy in use, similarity by embeddings can be added later on top of the same stored
  preferences.
- No changes to triage, its prompt, or anything else that costs model calls.

## Anti-goals

- A reader who can no longer see a major event because of something they swiped weeks ago.
- A preference the reader cannot find or undo.
- One swipe visibly reshaping the overview.
- A swipe right that fights vertical scrolling, the swipe left for "read", or opens the detail.

## Approaches

1. **Keywords (chosen by the owner).** An action moves the level of each of the event's keywords in
   the reader's profile; an event is adjusted by the levels of the keywords it carries. Transparent
   (Settings can list "Méně: hokej"), cheap, no model calls. Weak point: keywords are free text from
   the model, so wording varies, and one story carries several keywords, so its neighbours are
   nudged too.
2. **Embeddings.** Store each swiped event's vector and adjust new events by how close they sit to
   past swipes. Independent of wording, but opaque to the reader, and the vectors were tuned for
   "same event", not "same topic", so the cut-off would have to be measured first.
3. **A fixed list of sub-topics assigned at triage.** Cleanest matching, but needs a new prompt,
   re-scoring and a taxonomy to maintain. Too heavy.

## Design

Everything below is the author's call unless it restates a goal.

### Levels and their effect

- A preference is a whole-number **level** per keyword, from −6 to +6. No row means 0.
- One action moves the level by 1 and stops at the limits.
- An event's **topic level** is `max(0, highest level) + min(0, lowest level)` over those of its
  keywords the reader has a preference for; 0 when there is none. It stays between −6 and +6.
  Keywords of every article in the event count, kinds `topic`, `person` and `org` only.
- The **topic factor** is `1 + 0.05 × topic level`, so 0.70–1.30. The ends equal today's category
  choices "Méně" (0.7) and "Více" (1.3); one step is 5 %.
- An event is shown when `significance × category weight × topic factor ≥ MinSignificance`, with
  the other conditions of `Thresholds.Accepts` unchanged.
- **Important events ignore a negative topic level:** when the event's own significance is at least
  `ImportantFrom` (6.5), a topic factor below 1 counts as 1. Category weights, including "Skrýt",
  still apply to it.

The owner changed this rule and the one under "Order" on 2027-01-01, after the final review: with the
average used before, "less" could raise an event and "more" could hide it, because an action also adds
the event's new keywords at ±1, and with important events ordered by `significance × topic factor`,
three lifted events of 6.5 could push an 8.0 out of its section and the e-mail.

With the default bar of 5: one "less" hides events of that topic below 5.3; six hide everything
below 6.5; six "more" bring in events from 3.9 up.

### Which keywords an action moves

The event's keywords of kind `topic`, `person` and `org`, the ones carried by the most articles
first (ties by character code, which only has to be stable), at most 6. Places are left out: "Česko" or "Praha" would reach far
beyond the story. These are the event's **topics**; the list API returns them with each event so
that the web can name what an action will change.

Only the strongest preference in each direction counts, so one learned keyword carries its full level
to every event that has it, unless a preference in the other direction offsets it. No action moves an
event's level against what the reader asked: new keywords at ±1 do not weaken a stronger preference,
and a keyword that returns to 0 makes no jump. Two consequences are accepted. An event's level also
counts preferences on its keywords outside those 6, learned from other events, so an action can leave
the level as it is. And where preferences in both directions meet, one action can move it by two.

### Order

Lists are ordered in two groups: important events (significance of 6.5 or more) first, then the
rest. Important events are ordered by significance alone, so topic levels never reorder them; the
rest by `significance × topic factor`. In both groups the latest event comes first among equals.
(Before this feature the whole list was ordered by significance alone.) Without the factor, "more"
could never lift a minor event into the 3 shown per category; without the two groups, a lifted minor
event could push an important one out of them.
Category weights keep deciding only what is shown, not the order, as today.

### Data

New table `topic_preferences`: `profile_id`, `keyword` (together the primary key), `level`,
`updated_at`. The profile foreign key cascades on delete. A row whose level returns to 0 is removed.
There is no link to articles: a preference outlives the events it was learned from, which retention
deletes.

It is a table rather than a field of `Thresholds` because an action changes single keywords from any
device at any moment, and saving Settings writes the whole `Thresholds` object and would overwrite
actions made since the page was loaded.

### Core

A pure piece in `CalmNews.Core/Profiles` that takes an event's keywords and the reader's levels and
returns the topic factor, and the rule above folded into the decision `Thresholds.Accepts` makes
today. `EventQuery` loads the keywords of the listed events in one extra query and the reader's
levels in another, and skips both when the reader has no preferences and the caller does not need
the topics.

### API

- `POST /api/events/{id}/preference` with `{ "direction": "more" | "less" }` → 200 with the topics
  changed and their new levels, `[{ "keyword": "hokej", "level": -2 }]`. 404 for an unknown event,
  400 for another direction. The change of each level is one atomic statement, so two devices acting
  at once both count.
- `GET /api/profile/topics` → every preference of the profile, `[{ keyword, level }]`.
- `DELETE /api/profile/topics` with the keyword as a query parameter → 204, also when there was
  none. Without the parameter it forgets all of them.
- `GET /api/events`: every item gains `topics`, the list of keywords an action would move.
- MCP tools and RSS get no new operations; they only see the effect.

### Web — overview

Touch: dragging an item right past the same distance as the read swipe and releasing leaves a strip
open on the left with the two actions. Tapping outside, or dragging back, closes it. Unlike the read
swipe, releasing does nothing by itself; the reader must tap an action.

```
┌──────────────┬───────────────────────────────────────
│ Více         │ ◐  Sparta podepsala útočníka z NHL
│ takových     │    Klub oznámil dvouletou smlouvu …
│──────────────│    Vyvíjí se · 3 zdroje
│ Méně         │
│ takových     │
└──────────────┴───────────────────────────────────────
```

Without touch: each item has a text button "Více nebo méně takových" beside the "Přečteno" button of
the read-events design. It opens the same two actions in place.

After an action the strip closes and the item shows one line in place of the buttons, for example
"Příště méně: hokej, sparta praha, přestup. [Zpět]". "Zpět" sends the opposite action; at the ends of the scale this does not restore a keyword
exactly (one already at −6 ends at −5), which is accepted. The list
itself does not change until the next load, and the line is still there when the reader returns to it
from the detail of an event. If the server refuses, the line says so and nothing is
claimed.

An event with no topics offers neither the swipe nor the button.

The gesture extends the swipe component of the read-events design to the second direction, with the
same rules: touch and pen only, vertical scrolling untouched, a drag never opens the detail.

### Web — Settings

A new section "Co se přehled naučil" after "Kategorie", with the usual help button. Two lists,
"Více" and "Méně", strongest first, then by the Czech alphabet; each row shows the keyword, its level as small marks (●●●○○○),
and a "Zapomenout" button. Under them "Zapomenout vše" with a confirmation step like "Smazat
nastavení". The section acts at once and is not part of "Uložit nastavení". When nothing has been
learned, one sentence explains how to teach the overview.

### Tests

Unit: the topic level (preferences in both directions, in one, no match), no action moving it
against the reader, the topic factor and its limits, the important-event rule, the order.
Integration: the action endpoint (levels move, limits hold, concurrent actions both count, unknown
event and direction), the list (hidden after enough "less", shown after enough "more", important
event stays, "less" on an event with new keywords does not raise it, lifted important events do not
overtake a more important one, places ignored, `topics` present), the digest respects preferences,
forgetting one and all, deleting a profile removes its preferences. Web: the actions through the
button and through the swipe, the confirmation line and "Zpět", the failure message, the Settings
section. The Playwright reader flow gains one "less" action.

## Calls made while writing

- Six levels each way at 5 % a step, ending where the category choices "Méně" and "Více" are.
- 6.5 (`ImportantFrom`) is the line for "important news is still shown".
- Places never become topics.
- An action moves at most 6 keywords of the event.
- The order of lists does not follow the category weight. Important events stay ahead of the rest,
  by significance alone (the owner's decision); the rest follow the topic factor.
- The two accepted consequences of the topic level (see "Which keywords an action moves"). The rule
  itself is the owner's decision.
- "Zpět" is the opposite action, not an exact restore.
- The action does not mark the event as read and does not remove it from the list.
- A confirmation line with "Zpět" after each action, although the read-events design has no undo:
  here nothing else on the page shows that the action was taken.
- Text search results are adjusted like any other list.
- The number of preferences per profile is not capped.

## Constraints

- The core rule, the stored levels with their endpoints and the Settings section can be built on
  `main` as it is. The changes to lists and to the overview are built after both the read-events and
  the category-sections branches are merged to `main`; they reuse the swipe component and the
  per-item button row of the first and the sections of the second.
- No new npm or NuGet packages. Texts shown to readers are Czech; everything else is English.

## Left to the builder

- Names of the new types, constants and methods, and whether `EventFilter` carries the reader's
  levels or `EventQuery` loads them by profile.
- The exact look of the strip, the level marks and the confirmation line, within the existing
  palette and the `prefers-reduced-motion` rule.
- The Czech wording of the help text for the new Settings section and of the error messages, in the
  tone of the existing ones.
