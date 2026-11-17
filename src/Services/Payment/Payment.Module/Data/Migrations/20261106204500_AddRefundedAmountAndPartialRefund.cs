using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payment.Api.Data.Migrations
{
    /// <summary>
    /// D-P17-1/D-P17-2: kısmi iade için <c>payments.refunded_amount</c> (NOT NULL DEFAULT 0) ve
    /// <c>partially_refunded</c> durumu. Geri alma: check constraint + kolon drop; mevcut iadeler
    /// tam iade olduğundan veri kaybı yoktur.
    /// </summary>
    public partial class AddRefundedAmountAndPartialRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "refunded_amount",
                table: "payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "ck_payments_refunded_amount",
                table: "payments",
                sql: "refunded_amount >= 0 AND refunded_amount <= amount");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Geri alma notu: kısmi iade satırı varsa önce status='captured' yapılmalı; eski kod
            // 'partially_refunded' değerini okuyamaz. Kümülatif tutar refunds tablosundan
            // yeniden hesaplanabilir; kolon drop edildiğinde bu bilgi DB'de kalmaz.
            migrationBuilder.DropCheckConstraint(
                name: "ck_payments_refunded_amount",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "refunded_amount",
                table: "payments");
        }
    }
}
