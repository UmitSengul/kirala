using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Availability.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPeriodCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE holds ADD CONSTRAINT ck_holds_period CHECK (end_at > start_at);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE holds DROP CONSTRAINT ck_holds_period;");
        }
    }
}
