# LetsSnipe, How Mudae Works

What LetsSnipe relies on, read from Mudae itself. Part of `CLAUDE.md`, its rules bind the same way. Mudae's bot id is `432610292342587392`, its prefix `$`. Look things up here first, only what is missing needs Discord.

## Commands LetsSnipe Sends

| Command | What it does | Scope | When LetsSnipe sends it |
|---|---|---|---|
| `$tu` | Every timer in one reply | Per server, with the account lines | At a start without fresh timers, on Check Now, after an outage or a failed round, when a claim did not settle, and once every 20 to 28 hours in an hour's session |
| `$wa` and the other roll commands | Spawn a card, claimable for `$settimer` seconds by reacting with any emoji | Per server, hourly | While the claim is open, once an hour |
| `$mk` | (premium) Spawns kakera on a card someone already owns, +30% kakera, sometimes free | Per server, +1 an hour with Player Premium 1, never more than 1 waiting | Every hour, the claim open or not, with Kakera and Dailies on |
| `$daily` | Stocks a rolls reset, every 20 hours; Mudae answers with a ✅ | Account | At the first session after it is back |
| `$rolls` | Spends a stocked rolls reset, the hourly rolls and `$mk` are full again | Account stock, used in a server | In the final hour before the claim resets, when nothing open beats another batch |
| `$dk` (`$dailykakera`) | Kakera, and it refills kakera power to 100%. Every 10 h with Player Premium, two at most (20 h free) | Account stock, used in a server | For a green or better short of power, or before a batch when the stock is full. Its reply names nobody, so it goes to the oldest unanswered `$dk`, like rolls |
| `$k`, `$kt` | The badges with their next prices and the balance, the tower's level (`0`, then an emoji such as `:tow1:`), next price and a `☑️` before every built floor. Both are embeds, a locked badge reads `???` | Per server | Once, after a purchase, every 6 to 8 days, and on Check Now |
| `$sapphire`, `$ruby`, `$emerald`, `$build <floor>` and so on | Buys the next level of that badge, or that tower floor. `$build` asks `Do you really want to spend 5,000 to reach the floor? (y/n/yes/no)` and says nothing after the `y`; whether a badge asks was not seen yet. A question over the planned price gets no answer | Per server | Buy Upgrades on and the price in hand, one a session |
| `$mmnk=` | The own harem with values, highest first, 15 a page turned with the `wright` arrow (`$mm` with flags `n` without a note, `k=` values sorted). A line reads `Pingu **122** ka`, a keyed card `Ram | 🔑 **925** ka`, a ranked one `**#13** - Ram **925** ka`; the embed's author is `<username>'s harem`, the first page opens with the total | Per server | Before each divorce |
| `$divorce A$B` | Divorces own cards for their kakera value, 5% more with premium, for good. Asks `**A**, **B**: Do you confirm the divorce? (y/n/yes/no)` with the sum, answers the `y` with `💔 **A**, **B** and **player** are now divorced. 💔 (+**sum**)`; a wrong name gets `this character doesn't exist!` | Per server | Divorce Low Cards on, once every 20 to 28 hours and on Divorce Now, 20 cards a command, `y` only when the question names exactly those cards |
| `$settings` | The server's rules | Per server | Beside a `$tu` every 6 to 8 days, and on Check Now |
| `$overview` | The player's settings, its second line names `Player Premium N` | Account | Beside a `$tu` every 6 to 8 days |
| `$wl <user id>` | A player's character wishes and starwishes, never series wishes. By id it tags nobody; a name is read as a series search. Over 20 wishes it runs over pages, turned with the `wright` arrow button | Per server | Lay Low only, for each picked player: when missing, after 20 to 28 h, and when a card names them in `Wished by` but is not on their list, once per name |

`$settings`, `$overview`, `$k`, `$kt` and `$wl` go to the private channel in Lay Low, everything else to the roll channel like any player. A channel needs `$channelrestrict <command>` once before it answers one that is restricted elsewhere.

Kakera power, the kakera stock, badges, claims, rolls, wishlists, harems and tutorials are per server. `$daily`, `$dk`, the rolls reset stock and likes are per account.

## The Game In Numbers

