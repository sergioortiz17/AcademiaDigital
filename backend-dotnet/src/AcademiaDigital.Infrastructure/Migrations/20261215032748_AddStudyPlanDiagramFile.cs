using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademiaDigital.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStudyPlanDiagramFile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "diagram_content_type",
                table: "StudyPlans",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "diagram_file_name",
                table: "StudyPlans",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "diagram_storage_key",
                table: "StudyPlans",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "diagram_updated_at",
                table: "StudyPlans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "diagram_updated_by_user_id",
                table: "StudyPlans",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "diagram_content_type",
                table: "StudyPlans");

            migrationBuilder.DropColumn(
                name: "diagram_file_name",
                table: "StudyPlans");

            migrationBuilder.DropColumn(
                name: "diagram_storage_key",
                table: "StudyPlans");

            migrationBuilder.DropColumn(
                name: "diagram_updated_at",
                table: "StudyPlans");

            migrationBuilder.DropColumn(
                name: "diagram_updated_by_user_id",
                table: "StudyPlans");
        }
    }
}
