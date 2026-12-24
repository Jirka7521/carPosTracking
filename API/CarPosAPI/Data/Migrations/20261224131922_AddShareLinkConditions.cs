using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace CarPosAPI.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddShareLinkConditions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "require_bluetooth",
                table: "share_links",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<NpgsqlPolygon>(
                name: "zone",
                table: "share_links",
                type: "polygon",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "share_link_bluetooth_devices",
                columns: table => new
                {
                    share_link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bluetooth_device_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_share_link_bluetooth_devices", x => new { x.share_link_id, x.bluetooth_device_id });
                    table.ForeignKey(
                        name: "FK_share_link_bluetooth_devices_bluetooth_devices_bluetooth_de~",
                        column: x => x.bluetooth_device_id,
                        principalTable: "bluetooth_devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_share_link_bluetooth_devices_share_links_share_link_id",
                        column: x => x.share_link_id,
                        principalTable: "share_links",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_share_link_bluetooth_devices_bluetooth_device_id",
                table: "share_link_bluetooth_devices",
                column: "bluetooth_device_id");

            // Called by the share view through ShareZoneFunctions.Covers. A zone's points
            // are (longitude, latitude), x before y; the border counts as inside.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION share_zone_covers(
                    p_zone polygon,
                    p_latitude double precision,
                    p_longitude double precision)
                RETURNS boolean
                LANGUAGE sql IMMUTABLE PARALLEL SAFE
                AS $$
                    SELECT p_zone @> point(p_longitude, p_latitude)
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION share_zone_covers(polygon, double precision, double precision);");

            migrationBuilder.DropTable(
                name: "share_link_bluetooth_devices");

            migrationBuilder.DropColumn(
                name: "require_bluetooth",
                table: "share_links");

            migrationBuilder.DropColumn(
                name: "zone",
                table: "share_links");
        }
    }
}
