using LetsSnipe.Data;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace LetsSnipe.Services.Storage;

public sealed class History(IDbContextFactory<LetsSnipeContext> contextFactory)
{
    // Rows A Failing Database Refused, Saved With The Next One
    private const int MostUnsaved = 200;
    private readonly List<object> _unsaved = [];
    private readonly SemaphoreSlim _saving = new(1, 1);

    // True When A Claim Came With The Row
    public event Action<bool>? Changed;

    public async Task AddActivityAsync(
        ulong guildId,
        ActivityKind kind,
        string text,
        string? link,
        Claim? claim,
        CancellationToken cancellationToken
    )
    {
        // A Claim Is Saved With Its Row At One Time
        var now = DateTimeOffset.UtcNow;
        var activity = new Activity
        {
            GuildId = guildId,
            OccurredAt = now,
            Kind = kind,
            Text = text.Length > 500 ? text[..500] : text,
            Link = link,
        };
        claim?.GuildId = guildId;
        claim?.ClaimedAt = now;
        await _saving.WaitAsync(cancellationToken);
        try
        {
            // Ponytail: Waits In Memory, A Restart Still Loses Them
            _unsaved.Add(activity);
            if (claim is not null)
            {
                _unsaved.Add(claim);
            }

            if (_unsaved.Count > MostUnsaved)
            {
                _unsaved.RemoveRange(0, _unsaved.Count - MostUnsaved);
            }

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            context.AddRange(_unsaved);
            await context.SaveChangesAsync(cancellationToken);
            claim ??= _unsaved.OfType<Claim>().FirstOrDefault();
            _unsaved.Clear();
        }
        finally
        {
            _saving.Release();
        }

        Changed?.Invoke(claim is not null);
    }

    public async Task<List<Claim>> RecentClaimsAsync(
        ulong guildId,
        int count,
        DateTimeOffset? after,
        CancellationToken cancellationToken
    )
    {
        // One Server's Newest First, Only After A Time When Given
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context
            .Claims.AsNoTracking()
            .Where(claim => claim.GuildId == guildId)
            .Where(claim => after == null || claim.ClaimedAt > after)
            .OrderByDescending(claim => claim.ClaimedAt)
            .Take(count)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Activity>> RecentActivityAsync(
        ulong guildId,
        int count,
        DateTimeOffset? after,
        CancellationToken cancellationToken
    )
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context
            .Activities.AsNoTracking()
            .Where(activity => activity.GuildId == guildId)
            .Where(activity => after == null || activity.OccurredAt > after)
            .OrderByDescending(activity => activity.OccurredAt)
            .Take(count)
            .ToListAsync(cancellationToken);
    }
}
