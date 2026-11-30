using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Core;
using NexusWatch.Server.Data;
using NexusWatch.Server.Security;
using NexusWatch.Server.Services;

namespace NexusWatch.Server.Api;

public sealed record RuleRequest(
    string Name, string Metric, ComparisonOperator Operator, double? InformationThreshold, double? WarningThreshold,
    double? CriticalThreshold, int ForSeconds, int CooldownSeconds, bool Enabled, Guid? DeviceId, Guid? GroupId,
    string? Environment, string? Tag, string? DimensionFilter);

public sealed class RuleValidator : AbstractValidator<RuleRequest>
{
    public RuleValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Metric).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Operator).IsInEnum();
        RuleFor(x => x.ForSeconds).InclusiveBetween(0, 86400);
        RuleFor(x => x.CooldownSeconds).InclusiveBetween(0, 86400);
        RuleFor(x => x.Environment).MaximumLength(64);
        RuleFor(x => x.Tag).MaximumLength(64);
        RuleFor(x => x.DimensionFilter).MaximumLength(256);
        RuleFor(x => x).Must(x => x.WarningThreshold is not null || x.CriticalThreshold is not null || x.InformationThreshold is not null)
            .WithName("thresholds").WithMessage("At least one threshold is required.");
        // Levels must get stricter with severity in the direction of the comparison.
        RuleFor(x => x).Must(Ordered).WithName("thresholds")
            .WithMessage("Thresholds must become stricter from Information to Warning to Critical.");
    }

    private static bool Ordered(RuleRequest r)
    {
        var values = new[] { r.InformationThreshold, r.WarningThreshold, r.CriticalThreshold }.OfType<double>().ToList();
        var greater = r.Operator is ComparisonOperator.GreaterThan or ComparisonOperator.GreaterOrEqual;
        return values.Zip(values.Skip(1)).All(p => greater ? p.First <= p.Second : p.First >= p.Second);
    }
}

public static class AlertRulesApi
{
    public static void MapAlertRulesApi(this IEndpointRouteBuilder app)
    {
        var rules = app.MapGroup("/api/v1/alert-rules").RequireAuthorization(Perm.Read);
        rules.MapGet("/", async (NexusDbContext db, CancellationToken ct) =>
            Results.Ok(await db.AlertRules.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct)));

        static void Apply(AlertRule rule, RuleRequest r)
        {
            rule.Name = r.Name; rule.Metric = r.Metric; rule.Operator = r.Operator;
            rule.InformationThreshold = r.InformationThreshold; rule.WarningThreshold = r.WarningThreshold;
            rule.CriticalThreshold = r.CriticalThreshold; rule.ForSeconds = r.ForSeconds; rule.CooldownSeconds = r.CooldownSeconds;
            rule.Enabled = r.Enabled; rule.DeviceId = r.DeviceId; rule.GroupId = r.GroupId; rule.Environment = r.Environment;
            rule.Tag = r.Tag; rule.DimensionFilter = r.DimensionFilter;
        }

        static string Summary(AlertRule r) =>
            $"{r.Name}: {r.Metric} {r.Operator} info={r.InformationThreshold} warn={r.WarningThreshold} crit={r.CriticalThreshold} enabled={r.Enabled}";

        rules.MapPost("/", async (RuleRequest request, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var rule = new AlertRule();
            Apply(rule, request);
            db.AlertRules.Add(rule);
            audit.Add("alert_rule.create", "alert_rule", rule.Id, Summary(rule));
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/alert-rules/{rule.Id}", new { rule.Id });
        }).RequireAuthorization(Perm.RulesManage).Validate<RuleRequest>();

        rules.MapPut("/{id:guid}", async (Guid id, RuleRequest request, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var rule = await db.AlertRules.FindAsync([id], ct);
            if (rule is null) return Results.NotFound();
            Apply(rule, request);
            audit.Add("alert_rule.update", "alert_rule", id, Summary(rule));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Perm.RulesManage).Validate<RuleRequest>();

        rules.MapDelete("/{id:guid}", async (Guid id, NexusDbContext db, AuditService audit, CancellationToken ct) =>
        {
            var rule = await db.AlertRules.FindAsync([id], ct);
            if (rule is null) return Results.NotFound();
            db.AlertRules.Remove(rule);
            audit.Add("alert_rule.delete", "alert_rule", id, rule.Name);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Perm.RulesManage);
    }
}