Measured in a server without premium, as a player with Player Premium 1.

| What | How it works |
|---|---|
| Claim | One per 180 min, resetting at 01:08, 04:08, 07:08, 10:08, 13:08, 16:08, 19:08 and 22:08 (`$setclaim`, `$setinterval`, `$shifthour` +0), the same instants for every player: every claim reset is also a rolls reset, so one known reset gives the whole clock (The Reset Clock in `CLAUDE.md`) |
| Rolls | 16 an hour (the server's 8 plus 8 for Player Premium), all reset at xx:08:00. The roll that leaves two shows `⚠️ 2 ROLLS LEFT ⚠️` in its footer, the 17th gets the public limit reply |
| Claim window | 45 s after the card lands (`$settimer`); LetsSnipe keeps a 3 s margin |
| Sniping | `Rolls sniping: 0` and `Kakera sniping: 0`: other players' rolls and kakera can be claimed and clicked. LetsSnipe never takes another player's kakera |
| `$mk` | +1 an hour with Player Premium 1, never more than 1 waiting; other players showed `+2 $mk` |
| Rolls resets | `$daily` stocks one every 20 h, `$vote` (top.gg, every 12 h, by hand) gives one too, `$rolls` spends one; stocked ones never expire |
| Boost | `$bk` (`$boostkakera`) gives up rolls an hour for kakera: each adds 4% to every click, 2% past five and 1% past fifteen, doubled on `$mk`; lowering it again has a 12 h cooldown (the Mudae wiki) |
| Badges | Seven kinds with four levels, bought with kakera. Gold I and IV each take 10% off a click's power, Gold IV lets `$dk` refill it, Ruby III takes 20% more off, Ruby IV adds two rolls an hour and takes 25% off every other badge, Sapphire IV turns blue kakera on own rolls into yellow, `$mk` included, Emerald I unlocks `$rt` (another claim, every 50 h, 10 h less per level) and Emerald IV pays the value of every claim (the Mudae wiki). Level N costs N times the base: Bronze 1,000, Silver 2,000, Gold 3,000, Sapphire 5,000, Ruby 7,000, Emerald 9,000, Diamond 12,000. An admin sets each base from 1,000 to 100,000 (`$sapphirevalue 1000`, `$rubyvalue`, `$emeraldvalue` and so on) and `$kakerarefund` gives back everything spent on badges. |
| `$dk` | One every 10 h with Player Premium, two at most, each about 150 to 220 ka, and it refills that server's power to 100% |
| Kakera power | 100% at most, a click costs 80% (40% on the player's own characters with a chaos key, 10+ keys), purple is free, and so is any button on a green background, one in twelve, which only its roller can click (Mudae's Patreon page). It comes back 1% every 3 minutes: 20% to 80% takes exactly 3 h, matching Mudae's `can't react to kakera for 2h 59 min` |
| Kakera colours | Purple (free), blue, teal, green, yellow, orange, red, rainbow, light, then dark and chaos as the rarest. Light breaks into three or four others and pays about 594 before bonuses, between yellow and orange; the buttons are named `kakeraP`, `kakeraB`, `kakeraT` and so on, the rarest seen with a number (`kakeraC2`, `kakeraD2`), most likely from the server's `Kakera buttons more recognizable: yes` |
| Wishes | Slots differ per player (`12/21`, `20/20`, `22/22 $wl` seen) plus starwishes (`3/3`, `4/4 $sw`); series wishes come with Player Premium (`$wishseries`) and never show in `$wl` |

## A Server's Settings

`$settings` as Mudae answers it, Mudae's own text:

```text
Server Settings
(Server not premium)
· Prefix: $ ($prefix)
· Lang: en ($lang)
· Claim reset: every 180 min. ($setclaim)
· Exact minute of the reset: xx:08 ($setinterval)
· Reset shifted: by +0 min. ($shifthour)
· Rolls per hour: 8 ($setrolls)
· Time before the claim reaction expires: 45 sec. ($settimer)
· Spawn rarity multiplier for already claimed characters: 1 ($setrare)
· % kakera bonus: +0 ($setkakerabonus)
· % sphere bonus: +0 ($setspherebonus)
· Game mode: 2 ($gamemode)
· $servlimroul = 7,000 $wa, 7,000 $ha, 5,000 $wg, 5,000 $hg
· This channel instance: 1 ($channelinstance)
· Slash commands: enabled ($toggleslash)
· Ranking: enabled ($toggleclaimrank/$togglelikerank)
· Ranks displayed during rolls: claims and likes ($togglerolls)
· NSFW series: enabled ($togglensfw)
· Disturbing imagery series: enabled ($toggledisturbing)
· Child characters: enabled ($togglechildtag)
· Rolls sniping: 0 ($togglesnipe)
· Kakera sniping: 0 ($togglekakerasnipe)
· Limit of characters per collection: 12,000 ($haremlimit)
· Claim buttons: for public wishes only ($togglebutton)
· Custom buttons: no ($claimreact)
· Kakera buttons more recognizable: yes ($kakerabutton switchset)
· Sphere buttons more recognizable: no ($spherebutton switchset)
· Kakera trading: enabled ($togglekakeratrade)
· Kakera calculation: claim and like ranks (and number of claimed characters) ($togglekakeraclaim/$togglekakeralike)
· Kakera value displayed during rolls: enabled ($togglekakerarolls)
· $kakeraloots & $ouroperks wishprotect: enabled ($togglewishprotect)
· $ouroshop freewish: enabled ($togglewishfree)
· Spheres trading: enabled ($togglespheretrade)
```

`MudaeText.ParseRules` reads the claim interval, the reset minute and the claim window from it; the rest is for reference.

## Mudae's Commands

The ones that touch the game, from Mudae's `$help`, short. Most need `$channelrestrict` before they answer in another channel. `(admin)` needs Discord's administrator right, `(owner)` the server owner.

| Group | Commands |
|---|---|
| Rolls | `$w`, `$h`, `$m` (waifu, husbando, either), `g` for game and `a` for animanga after them (`$wa`, `$ha`, `$ma`, `$wg`, `$hg`, `$mg`), the long forms `$waifu`, `$husbando`, `$marry`; slash versions `/wa` and so on give a bonus. `$mk` (premium) spawns 2 kakera on an owned card |
| Timers | `$tu` or `$timersup` (all timers, `mu`, `ru`, `du`, `ku`, `rtu`, `dku`, `bku` merged), `$mu` (claim), `$rollsup` (rolls), `$kakeraup` (kakera), `$tuarrange` (which lines `$tu` shows: `claim, rolls, daily, bku, kakerareact, kakerapower, kakerainfo, kakerastock, rt, dk, pokemon, vote, rollsreset, oh, megasphere, perk8, perk8b, perk9, perk9b, spherestock, omegakeys, shop6, jump`) |
| Rolls resets | `$daily` (stocks one every 20 h), `$vote` (top.gg, a reset, also shows the stock), `$rolls` (spends one) |
| Kakera | `$dailykakera` or `$dk`, `$kakera` (badges), `$kakerareward`, `$kakeratower`, `$infokl` (lootboxes), `$givekakera`, `$kakeradm`, `$toggleletters` (letters on kakera buttons) |
| Wishes | `$wish`, `$wishlist` or `$wl` (`$wl <user id>` for another player), `$sw` (starwish), `$wishseries` (player premium), `$like`, `$likelist` |
| Collection | `$mm` (with flags such as `k` for kakera, `r` for ranks, `y` for keys), `$trade`, `$give`, `$fm`, `$sm`, `$divorce`, `$profile`, `$note`, `$renameclaim` (the claim line), `$renamedivorce` |
| Search | `$im <name>`, `$ima <series>`, `$left`, `$top`, `$topl`, `$topserv`, `$tag` |
| Player settings | `$overview`, `$bonus`, `$disable`, `$antidisable`, `$limroul` (mode 2), `$personalrare`, `$togglewestern`, `$toggleirl`, `$rollsleft` (where `2 rolls left` shows), `$preset`, `$haremcopy` and `$kakeracopy` (player premium 2) |
| Server options (admin) | `$settings`, `$setrolls`, `$settimer`, `$setclaim` (server premium), `$setinterval` (server premium 2), `$shifthour`, `$setrare`, `$haremlimit`, `$gamemode`, `$servlimroul`, `$togglebutton`, `$togglesnipe`, `$togglekakerasnipe`, `$togglekakerarolls`, `$toggleclaimrolls`, `$togglelikerolls`, `$togglekakera`, `$serverdisable`, `$claimreact`, `$kakerabutton` |
| Channels and roles | `$channelrestrict` (admin: only usable in the channel it is sent in), `$channeldeny` (admin: disable in this channel), `$restrict` and `$deny` (owner: by Discord role), `$setpermission`, `$togglesilent` (how refusals answer), `$channelinstance` |
| Moderation (admin) | `$forcedivorce`, `$cleanuser`, `$clearwishes`, `$clearnotes`, `$thanos`, `$restorelist`, `$restore`, `$fullreset`, `$leftusers` |
| Help | `$help` (by DM), `$search <word>` (400 commands), `$channelhelp`, `$myid` |

## Replies LetsSnipe Reads

All matching goes through `MudaeText`, whose self test holds the samples below. Markdown, zero width spaces and custom emoji ids are stripped first (`<:kakera:469835869059153940>` reads `:kakera:`). Every time Mudae gives in minutes rounds up (`1 min` with 56 s left).

- `$tu`, a full layout (bold marks dropped):

  ```text
  player1, you can claim right now! The next claim reset is in 2h 29 min.
  You have 0 rolls (+0 $mk) left. Next rolls reset in 29 min.
  You have 1 rolls reset in stock.
  Next $daily reset in 16h 30 min.
  You may vote right now!
  Next $dk in 7h 27 min.
  You can't react to kakera for 1h 41 min.
  Power: 46%
  Each kakera button consumes 80% of your reaction power.
  Your characters with 10+ keys consume half the power (40%)
  (Keys LVL 6+) 4,500 to collect before the next reset (2h 29 min.)
  Probability to complete + reset $bku on your next $sw: 10%
  ```

  Other forms seen: `you can't claim for another 9 min.`, `You have **8** rolls (+**1** $mk) left.`, `**2** $dk available. (Max)`, `**1** $dk available. Next in **8h 59** min.` (one of two, the next at that time), `$dk is ready!` (a free player's), `$daily is available`, `You __can__ react to kakera right now!`. A free player's has no `(+N $mk)`.
