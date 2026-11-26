using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetMonitor.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleEventReceivedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "received_at",
                table: "vehicle_events",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // Existing events were all stamped with the server receive time, so that is their received_at.
            migrationBuilder.Sql("UPDATE vehicle_events SET received_at = occurred_at;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "received_at",
                table: "vehicle_events");
        }
    }
}
