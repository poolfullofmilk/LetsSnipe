using LetsSnipe.Data;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LetsSnipe.Services.Storage;

public sealed class History(
    IDbContextFactory<LetsSnipeContext> contextFactory,
    ILogger<History> logger
) : BackgroundService
{
    private const int MostUnsaved = 200;
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly List<object> _unsaved = [];
    private readonly SemaphoreSlim _added = new(0);
    private bool _failing;

    public event Action<bool>? Changed;

    public void Add(ulong guildId, ActivityKind kind, string text, string? link, Claim? claim)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            _unsaved.Add(
                new Activity
                {
                    GuildId = guildId,
                    OccurredAt = now,
                    Kind = kind,
                    Text = text.Length > 500 ? text[..500] : text,
                    Link = link,
                }
            );
            if (claim is not null)
            {
                claim.GuildId = guildId;
                claim.ClaimedAt = now;
                _unsaved.Add(claim);
            }

            if (_unsaved.Count > MostUnsaved)
            {
                _unsaved.RemoveRange(0, _unsaved.Count - MostUnsaved);
            }
        }

        _added.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await _added.WaitAsync(
                _failing ? s_retryDelay : Timeout.InfiniteTimeSpan,
                stoppingToken
            );
            await SaveAsync(CancellationToken.None);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await SaveAsync(cancellationToken);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        List<object> rows;
        lock (_gate)
        {
            rows = [.. _unsaved];
        }

        try
        {
            if (rows.Count > 0)
            {
                await using var context = await contextFactory.CreateDbContextAsync(
                    cancellationToken
                );
                context.AddRange(rows);
                await context.SaveChangesAsync(cancellationToken);
                lock (_gate)
                {
                    _unsaved.RemoveAll(rows.Contains);
                }

                Changed?.Invoke(rows.Exists(row => row is Claim));
            }

            _failing = false;
        }
        catch (Exception exception)
        {
            if (!_failing)
            {
                logger.LogError("Failed To Save Activity: Error={Type}", exception.GetType().Name);
            }

            _failing = true;
        }
    }

    public async Task<List<Claim>> RecentClaimsAsync(
        ulong guildId,
        int count,
        DateTimeOffset? after,
        CancellationToken cancellationToken
    )
    {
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
