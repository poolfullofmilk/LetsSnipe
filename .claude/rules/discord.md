---
paths:
  - "LetsSnipe.Services/Discord/**"
  - "LetsSnipe.Services/Mudae/MudaeAgent.cs"
  - "LetsSnipe.Data/ViewModels/Discord/**"
---

# Discord

- No Discord library: Discord.Net refuses user tokens, so `DiscordGateway` writes the gateway and REST calls itself.
- It talks like a browser (User-Agent, identify properties) and sends presence `unknown`, so the owner's own status stays.
- With `DiscordId` set on the host only that account may sign in (`OnlyUserId`).
- Messages arrive on the receive loop, so a handler returns quickly.
- Only watched channels are parsed (`Watches`). A new channel to read has to be in `_watched`.
- A resume replays messages: one older than 2 minutes is never claimed or clicked.
- Closing with 4000 resumes. 1000 ends the session and is for Stop and shutdown.
- A refused message (403, captcha, verify ask, AutoMod) sets `Restricted`: no more messages until Resume, claims go on.
- A refused token, or a captcha or verify ask on anything else, stops everything until a token is pasted again or the process restarts.
- A route out of requests waits for its refill, a wait over 10 s fails without asking, three tries at most. The method and first two path parts stand in for Discord's bucket.
- Commands keep 1.5 to 2.6 s apart, Mudae drops close ones.
- On App Service a new container waits a minute, because the old one still runs.
- Member lists need moderator rights, without them only players seen rolling show. One page of 1,000. A refused list counts for the hour like a read one.
- `/Dev/Command` alone also catches DMs, where `$help` answers.
