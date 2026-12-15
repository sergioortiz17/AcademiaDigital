using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AcademiaDigital.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStudentPaymentReportsAndAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "payment_verified_at",
                table: "CertificateRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "payment_verified_by_user_id",
                table: "CertificateRequests",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InstitutionPaymentAccounts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    holder = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    bank = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    alias = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    cbu = table.Column<string>(type: "character varying(22)", maxLength: 22, nullable: true),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstitutionPaymentAccounts", x => x.id);
                    table.CheckConstraint("ck_institution_payment_accounts_alias_or_cbu", "alias IS NOT NULL OR cbu IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "StudentPaymentReports",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    student_id = table.Column<long>(type: "bigint", nullable: false),
                    concept_type = table.Column<int>(type: "integer", nullable: false),
                    detail = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    paid_on = table.Column<DateOnly>(type: "date", nullable: false),
                    channel = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by_user_id = table.Column<long>(type: "bigint", nullable: true),
                    receipt_storage_key = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    receipt_content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    receipt_file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    receipt_uploaded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    verified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    verified_by_user_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentPaymentReports", x => x.id);
                    table.CheckConstraint("ck_student_payment_reports_amount", "amount > 0");
                    table.CheckConstraint("ck_student_payment_reports_concept", "concept_type BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_StudentPaymentReports_Students_student_id",
                        column: x => x.student_id,
                        principalTable: "Students",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentPaymentReports_Users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentPaymentReports_Users_verified_by_user_id",
                        column: x => x.verified_by_user_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CertificateRequests_payment_verified_by_user_id",
                table: "CertificateRequests",
                column: "payment_verified_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_StudentPaymentReports_created_at",
                table: "StudentPaymentReports",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_StudentPaymentReports_created_by_user_id",
                table: "StudentPaymentReports",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_StudentPaymentReports_student_id_created_at",
                table: "StudentPaymentReports",
                columns: new[] { "student_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentPaymentReports_verified_by_user_id",
                table: "StudentPaymentReports",
                column: "verified_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificateRequests_Users_payment_verified_by_user_id",
                table: "CertificateRequests",
                column: "payment_verified_by_user_id",
                principalTable: "Users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CertificateRequests_Users_payment_verified_by_user_id",
                table: "CertificateRequests");

            migrationBuilder.DropTable(
                name: "InstitutionPaymentAccounts");

            migrationBuilder.DropTable(
                name: "StudentPaymentReports");

            migrationBuilder.DropIndex(
                name: "IX_CertificateRequests_payment_verified_by_user_id",
                table: "CertificateRequests");

            migrationBuilder.DropColumn(
                name: "payment_verified_at",
                table: "CertificateRequests");

            migrationBuilder.DropColumn(
                name: "payment_verified_by_user_id",
                table: "CertificateRequests");
        }
    }
}
