using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Discord;
using LetsSnipe.Data.ViewModels.Mudae;

namespace LetsSnipe.Data.Helpers;

public static partial class MudaeText
{
    public const ulong MudaeId = 432610292342587392;

    // Every Mudae Command That Spawns A Card
    private static readonly HashSet<string> s_rollWords =
    [
        "w",
        "h",
        "m",
        "wa",
        "ha",
        "ma",
        "wg",
        "hg",
        "mg",
        "mk",
        "waifu",
        "husbando",
        "marry",
    ];

    static MudaeText()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static string Normalize(string? text)
    {
        // Markdown, Invisible Marks And Custom Emoji Ids Mean Nothing Here
        var plain = (text ?? "")
            .Replace("**", "")
            .Replace("__", "")
            .Replace("~~", "")
            .Replace("​", "")
            .Replace('’', '\'');
        return CustomEmoji().Replace(plain, ":${name}:").Trim();
    }

    public static MudaeTimers ParseTimers(string? content)
    {
        var text = Normalize(content);
        var canClaim =
            Has(text, "you can claim right now") ? true
            : Has(text, "can't claim") ? false
            : (bool?)null;
        var claimMinutes = MinutesAfter(text, "next claim reset is in")
            ?? MinutesAfter(text, "can't claim for another");
        var rollsLimited = RollLimit().Match(text);
        var rolls = RollsLeft().Match(text);
        var mkRolls = MkRolls().Match(text);
        var resets = ResetStock().Match(text);
        var stock = DailyKakeraStock().Match(text);
        var dailyMinutes = MinutesAfter(text, "next $daily reset in");
        var dailyKakeraMinutes = MinutesAfter(text, "next $dk in")
            ?? MinutesAfter(text, "$dk available. next in");
        var kakeraMinutes = MinutesAfter(text, "can't react to kakera for");
        return new MudaeTimers
        {
            Owner = TimersOwner().Match(text) is { Success: true } owner
                ? owner.Groups["owner"].Value.Trim()
                : null,
            CanClaim = canClaim,
            ClaimResetMinutes = claimMinutes,
            RollsLeft = rolls.Success ? NumberOf(rolls.Groups["count"].Value) : null,
            MkRolls = mkRolls.Success ? NumberOf(mkRolls.Groups["count"].Value) : null,
            RollsResetMinutes = MinutesAfter(text, "next rolls reset in")
                ?? (rollsLimited.Success ? MinutesAfter(text, "uses per hour.") : null),
            RollsPerHour = rollsLimited.Success
                ? NumberOf(rollsLimited.Groups["count"].Value)
                : null,
            DailyReady =
                Has(text, "$daily is available") ? true
                : dailyMinutes is not null ? false
                : null,
            DailyMinutes = dailyMinutes,
            RollsResetStock = resets.Success ? NumberOf(resets.Groups["count"].Value) : null,
            DailyKakeraMinutes = dailyKakeraMinutes,
            DailyKakeraStock =
                stock.Success ? NumberOf(stock.Groups["count"].Value)
                : Has(text, "$dk is ready") ? 1
                : dailyKakeraMinutes is not null ? 0
                : null,
            DailyKakeraFull = Has(text, "$dk available. (max)") || Has(text, "$dk is ready"),
            KakeraReactMinutes = kakeraMinutes,
            Power = Power().Match(text) is { Success: true } power
                ? NumberOf(power.Groups["percent"].Value)
                : null,
            PowerCost = PowerCost().Match(text) is { Success: true } cost
                ? NumberOf(cost.Groups["percent"].Value)
                : null,
            OwnPowerCost = OwnPowerCost().Match(text) is { Success: true } own
                ? NumberOf(own.Groups["percent"].Value)
                : null,
            Kakera = KakeraStock().Match(text) is { Success: true } kakera
                ? NumberOf(kakera.Groups["count"].Value)
                : null,
        };
    }

    public static ServerRules? ParseRules(string? content)
    {
        // The $settings Page, Remembered For A Week
        var text = Normalize(content);
        if (!Has(text, "($setclaim)"))
        {
            return null;
        }

        return new ServerRules(
            NumberAfter(text, "claim reset: every"),
            NumberAfter(text, "exact minute of the reset: xx:"),
            NumberAfter(text, "claim reaction expires:")
        );
    }

    public static int? PremiumTierOf(string? content)
    {
        // $overview Names The Tier, Without One It Is Free
        var text = Normalize(content);
        if (!Has(text, "player settings"))
        {
            return null;
        }

        return PremiumTier().Match(text) is { Success: true } tier
            ? NumberOf(tier.Groups["tier"].Value)
            : 0;
    }

