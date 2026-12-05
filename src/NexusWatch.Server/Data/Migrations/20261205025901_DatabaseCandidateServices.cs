using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexusWatch.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class DatabaseCandidateServices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDatabaseCandidate",
                table: "MonitoredServices",
                type: "boolean",
                nullable: false,
                computedColumnSql: "\"Name\" ~* '^(mssql|postgresql|mysql|mariadb|mongo|redis|oracle)'",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_MonitoredServices_DatabaseCandidates",
                table: "MonitoredServices",
                column: "DeviceId",
                filter: "\"IsDatabaseCandidate\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MonitoredServices_DatabaseCandidates",
                table: "MonitoredServices");

            migrationBuilder.DropColumn(
                name: "IsDatabaseCandidate",
                table: "MonitoredServices");
        }
    }
}
