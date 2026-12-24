---
paths:
  - "LetsSnipe.Data/Models/**"
  - "LetsSnipe.Data/Enums/**"
  - "LetsSnipe.Data/Migrations/**"
  - "LetsSnipe.Data/LetsSnipeContext.cs"
  - "LetsSnipe.Data/Helpers/AppInfo.cs"
  - "LetsSnipe.Services/Storage/**"
---

# Data

- `settings.json` (`UserSettings`, the token in plain text) and `memory.json` (`MudaeMemory`) lie in `%AppData%\LetsSnipe Debug` in Debug, `$XDG_CONFIG_HOME/LetsSnipe` on Linux.
- `newest.json` beside them holds only when the newest copy started and can go at any time.
- `JsonFile` asks again for a second while a file is busy and moves a damaged one to `.damaged` beside it, the token with it. One it could not read is never written over, so what changes until the next start is lost.
- `MudaeAgent` saves under `_saveGate`, never under `_memoryGate`: a save may wait that second, and the receive loop takes the other.
- `AppInfo.DataDirectory` asks with `SpecialFolderOption.Create`, else Linux answers an empty path for a missing folder.
- Claims and activity: LocalDB `LetsSnipe` in Development, the configured SQL Server otherwise. The app migrates it at start, so a deploy migrates production.
- A sleeping database never holds up the start or the play: `History.Add` only queues a row, its own loop writes them in order.
- Refused rows wait in memory, 200 at most, are tried again every minute and once more at a stop. What that misses is lost.
- `History` is registered before `MudaeAgent`, because services stop in reverse and the agent's last rows still have to be written.
- A save under way is never cancelled, or its rows could be written twice.
- Enums are stored as numbers in the database and both files: a new value goes last, unused ones stay.
- `ServerName`, `Series`, `IsWished` and the divorce columns are unused and stay. Rows are told apart by `GuildId`.
