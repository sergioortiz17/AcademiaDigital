using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AcademiaDigital.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseSectionSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CourseSectionSchedules",
                columns: table => new
                {
                    course_section_id = table.Column<int>(type: "integer", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by_user_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseSectionSchedules", x => x.course_section_id);
                    table.CheckConstraint("CK_CourseSectionSchedules_Range", "ends_on >= starts_on");
                    table.ForeignKey(
                        name: "FK_CourseSectionSchedules_CourseSections_course_section_id",
                        column: x => x.course_section_id,
                        principalTable: "CourseSections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CourseSectionSchedules_Users_updated_by_user_id",
                        column: x => x.updated_by_user_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CourseSectionScheduleBlocks",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    course_section_id = table.Column<int>(type: "integer", nullable: false),
                    day_of_week = table.Column<int>(type: "integer", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    units = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseSectionScheduleBlocks", x => x.id);
                    table.CheckConstraint("CK_CourseSectionScheduleBlocks_Day", "day_of_week BETWEEN 0 AND 6");
                    table.CheckConstraint("CK_CourseSectionScheduleBlocks_Time", "end_time > start_time");
                    table.CheckConstraint("CK_CourseSectionScheduleBlocks_Units", "units BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_CourseSectionScheduleBlocks_CourseSectionSchedules_course_s~",
                        column: x => x.course_section_id,
                        principalTable: "CourseSectionSchedules",
                        principalColumn: "course_section_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CourseSectionScheduleBlocks_course_section_id",
                table: "CourseSectionScheduleBlocks",
                column: "course_section_id");

            migrationBuilder.CreateIndex(
                name: "IX_CourseSectionSchedules_updated_by_user_id",
                table: "CourseSectionSchedules",
                column: "updated_by_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CourseSectionScheduleBlocks");

            migrationBuilder.DropTable(
                name: "CourseSectionSchedules");
        }
    }
}
