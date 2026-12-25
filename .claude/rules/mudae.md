---
paths:
  - "LetsSnipe.Data/Helpers/MudaeText.cs"
  - "LetsSnipe.Data/Helpers/Odds.cs"
  - "LetsSnipe.Data/Helpers/UpgradePlanner.cs"
  - "LetsSnipe.Data/ViewModels/Mudae/**"
  - "LetsSnipe.Services/Mudae/**"
---

# How Mudae Works

Read from Mudae itself. Look here first, only what is missing needs Discord. Its bot id is `432610292342587392`, its prefix `$`. Samples of its replies are in `MudaeText.SelfTestPasses`, a new form goes there.

## Commands

| Command | What it does |
|---|---|
| `$tu` | Every timer, per server, with the account lines |
| `$wa` `$ha` `$ma` `$wg` `$hg` `$mg` `$w` `$h` `$m` | Roll a card, hourly |
| `$mk` | (premium) Kakera on an owned card, +30%, sometimes free. +1 an hour with Player Premium 1, never more than 1 waiting |
| `$daily` | Stocks a rolls reset every 20 h, answers with a ✅ alone |
| `$vote` | A rolls reset from top.gg every 12 h, by hand |
| `$rolls` | Spends a stocked reset: rolls and `$mk` are full again. Stocked ones never expire |
| `$rt` | (Emerald I) Opens a spent claim again, every 50 h, 10 h less per further level. Answers with a ✅ alone, or with the time left. `$tu` shows it from Emerald I on, unless `$tuarrange` leaves `rt` out |
| `$dk`, `$dailykakera` | Kakera, and a power refill with Gold IV, every 10 h with Player Premium, two at most (free: 20 h) |
| `$k`, `$kt` | Embeds: badges with next price and balance, tower level (`0` or an emoji such as `:tow1:`), price and a `☑️` per built floor. A locked badge reads `???` |
| `$sapphire` and so on, `$build <floor>` | Buys. `$build` asks `(y/n/yes/no)` and says nothing after the `y`. A badge was never seen to ask |
| `$mmnk=` | Own harem with values, without noted cards, 15 a page turned with the `wright` button. A key shows as `\| 🔑` |
| `$divorce A$B` | For good, for kakera (+5% with premium). Asks to confirm, naming the cards and the sum |
| `$settings` | The server's rules |
| `$overview` | Player settings, naming `Player Premium N` (no line when free) |
| `$wl <user id>` | A player's character wishes and starwishes, never series wishes. By id it tags nobody, a name is read as a series search. Over 20 wishes it pages |

A channel restricted elsewhere needs `$channelrestrict <command>` once, which answers with a ✅. Kakera, power, badges, claims, rolls, wishes and harems are per server. `$daily`, `$dk` and the reset stock are per account.

## The Game In Numbers

Measured in a server without premium, as a player with Player Premium 1.

- One claim per 180 min (`$setclaim`), resetting on the same instants for every player. Every claim reset is also a rolls reset.
- 16 rolls an hour (the server's 8 plus 8 for premium), back at the reset minute. The roll leaving two shows `⚠️ 2 ROLLS LEFT ⚠️` in its footer.
- A card can be claimed for 45 s (`$settimer`), LetsSnipe keeps a 3 s margin.
- With `$togglesnipe` and `$togglekakerasnipe` at 0, others' rolls and kakera can be taken.
- Cards are worth 54 ka on average (2,761 free rolls). The best claim to expect: 188 ka from 17 rolls, 259 from 34, 308 from 51, 346 from 68.
- Kakera pays: blue 135 to 198, teal 230 to 297, green 350 to 406, yellow 570 to 670, light about 594, rarer 940 to 1,755.
- About 80 `$mk` buttons: 48% blue, 36% teal, 8% green, 4% yellow, 4% rarer.
- A click costs 80% power, 40% on own cards with a chaos key (10+ keys). Purple is free, and so is any button on a green background (one in twelve, only its roller can click it).
- Power returns 1% every 3 minutes.
- A `$dk` pays 168 to 423 ka, 255 on average (18 of them).
- Without premium, 10 rolls an hour and Divorce Low Cards on, an account earns about 950 ka a day at 18 hours: three quarters from divorces, the rest from `$dk`. Kakera buttons came on 2 of 1,400 rolls.
- Colours rise purple, blue, teal, green, yellow, orange, red, rainbow. Dark and chaos (`kakeraD`, `kakeraC`) are read as `Light`, which ranks below orange.
- Keys, one per roll of an own card: 2 give +10% kakera, 3 turn teal and green on it orange, 6 pay its value per roll (4,500 per 3 h), 10 halve the click's power.

From the Mudae wiki:

- Badge level N costs N times the base: Bronze 1,000, Silver 2,000, Gold 3,000, Sapphire 5,000, Ruby 7,000, Emerald 9,000, Diamond 12,000. An admin sets each from 1,000 to 100,000.
- Gold I and IV each take 10% off a click, Gold IV lets `$dk` refill power, Ruby III takes 20% more off, Ruby IV gives two rolls an hour and 25% off other badges.
- Sapphire IV turns own blue kakera yellow, Emerald I unlocks `$rt`, Emerald IV pays the value of every claim.
- Emerald opens with Bronze, Silver and Gold at III or any two badges at IV.
- By hand in an own server, each in a message of its own: `$emeraldvalue 1000` and the like set a badge's price, `$kakerarefund` pays back what badges cost and drops them to 0, `$limroul 1 1 1 1` sets the smallest card pool, `$tuto` pays once.
- Not worth it: `$kl` (returns about 55 ka of every 1,000), tower floor 3.
- `$bk` trades rolls an hour for more kakera per click.

## Replies

- Matching assumes English. `MudaeText.Normalize` strips markdown, zero width spaces and emoji ids first.
- Every time in minutes is rounded up (`1 min` with 56 s left).
- A reply to a player starts with their name. Others' `$tu` and limit replies share the channel, so only those naming the account count.
- A roll is an embed with an image: author the card, description series, ranks and value, footer `Belongs to <name>` once claimed.
- An `$im` answer looks the same but its footer ends in pages (`98 / 106`), never a roll.
- Around Christmas and other feasts a roll can be an event card, its description saying `it's free!`: a press costs no claim, gives 7 more rolls this hour (December 2026) and nobody owns it. Its button carries the event's own emoji, Mudae's `+7 rolls for this interval!` comes 90 s later.
- Mudae edits every roll one to three times, so an edit is never a new roll and anything done per card happens once per id.
- A wish is `Wished by <@id>` in the text, a series wish `Wished by (Series) <@id>`.
- With claim buttons `for public wishes only` a wished card has a button (its heart varies), any other is claimed by a reaction.
- The claim line `are now married` can be renamed (`$renameclaim`), the footer edit cannot.
- A kakera payout nobody here clicked was clicked by hand.
- A `$dk` reply names nobody and is no Discord reply. With power left it asks first and wants a `y`.
- A `$dk` sent about a second after another command or click got only a 🛑 and used nothing.
- A premium command without premium answers `This is a premium command!`, naming nobody.

## Whose Roll Is Whose

- A slash roll names its player in `interaction_metadata.user`.
- A prefix roll carries no link, so each roll goes to the oldest roll command anyone sent in the channel within 15 s. `$dk` has its own queue.