    public static string? OwnerOf(string? content)
    {
        // Replies To A Player Start With Their Name
        return ReplyOwner().Match(Normalize(content)) is { Success: true } owner
            ? owner.Groups["owner"].Value.Trim().TrimStart('@')
            : null;
    }

    public static bool IsRollCommand(string? content)
    {
        // Anyone's Prefix Roll, So Replies Match Their Sender
        return CommandWord(content) is { } word && s_rollWords.Contains(word);
    }

    public static bool IsDailyKakeraCommand(string? content)
    {
        // Its Reply Names Nobody, So It Matches Its Sender Too
        return CommandWord(content) is "dk" or "dailykakera";
    }

    private static string? CommandWord(string? content)
    {
        var text = (content ?? "").Trim();
        return text.StartsWith('$') ? text[1..].Split(' ', 2)[0].ToLowerInvariant() : null;
    }

    public static (string Owner, int Amount, KakeraColor? Color, bool Free)? KakeraGain(
        string? content
    )
    {
        // Purple Or Marked Free Cost No Power
        var match = KakeraGainLine().Match(Normalize(content));
        var color = KakeraColorOf(match.Groups["emoji"].Value);
        return match.Success
            ? (
                match.Groups["owner"].Value,
                NumberOf(match.Groups["amount"].Value) ?? 0,
                color,
                color == KakeraColor.Purple || match.Groups["free"].Success
            )
            : null;
    }

    public static bool AsksToUseDailyKakera(string? content)
    {
        // With Power Left Mudae Asks First, A y Confirms
        return Has(Normalize(content), "do you really want to use $d");
    }

    public static int? DailyKakeraGain(string? content)
    {
        return DailyKakeraLine().Match(Normalize(content)) is { Success: true } match
            ? NumberOf(match.Groups["amount"].Value)
            : null;
    }

    public static int? DailyKakeraTotal(string? content)
    {
        // The Balance After $dk, Like (5,103 total)
        return TotalLine().Match(Normalize(content)) is { Success: true } match
            ? NumberOf(match.Groups["total"].Value)
            : null;
    }

    public static (int? Balance, Dictionary<Badge, BadgeLevel> Badges)? ParseBadges(
        DiscordMessage message
    )
    {
        // The $k Page, Locked Badges Read ??? And Are Skipped
        var text = Normalize(message.Embed?.Description);
        if (message.AuthorId != MudaeId || !Has(text, "into power badges"))
        {
            return null;
        }

        return (
            BalanceOf(text),
            BadgeLine()
                .Matches(text)
                .ToDictionary(
                    match => Enum.Parse<Badge>(match.Groups["badge"].Value),
                    match => new BadgeLevel(
                        KakeraBook.LevelOf(match.Groups["level"].Value),
                        NumberOf(match.Groups["price"].Value)
                    )
                )
        );
    }

    public static (int Level, int? Price, List<int> Floors)? ParseTower(DiscordMessage message)
    {
        // The $kt Page Counts Floors And Ticks The Built Ones
        var text = Normalize(message.Embed?.Description);
        return
            message.AuthorId == MudaeId
            && TowerLevel().Match(text) is { Success: true } level
            && NumberOf(level.Groups["level"].Value) is { } built
            ? (
                built,
                NumberAfter(text, "the next level costs"),
                [
                    .. BuiltFloor()
                        .Matches(text)
                        .Select(match => int.Parse(match.Groups["floor"].Value)),
                ]
            )
            : null;
    }

    public static bool AsksToConfirm(DiscordMessage message)
    {
        // Mudae's y Or n Question Before Kakera Is Spent
        return message.AuthorId == MudaeId
            && ConfirmQuestion()
                .IsMatch(Normalize($"{message.Content}\n{message.Embed?.Description}"));
    }

    public static bool AsksToDivorce(DiscordMessage message, IReadOnlyList<string> names)
    {
        // Exactly These Cards, As Mudae Names Them Before Its Question
        if (
            !AsksToConfirm(message)
            || DivorceQuestion().Match(message.Content) is not { Success: true } question
        )
        {
            return false;
        }

        List<string> asked =
        [
            .. BoldName()
                .Matches(question.Groups["names"].Value)
                .Select(match => match.Groups["name"].Value),
        ];
        return asked.Count == names.Count
            && asked.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(names);
    }

    public static bool Mentions(DiscordMessage message, IReadOnlyList<string> names)
    {
        var text = Normalize($"{message.Content}\n{message.Embed?.Description}");
        return Has(text, "divorce") || names.Any(name => Has(text, name));
    }

    public static bool IsDivorced(DiscordMessage message)
    {
        return message.AuthorId == MudaeId && Has(Normalize(message.Content), "are now divorced");
    }

