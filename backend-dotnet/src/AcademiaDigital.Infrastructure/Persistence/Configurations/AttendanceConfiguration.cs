using AcademiaDigital.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AcademiaDigital.Infrastructure.Persistence.Configurations;

public sealed class AttendanceSessionConfiguration : IEntityTypeConfiguration<AttendanceSession>
{
    public void Configure(EntityTypeBuilder<AttendanceSession> builder)
    {
        builder.ToTable("AttendanceSessions", table =>
        {
            table.HasCheckConstraint("CK_AttendanceSessions_Units", "units >= 1 AND units <= 12");
            table.HasCheckConstraint("CK_AttendanceSessions_TimeRange", "(scope = 0 AND start_time IS NOT NULL AND end_time IS NOT NULL AND end_time > start_time) OR (scope = 1 AND start_time IS NULL AND end_time IS NULL AND units = 1)");
        });
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(session => session.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100).IsRequired();
        builder.Property(session => session.CourseSectionId).HasColumnName("course_section_id");
        builder.Property(session => session.SessionDate).HasColumnName("session_date");
        builder.Property(session => session.StartTime).HasColumnName("start_time");
        builder.Property(session => session.EndTime).HasColumnName("end_time");
        builder.Property(session => session.Scope).HasColumnName("scope").HasConversion<int>();
        builder.Property(session => session.Units).HasColumnName("units");
        builder.Property(session => session.Status).HasColumnName("status").HasConversion<int>();
        builder.Property(session => session.EditDeadlineUtc).HasColumnName("edit_deadline_utc");
        builder.Property(session => session.IsAdministrativelyReopened).HasColumnName("is_administratively_reopened");
        builder.Property(session => session.CreatedAt).HasColumnName("created_at");
        builder.Property(session => session.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(session => session.ClosedAt).HasColumnName("closed_at");
        builder.Property(session => session.ClosedByUserId).HasColumnName("closed_by_user_id");
        builder.HasIndex(session => session.IdempotencyKey).IsUnique();
        builder.HasIndex(session => new
        {
            session.CourseSectionId,
            session.SessionDate,
            session.StartTime,
            session.Scope
        }).IsUnique().HasFilter(null);
        builder.HasOne(session => session.CourseSection).WithMany().HasForeignKey(session => session.CourseSectionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(session => session.CreatedByUser).WithMany().HasForeignKey(session => session.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(session => session.ClosedByUser).WithMany().HasForeignKey(session => session.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.ToTable("AttendanceRecords");
        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(record => record.AttendanceSessionId).HasColumnName("attendance_session_id");
        builder.Property(record => record.EnrollmentId).HasColumnName("enrollment_id");
        builder.Property(record => record.StudentId).HasColumnName("student_id");
        builder.Property(record => record.Status).HasColumnName("status").HasConversion<int>();
        builder.Property(record => record.Notes).HasColumnName("notes").HasMaxLength(500);
        builder.Property(record => record.UpdatedAt).HasColumnName("updated_at");
        builder.Property(record => record.UpdatedByUserId).HasColumnName("updated_by_user_id");
        builder.HasIndex(record => new { record.AttendanceSessionId, record.EnrollmentId }).IsUnique();
        builder.HasIndex(record => new { record.StudentId, record.AttendanceSessionId });
        builder.HasOne(record => record.AttendanceSession).WithMany(session => session.Records).HasForeignKey(record => record.AttendanceSessionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(record => record.Enrollment).WithMany().HasForeignKey(record => record.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(record => record.Student).WithMany().HasForeignKey(record => record.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(record => record.UpdatedByUser).WithMany().HasForeignKey(record => record.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceJustificationConfiguration : IEntityTypeConfiguration<AttendanceJustification>
{
    public void Configure(EntityTypeBuilder<AttendanceJustification> builder)
    {
        builder.ToTable("AttendanceJustifications");
        builder.HasKey(justification => justification.Id);
        builder.Property(justification => justification.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(justification => justification.AttendanceRecordId).HasColumnName("attendance_record_id");
        builder.Property(justification => justification.PreviousStatus).HasColumnName("previous_status").HasConversion<int>();
        builder.Property(justification => justification.Category).HasColumnName("category").HasMaxLength(100).IsRequired();
        builder.Property(justification => justification.Reason).HasColumnName("reason").HasMaxLength(1000).IsRequired();
        builder.Property(justification => justification.EvidenceUrl).HasColumnName("evidence_url").HasMaxLength(1000);
        builder.Property(justification => justification.IsCurrent).HasColumnName("is_current");
        builder.Property(justification => justification.CreatedAt).HasColumnName("created_at");
        builder.Property(justification => justification.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.HasIndex(justification => justification.AttendanceRecordId).IsUnique().HasFilter("is_current");
        builder.HasOne(justification => justification.AttendanceRecord).WithMany(record => record.Justifications).HasForeignKey(justification => justification.AttendanceRecordId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(justification => justification.CreatedByUser).WithMany().HasForeignKey(justification => justification.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AttendanceSessionReopeningConfiguration : IEntityTypeConfiguration<AttendanceSessionReopening>
{
    public void Configure(EntityTypeBuilder<AttendanceSessionReopening> builder)
    {
        builder.ToTable("AttendanceSessionReopenings");
        builder.HasKey(reopening => reopening.Id);
        builder.Property(reopening => reopening.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(reopening => reopening.AttendanceSessionId).HasColumnName("attendance_session_id");
        builder.Property(reopening => reopening.Reason).HasColumnName("reason").HasMaxLength(1000).IsRequired();
        builder.Property(reopening => reopening.ReopenedAt).HasColumnName("reopened_at");
        builder.Property(reopening => reopening.ReopenedByUserId).HasColumnName("reopened_by_user_id");
        builder.HasIndex(reopening => new { reopening.AttendanceSessionId, reopening.ReopenedAt });
        builder.HasOne(reopening => reopening.AttendanceSession).WithMany(session => session.Reopenings).HasForeignKey(reopening => reopening.AttendanceSessionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(reopening => reopening.ReopenedByUser).WithMany().HasForeignKey(reopening => reopening.ReopenedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TeacherLatenessRuleConfiguration : IEntityTypeConfiguration<TeacherLatenessRule>
{
    public void Configure(EntityTypeBuilder<TeacherLatenessRule> builder)
    {
        builder.ToTable("TeacherLatenessRules", table =>
            table.HasCheckConstraint("CK_TeacherLatenessRules_LatesPerAbsence", "lates_per_absence IN (2, 3)"));
        builder.HasKey(rule => rule.Id);
        builder.Property(rule => rule.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(rule => rule.TeacherId).HasColumnName("teacher_id");
        builder.Property(rule => rule.LatesPerAbsence).HasColumnName("lates_per_absence");
        builder.Property(rule => rule.EffectiveFrom).HasColumnName("effective_from");
        builder.Property(rule => rule.CreatedAt).HasColumnName("created_at");
        builder.Property(rule => rule.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.HasIndex(rule => new { rule.TeacherId, rule.EffectiveFrom }).IsUnique();
        builder.HasOne(rule => rule.Teacher).WithMany().HasForeignKey(rule => rule.TeacherId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(rule => rule.CreatedByUser).WithMany().HasForeignKey(rule => rule.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CourseSectionScheduleConfiguration : IEntityTypeConfiguration<CourseSectionSchedule>
{
    public void Configure(EntityTypeBuilder<CourseSectionSchedule> builder)
    {
        builder.ToTable("CourseSectionSchedules", table =>
            table.HasCheckConstraint("CK_CourseSectionSchedules_Range", "ends_on >= starts_on"));
        builder.HasKey(schedule => schedule.CourseSectionId);
        builder.Property(schedule => schedule.CourseSectionId).HasColumnName("course_section_id").ValueGeneratedNever();
        builder.Property(schedule => schedule.StartsOn).HasColumnName("starts_on");
        builder.Property(schedule => schedule.EndsOn).HasColumnName("ends_on");
        builder.Property(schedule => schedule.UpdatedAt).HasColumnName("updated_at");
        builder.Property(schedule => schedule.UpdatedByUserId).HasColumnName("updated_by_user_id");
        builder.HasOne(schedule => schedule.CourseSection).WithOne().HasForeignKey<CourseSectionSchedule>(schedule => schedule.CourseSectionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(schedule => schedule.UpdatedByUser).WithMany().HasForeignKey(schedule => schedule.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(schedule => schedule.Blocks).WithOne().HasForeignKey(block => block.CourseSectionId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class CourseSectionScheduleBlockConfiguration : IEntityTypeConfiguration<CourseSectionScheduleBlock>
{
    public void Configure(EntityTypeBuilder<CourseSectionScheduleBlock> builder)
    {
        builder.ToTable("CourseSectionScheduleBlocks", table =>
        {
            table.HasCheckConstraint("CK_CourseSectionScheduleBlocks_Day", "day_of_week BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_CourseSectionScheduleBlocks_Time", "end_time > start_time");
            table.HasCheckConstraint("CK_CourseSectionScheduleBlocks_Units", "units BETWEEN 1 AND 12");
        });
        builder.HasKey(block => block.Id);
        builder.Property(block => block.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(block => block.CourseSectionId).HasColumnName("course_section_id");
        builder.Property(block => block.DayOfWeek).HasColumnName("day_of_week").HasConversion<int>();
        builder.Property(block => block.StartTime).HasColumnName("start_time");
        builder.Property(block => block.EndTime).HasColumnName("end_time");
        builder.Property(block => block.Units).HasColumnName("units");
    }
}
