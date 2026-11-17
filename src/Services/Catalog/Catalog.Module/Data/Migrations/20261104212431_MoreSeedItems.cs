using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Catalog.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MoreSeedItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "items",
                columns: new[] { "id", "amount", "created_at", "currency", "image_url", "market", "title" },
                values: new object[,]
                {
                    { new Guid("11111111-1111-1111-1111-111111111104"), 35.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "/items/de-drone.jpg", "DE", "Beamer" },
                    { new Guid("11111111-1111-1111-1111-111111111105"), 27.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "/items/de-tent.jpg", "DE", "Kajak" },
                    { new Guid("11111111-1111-1111-1111-111111111106"), 24.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "/items/de-camera.jpg", "DE", "Fahrrad" },
                    { new Guid("11111111-1111-1111-1111-111111111107"), 15.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "/items/de-tent.jpg", "DE", "Grill" },
                    { new Guid("11111111-1111-1111-1111-111111111108"), 9.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "/items/de-drone.jpg", "DE", "Lautsprecher" },
                    { new Guid("11111111-1111-1111-1111-111111111109"), 7.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "EUR", "/items/de-camera.jpg", "DE", "Schlafsack" },
                    { new Guid("22222222-2222-2222-2222-222222222203"), 95.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-camera.jpg", "US", "Drone" },
                    { new Guid("22222222-2222-2222-2222-222222222204"), 14.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-tent.jpg", "US", "Tripod" },
                    { new Guid("22222222-2222-2222-2222-222222222205"), 38.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-camera.jpg", "US", "Projector" },
                    { new Guid("22222222-2222-2222-2222-222222222206"), 30.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-tent.jpg", "US", "Kayak" },
                    { new Guid("22222222-2222-2222-2222-222222222207"), 26.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-camera.jpg", "US", "Bike" },
                    { new Guid("22222222-2222-2222-2222-222222222208"), 16.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-tent.jpg", "US", "Grill" },
                    { new Guid("22222222-2222-2222-2222-222222222209"), 11.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "USD", "/items/us-camera.jpg", "US", "Speaker" },
                    { new Guid("33333333-3333-3333-3333-333333333303"), 2800.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-camera.jpg", "TR", "Drone" },
                    { new Guid("33333333-3333-3333-3333-333333333304"), 420.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-tent.jpg", "TR", "Tripod" },
                    { new Guid("33333333-3333-3333-3333-333333333305"), 1150.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-camera.jpg", "TR", "Projeksiyon" },
                    { new Guid("33333333-3333-3333-3333-333333333306"), 900.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-tent.jpg", "TR", "Kano" },
                    { new Guid("33333333-3333-3333-3333-333333333307"), 780.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-camera.jpg", "TR", "Bisiklet" },
                    { new Guid("33333333-3333-3333-3333-333333333308"), 350.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-tent.jpg", "TR", "Mangal" },
                    { new Guid("33333333-3333-3333-3333-333333333309"), 300.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "TRY", "/items/tr-camera.jpg", "TR", "Hoparlör" },
                    { new Guid("44444444-4444-4444-4444-444444444403"), 8500.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-camera.jpg", "RU", "Дрон" },
                    { new Guid("44444444-4444-4444-4444-444444444404"), 1300.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-tent.jpg", "RU", "Штатив" },
                    { new Guid("44444444-4444-4444-4444-444444444405"), 3400.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-camera.jpg", "RU", "Проектор" },
                    { new Guid("44444444-4444-4444-4444-444444444406"), 2700.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-tent.jpg", "RU", "Каяк" },
                    { new Guid("44444444-4444-4444-4444-444444444407"), 2400.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-camera.jpg", "RU", "Велосипед" },
                    { new Guid("44444444-4444-4444-4444-444444444408"), 1100.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-tent.jpg", "RU", "Гриль" },
                    { new Guid("44444444-4444-4444-4444-444444444409"), 950.00m, new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "RUB", "/items/ru-camera.jpg", "RU", "Колонка" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111104"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111105"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111106"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111107"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111108"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111109"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222203"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222204"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222205"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222206"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222207"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222208"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222209"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333303"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333304"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333305"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333306"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333307"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333308"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333309"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444403"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444404"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444405"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444406"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444407"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444408"));

            migrationBuilder.DeleteData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444409"));
        }
    }
}
