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
- `AppInfo.DataDirectory` asks with `SpecialFolderOption.Create`, else Linux answers an empty path for a missing folder.
- Claims and activity: LocalDB `LetsSnipe` in Development, the configured SQL Server otherwise. The app migrates it at start, so a deploy migrates production.
- A sleeping database never holds up the start or the play. Refused rows wait in memory, 200 at most, and a restart loses them.
- Enums are stored as numbers in the database and both files: a new value goes last, unused ones stay.
- `ServerName`, `Series`, `IsWished` and the divorce columns are unused and stay. Rows are told apart by `GuildId`.
