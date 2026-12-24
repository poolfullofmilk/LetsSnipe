# LetsSnipe

Plays Mudae as the owner's own Discord account in one server, for the best cards and most kakera of every reset with as few Discord calls as possible. A Blazor Server dashboard on .NET 11 with MudBlazor holds every setting, works on a phone and sits behind a six digit PIN online.

## Never

- **It is a selfbot, which breaks Discord's terms and can get the account banned.** Weigh that first in every change.
- **Never run the app with a saved token unless the owner asks in that turn.** With `Enabled` on it signs in and plays at once, and only one copy may ever run with a token.
- **Never read `settings.json`.** It holds the token.
- **Never write a token, a PIN, a connection string, an account, a player, a server or a host name in this repository.**
- **Never ask Discord what the guide or memory already knows**, never retry in a tight loop, never draw a 429.
- **No comments, in any file** (the owner).

## Layout

| Project | Holds |
|---|---|
| `LetsSnipe.Data` | `LetsSnipeContext` (claims and activity, schema `letssnipe`), `Models`, `Enums`, `Migrations`, `ViewModels` and `Helpers` (`MudaeText`, `Odds`, `UpgradePlanner`, `Chance`, `Formatter`) |
| `LetsSnipe.Services` | `DiscordGateway`, `MudaeAgent` (session, settings, memory), `MudaeChannel` (the server's loop), `Storage` |
| `LetsSnipe.Web` | `Program`, `PinGate`, `Components`, `StatusTheme` (colour, icon and wording of every kind), `wwwroot` |
| `LetsShared.Look` | The shared look, a copy pinned by `LetsShared.pin`, never edited here: change `..\LetsShared`, then `powershell -File ..\LetsShared\Sync.ps1 -App .` |

## Where The Rules Are

This file holds for every change. Each area has a file in `.claude/rules/` that loads when a file of that area is read. Read it whole before you change the area (`cat` it when it did not load), and correct it in the same change when it stops being true. It holds only what the code cannot say.

| File | Area |
|---|---|
| `play.md` | What it does and when: the hour, claims, kakera, upgrades, divorces, the two modes |
| `mudae.md` | Mudae's side: commands, the game in numbers, replies. Look here before asking Discord |
| `discord.md` | The gateway, REST, restrictions and rate limits |
| `data.md` | Settings, memory, the database, enums |
| `web.md` | Pages, texts, layout, the PIN |

The long guide of before and the comments that gave reasons are at `git show 91a7a34:CLAUDE.md`, `:Docs/Mudae.md` and `:<file>`.

## Every Change

- One goal, kept simple: show only what serves it (the owner). One server only.
- Anything that costs kakera, divorces or deletes is off until the player turns it on.
- The site stays behind its PIN, and playing never starts before somebody presses Start.
- `dotnet run --project LetsSnipe.Web` serves http://localhost:5090 on LocalDB. Locally without a PIN every page is open.
- A self test runs when a Debug build first uses its class, so a file-based app on `LetsSnipe.Data` that touches the class runs it without signing in anywhere.
- After a deploy `/Health` names the pushed commit.
- Locally `POST /Dev/Command` sends a command in the roll channel (or `?channel=`) and returns Mudae's messages of the next 5 seconds. Only in a server of the owner's own.
