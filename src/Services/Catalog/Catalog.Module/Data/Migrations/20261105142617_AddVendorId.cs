using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVendorId : Migration
    {
        /// <inheritdoc />
        /// <remarks>
        /// Üç adım bilinçlidir: (1) kolon nullable eklenir, (2) mevcut 36 satır pazar bazlı
        /// doldurulur, (3) kolon NOT NULL yapılır. Tohum yalnız insert değil; önceki
        /// migration'larla yazılmış satırlar da backfill edilir.
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "vendor_id",
                table: "items",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE items SET vendor_id = 'aaaaaaaa-0000-0000-0000-000000000001' WHERE market = 'DE';");
            migrationBuilder.Sql(
                "UPDATE items SET vendor_id = 'aaaaaaaa-0000-0000-0000-000000000002' WHERE market = 'US';");
            migrationBuilder.Sql(
                "UPDATE items SET vendor_id = 'aaaaaaaa-0000-0000-0000-000000000003' WHERE market = 'TR';");
            migrationBuilder.Sql(
                "UPDATE items SET vendor_id = 'aaaaaaaa-0000-0000-0000-000000000004' WHERE market = 'RU';");

            migrationBuilder.AlterColumn<Guid>(
                name: "vendor_id",
                table: "items",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "vendor_id",
                table: "items");
        }
    }
}
