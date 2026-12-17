# LetsSnipe

Plays Mudae as your own Discord account in the one server you pick, with one goal: get the best cards and the most kakera out of every reset, with as few Discord calls as possible. A Blazor Server dashboard shows the server, the account, the recent claims and an activity log, and holds every setting. It works on a phone and sits behind a six digit PIN online.

It signs in with a user token (a selfbot), which breaks Discord's terms and can get the account banned. Every choice here weighs that first.

| Project | Holds |
|---|---|
| `LetsSnipe.Data` | `LetsSnipeContext` (claims and activity, SQL Server, schema `letssnipe`), `Models`, `Enums`, `Migrations`, `ViewModels` (`Discord` messages and lists; `Mudae` timers, rules, the agent's status, and `ChannelStatus`, which holds the clock's steps, each hour's plan, the nights and the power rules) and `Helpers` (`MudaeText` parses every Mudae reply, `Odds` says what a claim is still worth, `UpgradePlanner` what to buy next, `Chance` every random wait, `Formatter`, `AppInfo`) |
| `LetsSnipe.Services` | `Discord/DiscordGateway` (the gateway connection with resume and heartbeat, REST over one warm HTTP/2 connection, rate limits), `Mudae/MudaeAgent` (the hosted service: session, settings, memory, the one door every message goes through), `Mudae/MudaeChannel` (the server's loop: clock, rolls, claims, kakera), `Storage` (`UserSettings`, `MudaeMemory`, `JsonFile`, `History`) |
| `LetsSnipe.Web` | `Program`, `PinGate`, `Components` (`Pages`, `Layout`, `Shared/Common`, `Shared/Status`), `Theming/StatusTheme` (every kind's colour, icon and wording), `wwwroot` |
| `LetsShared.Look` | The shared look, a copy pinned by `LetsShared.pin`. Never edited here |

No Discord library: Discord.Net refuses user tokens, so the gateway and REST calls are written out in `DiscordGateway`.

Read `Docs/Mudae.md` before touching `MudaeText`, `MudaeChannel`, `MudaeAgent` or any timing, and `Docs/Layout.md` before touching a page, component or the stylesheet. Both bind like this file.

## How It Plays

Mudae's side of every rule is in `Docs/Mudae.md`.

- **One server, one loop.** Another server or roll channel replaces the loop (`MudaeAgent.SyncChannel`), another private channel applies at once, only Start, Stop or another token reconnect. A settings change never sends a Mudae command. Every claim and activity row carries its `GuildId`, so the Dashboard shows the picked server only.
- **One session an hour.** At the hour's planned moment it sends whatever is due in one go: `$tu`, `$dk`, `$daily`, the rolls, `$mk`. Roll Time picks the moment: Early 3 to 8 minutes after the reset, Late 8 to 3 before the next, Any in between. It is drawn from a seed kept for good and mixed by hand (`Chance.Seeded`), since `HashCode` changes with every process.
- **Rolls only while the claim is open, `$mk` every hour.** A batch takes the picked commands in turn and stops at the remembered hourly count. `$mk` follows the premium tier `$overview` last showed; `This is a premium command!` sets the tier to 0 and has the next `$tu` ask `$overview` again.
- **Claims.** Reserved on the receive thread the moment the card lands (`OnMessage`, `ReasonToClaim`), for an own wish, or with Claim From Others on a picked player's wish and a card others rolled at or over Only Above. Settled when Mudae edits the card's footer to name its owner, since claim lines can be customised; one unsettled after 30 s gets a `$tu`.
- **The best of every claim** (`ClaimBest`). After each batch the best card still open is claimed when it is worth more than waiting. `Odds.BestOf` works backwards over the rolls still to come before the claim resets, hours asleep or resting left out, against the last 500 values this server rolled (`MudaeMemory.CardValues`). In Solo a held card is decided on 10 s before its window closes; laying low it goes the moment it beats waiting.
- **`$rolls`** goes once, in the final hour, when nothing open beats what another batch is worth.
- **Kakera** (one switch, Kakera and Dailies, `$mk`, `$dk`, `$daily` and `$rolls` with it) on own rolls and on own cards others roll. Purple and every button on a green background (Discord button style 3) are free and go first, then what pays most. Power is what runs out, so it waits for green and up: teal only goes while a `$dk` waits, blue only with power that would go over 100% before the next hour, anything on a character at half cost. A green or better short of power spends the waiting `$dk` mid batch (`GatherPowerAsync`). Power is tracked to the second, since Mudae shows it rounded down: 1% every 3 minutes, a click takes its cost the moment it is chosen and gets it back when the payout says `(Free)`.
- **Upgrades** (Buy Upgrades, off by default). `KakeraBook` holds the balance, badges, tower and today's earnings per source. `UpgradePlanner` goes through every mix of the six badges at each level and tower floors 8, 10 and 11, and takes the route that leaves the most kakera after 90 days. One purchase a session, whole price in hand, a question up to that price is answered `y`, then `$k` and `$kt` tell whether it worked.
- **Divorcing** (Divorce Low Cards, off by default). `$mmnk=` reads the own harem with values, and every card under the value set goes, 20 to a `$divorce A$B`. A card with a key or a `$note` stays; wishes cannot be seen in the harem, so a wished low card needs a note. Once every 20 to 28 hours and at once on Divorce Now. `y` goes only to a question that names exactly those cards, anything else gets `n`.
- **Others first.** 8 to 15 quiet seconds before a message in the roll channel, before a batch only its first roll. Reactions and clicks never wait.

### Modes

| | Solo | Lay Low |
|---|---|---|
| For | A server where only you play | A server where others play too |
| Plays | Every hour, asleep from about 1:00 to 7:00 | One waking hour in four, asleep from about midnight to 8:00 |
| Claims | Own rolls only | Own rolls. With Claim From Others on also others', two of those a day |
| Whose cards | Your own | Your own and the picked players' (everyone's while nobody is picked), a card without a known roller never |
| Private channel | Not used | `$settings`, `$overview`, `$k`, `$kt` and the `$wl` of picked players |

- Asleep (`MudaeAgent.Asleep`) nothing is sent and the timers move on by themselves.
- Claim From Others off (`UserSettings.Snipes`) touches nothing of another player's roll. Picking another server turns it off and forgets the picked players.
- Settings shows only what the picked mode uses, the rest is kept and comes back with the mode.

### The Reset Clock

Claims and rolls reset on one fixed server clock, so `memory.json` keeps a single exact claim reset per channel (`ClaimResets`) and every later reset is whole steps from it. Every reading checks it (`Clocked`): Mudae rounds minutes up, so a reading a minute late is put back, one a minute early moves the clock, anything further means the server moved. A restart therefore asks nothing: the timers of the last `$tu` (`SavedTimers`) hold for a day.

## Asking Discord Little

Everything that can be known is kept in memory, Discord is asked only where nothing else can tell, nothing retries in a tight loop or draws a 429.

- `$tu` goes out at a start without fresh timers, on Check Now, after an outage Discord could not resume, after a failed round (2 minutes later, then twice as long each time, two hours at most), when a claim did not settle, and once every 20 to 28 hours. `$settings` and `$overview` are asked beside a `$tu` every 6 to 8 days.
- The gateway closes with 4000 and resumes, only Stop closes with 1000, which ends the session.
- A refused message (403, a captcha, a verify ask, AutoMod) sets `Restricted`: no more messages until Resume is pressed. A refused token, or a captcha or verify ask on anything else, stops everything until a token is pasted again.
- A route out of requests waits its refill, waits over 10 s fail without asking Discord, three tries at most.
- On App Service a new container waits a minute before it connects (`s_azureHandover`), since the old one still runs. Only one copy may ever run with the token.

## Where Data Lives

| What | Where |
|---|---|
| `settings.json` (`UserSettings`, the token included) and `memory.json` (`MudaeMemory`) | `%AppData%\LetsSnipe Debug` in Debug, `$XDG_CONFIG_HOME/LetsSnipe` on Linux. Never read `settings.json`, it holds the token |
| Claims and activity | LocalDB `LetsSnipe` in Development, the configured SQL Server otherwise. Migrations run in the background at start and retry each minute; rows the database refuses wait in memory (200 at most) |
| Logs | The console |

Hosting and its environment variables are in `README.md`. Never write a token, a PIN, a connection string, an account, a player, a server or a host name in this repository.

## Build And Verify

```bash
dotnet build LetsSnipe.slnx
dotnet ef migrations add Name --project LetsSnipe.Data --startup-project LetsSnipe.Web --output-dir Migrations
```

- `dotnet run --project LetsSnipe.Web` serves http://localhost:5090. Locally without a PIN every page is open. Stop it before a build, it locks `bin`.
- The self tests in `LetsSnipe.Data` run by themselves in a Debug build the first time each class is used.
- Locally `POST /Dev/Command` sends a command in the roll channel (or `?channel=`) and returns every Mudae message of the next 5 seconds. Only use it in a server of your own.

## Looks Wrong, Is Not

- The token sits in `settings.json` in plain text, as it would in an environment variable. The page never shows it again.
- `/Login/Finish` takes a one minute, single use ticket in the URL: only a request can set the cookie, an interactive page cannot. The cookie carries a hash of the PIN, so another PIN signs every browser out.
- The PIN field is not `Immediate` and drops whatever a phone's keyboard adds.
- Claims and kakera clicks are fire and forget tasks from the receive loop on purpose; each catches its own failures.
- Enum values are stored as numbers, so a new activity kind or claim reason goes last, and the removed ones stay.
- A roll's edits never count as rolls, Mudae edits each one to three times. An embed whose footer ends in pages is an `$im`, never a roll.
- A table's spinner and empty state sit in MudTable's pager slot (`HistoryTable`): a virtualized one never draws `NoRecordsContent`. The Dashboard reads no rows while it prerenders.
- An attribute captured by `ChoiceSelect` needs `@` before a C# value, it reaches MudBlazor untyped and arrives as text otherwise.
- Stop sources of replaced loops are never disposed, the session's own frees them.

## Working Agreement

- One goal, kept simple: show only what serves it. A feature that adds nothing is removed. One server only.
- The site stays behind its PIN and never starts by itself.
- Anything that costs kakera, divorces or deletes is off until the player turns it on.
