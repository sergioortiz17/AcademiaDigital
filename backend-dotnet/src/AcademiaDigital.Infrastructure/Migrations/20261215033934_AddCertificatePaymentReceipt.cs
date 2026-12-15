using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademiaDigital.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCertificatePaymentReceipt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "payment_receipt_content_type",
                table: "CertificateRequests",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_receipt_file_name",
                table: "CertificateRequests",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_receipt_storage_key",
                table: "CertificateRequests",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "payment_receipt_uploaded_at",
                table: "CertificateRequests",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "payment_receipt_content_type",
                table: "CertificateRequests");

            migrationBuilder.DropColumn(
                name: "payment_receipt_file_name",
                table: "CertificateRequests");

            migrationBuilder.DropColumn(
                name: "payment_receipt_storage_key",
                table: "CertificateRequests");

            migrationBuilder.DropColumn(
                name: "payment_receipt_uploaded_at",
                table: "CertificateRequests");
        }
    }
}
