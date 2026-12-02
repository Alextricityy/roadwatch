using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Roadwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    event_reference = table.Column<long>(type: "bigint", nullable: false),
                    event_type = table.Column<string>(type: "text", nullable: false),
                    object_type = table.Column<string>(type: "text", nullable: false),
                    object_reference = table.Column<string>(type: "text", nullable: false),
                    work_reference = table.Column<string>(type: "text", nullable: true),
                    event_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_events", x => x.event_reference);
                });

            migrationBuilder.CreateTable(
                name: "works",
                columns: table => new
                {
                    work_reference = table.Column<string>(type: "text", nullable: false),
                    permit_reference = table.Column<string>(type: "text", nullable: true),
                    highway_authority = table.Column<string>(type: "text", nullable: false),
                    highway_authority_swa_code = table.Column<string>(type: "text", nullable: false),
                    promoter = table.Column<string>(type: "text", nullable: true),
                    promoter_swa_code = table.Column<string>(type: "text", nullable: true),
                    street_name = table.Column<string>(type: "text", nullable: true),
                    town = table.Column<string>(type: "text", nullable: true),
                    area_name = table.Column<string>(type: "text", nullable: true),
                    usrn = table.Column<string>(type: "text", nullable: true),
                    road_category = table.Column<int>(type: "integer", nullable: true),
                    work_category = table.Column<string>(type: "text", nullable: true),
                    traffic_management = table.Column<string>(type: "text", nullable: true),
                    current_traffic_management = table.Column<string>(type: "text", nullable: true),
                    work_status = table.Column<string>(type: "text", nullable: true),
                    permit_status = table.Column<string>(type: "text", nullable: true),
                    impact = table.Column<int>(type: "integer", nullable: false),
                    planned_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    planned_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    location = table.Column<Geometry>(type: "geometry(Geometry,27700)", nullable: true),
                    last_event_reference = table.Column<long>(type: "bigint", nullable: false),
                    last_event_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_works", x => x.work_reference);
                });

            migrationBuilder.CreateIndex(
                name: "ix_events_event_time",
                table: "events",
                column: "event_time");

            migrationBuilder.CreateIndex(
                name: "ix_events_work_reference",
                table: "events",
                column: "work_reference");

            migrationBuilder.CreateIndex(
                name: "ix_works_highway_authority_swa_code",
                table: "works",
                column: "highway_authority_swa_code");

            migrationBuilder.CreateIndex(
                name: "ix_works_location",
                table: "works",
                column: "location")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_works_planned_start_planned_end",
                table: "works",
                columns: new[] { "planned_start", "planned_end" });

            migrationBuilder.CreateIndex(
                name: "ix_works_work_status",
                table: "works",
                column: "work_status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "events");

            migrationBuilder.DropTable(
                name: "works");
        }
    }
}
