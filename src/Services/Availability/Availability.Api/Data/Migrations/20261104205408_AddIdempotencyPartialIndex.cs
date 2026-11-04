using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Availability.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIdempotencyPartialIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_holds_idempotency_key",
                table: "holds");

            migrationBuilder.CreateIndex(
                name: "ux_holds_idempotency_key",
                table: "holds",
                column: "idempotency_key",
                unique: true,
                filter: "status IN ('held','confirmed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_holds_idempotency_key",
                table: "holds");

            migrationBuilder.CreateIndex(
                name: "ux_holds_idempotency_key",
                table: "holds",
                column: "idempotency_key",
                unique: true);
        }
    }
}
