using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NexusWatch.Core;

namespace NexusWatch.Server.Data;

public class AppUser : IdentityUser
{
    public string? DisplayName { get; set; }
}

public class NexusDbContext(DbContextOptions<NexusDbContext> options) : IdentityDbContext<AppUser, IdentityRole, string>(options)
{
    public DbSet<MonitoredDevice> Devices => Set<MonitoredDevice>();
    public DbSet<DeviceGroup> DeviceGroups => Set<DeviceGroup>();
    public DbSet<DeviceTag> DeviceTags => Set<DeviceTag>();
    public DbSet<DeviceRelationship> DeviceRelationships => Set<DeviceRelationship>();
    public DbSet<MonitoringAgent> Agents => Set<MonitoringAgent>();
    public DbSet<AgentCredential> AgentCredentials => Set<AgentCredential>();
    public DbSet<EnrollmentToken> EnrollmentTokens => Set<EnrollmentToken>();
    public DbSet<MetricDefinition> MetricDefinitions => Set<MetricDefinition>();
    public DbSet<MetricSample> MetricSamples => Set<MetricSample>();
    public DbSet<MetricRollup> MetricRollups => Set<MetricRollup>();
    public DbSet<LatestMetric> LatestMetrics => Set<LatestMetric>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<AlertAcknowledgment> AlertAcknowledgments => Set<AlertAcknowledgment>();
    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();
    public DbSet<NotificationHistory> NotificationHistory => Set<NotificationHistory>();
    public DbSet<IisWebsite> IisWebsites => Set<IisWebsite>();
    public DbSet<IisApplicationPool> IisApplicationPools => Set<IisApplicationPool>();
    public DbSet<VirtualMachine> VirtualMachines => Set<VirtualMachine>();
    public DbSet<Hypervisor> Hypervisors => Set<Hypervisor>();
    public DbSet<NetworkInterfaceRecord> NetworkInterfaces => Set<NetworkInterfaceRecord>();
    public DbSet<NetworkDevice> NetworkDevices => Set<NetworkDevice>();
    public DbSet<MonitoredProbe> Probes => Set<MonitoredProbe>();
    public DbSet<MonitoredService> MonitoredServices => Set<MonitoredService>();
    public DbSet<DeviceEvent> DeviceEvents => Set<DeviceEvent>();
    public DbSet<DeviceSnapshot> DeviceSnapshots => Set<DeviceSnapshot>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DashboardLayout> DashboardLayouts => Set<DashboardLayout>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    private sealed class UtcConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(v => v.ToUniversalTime(), v => v);

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // PostgreSQL timestamptz stores instants; everything is normalised to UTC.
        builder.Properties<DateTimeOffset>().HaveConversion<UtcConverter>();
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<AppUser>().ToTable("Users");
        b.Entity<IdentityRole>().ToTable("Roles");
        b.Entity<IdentityUserRole<string>>().ToTable("UserRoles");
        b.Entity<IdentityUserClaim<string>>().ToTable("UserClaims");
        b.Entity<IdentityUserLogin<string>>().ToTable("UserLogins");
        b.Entity<IdentityRoleClaim<string>>().ToTable("RoleClaims");
        b.Entity<IdentityUserToken<string>>().ToTable("UserTokens");

