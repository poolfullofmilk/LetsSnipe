using Azure;
using Azure.Communication.Email;
using LetsShared.Look;
using LetsSnipe.Data;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Services.Discord;
using LetsSnipe.Services.Mudae;
using LetsSnipe.Services.Storage;
using LetsSnipe.Web.Components;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MudBlazor;
using MudBlazor.Services;
using Serilog;
using Serilog.Events;

namespace LetsSnipe.Web;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Console Logs, Which Azure's Log Stream Shows
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .MinimumLevel.Override(
                "LetsSnipe",
                builder.Environment.IsDevelopment()
                    ? LogEventLevel.Debug
                    : LogEventLevel.Information
            )
            .WriteTo.Console(
                theme: Serilog.Sinks.SystemConsole.Themes.AnsiConsoleTheme.Code,
                outputTemplate: "\e[90m[{Timestamp:yyyy-MM-dd HH:mm:ss}]\e[0m [{Level:t4}] \e[36m{SourceContext}\e[0m{NewLine}    {Message:lj}{NewLine}{Exception}"
            )
            .CreateLogger();
        builder.Host.UseSerilog();

        // Closed Pages Are Forgotten Soon, The Plan's Memory Is Shared
        builder
            .Services.AddRazorComponents()
            .AddInteractiveServerComponents(options =>
            {
                options.DisconnectedCircuitMaxRetained = 5;
                options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(1);
            });
        builder.Services.AddMudServices(configuration =>
            AppTheme.SetSnackbars(configuration.SnackbarConfiguration)
        );

        // Claims And Activity In The Database, Settings In A File
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection String DefaultConnection Not Found");
        builder.Services.AddPooledDbContextFactory<LetsSnipeContext>(options =>
            options.UseSqlServer(connectionString, sqlOptions =>
                sqlOptions
                    .EnableRetryOnFailure()
                    .MigrationsHistoryTable("__EFMigrationsHistory", LetsSnipeContext.Schema)
            )
        );

        // A Six Digit PIN From Azure Guards Every Page
        var pinGate = new PinGate(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton(pinGate);
        builder
            .Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(AppInfo.DataDirectory, "Keys")))
            .SetApplicationName(AppInfo.DisplayName);
        builder
            .Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/Login";
                options.Cookie.Name = AppInfo.DisplayName;
                options.ExpireTimeSpan = PinGate.Remembered;
                options.SlidingExpiration = true;
                options.Events.OnValidatePrincipal = context =>
                {
                    // A Changed PIN Signs Every Browser Out
                    if (!pinGate.Matches(context.Principal))
                    {
                        context.RejectPrincipal();
                    }

                    return Task.CompletedTask;
                };
            });
        builder.Services.AddAuthorization(options =>
        {
            // Without A PIN On This PC Every Page Stays Open
            if (pinGate.IsOpen)
            {
                options.DefaultPolicy = new AuthorizationPolicyBuilder()
                    .RequireAssertion(_ => true)
                    .Build();
            }
        });
        builder.Services.AddCascadingAuthenticationState();

        builder.Services.AddSingleton<History>();
        builder.Services.AddSingleton<DiscordGateway>();
        builder.Services.AddSingleton<MudaeAgent>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<MudaeAgent>());

        var application = builder.Build();

        // A Sleeping Database Never Holds Up The Start
        _ = MigrateAsync(application);

        var agent = application.Services.GetRequiredService<MudaeAgent>();
        agent.OnlyUserId = ulong.TryParse(builder.Configuration["DiscordId"], out var onlyUserId)
            ? onlyUserId
            : null;

        // Claims Mailed Through Azure, When Set Up
        if (
            builder.Configuration["Email:ConnectionString"] is { Length: > 0 } connection
            && builder.Configuration["Email:SenderEmail"] is { Length: > 0 } sender
            && builder.Configuration["NotifyEmail"] is { Length: > 0 } recipient
        )
        {
            var email = new EmailClient(connection);
            agent.Notify = (subject, html) =>
                email.SendAsync(WaitUntil.Started, sender, recipient, subject, html);
        }

        application.UseAuthentication();
        application.UseAuthorization();
        application.UseAntiforgery();
        application.MapStaticAssets();
        application.MapRazorComponents<App>().AddInteractiveServerRenderMode();

        // The Sign In Page's Ticket Becomes The Cookie Here
        application.MapGet(
            "/Login/Finish",
            async (HttpContext context, string? ticket, string? returnUrl) =>
            {
                if (!pinGate.TryFinish(ticket, out var remember))
                {
                    return Results.Redirect("/Login");
                }

                await context.SignInAsync(
                    pinGate.Principal(),
                    new AuthenticationProperties
                    {
                        IsPersistent = remember,
                        ExpiresUtc = remember ? null : DateTimeOffset.UtcNow + PinGate.Forgotten,
                    }
                );
                return Results.LocalRedirect(PinGate.LocalOrHome(returnUrl));
            }
        );
        application.MapGet("/Logout", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.Redirect("/Login");
        });

        // Local Only, Sends A Mudae Command And Returns The Replies
        if (application.Environment.IsDevelopment())
        {
            application
                .MapPost(
                    "/Dev/Command",
                    async (HttpRequest request, MudaeAgent agent, ulong? channel) =>
                    {
                        using var reader = new StreamReader(request.Body);
                        var command = await reader.ReadToEndAsync();
                        return Results.Json(
                            await agent.ProbeAsync(
                                command,
                                channel,
                                request.HttpContext.RequestAborted
                            )
                        );
                    }
                )
                .DisableAntiforgery();
        }
        await application.RunAsync();
    }

    private static async Task MigrateAsync(WebApplication application)
    {
        // Every Start Brings The Database Up To Date
        var contextFactory = application.Services.GetRequiredService<
            IDbContextFactory<LetsSnipeContext>
        >();
        var stopping = application.Lifetime.ApplicationStopping;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await using var context = await contextFactory.CreateDbContextAsync(stopping);
                await context.Database.MigrateAsync(stopping);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Rows Wait In Memory Until It Works
                Log.Warning("Failed To Reach The Database: Error={Type}", exception.GetType().Name);
                await Task.Delay(TimeSpan.FromMinutes(1), stopping);
            }
        }
    }
}
