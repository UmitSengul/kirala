using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Availability.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "holds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    booking_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_holds", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_holds_expires_at_held",
                table: "holds",
                column: "expires_at",
                filter: "status = 'held'");

            migrationBuilder.CreateIndex(
                name: "ix_holds_item_id_status",
                table: "holds",
                columns: new[] { "item_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_holds_idempotency_key",
                table: "holds",
                column: "idempotency_key",
                unique: true);

            // D-P2-6: yarışı DB'de koruyan kısıt. period generated column'dır; EF eşlemez.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");

            migrationBuilder.Sql(
                "ALTER TABLE holds ADD COLUMN period tstzrange " +
                "GENERATED ALWAYS AS (tstzrange(start_at, end_at, '[)')) STORED;");

            migrationBuilder.Sql(
                "ALTER TABLE holds ADD CONSTRAINT ex_holds_period\n" +
                "  EXCLUDE USING gist (item_id WITH =, period WITH &&)\n" +
                "  WHERE (status IN ('held','confirmed'));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "holds");
        }
    }
}