        b.Entity<Permission>().HasKey(x => x.Name);
        b.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.PermissionName });
            e.HasOne<IdentityRole>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionName).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MonitoredDevice>(e =>
        {
            e.ToTable("MonitoredDevices");
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Name);
            e.HasIndex(x => new { x.Environment, x.Status });
            e.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<DeviceGroup>().HasIndex(x => x.Name).IsUnique();
        b.Entity<DeviceTag>(e =>
        {
            e.HasKey(x => new { x.DeviceId, x.Tag });
            e.HasIndex(x => x.Tag);
            e.HasOne<MonitoredDevice>().WithMany(d => d.Tags).HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DeviceRelationship>(e =>
        {
            e.HasIndex(x => new { x.SourceDeviceId, x.TargetDeviceId, x.Kind }).IsUnique();
            DeviceFk(e, nameof(DeviceRelationship.SourceDeviceId));
            DeviceFk(e, nameof(DeviceRelationship.TargetDeviceId));
        });

        b.Entity<MonitoringAgent>(e =>
        {
            e.ToTable("MonitoringAgents");
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.CollectorsJson).HasColumnType("jsonb");
        });
        b.Entity<AgentCredential>(e =>
        {
            e.HasIndex(x => x.SecretHash).IsUnique();
            e.HasIndex(x => x.AgentId);
            e.HasOne<MonitoringAgent>().WithMany().HasForeignKey(x => x.AgentId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<EnrollmentToken>().HasIndex(x => x.TokenHash).IsUnique();

        b.Entity<MetricDefinition>(e => { e.HasKey(x => x.Name); e.Property(x => x.Name).HasMaxLength(100); });
        b.Entity<MetricSample>(e =>
        {
            // The key is both the ingestion de-duplication constraint and the time-range index.
            e.HasKey(x => new { x.DeviceId, x.Metric, x.DimensionKey, x.Timestamp });
            e.HasIndex(x => x.Timestamp).HasMethod("brin");
            e.HasIndex(x => x.ReceivedAt).HasMethod("brin");
            DeviceFk(e, nameof(MetricSample.DeviceId));
        });
        b.Entity<MetricRollup>(e =>
        {
            e.HasKey(x => new { x.ResolutionSeconds, x.DeviceId, x.Metric, x.DimensionKey, x.BucketStart });
            e.HasIndex(x => new { x.ResolutionSeconds, x.BucketStart });
            DeviceFk(e, nameof(MetricRollup.DeviceId));
        });
        b.Entity<LatestMetric>(e =>
        {
            e.HasKey(x => new { x.DeviceId, x.Metric, x.DimensionKey });
            e.HasIndex(x => x.Metric);
            DeviceFk(e, nameof(LatestMetric.DeviceId));
        });

        b.Entity<AlertRule>().Property(x => x.Name).HasMaxLength(200);
        b.Entity<Alert>(e =>
        {
            e.HasIndex(x => new { x.RuleId, x.DeviceId, x.DimensionKey })
                .IsUnique().HasFilter("\"Status\" <> 'Resolved'").HasDatabaseName("IX_Alerts_OpenSeries");
            e.HasIndex(x => new { x.Status, x.Severity });
            e.HasIndex(x => x.TriggeredAt);
            e.HasIndex(x => new { x.DeviceId, x.TriggeredAt });
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
            e.Property<uint>("xmin").IsRowVersion();
        });
        b.Entity<AlertAcknowledgment>().HasOne<Alert>().WithMany(a => a.Acknowledgments)
            .HasForeignKey(x => x.AlertId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<NotificationHistory>(e =>
        {
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.ChannelId, x.SentAt });
            e.HasOne<NotificationChannel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<IisWebsite>(e => { e.ToTable("IISWebsites"); e.HasKey(x => new { x.DeviceId, x.Name }); DeviceFk(e, "DeviceId"); });
        b.Entity<IisApplicationPool>(e => { e.ToTable("IISApplicationPools"); e.HasKey(x => new { x.DeviceId, x.Name }); DeviceFk(e, "DeviceId"); });
        b.Entity<Hypervisor>(e =>
        {
            e.HasIndex(x => new { x.DeviceId, x.Provider, x.Name }).IsUnique();
            DeviceFk(e, "DeviceId");
        });
        b.Entity<VirtualMachine>(e =>
        {
            e.HasIndex(x => new { x.HypervisorId, x.ExternalId }).IsUnique();
            e.HasOne(x => x.Hypervisor).WithMany().HasForeignKey(x => x.HypervisorId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<NetworkInterfaceRecord>(e =>
        {
            e.ToTable("NetworkInterfaces");
            e.HasKey(x => new { x.DeviceId, x.Name });
            DeviceFk(e, "DeviceId");
        });
        b.Entity<NetworkDevice>(e =>
        {
            e.HasKey(x => x.DeviceId);
            e.HasOne(x => x.Device).WithOne().HasForeignKey<NetworkDevice>(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<MonitoredProbe>(e =>
        {
            e.ToTable("MonitoredProbes");
            e.HasIndex(x => new { x.DeviceId, x.Name }).IsUnique();
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<MonitoredService>(e =>
        {
            e.HasKey(x => new { x.DeviceId, x.Name });
            e.Property(x => x.IsDatabaseCandidate)
                .HasComputedColumnSql($"\"Name\" ~* '{DatabaseCatalog.CandidatePattern}'", stored: true);
            e.HasIndex(x => x.DeviceId).HasFilter("\"IsDatabaseCandidate\"").HasDatabaseName("IX_MonitoredServices_DatabaseCandidates");
            DeviceFk(e, "DeviceId");
        });
        b.Entity<DeviceEvent>(e =>
        {
            e.HasIndex(x => new { x.DeviceId, x.SourceKey }).IsUnique();
            e.HasIndex(x => new { x.DeviceId, x.Timestamp });
            e.HasIndex(x => x.Timestamp);
            DeviceFk(e, "DeviceId");
        });
        b.Entity<DeviceSnapshot>(e =>
        {
            e.HasKey(x => new { x.DeviceId, x.Kind });
            e.Property(x => x.Json).HasColumnType("jsonb");
            DeviceFk(e, "DeviceId");
        });
        b.Entity<AuditLog>(e => { e.HasIndex(x => x.At); e.HasIndex(x => new { x.Actor, x.At }); });
        b.Entity<DashboardLayout>().HasKey(x => x.UserId);
        b.Entity<SystemSetting>().HasKey(x => x.Key);
    }

    private static void DeviceFk<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e, string property) where T : class =>
        e.HasOne<MonitoredDevice>().WithMany().HasForeignKey(property).OnDelete(DeleteBehavior.Cascade);
}

/// <summary>Used only by the EF command line tools; no database connection is made while generating migrations.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<NexusDbContext>
{
    public NexusDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<NexusDbContext>().UseNpgsql("Host=localhost;Database=nexuswatch_design").Options);
}
