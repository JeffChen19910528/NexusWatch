using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;
using Severity = NexusWatch.Core.Severity;

namespace NexusWatch.Server.Api;

public sealed record ChannelRequest(
    string Name, ChannelType Type, bool Enabled, string? Target, string? Secret, Severity MinimumSeverity, bool SendRecovery, int MaxPerHour);

public sealed class ChannelValidator : AbstractValidator<ChannelRequest>
{
    public ChannelValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.MinimumSeverity).IsInEnum();
        RuleFor(x => x.MaxPerHour).InclusiveBetween(1, 1000);
        RuleFor(x => x.Target).MaximumLength(1000);
        RuleFor(x => x.Secret).MaximumLength(256);
        RuleFor(x => x.Target).Must(t => Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo == "")
            .When(x => x.Type == ChannelType.Webhook).WithMessage("An http(s) URL without embedded credentials is required.");
        RuleFor(x => x.Target).Must(t => t is not null && t.Split(',', StringSplitOptions.TrimEntries).All(a => MimeKit.MailboxAddress.TryParse(a, out var m) && m.Address.Contains('@')))
            .When(x => x.Type == ChannelType.Email).WithMessage("A comma separated list of email addresses is required.");
    }
}

public static class NotificationChannelsApi
{
    public static void MapNotificationChannelsApi(this IEndpointRouteBuilder app)
    {
        var channels = app.MapGroup("/api/v1/notification-channels").RequireAuthorization(Perm.RulesManage);
        channels.MapGet("/", async (NexusDbContext db, CancellationToken ct) => Results.Ok(
            await db.NotificationChannels.AsNoTracking().OrderBy(c => c.Name).Select(c => new
            {
                c.Id, c.Name, c.Type, c.Enabled, c.Target, hasSecret = c.ProtectedSecret != null, c.MinimumSeverity, c.SendRecovery, c.MaxPerHour,
            }).ToListAsync(ct)));

        static void ApplyChannel(NotificationChannel c, ChannelRequest r, SecretProtector protector)
        {
            c.Name = r.Name; c.Type = r.Type; c.Enabled = r.Enabled; c.Target = r.Target ?? "";
            c.ProtectedSecret = protector.Protect(r.Secret, c.ProtectedSecret);
            c.MinimumSeverity = r.MinimumSeverity; c.SendRecovery = r.SendRecovery; c.MaxPerHour = r.MaxPerHour;
        }

        // Only names and types are audited: webhook URLs often embed tokens.
        channels.MapPost("/", async (ChannelRequest request, NexusDbContext db, SecretProtector protector, AuditService audit, CancellationToken ct) =>
        {
            var channel = new NotificationChannel();
            ApplyChannel(channel, request, protector);
            db.NotificationChannels.Add(channel);
            audit.Add("notification_channel.create", "notification_channel", channel.Id, $"{channel.Name} ({channel.Type})");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/notification-channels/{channel.Id}", new { channel.Id });
        }).Validate<ChannelRequest>();

        channels.MapPut("/{id:guid}", async (Guid id, ChannelRequest request, NexusDbContext db, SecretProtector protector, AuditService audit, CancellationToken ct) =>
        {
            var channel = await db.NotificationChannels.FindAsync([id], ct);
            if (channel is null) return Results.NotFound();
            ApplyChannel(channel, request, protector);
            audit.Add("notification_channel.update", "notification_channel", id, $"{channel.Name} ({channel.Type})");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).Validate<ChannelRequest>();

        channels.MapDelete("/{id:guid}", async (Guid id, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var channel = await db.NotificationChannels.FindAsync([id], ct);
            if (channel is null) return Results.NotFound();
            db.NotificationChannels.Remove(channel);
            audit.Add("notification_channel.delete", "notification_channel", id, channel.Name);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        channels.MapPost("/{id:guid}/test", async (Guid id, ChannelTester tester, CancellationToken ct) =>
            await tester.TestAsync(id, ct) is { } result ? Results.Ok(result) : Results.NotFound());
    }
}
