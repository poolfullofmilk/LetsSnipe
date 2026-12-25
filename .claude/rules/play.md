---
paths:
  - "LetsSnipe.Services/Mudae/**"
  - "LetsSnipe.Services/Storage/UserSettings.cs"
  - "LetsSnipe.Data/ViewModels/Mudae/**"
  - "LetsSnipe.Data/Helpers/Odds.cs"
  - "LetsSnipe.Data/Helpers/UpgradePlanner.cs"
  - "LetsSnipe.Data/Helpers/Chance.cs"
---

# How It Plays

Mudae's side of every rule is in `mudae.md`.

## The Loop And The Hour

- One server, one loop. A new server or roll channel replaces it, the private channel applies live, only Start, Stop or another token reconnects. A settings change sends no Mudae command by itself.
- One session an hour sends all that is due in one go. The Roll Time moment is drawn from `RollSeed`, kept for good and mixed by `Chance.Seeded`, because `HashCode` changes with every process.
- Solo rolls day and night, only Lay Low sleeps.
- Lay Low rests three hours in four. In half of all hours it is also away and takes nothing from others' rolls.
- Asleep or `Restricted`, the loop sends nothing and the timers move on by themselves.
- Nights and claim days use the process's local time, so a host needs `TZ`.
- Every wait before something Discord sees is random (`Chance`), except the fixed `HumanPause` of an own roll's claim in Lay Low.
- A roll command goes after 8 to 15 quiet seconds in the roll channel, in a batch only the first, at the latest 2 minutes before the reset. Reactions, clicks and a `y` or `n` never wait.
- Stop sources of replaced loops are never disposed, the session's own frees them. Claims and clicks are fire and forget on purpose, each catches its own failures.
- Rolls go only while the claim is open, `$mk` also with the claim spent. With the hourly count unknown, as after an event card, it rolls until Mudae's limit reply.
- A `$tu` that finds the claim open and rolls left lets the hour's session run once more.
- `newest.json` holds when the newest copy started. An older one still running reads that each round and sends nothing: Azure once kept both for five minutes and both rolled.

## Claims

- A wanted card is reserved on the receive thread the moment it lands, before anything else can spend the claim.
- A card with no known roller is never claimed, not even an own wish.
- A claim is settled by the card's footer, because players change the claim line. One unsettled after 30 s gets a `$tu`: a spent claim means it is ours, an open one that it was missed.
- An event card costs no claim and is never owned: it is pressed only when an own batch rolls it, and never counts as a card to claim or value.
- `$rt` goes out in a session that finds the claim spent and rolls left. A refusal names the time left, else the `$tu` after it says whether it worked.
- `ClaimBest` takes the best open card once it is worth more than waiting (`Odds.BestOf` over the rolls still to come). In Solo it is decided only 10 s before the window closes.
- Solo claims on own rolls only. Lay Low with Claim From Others also takes a picked player's wish or a card over Only Above on others' rolls (everyone's while nobody is picked), two a day.
- Picking another server turns Claim From Others off and forgets the picked players.

## Kakera And Power

- LetsSnipe clicks on its own rolls and on own cards others roll, never takes another player's kakera.
- Free buttons (purple, green background) go first, then what pays most.
- Below green a click needs half cost, power that would pass 100% within the hour, or for teal a waiting `$dk`.
- A green or better short of power waits while the card is open, else spends the `$dk` mid batch on an own roll.
- Power is tracked to the second because Mudae shows it rounded down. A click takes its cost when chosen and gets it back on a `(Free)` payout or when Discord refuses it, never after a timeout, where it may have arrived.
- A `$dk` refills power only with Gold IV, and is taken for a refill while the badges are still unknown (`RefillsPower`).
- A hand click that paid costs the full rate, a known limit.

## Upgrades And Divorces

- `UpgradePlanner` picks the route with the most kakera after a year over badges and tower floors 8, 10 and 11. Kakera buys nothing else, and at 90 days a free account found nothing worth buying and saved for no reason.
- Known limits: the first tower only, Diamond left out (spheres only), the share of power used is fitted to a full simulation.
- One purchase a session, only with the whole price in hand. A question over the planned price gets no `y`. `$k` and `$kt` then tell whether it worked, and one that failed rests for a day.
- A badge price or refund typed by anyone in the roll or private channel, or a purchase the owner types there, makes the next session read `$k` and `$kt` again.
- Divorce Low Cards takes every own card under the set value, 20 a command. A card with a key or a `$note` stays, wishes are invisible in the harem, so a wished low card needs a `$note` or it goes. A name holding `$` is skipped.
- `y` goes only to a question naming exactly those cards, anything else gets `n`.
- Turning it on divorces nothing: the first automatic run comes 20 to 28 hours later. Divorce Now asks, then runs at once.

## Asking Little

- `$tu` goes out only: at a start without fresh timers, on Check Now, after an outage Discord could not resume, after a failed round, after an unsettled claim or unanswered `$dk`, after a purchase or `$rt`, and every 20 to 28 hours.
- Retries start at 2 minutes and double to about two hours, plus up to half again.
- `$overview`, `$k` and `$kt` are asked again after 6 to 8 days. `$settings` only on Check Now or when a new loop finds it that old.
- Saved timers hold 20 to 28 hours and the claim clock for good, so a restart asks nothing.
- In Lay Low `$settings`, `$overview`, `$k`, `$kt` and `$wl` go to the private channel. One refused there goes to the roll channel, `$wl` never does and waits for Check Now.
- A picked player's `$wl` is read when missing, after 20 to 28 hours, and once per card name when a card says they wish it but their list lacks it.

## The Reset Clock

- Claims and rolls reset on one server clock, so one exact claim reset per channel in `MudaeMemory.ClaimResets` gives every later one.
- Mudae rounds minutes up: a reading a minute late is put back, one a minute early moves the clock, further off means the server moved.
- Another player's `$tu` or claim refusal fills unknown resets. Everything else in it is theirs.
