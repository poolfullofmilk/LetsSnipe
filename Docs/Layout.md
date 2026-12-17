# LetsSnipe, Text And Layout

What this app does on top of the shared design system and `LetsShared.Look`. Read before touching any page, component or the stylesheet.

## Text

- Mudae commands and kakera amounts always read like Discord's inline code: `CommandText` turns every `$word` and amount in a label, item, row or cell into a dark monospace chip (`.command`), and a name in brackets into a link to its message. Never write a command as plain text in markup.
- Activity rows explain themselves, what happened, the values and why: `Claimed [Reze] (410 ka) in 4.2 s, Best Roll`. One row per batch, never one per card.
- Countdowns show the two largest parts without a space, `2h5m`, seconds only where the time is exact (claim, rolls, the hour's session), otherwise rounded up to the minute like Mudae. Table times are static, `13h27m` today and `23 Nov 13h27m` before, so the tables never tick.
- Every route starts each word with a capital. Every page's title reads `LetsSnipe - Page`.

## Layout

- The page is at most 1280 px wide and centred (`MudContainer`, `MaxWidth.Large`).
- App bar: the name, Dashboard and Settings as icon only buttons, the current one `Info`; right the agent chip, Check Now, Start, Stop or Resume, and Sign Out while a PIN guards the site. The chip wraps on a narrow screen instead of hiding.
- Dashboard: a `Notice` only for what stops it or what to do next, the server and account cards as halves, then the Kakera strip: balance, best source today, next upgrade with a bar to its price, and the badges as chips, then Recent Claims beside Activity, both of the picked server only. From 960 px up the page fills the screen and the tables scroll inside (`fill-screen`, `fill-rest`). A card's three stats each hold a caption, a value and a grey detail of two lines, so nothing jumps. A value spins until Mudae answered and reads `-` while paused.
- Kakera Power is a small bar that counts up live, green while it covers a click, with a line at a click's cost.
- Settings: left the mode with a ticked line for each thing it does, then Server with its channels and Account, right You Choose and, laying low, Other Players. What the mode does not use is hidden, and so are the rows under Claim From Others while it is off. The token field and how to get one show only without a token or after Change. Every change applies at once.
- Tables are virtualized and striped by row index. Long text wraps inside its cell and a table never scrolls sideways, also on a phone.
- Servers and players show their round Discord icon left of the name (`AvatarName`). Channels list in Discord's order, a line closing each category.

## Phone

The app bar loses the name, cards and table halves stack, a card's stats stay side by side with their details wrapping. Nothing is wider than the screen.

The app icon is a light crosshair on the shared grey tile (`wwwroot/Images`).