    public static IReadOnlyList<(string Name, int Kakera)>? HaremOf(
        DiscordMessage message,
        string? owner
    )
    {
        // Own $mm Pages Only, Keyed Or Marked Cards Stay
        if (
            message.AuthorId != MudaeId
            || owner is null
            || !string.Equals(
                Normalize(message.Embed?.AuthorName),
                $"{owner}'s harem",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return null;
        }

        return
        [
            .. HaremLine()
                .Matches(Normalize(message.Embed?.Description))
                .Where(match => !match.Groups["mark"].Success)
                .Select(match =>
                    (match.Groups["name"].Value.Trim(), NumberOf(match.Groups["value"].Value) ?? 0)
                ),
        ];
    }

    public static int? AskedPrice(DiscordMessage question)
    {
        return NumberAfter(
            Normalize($"{question.Content}\n{question.Embed?.Description}"),
            "want to spend"
        );
    }

    private static int? BalanceOf(string text)
    {
        return Balance().Match(text) is { Success: true } match
            ? NumberOf(match.Groups["count"].Value)
            : null;
    }

    public static bool IsTimers(string? content)
    {
        // The Rolls Line Shows On Every $tu Layout
        var text = Normalize(content);
        return RollsLeft().IsMatch(text) && (Has(text, "claim") || Has(text, "rolls reset"));
    }

    public static RolledCard? ParseRoll(DiscordMessage message)
    {
        // A Card Has A Picture, Name And Kakera Value
        if (
            message.AuthorId != MudaeId
            || message.Embed is not { AuthorName: { Length: > 0 } name, HasImage: true } embed
        )
        {
            return null;
        }

        var footer = Normalize(embed.FooterText);
        var lines = Normalize(embed.Description)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var value = lines
            .Select(line => KakeraValue().Match(line))
            .FirstOrDefault(match => match.Success);
        if (value is null || Paging().IsMatch(footer))
        {
            return null;
        }

        // Mudae Marks Each Series Wisher, Their $wl Never Lists It
        var wished = Has(Normalize(message.Content), "wished by");
        return new RolledCard(
            name.Trim(),
            NumberOf(value.Groups["value"].Value) ?? 0,
            CardOwner().Match(footer) is { Success: true } owner
                ? owner.Groups["owner"].Value
                : null,
            wished ? MentionsOf(message) : [],
            wished
                ?
                [
                    .. SeriesMention()
                        .Matches(message.Content)
                        .Select(match =>
                            ulong.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture)
                        ),
                ]
                : [],
            Has(string.Join('\n', lines), ":chaoskey:")
        );
    }

    public static (string Owner, string Name)? Married(string? content)
    {
        var match = MarriedLine().Match(EmojiName().Replace(Normalize(content), ""));
        return match.Success
            ? (match.Groups["owner"].Value.Trim(), match.Groups["name"].Value.Trim())
            : null;
    }

    public static IReadOnlyList<string>? WishlistOf(DiscordMessage message)
    {
        // Character Wishes And Starwishes Only, Series Wishes Never Show
        if (!WishlistHeader().IsMatch(Normalize(message.Embed?.AuthorName)))
        {
            return null;
        }

        return
        [
            .. Normalize(message.Embed?.Description)
                .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(line =>
                    EmojiName().Replace(line, "").Replace("⭐", "").Replace("✅", "").Trim('️', ' ')
                )
                .Where(name => name.Length > 0),
        ];
    }

    public static bool IsRollLimit(string? content)
    {
        return RollLimit().IsMatch(Normalize(content));
    }

    public static bool IsRestricted(string? content)
    {
        // A Command Not Allowed In This Channel
        return Has(Normalize(content), "command restricted");
    }

    public static bool IsPremiumCommand(string? content)
    {
        // $mk And The Like Without Premium
        return Has(Normalize(content), "this is a premium command");
    }

    public static (int Page, int Pages)? PageOf(string? footer)
    {
        return PageLine().Match(Normalize(footer)) is { Success: true } match
            ? (
                NumberOf(match.Groups["page"].Value) ?? 1,
                NumberOf(match.Groups["pages"].Value) ?? 1
            )
            : null;
    }

    public static int? ClaimRefusedMinutes(string? content)
    {
        // A Refused Claim, And When The Next One Opens
        var text = Normalize(content);
        return MinutesAfter(text, "the next interval begins in")
            ?? MinutesAfter(text, "can't claim another character for");
    }

    public static int? KakeraRefusedMinutes(string? content)
    {
        return MinutesAfter(Normalize(content), "can't react to kakera for");
    }

