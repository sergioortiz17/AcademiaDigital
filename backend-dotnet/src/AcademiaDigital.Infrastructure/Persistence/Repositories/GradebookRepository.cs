using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AcademiaDigital.Infrastructure.Persistence.Repositories;

public sealed class GradebookRepository(AppDbContext db) : IGradebookRepository
{
    public Task<bool> CanTeacherManagePositionAsync(long userId, int teachingPositionId, CancellationToken ct = default)
        => db.TeacherAssignments.AsNoTracking().AnyAsync(assignment =>
            assignment.Teacher.UserId == userId
            && assignment.CourseSectionId == teachingPositionId
            && assignment.IsCurrent, ct);

    public Task<bool> CanTeacherManageGradebookAsync(long userId, long gradebookId, CancellationToken ct = default)
        => db.Gradebooks.AsNoTracking().AnyAsync(gradebook => gradebook.Id == gradebookId
            && db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == userId
                && assignment.CourseSectionId == gradebook.CourseSectionId
                && assignment.IsCurrent), ct);

    public async Task<IReadOnlyList<Gradebook>> GetGradebooksAsync(
        int? academicYear,
        int? courseId,
        int? commissionId,
        long? teacherUserId,
        CancellationToken ct = default)
    {
        var query = Details();
        if (academicYear.HasValue) query = query.Where(item => item.CourseSection.AcademicYear == academicYear);
        if (courseId.HasValue) query = query.Where(item => item.CourseSection.CourseId == courseId);
        if (commissionId.HasValue) query = query.Where(item => item.CourseSection.DivisionId == commissionId);
        if (teacherUserId.HasValue)
            query = query.Where(gradebook => db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == teacherUserId
                && assignment.CourseSectionId == gradebook.CourseSectionId
                && assignment.IsCurrent));
        return await query.OrderByDescending(item => item.CourseSection.AcademicYear)
            .ThenByDescending(item => item.CourseSection.Semester)
            .ToArrayAsync(ct);
    }

    public Task<Gradebook?> FindAsync(long gradebookId, CancellationToken ct = default)
        => Details().SingleOrDefaultAsync(item => item.Id == gradebookId, ct);

    public async Task<Gradebook?> FindForUpdateAsync(long gradebookId, CancellationToken ct = default)
        => await db.Gradebooks
            .FromSqlInterpolated($"SELECT * FROM \"Gradebooks\" WHERE id = {gradebookId} FOR UPDATE")
            .Include(item => item.CourseSection)
            .Include(item => item.Evaluations)
            .Include(item => item.GradeRevisions).ThenInclude(item => item.Evaluation)
            .Include(item => item.GradeRevisions).ThenInclude(item => item.Enrollment)
                .ThenInclude(item => item.StudyPlanCourse)!.ThenInclude(item => item!.ApprovalRule)
            .Include(item => item.Reopenings)
            .Include(item => item.ConditionOverrides)
            .SingleOrDefaultAsync(ct);

    public async Task<(Gradebook Gradebook, bool Created)> CreateIdempotentAsync(Gradebook gradebook, CancellationToken ct = default)
    {
        _ = await db.CourseSections
            .FromSqlInterpolated($"SELECT * FROM \"CourseSections\" WHERE id = {gradebook.CourseSectionId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Teaching position not found.");
        var existing = await db.Gradebooks.AsNoTracking()
            .SingleOrDefaultAsync(item => item.IdempotencyKey == gradebook.IdempotencyKey, ct);
        if (existing is not null)
        {
            var loaded = await Details().SingleAsync(item => item.Id == existing.Id, ct);
            var sameEvaluations = loaded.Evaluations.OrderBy(item => item.DisplayOrder)
                .Select(item => (item.Name, item.WeightPercentage, item.MaximumScore))
                .SequenceEqual(gradebook.Evaluations.OrderBy(item => item.DisplayOrder)
                    .Select(item => (item.Name, item.WeightPercentage, item.MaximumScore)));
            if (existing.CourseSectionId != gradebook.CourseSectionId || !sameEvaluations)
                throw new InvalidOperationException("The idempotency key was already used with a different gradebook.");
            return (loaded, false);
        }
        if (await db.Gradebooks.AsNoTracking().AnyAsync(item =>
                item.CourseSectionId == gradebook.CourseSectionId, ct))
            throw new InvalidOperationException("A gradebook already exists for this course offering.");
        db.Gradebooks.Add(gradebook);
        await db.SaveChangesAsync(ct);
        return (await Details().SingleAsync(item => item.Id == gradebook.Id, ct), true);
    }

    public Task<IReadOnlyList<GradebookRosterRow>> GetRosterAsync(Gradebook gradebook, CancellationToken ct = default)
        => GetSectionRosterAsync(gradebook.CourseSection, ct);

    public async Task<IReadOnlyList<GradebookRosterRow>> GetSectionRosterAsync(CourseSection section, CancellationToken ct = default)
    {
        // Valores locales: EF los parametriza en vez de traducir la navegación.
        var sectionId = section.Id;
        var courseId = section.CourseId;
        var academicYear = section.AcademicYear;
        var semester = section.Semester;
        var divisionId = section.DivisionId;
        return await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.CourseId == courseId
                && enrollment.AcademicYear == academicYear
                && enrollment.Semester == semester
                && enrollment.Status != EnrollmentStatus.Withdrawn
                && (enrollment.CourseSectionId == sectionId
                    || (enrollment.CourseSectionId == null && db.StudentAcademicAssignments.Any(assignment =>
                        assignment.StudentCareerId == enrollment.StudentCareerId
                        && assignment.DivisionId == divisionId
                        && assignment.AcademicYear == academicYear))))
            .OrderBy(enrollment => enrollment.Student.User.LastName)
            .ThenBy(enrollment => enrollment.Student.User.Username)
            .Select(enrollment => new GradebookRosterRow(
                enrollment.Id,
                enrollment.StudentId,
                (enrollment.Student.User.Username + " " + enrollment.Student.User.LastName).Trim(),
                enrollment.Student.LegajoNumber,
                enrollment.Student.User.Dni ?? string.Empty))
            .ToArrayAsync(ct);
    }

    public async Task<IReadOnlyList<GradebookExamResultRow>> GetLatestExamResultsAsync(
        int courseId, int academicYear, IReadOnlyCollection<long> enrollmentIds, CancellationToken ct = default)
    {
        if (enrollmentIds.Count == 0) return [];

        var registrations = await db.ExamRegistrations.AsNoTracking()
            .Where(registration => enrollmentIds.Contains(registration.EnrollmentId)
                && registration.ExamTable.CourseId == courseId
                && registration.ExamTable.AcademicYear == academicYear)
            .Select(registration => new GradebookExamResultRow(
                registration.EnrollmentId,
                registration.ExamTable.ExamDateUtc,
                registration.RegisteredAt,
                registration.AttemptNumber,
                registration.ExamTable.Status,
                registration.GradeRevisions
                    .Where(revision => revision.IsCurrent)
                    .Select(revision => (decimal?)revision.Grade)
                    .FirstOrDefault(),
                registration.GradeRevisions
                    .Where(revision => revision.IsCurrent)
                    .Select(revision => (ExamResultOutcome?)revision.Outcome)
                    .FirstOrDefault()))
            .ToArrayAsync(ct);

        return registrations
            .GroupBy(registration => registration.EnrollmentId)
            .Select(group => group
                .OrderByDescending(registration => registration.RegisteredAt)
                .ThenByDescending(registration => registration.ExamDateUtc)
                .ThenByDescending(registration => registration.AttemptNumber)
                .First())
            .ToArray();
    }

    public async Task<IReadOnlyList<EnrollmentAttendanceRow>> GetAttendanceAsync(
        IReadOnlyCollection<long> enrollmentIds, CancellationToken ct = default)
    {
        if (enrollmentIds.Count == 0) return [];
        return await db.AttendanceRecords.AsNoTracking()
            .Where(record => enrollmentIds.Contains(record.EnrollmentId))
            .Select(record => new EnrollmentAttendanceRow(
                record.EnrollmentId,
                record.Enrollment.StudyPlanCourse!.ApprovalRule!.MinimumAttendancePercentage,
                record.Status,
                record.AttendanceSession.Units))
            .ToArrayAsync(ct);
    }

    public async Task SaveGradeRevisionsAsync(IReadOnlyList<GradeEntryRevision> revisions, CancellationToken ct = default)
    {
        foreach (var revision in revisions)
        {
            var previous = await db.GradeEntryRevisions
                .Where(item => item.EvaluationId == revision.EvaluationId && item.EnrollmentId == revision.EnrollmentId)
                .OrderByDescending(item => item.Version)
                .FirstOrDefaultAsync(ct);
            if (previous is not null) previous.IsCurrent = false;
            revision.Version = (previous?.Version ?? 0) + 1;
            db.GradeEntryRevisions.Add(revision);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task ClearCurrentGradesAsync(long gradebookId, IReadOnlyList<(long EvaluationId, long EnrollmentId)> grades, CancellationToken ct = default)
    {
        foreach (var (evaluationId, enrollmentId) in grades)
        {
            var current = await db.GradeEntryRevisions
                .Where(item => item.GradebookId == gradebookId && item.EvaluationId == evaluationId
                    && item.EnrollmentId == enrollmentId && item.IsCurrent)
                .ToListAsync(ct);
            foreach (var revision in current) revision.IsCurrent = false;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveAsync(Gradebook gradebook, CancellationToken ct = default)
        => _ = await db.SaveChangesAsync(ct);

    public async Task ApplyFinalResultsAsync(
        Gradebook gradebook,
        IReadOnlyList<EnrollmentGradebookResult> results,
        CancellationToken ct = default)
    {
        foreach (var result in results)
        {
            var enrollment = await db.Enrollments
                .FromSqlInterpolated($"SELECT * FROM \"Enrollments\" WHERE id = {result.EnrollmentId} FOR UPDATE")
                .SingleAsync(ct);
            enrollment.FinalGrade = result.Average;
            enrollment.Status = result.Status;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<Gradebook>> GetForStudentAsync(
        long studentId,
        int? courseId,
        CancellationToken ct = default)
    {
        // El alumno ve sus notas apenas se guardan, en cualquier estado de la planilla.
        var query = Details().Where(item =>
            item.GradeRevisions.Any(revision => revision.StudentId == studentId && revision.IsCurrent)
            || item.ConditionOverrides.Any(assigned => assigned.IsCurrent && assigned.Status != null
                && assigned.Enrollment.StudentId == studentId));
        if (courseId.HasValue) query = query.Where(item => item.CourseSection.CourseId == courseId);
        return await query.OrderByDescending(item => item.CourseSection.AcademicYear).ThenByDescending(item => item.CourseSection.Semester).ToArrayAsync(ct);
    }

    private IQueryable<Gradebook> Details()
        => db.Gradebooks.AsNoTracking()
            .Include(item => item.CourseSection).ThenInclude(section => section.Course)
            .Include(item => item.CourseSection).ThenInclude(section => section.Division)
            .Include(item => item.Evaluations)
            .Include(item => item.GradeRevisions.Where(revision => revision.IsCurrent)).ThenInclude(item => item.Evaluation)
            .Include(item => item.GradeRevisions.Where(revision => revision.IsCurrent))
            .ThenInclude(revision => revision.Enrollment).ThenInclude(enrollment => enrollment.StudyPlanCourse)!.ThenInclude(item => item!.ApprovalRule)
            .Include(item => item.Reopenings)
            .Include(item => item.ConditionOverrides).ThenInclude(item => item.CreatedByUser)
            .Include(item => item.ConditionOverrides).ThenInclude(item => item.Enrollment);
}
