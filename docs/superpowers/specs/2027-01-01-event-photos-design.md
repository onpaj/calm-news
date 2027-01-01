# Photos from the sources — design

Date: 2027-01-01. Status: approved by the owner on 2027-01-01. The owner chose the placement (small
thumbnails in the overview, a larger photo in the detail) and approach A. The items under "Calls made
while writing" are the author's.

## Intent

The digest is a wall of text. Photos that the sources already publish with their articles should make
it easier on the eye, without giving up the calm tone.

## What exists today

- `FeedParser` ignores pictures. On 2027-01-01, 15 of the 16 feeds had one with every item and Respekt
  with about half. All the addresses seen were https.
- Feeds carry them as `enclosure`, `media:content`, `media:thumbnail`, an `image` element
  (Seznam Zprávy, Novinky.cz, Deník N), or an `<img>` inside the description (E15).
- Widths differ: iROZHLAS 160 px, BBC 240 px, most others 330–700 px, a few over 1000 px.
- The content security policy allows pictures only from our own server.

## Goals

- An event in the overview has a small thumbnail on the right, in search results too.
- The detail has one larger photo between the verification label and the summary.
- Every photo names its source. In the detail the credit links to the article it came from.
- An event without a photo, or whose photo does not load, looks as it does today.

## Non-goals

- No photos in the e-mail digest or RSS.
- No copies, resizing or proxying of photos on our server.
- No scraping of article pages for photos, and no generated or stock pictures.
- No judging of photos by a model. No setting to switch photos off.

## Anti-goals

- Photos that outweigh the headlines, or text that jumps when a photo loads or fails.
- A small photo stretched until it is blurry.

## Approaches

- **A. The browser loads the photo from the publisher; we store its address. Chosen by the owner.**
  The smallest change, and we keep no copies. Publishers' servers see the reader's IP address, and
  a photo disappears when the publisher removes it.
- **B. Our server relays the photo with a short cache.** Hides readers from publishers and keeps the
  policy strict, but needs more code and traffic, and we would be serving the photo.
- **C. Download, resize and store.** Rejected: permanent copies, an image library and cleanup, for
  files that are already small.

## Design

**Feed.** `Article` gets an optional `ImageUrl`. The parser reads the forms listed above, resolves
nothing relative, and accepts only absolute https addresses up to the existing URL limit. When an item
offers several sizes, it takes the widest declared one. A missing or bad address never drops the
article.

**Data.** A nullable `image_url` on `articles`, stored at ingest. Retention deletes it with the
article. The photo is not part of `content_hash` and is never sent to a model.

**Which photo an event shows.** The one from its earliest article that has a photo, so that it does not
change as articles arrive. Sources that publish only tiny pictures (iROZHLAS, BBC World) are marked
in `eval/sources.json` and used only when no other source of the event has a photo. The rule is one
pure function, used by the overview and the detail.

**API.** `EventSummaryDto` gets `image`: null, or the photo address, source name and article address.
The list loads photos with one query for the events it returns, not one per event. MCP uses the same
DTO, so its results carry the address too.

**Web.** One photo component for both places. It is removed when loading fails. Thumbnails load lazily
in a fixed 3:2 box, cropped to fill it. The detail photo keeps its proportions, is never wider than its
file or the column, and has a height limit. The headline says what matters, so photos have an empty
`alt`; the credit is ordinary text.

**Security headers.** `img-src` becomes `'self' data: https:`. A list of publishers' hosts would break
whenever one changes its CDN. `Referrer-Policy: no-referrer` stays, so publishers do not learn the
page or the access key.

**Documentation.** Decision R5 in the implementation plan gets a note: photos are shown from the
publisher's address with a credit, for invited readers only. They belong to the legal consultation
that the plan requires before a public launch.

**Tests.** Parser tests for each form, several sizes, and refused addresses (http, `data:`,
`javascript:`, relative, too long); unit tests for choosing the photo; integration tests for ingest,
list and detail; web tests for an event with, without and with a failing photo; the Playwright reader
flow updated.

## Calls made while writing

- The thumbnail is about 96 px wide on a phone and 128 px on a larger screen, with the source's name
  under it in small text.
- The marking of sources with tiny pictures.
- Photos are not kept for offline use; offline, events show as text.

## Consequences to accept

- Articles stored before the release have no photo. The overview covers 24 hours, so it fills up
  within a day.
- An event covered only by iROZHLAS or BBC has a small photo in the detail as well.
- Publishers choose photos to attract attention, so some will be more dramatic than our headline.

## Left to the builder

- Names, the exact sizes and spacing within the existing style, and how the mark on sources reaches
  sources already in the database.
- Fitting the thumbnail to category sections and to swiping events as read, whichever is in the code
  by then.
