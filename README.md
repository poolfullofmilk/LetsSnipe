# LetsSnipe

| Dashboard | Settings |
|---|---|
| ![Dashboard](Screenshots/Dashboard.png) | ![Settings](Screenshots/Settings.png) |

## Features
- Plays Mudae for you in one server: rolls, claims, kakera and the dailies
- Picks the best card of every claim, weighing what is open now against the rolls still to come
- Rolls every hour, day and night, in a server of your own (Solo), or rests, sleeps and takes little where others play too (Lay Low)
- Claims your wishes and, only if you let it, what others roll over the value you set
- Spends kakera power where it pays most, clicks every free button and keeps `$dk` for the rare ones
- Shows what your kakera earns and saves for, and buys upgrades in the best order for your server if you let it
- Trades your low cards for kakera once a day or on a press, keeping keyed and noted ones, if you want it to
- Keeps every timer itself, so it asks Mudae and Discord as little as possible
- Emails you each claim, if you want it to

## Quick start
You need Windows with the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and [SQL Server LocalDB](https://learn.microsoft.com/sql/database-engine/configure-windows/sql-server-express-localdb), which comes with Visual Studio.

1. Clone and run it, the database is made on the first start
   ```
   git clone https://github.com/poolfullofmilk/LetsSnipe.git
   cd LetsSnipe
   dotnet run --project LetsSnipe.Web
   ```
2. Open http://localhost:5090 and go to Settings
3. Paste your Discord token under Account, the page says where to find it
4. Pick your server, check the roll channel and choose Solo or Lay Low
5. Choose your roll commands and turn on Kakera and Dailies if you want them
6. Press Start

## Settings

| Setting | What it does |
|---|---|
| Mode | Solo for a server where only you play, Lay Low where others do too |
| Roll Channel | Where it rolls, guessed from the channel's name |
| Private Channel | Lay Low only, where it asks Mudae for settings and wishlists |
| Roll Commands | What it rolls, `$wa` unless you pick others |
| Roll Time | Early, late or any time in the hour |
| Kakera and Dailies | Clicks kakera and uses `$mk`, `$dk`, `$daily`, `$rolls` and, with an Emerald badge, `$rt` |
| Buy Upgrades | Spends your kakera on badges and tower floors |
| Divorce Low Cards | Divorces every card under the value you set, for good |
| Claim From Others | Lay Low only, takes at most two cards a day from the players you pick, or from everyone if you pick nobody |
| Only Above | Lay Low only, from which value it takes what others roll, wishes at any value |
| Reply When Tagged | Lay Low only, what it answers when you are tagged after such a claim, commas part several replies |
| Email Each Claim | Needs the email settings below |

## Run it online
It runs on any Linux host with the ASP.NET Core 11 runtime and a SQL Server database. Build it with `dotnet publish LetsSnipe.Web -c Release -o publish`, then set these as environment variables:

| Variable | Value |
|---|---|
| `Pin` | Six digits that guard every page, nobody can sign in without it |
| `ConnectionStrings__DefaultConnection` | Your SQL Server database |
| `DiscordId` | Your Discord user id, so no other account can be used |
| `TZ` | Your time zone, like `Europe/London`, so days and Lay Low's nights are yours |
| `XDG_CONFIG_HOME` | A folder that survives a deploy, `/home/.config` on Azure App Service |
| `Email__ConnectionString`, `Email__SenderEmail`, `NotifyEmail` | Optional, Azure Communication Services and the address to mail |

Serve it over HTTPS with WebSockets on, and never run two copies with the same token.

## ⚠️ Important
- It plays as your own Discord account, which breaks Discord's terms and can get the account banned, use it at your own risk
- Your token gives full access to your account, never share it
- The token is kept as plain text in `settings.json` on the machine it runs on and is never shown again: `%AppData%\LetsSnipe Debug` for the quick start, `LetsSnipe` in the folder above online
- Not made by or linked to Discord or Mudae

## Technical details
- .NET 11, Blazor Server and MudBlazor, EF Core on SQL Server
- Talks to Discord's gateway and API directly and resumes its session after every drop
- MIT, see [LICENSE.txt](LICENSE.txt); the bundled Nunito font is under the [Open Font License](LetsShared.Look/wwwroot/Fonts/OFL.txt)
