using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CarPosAPI.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBluetoothDevices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_device_events_kind",
                table: "device_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_events_reason",
                table: "device_events");

            migrationBuilder.AddColumn<string>(
                name: "command_nonce",
                table: "devices",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "command_private_key_ciphertext",
                table: "devices",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "command_public_key_pem",
                table: "devices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "command_sequence",
                table: "devices",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "actor_user_id",
                table: "device_events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "previous_name",
                table: "device_events",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "subject_name",
                table: "device_events",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "bluetooth_enabled",
                table: "device_config_versions",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "bluetooth_interval_s",
                table: "device_config_versions",
                type: "integer",
                nullable: false,
                defaultValue: 600);

            migrationBuilder.AddColumn<int>(
                name: "bluetooth_search_s",
                table: "device_config_versions",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<bool>(
                name: "bluetooth_enabled",
                table: "device_config_profiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "bluetooth_interval_s",
                table: "device_config_profiles",
                type: "integer",
                nullable: false,
                defaultValue: 600);

            migrationBuilder.AddColumn<int>(
                name: "bluetooth_search_s",
                table: "device_config_profiles",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.CreateTable(
                name: "bluetooth_devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    protection = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    added_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    added_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    removed_by_user_id = table.Column<int>(type: "integer", nullable: true),
                    removed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    erased_on_tracker_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    missing_since = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bluetooth_devices", x => x.id);
                    table.CheckConstraint("ck_bluetooth_devices_category", "category IN ('phone', 'watch', 'audio', 'tag', 'computer', 'other')");
                    table.CheckConstraint("ck_bluetooth_devices_protection", "protection IN ('secure', 'weak', 'copyable')");
                    table.ForeignKey(
                        name: "FK_bluetooth_devices_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bluetooth_devices_users_added_by_user_id",
                        column: x => x.added_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_bluetooth_devices_users_removed_by_user_id",
                        column: x => x.removed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "bluetooth_searches",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<long>(type: "bigint", nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    time_known = table.Column<bool>(type: "boolean", nullable: false),
                    trigger = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    found_any = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bluetooth_searches", x => x.id);
                    table.CheckConstraint("ck_bluetooth_searches_trigger", "trigger IN ('accelerometer', 'interval')");
                    table.ForeignKey(
                        name: "FK_bluetooth_searches_device_events_event_id",
                        column: x => x.event_id,
                        principalTable: "device_events",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_bluetooth_searches_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bluetooth_sightings",
                columns: table => new
                {
                    search_id = table.Column<long>(type: "bigint", nullable: false),
                    bluetooth_device_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bluetooth_sightings", x => new { x.search_id, x.bluetooth_device_id });
                    table.ForeignKey(
                        name: "FK_bluetooth_sightings_bluetooth_devices_bluetooth_device_id",
                        column: x => x.bluetooth_device_id,
                        principalTable: "bluetooth_devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_bluetooth_sightings_bluetooth_searches_search_id",
                        column: x => x.search_id,
                        principalTable: "bluetooth_searches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_device_events_actor_user_id",
                table: "device_events",
                column: "actor_user_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_events_kind",
                table: "device_events",
                sql: "kind IN ('offline', 'restart', 'wake', 'motion', 'bluetooth')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_events_reason",
                table: "device_events",
                sql: "(kind = 'offline' AND reason IN ('sleep', 'sleepNoMotion', 'powerOff', 'batteryLow', 'error', 'connectionLost')) OR (kind = 'restart' AND reason IN ('powerOn', 'powerLoss', 'crash')) OR (kind = 'wake' AND reason IN ('timer', 'accelerometer', 'powerSwitch')) OR (kind = 'motion' AND reason IN ('checking', 'activity', 'motionOn', 'moving', 'noMotion', 'stopped', 'motionOff')) OR (kind = 'bluetooth' AND reason IN ('found', 'notFound', 'deviceAdded', 'deviceRenamed', 'deviceRemoved'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_config_versions_bluetooth_interval_s",
                table: "device_config_versions",
                sql: "bluetooth_interval_s BETWEEN 60 AND 86400");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_config_versions_bluetooth_search_s",
                table: "device_config_versions",
                sql: "bluetooth_search_s BETWEEN 10 AND 300");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_config_profiles_bluetooth_interval_s",
                table: "device_config_profiles",
                sql: "bluetooth_interval_s BETWEEN 60 AND 86400");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_config_profiles_bluetooth_search_s",
                table: "device_config_profiles",
                sql: "bluetooth_search_s BETWEEN 10 AND 300");

            migrationBuilder.CreateIndex(
                name: "IX_bluetooth_devices_added_by_user_id",
                table: "bluetooth_devices",
                column: "added_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_bluetooth_devices_device_id",
                table: "bluetooth_devices",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "IX_bluetooth_devices_removed_by_user_id",
                table: "bluetooth_devices",
                column: "removed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_bluetooth_searches_device_id_occurred_at",
                table: "bluetooth_searches",
                columns: new[] { "device_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ux_bluetooth_searches_event_id",
                table: "bluetooth_searches",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bluetooth_sightings_bluetooth_device_id",
                table: "bluetooth_sightings",
                column: "bluetooth_device_id");

            migrationBuilder.AddForeignKey(
                name: "FK_device_events_users_actor_user_id",
                table: "device_events",
                column: "actor_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_device_events_users_actor_user_id",
                table: "device_events");

            migrationBuilder.DropTable(
                name: "bluetooth_sightings");

            migrationBuilder.DropTable(
                name: "bluetooth_devices");

            migrationBuilder.DropTable(
                name: "bluetooth_searches");

            migrationBuilder.DropIndex(
                name: "IX_device_events_actor_user_id",
                table: "device_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_events_kind",
                table: "device_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_events_reason",
                table: "device_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_config_versions_bluetooth_interval_s",
                table: "device_config_versions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_config_versions_bluetooth_search_s",
                table: "device_config_versions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_config_profiles_bluetooth_interval_s",
                table: "device_config_profiles");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_config_profiles_bluetooth_search_s",
                table: "device_config_profiles");

            migrationBuilder.DropColumn(
                name: "command_nonce",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "command_private_key_ciphertext",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "command_public_key_pem",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "command_sequence",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "actor_user_id",
                table: "device_events");

            migrationBuilder.DropColumn(
                name: "previous_name",
                table: "device_events");

            migrationBuilder.DropColumn(
                name: "subject_name",
                table: "device_events");

            migrationBuilder.DropColumn(
                name: "bluetooth_enabled",
                table: "device_config_versions");

            migrationBuilder.DropColumn(
                name: "bluetooth_interval_s",
                table: "device_config_versions");

            migrationBuilder.DropColumn(
                name: "bluetooth_search_s",
                table: "device_config_versions");

            migrationBuilder.DropColumn(
                name: "bluetooth_enabled",
                table: "device_config_profiles");

            migrationBuilder.DropColumn(
                name: "bluetooth_interval_s",
                table: "device_config_profiles");

            migrationBuilder.DropColumn(
                name: "bluetooth_search_s",
                table: "device_config_profiles");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_events_kind",
                table: "device_events",
                sql: "kind IN ('offline', 'restart', 'wake', 'motion')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_events_reason",
                table: "device_events",
                sql: "(kind = 'offline' AND reason IN ('sleep', 'sleepNoMotion', 'powerOff', 'batteryLow', 'error', 'connectionLost')) OR (kind = 'restart' AND reason IN ('powerOn', 'powerLoss', 'crash')) OR (kind = 'wake' AND reason IN ('timer', 'accelerometer', 'powerSwitch')) OR (kind = 'motion' AND reason IN ('checking', 'activity', 'motionOn', 'moving', 'noMotion', 'stopped', 'motionOff'))");
        }
    }
}