    public static KakeraColor? KakeraColorOf(string? emojiName)
    {
        // Dark And Chaos Count As The Rarest
        // Drawn As Letters The Names Carry A Number, KakeraC2
        return emojiName?.ToLowerInvariant().TrimEnd('1', '2', '3') switch
        {
            "kakerap" => KakeraColor.Purple,
            "kakera" or "kakerab" => KakeraColor.Blue,
            "kakerat" => KakeraColor.Teal,
            "kakerag" => KakeraColor.Green,
            "kakeray" => KakeraColor.Yellow,
            "kakerao" => KakeraColor.Orange,
            "kakerar" => KakeraColor.Red,
            "kakeraw" => KakeraColor.Rainbow,
            "kakeral" or "kakerad" or "kakerac" => KakeraColor.Light,
            _ => null,
        };
    }

    public static MessageButton? ClaimButtonOf(DiscordMessage message)
    {
        // Any Live Button Other Than Kakera Or Spheres
        return message.Buttons.FirstOrDefault(button =>
            !button.Disabled
            && KakeraColorOf(button.EmojiName) is null
            && !(button.EmojiName ?? "").StartsWith("sp", StringComparison.OrdinalIgnoreCase)
        );
    }

    private static IReadOnlyList<ulong> MentionsOf(DiscordMessage message)
    {
        return
        [
            .. message
                .MentionIds.Concat(
                    Mention()
                        .Matches(message.Content)
                        .Select(match =>
                            ulong.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture)
                        )
                )
                .Distinct(),
        ];
    }

    private static bool Has(string text, string phrase)
    {
        return text.Contains(phrase, StringComparison.OrdinalIgnoreCase);
    }

    private static int? MinutesAfter(string text, string phrase)
    {
        var start = text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return null;
        }

        // The Time Follows Its Phrase On The Same Line
        var match = DurationText().Match(text, start + phrase.Length);
        var hours = NumberOf(match.Groups["hours"].Value);
        var minutes = NumberOf(match.Groups["minutes"].Value);
        return hours is null && minutes is null ? null : ((hours ?? 0) * 60) + (minutes ?? 0);
    }

    private static int? NumberAfter(string text, string phrase)
    {
        var start = text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
        return
            start >= 0
            && FirstNumber().Match(text, start + phrase.Length) is { Success: true } match
            ? NumberOf(match.Groups["number"].Value)
            : null;
    }

    private static int? NumberOf(string text)
    {
        return int.TryParse(
            text.Replace(",", "").Replace(".", ""),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var number
        )
            ? number
            : null;
    }

    [GeneratedRegex(@"<a?:(?<name>\w+):\d+>")]
    private static partial Regex CustomEmoji();

    [GeneratedRegex(@":\w+:")]
    private static partial Regex EmojiName();

    [GeneratedRegex(@"<@!?(?<id>\d+)>")]
    private static partial Regex Mention();

    [GeneratedRegex(@"\(series\)\s*<@!?(?<id>\d+)>", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesMention();

    // Hours Then Minutes, Either Part Optional
    [GeneratedRegex(
        @"\G\s*(?:(?<hours>\d+)\s*h\s*)?(?:(?<minutes>\d+)\s*min)?(?=\W|$)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex DurationText();

    [GeneratedRegex(@"^(?<owner>[^,\n]{1,64}),\s*you\b", RegexOptions.IgnoreCase)]
    private static partial Regex TimersOwner();

    [GeneratedRegex(
        @"you have (?<count>\d[\d,]*)\s*(?:\([^)]*\)\s*)?rolls?(?:\s*\([^)]*\))?\s*left",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex RollsLeft();

    [GeneratedRegex(@"\(\+(?<count>\d[\d,]*)\s*\$mk\)", RegexOptions.IgnoreCase)]
    private static partial Regex MkRolls();

    [GeneratedRegex(
        @"the roulette is limited to (?<count>\d+) uses per hour",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex RollLimit();

    [GeneratedRegex(@"you have (?<count>\d+) rolls? resets? in stock", RegexOptions.IgnoreCase)]
    private static partial Regex ResetStock();

    [GeneratedRegex(@"page (?<page>\d+)\s*/\s*(?<pages>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PageLine();

    [GeneratedRegex(@"(?<count>\d+)\s*\$dk available", RegexOptions.IgnoreCase)]
    private static partial Regex DailyKakeraStock();

    [GeneratedRegex(@"power:\s*(?<percent>\d+)%", RegexOptions.IgnoreCase)]
    private static partial Regex Power();

    [GeneratedRegex(
        @"each kakera (?:button|reaction) consumes (?<percent>\d+)%",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex PowerCost();

    [GeneratedRegex(
        @"10\+ keys consume half the power \((?<percent>\d+)%\)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex OwnPowerCost();

    [GeneratedRegex(@"\+?(?<value>\d[\d,]*)\s*:kakera:")]
    private static partial Regex KakeraValue();

    // Paged Footers End In 98 / 106, Rolls Never Do
    [GeneratedRegex(@"\d+\s*/\s*\d+\s*$")]
    private static partial Regex Paging();

    [GeneratedRegex(@"belongs to (?<owner>[^\s~]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CardOwner();

    [GeneratedRegex(
        @"(?<owner>[\w@<][^\n]*?) and (?<name>.+?) are now married",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex MarriedLine();

    [GeneratedRegex(@"\G\s*\+?(?<number>\d[\d,]*)")]
    private static partial Regex FirstNumber();

    [GeneratedRegex(@"'s wishlist\s*-\s*\d+\s*/\s*\d+\s*\$wl", RegexOptions.IgnoreCase)]
    private static partial Regex WishlistHeader();

    [GeneratedRegex(@"player premium (?<tier>\d)", RegexOptions.IgnoreCase)]
    private static partial Regex PremiumTier();

    [GeneratedRegex(@"^(?<owner>[^,:\n]{1,64}),")]
    private static partial Regex ReplyOwner();

    [GeneratedRegex(
        @"^:(?<emoji>kakera\w*):\s*(?<free>\(free\)\s*)?([^\n]*=>\s*)?(?<owner>[^\s+]+)\s*\+(?<amount>\d[\d,]*)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex KakeraGainLine();

    [GeneratedRegex(
        @"\+(?<amount>\d[\d,]*)\s*:kakera:\s*added to your kakera collection",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex DailyKakeraLine();

    [GeneratedRegex(@"\((?<total>\d[\d,]*) total\)", RegexOptions.IgnoreCase)]
    private static partial Regex TotalLine();

    [GeneratedRegex(@"stock:\s*(?<count>\d[\d,]*)\s*:kakera:", RegexOptions.IgnoreCase)]
    private static partial Regex KakeraStock();

    [GeneratedRegex(@"you have (?<count>\d[\d,]*)\s*:kakera:", RegexOptions.IgnoreCase)]
    private static partial Regex Balance();

    [GeneratedRegex(
        @"(?<badge>Bronze|Silver|Gold|Sapphire|Ruby|Emerald|Diamond) (?<level>0|IV|I{1,3})\W+(?:Next level:\s*(?<price>\d[\d,]*)|Max reached)"
    )]
    private static partial Regex BadgeLine();

    [GeneratedRegex(@"your current level is\s*(:tow)?(?<level>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex TowerLevel();

    [GeneratedRegex(@"(☑|✅|check\w*:)\S*\s*\[(?<floor>\d+)\]")]
    private static partial Regex BuiltFloor();

    [GeneratedRegex(
        @"\by(es)?\s*/\s*n(o)?\b|do you (really )?want|are you sure|confirm",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex ConfirmQuestion();

    [GeneratedRegex(@"^(?<names>.+?):\s*do you confirm the divorce", RegexOptions.IgnoreCase)]
    private static partial Regex DivorceQuestion();

    [GeneratedRegex(@"\*\*(?<name>[^*]+)\*\*")]
    private static partial Regex BoldName();

    [GeneratedRegex(
        @"^(?:#[\d,]+ - )?(?<name>[^|\n]+?)(?<mark>\s*\|[^\n]*?)? (?<value>\d[\d,]*) ka$",
        RegexOptions.Multiline
    )]
    private static partial Regex HaremLine();

    private static bool SelfTestPasses()
    {
        // Real Mudae Replies, Full And Trimmed
        var ready = ParseTimers(
            "**player2**, you __can__ claim right now! The next claim reset is in **2h 32** min.\n"
                + "You have **17** rolls left. Next rolls reset in **6** min.\n"
                + "Next $daily reset in **17h 13 min**.\n"
                + "$dk is ready!\n"
                + "$rt is available!\n"
                + "**You can react to kakera right now!**\n"
                + "**Power: 110%**\n"
                + "Each kakera button consumes **36%** of your reaction power.\n"
                + "**Stock: 23,282<:kakera:469835869059153940>**"
        );
        var waiting = ParseTimers(
            "player2, you can't claim for another 14 min.\n"
                + "You have 0 (+3 $mk) rolls left. Next rolls reset in 14 min.\n"
                + "You can't react to kakera for 11 min.\n"
                + "Next $dk in 19h 26 min.\n"
                + "The cooldown of $rt is not over. Time left: 10h 12 min. ($rtu)"
        );
        var limited = ParseTimers(
            "some_player_12345, the roulette is limited to 10 uses per hour. **55** min left."
        );

        // A Premium Player's $tu, $settings And $overview
        var premium = ParseTimers(
            "**player1**, you can't claim for another **1h 37** min.\n"
                + "You have **8** rolls (+**1** $mk) left. Next rolls reset in **37** min.\n"
                + "Next $daily reset in **5h 44** min.\n\n"
                + "You __can__ react to kakera right now!\nPower: **100%**\n"
                + "Each kakera button consumes 100% of your reaction power.\n"
                + "Stock: **6,386**<:kakera:469835869059153940>\n\n"
                + "**1** $dk available. Next in **9h 39** min.\nYou may vote again in **10h 38** min."
        );
        var full = ParseTimers("**2** $dk available. (Max)\nYou may vote again in **10h 42** min.");
        var rules = ParseRules(
            "🛠️ __**Server Settings**__ 🛠️\n· Claim reset: every **180** min. ($setclaim)\n"
                + "· Exact minute of the reset: xx:**08** ($setinterval)\n"
                + "· Rolls per hour: **8** ($setrolls)\n"
                + "· Time before the claim reaction expires: **45** sec. ($settimer)"
        );

        // A $tu With A Reset In Stock
        var stocked = ParseTimers(
            "**player1**, you __can__ claim right now! The next claim reset is in **1h 01** min.\n"
                + "You have **0** rolls (+**1** $mk) left. Next rolls reset in **1** min.\n"
                + "You have **1** rolls reset in stock.\n\nNext $daily reset in **18h 02** min.\n"
                + "**1** $dk available. Next in **8h 59** min.\n"
                + "Each kakera button consumes 80% of your reaction power.\n"
                + "Your characters with 10+ keys consume half the power (40%)"
        );
        var embed = new MessageEmbed(
            "Mai Sakurajima",
            "Seishun Buta Yarou <:female:452463537508450304>\nAnimanga roulette · **1,494**<:kakera:469835869059153940>\nClaim Rank: #9",
            null,
            HasImage: true
        );
        var roll = ParseRoll(
            new DiscordMessage(
                1,
                2,
                3,
                MudaeId,
                "Wished by <@100000000000000001>",
                0,
                embed,
                [],
                []
            )
        );
        var owned = ParseRoll(
            new DiscordMessage(
                1,
                2,
                3,
                MudaeId,
                "",
                0,
                embed with
                {
                    Description =
                        "Kono Subarashii Sekai ni Shukufuku\nwo!\nClaims: #812\n55:kakera:",
                    FooterText = "Belongs to some_player_12345",
                },
                [],
                []
            )
        );
        // Rolls With A Footer, Series Wishes And $im Pages
        var footed = new MessageEmbed(
            "Yukari Takeba",
            "Persona 3\nClaims: #643\nLikes: #1,199\n**168**<:kakera:469835869059153940>\nReact with any emoji to claim!",
            "Yukari Takeba / Persona 3 - 168 ka",
            HasImage: true
        );
        var free = ParseRoll(new DiscordMessage(1, 2, 3, MudaeId, "", 0, footed, [], []));
        var series = ParseRoll(
            new DiscordMessage(
                1,
                2,
                3,
                MudaeId,
                "Wished by (Series) <@100000000000000002>",
                0,
                footed with
                {
                    FooterText = "⚠️ 2 ROLLS LEFT ⚠️  · Yukari Takeba / Persona 3 - 168 ka",
                },
                [],
                []
            )
        );
        var paged = ParseRoll(
            new DiscordMessage(
                1,
                2,
                3,
                MudaeId,
                "",
                0,
                footed with
                {
                    FooterText = "Belongs to player5 ~~ 98 / 106",
                },
                [],
                []
            )
        );
        var single = ParseTimers(
            "**player1**, you __can__ claim right now! The next claim reset is in **2h 45** min.\n"
                + "You have **1** roll (+**1** $mk) left. Next rolls reset in **45** min."
        );

        // Real $k And $kt Replies
        static DiscordMessage Page(string text) =>
            new(1, 2, 3, MudaeId, "", 0, new MessageEmbed(null, text, null, false), [], []);
        static DiscordMessage Said(string text) => new(1, 2, 3, MudaeId, text, 0, null, [], []);

        // Real $divorce And $mm Replies
        const string divorce =
            "**Chitoge Kirisaki**, **Kaori Miyazono**, **Nico Yazawa**: Do you confirm the divorce? "
            + "(y/n/yes/no)\nCharacters divorced by $divorce are also removed from the $restorelist "
            + "(+**964**<:kakera:469835869059153940>if you confirm)";
        var harem = new DiscordMessage(
            1,
            2,
            3,
            MudaeId,
            "",
            0,
            new MessageEmbed(
                "player1's harem",
                "​\nTotal value: **2,523**<:kakera:469835869059153940>\n\n"
                    + "Nao Tomori **353** ka\n**#13** - Ram | 🔑 **925** ka\nPingu **122** ka\n"
                    + "**#9,192** - Senor Pink **47** ka\nJade West **43** ka",
                "Page 1 / 2",
                false
            ),
            [],
            []
        );
        var badges = ParseBadges(
            Page(
                "You have **6,898**<:kakera:469835869059153940>!\n\nMelt your kakera into power badges:\n"
                    + "<:BronzeI:1> **Bronze I** · Next level: **2,000**<:kakera:2> +1 wishlist slot\n"
                    + "<:GoldIV:1> **Gold IV** · Max reached!\n"
                    + "<:SapphireI:1> **Sapphire I** · Next level: **10,000**<:kakera:2> +1 roll\n"
                    + "??? · Prerequisites: Bronze II + Silver II + Gold II or 2 badges IV\n"
                    + "**Diamond 0** · Next level: **12,000**<:kakera:2> +1 $ouroharvest"
            )
        );
        var tower = ParseTower(
            Page("Your current level is **0**\nThe next level costs **5,000**<:kakera:2>")
        );

        // Built Floors Show As An Emoji
        var builtTower = ParseTower(
            Page(
                "Your current level is <:tow1:811185249034960896>\nThe next level costs **10,000**<:kakera:2>\n[**9**] Gold keys\n☑️ [**10**] \u200b Light kakera\n[**11**] +1 roll"
            )
        );
        var question = Page(
            "Do you really want to spend **5,000**<:kakera:2>to reach the floor **<:tow1:3>**? (y/n/yes/no)"
        );

        // A Player's $wl Read By Id, Stars Mark Starwishes
        var wishlist = WishlistOf(
            new DiscordMessage(
                1,
                2,
                3,
                MudaeId,
                "",
                0,
                new MessageEmbed(
                    "player3's Wishlist - 12/21 $wl, 3/3 $sw",
                    "**Reze** ⭐\n**Aqua** ⭐\n**Strawberry Shortcake**\n**Saber** ✅<:kakera:469835869059153940>",
                    null,
                    HasImage: false
                ),
                [],
                []
            )
        );
        return wishlist is ["Reze", "Aqua", "Strawberry Shortcake", "Saber"]
            && ready
                is {
                    Owner: "player2",
                    CanClaim: true,
                    ClaimResetMinutes: 152,
                    RollsLeft: 17,
                    RollsResetMinutes: 6,
                    DailyReady: false,
                    DailyMinutes: 1033,
                    DailyKakeraFull: true,
                    Power: 110,
                    PowerCost: 36,
                }
            && waiting
                is {
                    CanClaim: false,
                    ClaimResetMinutes: 14,
                    RollsLeft: 0,
                    MkRolls: 3,
                    KakeraReactMinutes: 11,
                    DailyKakeraStock: 0,
                    DailyKakeraMinutes: 1166,
                }
            && limited is { RollsResetMinutes: 55, RollsPerHour: 10 }
            && stocked
                is {
                    RollsLeft: 0,
                    MkRolls: 1,
                    RollsResetStock: 1,
                    DailyKakeraStock: 1,
                    DailyKakeraFull: false,
                    DailyKakeraMinutes: 539,
                    PowerCost: 80,
                    OwnPowerCost: 40,
                }
            && IsTimers("You have **0** rolls left. Next rolls reset in **49** min.")
            && !IsTimers("💖 **player2** and **Pakunoda** are now married! 💖")
            && roll
                is {
                    Name: "Mai Sakurajima",
                    Kakera: 1494,
                    IsClaimed: false,
                    WishedBy: [100000000000000001],
                    SeriesWishedBy: [],
                }
            && owned is { Kakera: 55, Owner: "some_player_12345", WishedBy: [] }
            && Married("💖 **player2** and **Pakunoda** are now married! 💖")
                == ("player2", "Pakunoda")
            && Married("💖 **player1** **Mai Zenin** are french kissing right now!! 💖") is null
            && ClaimRefusedMinutes(
                "@player2, For this server, you can claim once per interval of 3h. The next interval begins in **53** min."
            ) == 53
            && KakeraColorOf("kakeraP") == KakeraColor.Purple
            && KakeraColorOf("kakeraW") == KakeraColor.Rainbow
            && KakeraColorOf("kakeraB") == KakeraColor.Blue
            && KakeraColorOf("kakeraC2") == KakeraColor.Light
            && KakeraColorOf("💖") is null
            && premium
                is {
                    Owner: "player1",
                    CanClaim: false,
                    ClaimResetMinutes: 97,
                    RollsLeft: 8,
                    MkRolls: 1,
                    DailyMinutes: 344,
                    DailyKakeraStock: 1,
                    DailyKakeraMinutes: 579,
                    DailyKakeraFull: false,
                    Power: 100,
                    PowerCost: 100,
                }
            && full is { DailyKakeraStock: 2, DailyKakeraFull: true }
            && rules is { ClaimMinutes: 180, ResetMinute: 8, ClaimSeconds: 45 }
            && IsRestricted("Command RESTRICTED to other channels (use $channelrestrict <command>)")
            && IsPremiumCommand(
                "This is a premium command! (Player Premium and/or Server Premium 2 & 3)"
            )
            && !IsPremiumCommand("Something else")
            && PageOf("Page 1 / 2") == (1, 2)
            && PremiumTierOf("**⚒️ __Player Settings__** ⚒️\n⭐ Player Premium 1 ⭐") == 1
            && PremiumTierOf("**⚒️ __Player Settings__** ⚒️\n· Western animanga series") == 0
            && PremiumTierOf("Something else") is null
            && OwnerOf("**player3**, the roulette is limited to 16 uses per hour.") == "player3"
            && IsRollCommand("$wa")
            && IsRollCommand("$MK extra")
            && !IsRollCommand("$tu")
            && KakeraGain("<:kakeraG:609264166381027329>**player1 +354** ($k)")
                == ("player1", 354, KakeraColor.Green, false)
            && KakeraGain("<:kakeraP:609264156347990016>(Free) **player1 +135** ($k)")
                == ("player1", 135, KakeraColor.Purple, true)
            && KakeraGain("<:kakeraY:609264174090289172>(Free) **player1 +620** ($k)")
                == ("player1", 620, KakeraColor.Yellow, true)
            && KakeraGain("Something else") is null
            && KakeraGain("<:kakeraB:609264156347990016> (Free) **player4 +174** ($k)")
                == ("player4", 174, KakeraColor.Blue, true)
            && KakeraGain(
                "<:kakeraL:1>breaks down into <:kakeraY:2> + <:kakeraB:3> => **player1 +1,628** ($k)"
            ) == ("player1", 1628, KakeraColor.Light, false)
            && free is { Name: "Yukari Takeba", Kakera: 168, IsClaimed: false, WishedBy: [] }
            && series
                is {
                    Kakera: 168,
                    WishedBy: [100000000000000002],
                    SeriesWishedBy: [100000000000000002],
                }
            && paged is null
            && single is { RollsLeft: 1, MkRolls: 1, CanClaim: true }
            && IsRollCommand("$Ma")
            && badges is { Balance: 6898, Badges.Count: 4 }
            && badges.Value.Badges[Badge.Bronze] == new BadgeLevel(1, 2000)
            && badges.Value.Badges[Badge.Gold] == new BadgeLevel(4, null)
            && badges.Value.Badges[Badge.Sapphire] == new BadgeLevel(1, 10000)
            && badges.Value.Badges[Badge.Diamond] == new BadgeLevel(0, 12000)
            && tower is (0, 5000, { Count: 0 })
            && builtTower is (1, 10000, [10])
            && AsksToDivorce(Said(divorce), ["Chitoge Kirisaki", "kaori miyazono", "Nico Yazawa"])
            && !AsksToDivorce(Said(divorce), ["Chitoge Kirisaki", "Kaori Miyazono"])
            && !AsksToDivorce(Said(divorce), ["Chitoge", "Kaori Miyazono", "Nico Yazawa"])
            && !AsksToDivorce(Said("**Rin**, this character doesn't exist! (RIN)"), ["Rin"])
            && IsDivorced(Said("💔 **Rin** and **player6** are now divorced. 💔 (+**161**)"))
            && !IsDivorced(Said(divorce))
            && HaremOf(harem, "Player1")
                is [("Nao Tomori", 353), ("Pingu", 122), ("Senor Pink", 47), ("Jade West", 43)]
            && HaremOf(harem, "player5") is null
            && HaremOf(Page("player1's harem"), "player1") is null
            && AsksToConfirm(question)
            && AskedPrice(question) == 5000
            && AskedPrice(Page("Are you sure? (y/n)")) is null
            && ParseBadges(Page("Your current level is 0")) is null
            && ParseTower(Page("Melt your kakera into power badges:")) is null
            && DailyKakeraTotal("**+158**<:kakera:1>added! (**5,103** total).") == 5103
            && AsksToConfirm(Page("Buy Sapphire II for 10,000? (y/n)"))
            && !AsksToConfirm(Page("You have 5 rolls"))
            && IsDailyKakeraCommand("$DK")
            && IsDailyKakeraCommand("$dailykakera")
            && !IsDailyKakeraCommand("$dkx")
            && !IsDailyKakeraCommand("dk")
            && DailyKakeraGain(
                "**+221**<:kakera:469835869059153940>added to your kakera collection! (**1,096** total)."
            ) == 221
            && AsksToUseDailyKakera(
                "You have enough power to react to kakera right now (**100%**). Do you really want to use $dk? (y/n)"
            );
    }
}