- Another player's `$tu` (like `player7, you can claim right now! The next claim reset is in 36 min.` then `Next rolls reset in 36 min.`) and Mudae's claim refusal to another player (`@player2, For this server, you can claim once per interval of 3h. The next interval begins in 53 min.`) name the server wide resets, so LetsSnipe reads those two times from them (`LearnClock`); their claim state, rolls left, power, `$daily` and `$dk` lines are theirs and ignored. A `$tu` typed by hand is read whole.
- A reply to a player starts with their name. The limit reply: `player1, the roulette is limited to 16 uses per hour. 60 min left.` then `Upvote Mudae to reset the timer: $vote.` Other players' `$tu` and limit replies land in the same channel, so LetsSnipe only takes the ones that name it. Its own limit reply tells it how many rolls an hour it gets and when they come back; the count is remembered in `memory.json`, so it never rolls into the limit again after a restart.
- A roll is an embed: the author is the card's name, the description its series (it can wrap over lines), `Claims: #1,945` and `Likes: #2,469` lines, `**105**:kakera:` and, while free, `React with any emoji to claim!`; its footer can read `Yukari Takeba / Persona 3 - 168 ka` while free (`⚠️ 2 ROLLS LEFT ⚠️  · ` before it on the roll that leaves two) and `Belongs to player1` once claimed, the description left as it was. An `$im` answer is an embed too, its footer ending in pages (`Belongs to player5 ~~ 98 / 106`), so it is never read as a roll. Mudae edits every roll one to three times right after posting it, so edits never count as new rolls. A wish shows as `Wished by <@id>` in the message text, a series wish as `Wished by (Series) <@id>`; Mudae's claim button on a wished card carries a heart that varies (💖, 💕, 💘, ❤️). With claim buttons `for public wishes only`, a wished card has a claim button, any other is claimed by a reaction.
- Kakera buttons sit on rolls of claimed cards, emoji names `kakeraP` (purple, free), `kakera` or `kakeraB` (blue), `kakeraT`, `kakeraG`, `kakeraY`, `kakeraO`, `kakeraR`, `kakeraW` (rainbow), `kakeraL` (light), `kakeraD` and `kakeraC`. A click pays out as `:kakeraG:player1 +354 ($k)`, a free one as `:kakeraP:(Free) player1 +135 ($k)` or with a space, `:kakeraB: (Free) player4 +174 ($k)` (purple always, other colours on a green button), a light one as `:kakeraL:breaks down into :kakeraY: + :kakeraB: => player1 +1,628 ($k)`, and a payout LetsSnipe did not click was clicked by hand; a click without power answers `player1, You can't react to kakera for 2h 01 min. ($ku)`.
- A claim: `💖 **player1** and **Pakunoda** are now married! 💖`, but players change that line with `$renameclaim`, so a claim is settled by the card itself: Mudae edits the claimed roll's footer to `Belongs to player1` within a second. The claim line only settles a claim where it keeps the default. A refused one: `For this server, you can claim once per interval of 3h. The next interval begins in **53** min.`
- `$dk`: `**+158**:kakera:added to your kakera collection! (**5,103** total).`, naming nobody and never a Discord reply, so LetsSnipe matches it to the oldest unanswered `$dk` like a roll. With power left it asks `You have enough power to react to kakera right now (100%). Do you really want to use $dk?` first, a `y` confirms. Sent about a second after another command or click it only got a 🛑 reaction and nothing was used
- `$tu` ends with `Stock: **6,898**:kakera:` in a full layout, the balance, and `$dk` with `(**5,103** total)`.
- `$daily` and `$channelrestrict`: no text, a ✅ reaction on the command.
- A premium command without premium (`$mk`), a plain message naming nobody: `This is a premium command! (Player Premium and/or Server Premium 2 & 3)`, then a Patreon link and a Mudae Store embed.
- A command not allowed in the channel: `Command RESTRICTED to other channels (use $channelrestrict <command> to allow it here as well)`.
- `$settings`: see A Server's Settings above; `· Exact minute of the reset: xx:08 ($setinterval)` gives the reset minute.
- `$overview`: `⚒️ Player Settings ⚒️` then `⭐ Player Premium 1 ⭐` (no premium line when free).
- `$wl <user id>`: an embed whose author reads `player4's Wishlist - 22/22 $wl, 4/4 $sw`, each wish a bold line, `⭐` on each starwish, `✅` on a wish someone owns, a footer `Page 1 / 2` with `wleft` and `wright` arrow buttons when the list runs over 20. Series wishes never show.
- `$help` answers by DM (`DM sent!` in the channel); the probe catches DMs too.

