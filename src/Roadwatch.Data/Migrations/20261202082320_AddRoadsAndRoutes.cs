using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Roadwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRoadsAndRoutes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pgrouting", ",,")
                .Annotation("Npgsql:PostgresExtension:postgis", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "road_links",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    os_id = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<long>(type: "bigint", nullable: false),
                    target = table.Column<long>(type: "bigint", nullable: false),
                    length_m = table.Column<double>(type: "double precision", nullable: false),
                    cost = table.Column<double>(type: "double precision", nullable: false),
                    function = table.Column<string>(type: "text", nullable: true),
                    form_of_way = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    road_number = table.Column<string>(type: "text", nullable: true),
                    geometry = table.Column<LineString>(type: "geometry(LineString,27700)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_road_links", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "road_nodes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    os_id = table.Column<string>(type: "text", nullable: false),
                    location = table.Column<Point>(type: "geometry(Point,27700)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_road_nodes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "routes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    name = table.Column<string>(type: "text", nullable: true),
                    waypoints = table.Column<string>(type: "jsonb", nullable: false),
                    line = table.Column<LineString>(type: "geometry(LineString,27700)", nullable: false),
                    corridor = table.Column<Geometry>(type: "geometry(Geometry,27700)", nullable: false),
                    buffer_m = table.Column<int>(type: "integer", nullable: false),
                    length_m = table.Column<double>(type: "double precision", nullable: false),
                    duration_s = table.Column<double>(type: "double precision", nullable: false),
                    is_demo = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_viewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_routes", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_road_links_geometry",
                table: "road_links",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_road_links_os_id",
                table: "road_links",
                column: "os_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_road_nodes_location",
                table: "road_nodes",
                column: "location")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_road_nodes_os_id",
                table: "road_nodes",
                column: "os_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_routes_token_hash",
                table: "routes",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "road_links");

            migrationBuilder.DropTable(
                name: "road_nodes");

            migrationBuilder.DropTable(
                name: "routes");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:pgrouting", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:postgis", ",,");
        }
    }
}
