---
paths:
  - "LetsSnipe.Web/**"
  - "LetsSnipe.Data/Helpers/Formatter.cs"
---

# Pages And Texts

## Texts

- `$commands` and `ka` amounts in a label, row or cell go through `CommandText`, so they read like Discord's inline code. `[Name]` becomes the link to the message.
- An activity row explains itself: what happened, the values and why (`Claimed [Reze] (410 ka) in 4.2 s, Best Roll`). One row per batch, never one per card.
- Countdowns are the two largest parts without a space (`2h5m`). Seconds only where the time is exact (claim, rolls, the hour's session), else rounded up to the minute like Mudae.
- Table times never tick: `13h27m` today, `23 Nov 13h27m` before.
- A page's title reads `LetsSnipe - Page`.

## Layout

- A `Notice` only for what stops it or says what to do next.
- Stat details keep two lines, so nothing jumps. The agent chip wraps on a narrow screen, never hides.
- Settings shows only what the picked mode uses, the rest is kept. Every change applies at once.
- Long text wraps in its cell, a table never scrolls sideways and nothing is wider than a phone's screen.
- Tables are virtualized and striped by row index, or stripes flip while scrolling.

## The Installed App

- The icons, the start picture and the manifest are the set every web app has (`..\LetsShared\.claude\rules\look.md`): Change `Icon.svg`, then `powershell -File ..\LetsShared\HomeScreen.ps1 -Icon LetsSnipe.Web\wwwroot\Icon.svg -Folder LetsSnipe.Web\wwwroot`. The shared `PageHead` links them.
- The reconnect card and the pull to reload are LetsShared's. `App.razor` starts Blazor through `letsConnect`, and `/Health` is open to anyone, because behind the PIN it would reload a PIN page somebody types in.

## Looks Wrong, Is Not

- `HistoryTable` shows the spinner and `EmptyState` in place of the table, a virtualized `MudTable` never draws `NoRecordsContent`.
- The Dashboard reads no rows while it prerenders.
- Agent changes redraw Settings only when `RedrawKey` changes and the Dashboard only when its `ShouldRender` key does: what shows or hides there goes into that key.
- `data-enhance-nav="false"` on `<body>`: with enhanced navigation a link pressed before the circuit listens is lost.
- A number written into a `Style` uses the invariant culture, a decimal comma breaks it.
- The token field is set, then cleared, so it empties to its placeholder. The token never shows again.

## The PIN

- `/Login/Finish` takes a single use, one minute ticket in the URL, because only a request can set the cookie.
- The cookie carries a hash of the PIN, so a new PIN signs every browser out.
- The cookie is always `Secure`, because behind a proxy the request itself can read as HTTP. A sign in over plain HTTP works on localhost alone.
- The PIN field is not `Immediate`, and whatever a phone's keyboard adds is dropped. A focused field keeps its text unless cleared.
- Leaving the field with six digits already tries them, so Sign In does nothing without six, or one mistake would cost two tries.
