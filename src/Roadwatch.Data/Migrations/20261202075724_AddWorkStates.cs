using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roadwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_states",
                columns: table => new
                {
                    event_reference = table.Column<long>(type: "bigint", nullable: false),
                    work_reference = table.Column<string>(type: "text", nullable: false),
                    effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    traffic_management = table.Column<string>(type: "text", nullable: true),
                    impact = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_states", x => x.event_reference);
                });

            migrationBuilder.CreateIndex(
                name: "ix_work_states_work_reference_effective_from",
                table: "work_states",
                columns: new[] { "work_reference", "effective_from" });

            // A work's worst impact at any moment in [t0, t1): the state in force at t0 plus any changes before t1.
            // NULL when the work has no state before t1 (callers fall back to its latest impact).
            // Existing data is backfilled by re-running the importer: ingest writes states for replayed events too.
            migrationBuilder.Sql("""
                CREATE FUNCTION work_impact_between(ref text, t0 timestamptz, t1 timestamptz) RETURNS integer
                LANGUAGE sql STABLE PARALLEL SAFE AS $$
                    SELECT max(s.impact)
                    FROM work_states s
                    WHERE s.work_reference = ref
                      AND s.effective_from < t1
                      AND s.effective_from >= coalesce(
                            (SELECT max(p.effective_from) FROM work_states p
                             WHERE p.work_reference = ref AND p.effective_from <= t0),
                            '-infinity')
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION work_impact_between(text, timestamptz, timestamptz);");

            migrationBuilder.DropTable(
                name: "work_states");
        }
    }
}