## Whose Roll Is Whose

A roll from a slash command (`/wa`) names its player in the message's `interaction_metadata.user`. Prefix rolls carry no link to the player who sent them, so LetsSnipe keeps a queue per channel of every roll command anyone sends, its own included (any case, `$Ma` too), and gives each roll Mudae posts to the oldest command still waiting (older than 15 s is dropped). `$dk` (`$dailykakera`) has its own queue the same way. A card that answers no queued command has no roller: it can still be claimed as a wish, never as a valuable card. Its own batch only counts rolls that came back to it.

## What A Solo Server Pays

- What cards are worth, from a log of 2,761 free rolls: 54 ka on average. The best claim to expect is 188 ka from 17 rolls, 259 from 34, 308 from 51, 346 from 68.
- What kakera pays: blue 135 to 198, teal 230 to 297, green 350 to 406, yellow 570 to 670, anything rarer 940 to 1,755. Of about 80 `$mk` buttons seen roughly 48% were blue, 36% teal, 8% green, 4% yellow and 4% rarer.
- Keys: each roll of an own character adds one. LVL 1 unlocks `$embedcolor`, 2 gives 10% more kakera, 3 turns teal and green on it into orange, 6 pays its value on every roll (4,500 at most per 3 h), 10 halves the click's power.
- `$oh` spawns 25 hidden sphere buttons for five clicks in 2 minutes (blue unveils three, teal one, purple is free), about 100 spheres a game. Without the Diamond badge there are no daily ones.
