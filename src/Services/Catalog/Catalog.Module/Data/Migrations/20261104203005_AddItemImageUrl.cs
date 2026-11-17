using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddItemImageUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "image_url",
                table: "items",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111101"),
                column: "image_url",
                value: "/items/de-camera.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111102"),
                column: "image_url",
                value: "/items/de-tent.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111103"),
                column: "image_url",
                value: "/items/de-drone.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222201"),
                column: "image_url",
                value: "/items/us-camera.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("22222222-2222-2222-2222-222222222202"),
                column: "image_url",
                value: "/items/us-tent.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333301"),
                column: "image_url",
                value: "/items/tr-camera.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("33333333-3333-3333-3333-333333333302"),
                column: "image_url",
                value: "/items/tr-tent.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444401"),
                column: "image_url",
                value: "/items/ru-camera.jpg");

            migrationBuilder.UpdateData(
                table: "items",
                keyColumn: "id",
                keyValue: new Guid("44444444-4444-4444-4444-444444444402"),
                column: "image_url",
                value: "/items/ru-tent.jpg");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "image_url",
                table: "items");
        }
    }
}
