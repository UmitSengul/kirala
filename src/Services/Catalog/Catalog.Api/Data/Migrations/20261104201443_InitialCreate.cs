using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Catalog.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    market = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_items", x => x.id);
                    table.CheckConstraint("ck_items_amount", "amount >= 0");
                    table.CheckConstraint("ck_items_currency", "currency IN ('USD','EUR','TRY','RUB')");
                    table.CheckConstraint("ck_items_market", "market IN ('US','DE','TR','RU')");
                });

            migrationBuilder.InsertData(
                table: "items",
                columns: new[] { "id", "amount", "created_at", "currency", "market", "title" },
                values: new object[,]
                {
                    { new Guid("11111111-1111-1111-1111-111111111101"), 45.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "DE", "Kamera" },
                    { new Guid("11111111-1111-1111-1111-111111111102"), 18.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "DE", "Çadır" },
                    { new Guid("11111111-1111-1111-1111-111111111103"), 90.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "DE", "Drone" },
                    { new Guid("22222222-2222-2222-2222-222222222201"), 50.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "US", "Camera" },
                    { new Guid("22222222-2222-2222-2222-222222222202"), 20.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "US", "Tent" },
                    { new Guid("33333333-3333-3333-3333-333333333301"), 1500.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "TR", "Kamera" },
                    { new Guid("33333333-3333-3333-3333-333333333302"), 600.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "TR", "Çadır" },
                    { new Guid("44444444-4444-4444-4444-444444444401"), 4500.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "RU", "Камера" },
                    { new Guid("44444444-4444-4444-4444-444444444402"), 1800.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "RU", "Палатка" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_items_market_id",
                table: "items",
                columns: new[] { "market", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "items");
        }
    }
}
