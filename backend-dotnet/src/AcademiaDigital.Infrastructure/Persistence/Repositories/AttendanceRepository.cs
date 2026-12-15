using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AcademiaDigital.Infrastructure.Persistence.Repositories;

public sealed class AttendanceRepository(AppDbContext db) : IAttendanceRepository
{
    public Task<bool> CanTeacherManagePositionAsync(long userId, int teachingPositionId, DateOnly onDate, CancellationToken ct = default)
        => db.TeacherAssignments.AsNoTracking().AnyAsync(assignment =>
            assignment.Teacher.UserId == userId
            && assignment.CourseSectionId == teachingPositionId
            && assignment.StartedOn <= onDate
            && (!assignment.EndedOn.HasValue || assignment.EndedOn.Value >= onDate), ct);

    public async Task<DateOnly?> GetTeacherAssignmentStartAsync(long userId, int teachingPositionId, CancellationToken ct = default)
        => await db.TeacherAssignments.AsNoTracking()
            .Where(assignment => assignment.Teacher.UserId == userId && assignment.CourseSectionId == teachingPositionId)
            .Select(assignment => (DateOnly?)assignment.StartedOn)
            .MinAsync(ct);

    public Task<bool> CanTeacherManageSessionAsync(long userId, long sessionId, CancellationToken ct = default)
        => db.AttendanceSessions.AsNoTracking().AnyAsync(session => session.Id == sessionId
            && db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == userId
                && assignment.CourseSectionId == session.CourseSectionId
                && assignment.StartedOn <= session.SessionDate
                && (!assignment.EndedOn.HasValue || assignment.EndedOn.Value >= session.SessionDate)), ct);

    public Task<bool> CanTeacherViewStudentAsync(
        long userId,
        long studentId,
        int? courseId,
        int? commissionId,
        CancellationToken ct = default)
        => db.AttendanceRecords.AsNoTracking().AnyAsync(record =>
            record.StudentId == studentId
            && record.AttendanceSession.Status == AttendanceSessionStatus.Closed
            && (!courseId.HasValue || record.AttendanceSession.CourseSection.CourseId == courseId)
            && (!commissionId.HasValue || record.AttendanceSession.CourseSection.DivisionId == commissionId)
            && db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == userId
                && assignment.CourseSectionId == record.AttendanceSession.CourseSectionId
                && assignment.StartedOn <= record.AttendanceSession.SessionDate
                && (!assignment.EndedOn.HasValue || assignment.EndedOn.Value >= record.AttendanceSession.SessionDate)), ct);

    public async Task<IReadOnlyList<AttendanceSession>> GetSessionsAsync(
        int? academicYear,
        int? courseId,
        int? commissionId,
        long? teacherUserId,
        CancellationToken ct = default,
        int? courseSectionId = null)
    {
        var query = Details();
        if (courseSectionId.HasValue) query = query.Where(session => session.CourseSectionId == courseSectionId);
        if (academicYear.HasValue) query = query.Where(session => session.CourseSection.AcademicYear == academicYear);
        if (courseId.HasValue) query = query.Where(session => session.CourseSection.CourseId == courseId);
        if (commissionId.HasValue) query = query.Where(session => session.CourseSection.DivisionId == commissionId);
        if (teacherUserId.HasValue)
            query = query.Where(session => db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == teacherUserId
                && assignment.CourseSectionId == session.CourseSectionId
                && assignment.StartedOn <= session.SessionDate
                && (!assignment.EndedOn.HasValue || assignment.EndedOn.Value >= session.SessionDate)));
        return await query.OrderByDescending(session => session.SessionDate)
            .ThenByDescending(session => session.StartTime)
            .ToArrayAsync(ct);
    }

    public Task<AttendanceSession?> FindSessionAsync(long sessionId, CancellationToken ct = default)
        => Details().SingleOrDefaultAsync(session => session.Id == sessionId, ct);

    public async Task<AttendanceSession?> FindSessionForUpdateAsync(long sessionId, CancellationToken ct = default)
        => await db.AttendanceSessions
            .FromSqlInterpolated($"SELECT * FROM \"AttendanceSessions\" WHERE id = {sessionId} FOR UPDATE")
            .Include(item => item.CourseSection)
            .SingleOrDefaultAsync(ct);

    public async Task<(AttendanceSession Session, bool Created)> CreateIdempotentAsync(
        AttendanceSession session,
        CancellationToken ct = default)
    {
        _ = await db.CourseSections
            .FromSqlInterpolated($"SELECT * FROM \"CourseSections\" WHERE id = {session.CourseSectionId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Teaching position not found.");
        var existing = await db.AttendanceSessions.AsNoTracking()
            .SingleOrDefaultAsync(item => item.IdempotencyKey == session.IdempotencyKey, ct);
        if (existing is not null)
        {
            if (existing.CourseSectionId != session.CourseSectionId
                || existing.SessionDate != session.SessionDate
                || existing.StartTime != session.StartTime
                || existing.EndTime != session.EndTime
                || existing.Scope != session.Scope
                || existing.Units != session.Units)
                throw new InvalidOperationException("The idempotency key was already used with a different attendance session.");
            return ((await Details().SingleAsync(item => item.Id == existing.Id, ct)), false);
        }

        var duplicateOffering = await db.AttendanceSessions.AsNoTracking().AnyAsync(item =>
            item.CourseSectionId == session.CourseSectionId
            && item.SessionDate == session.SessionDate
            && item.StartTime == session.StartTime
            && item.Scope == session.Scope, ct);
        if (duplicateOffering)
            throw new InvalidOperationException("An attendance session already exists for this course, commission and time.");

        db.AttendanceSessions.Add(session);
        await db.SaveChangesAsync(ct);
        return ((await Details().SingleAsync(item => item.Id == session.Id, ct)), true);
    }

    public async Task<IReadOnlyList<AttendanceRosterRow>> GetRosterAsync(
        AttendanceSession session,
        CancellationToken ct = default)
        => await db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.CourseId == session.CourseSection.CourseId
                && enrollment.AcademicYear == session.CourseSection.AcademicYear
                && enrollment.Semester == session.CourseSection.Semester
                && enrollment.Status != EnrollmentStatus.Withdrawn
                && (enrollment.CourseSectionId == session.CourseSectionId
                    || (enrollment.CourseSectionId == null && db.StudentAcademicAssignments.Any(assignment =>
                        assignment.StudentCareerId == enrollment.StudentCareerId
                        && assignment.DivisionId == session.CourseSection.DivisionId
                        && assignment.AcademicYear == session.CourseSection.AcademicYear))))
            .OrderBy(enrollment => enrollment.Student.User.LastName)
            .ThenBy(enrollment => enrollment.Student.User.Username)
            .Select(enrollment => new AttendanceRosterRow(
                enrollment.Id,
                enrollment.StudentId,
                (enrollment.Student.User.Username + " " + enrollment.Student.User.LastName).Trim(),
                enrollment.Student.LegajoNumber,
                enrollment.Student.User.Dni ?? string.Empty))
            .ToArrayAsync(ct);

    public async Task SaveRecordsAsync(
        AttendanceSession session,
        IReadOnlyList<AttendanceRecord> records,
        CancellationToken ct = default)
    {
        var enrollmentIds = records.Select(record => record.EnrollmentId).ToArray();
        var existing = await db.AttendanceRecords
            .Where(record => record.AttendanceSessionId == session.Id && enrollmentIds.Contains(record.EnrollmentId))
            .ToDictionaryAsync(record => record.EnrollmentId, ct);
        foreach (var record in records)
        {
            if (existing.TryGetValue(record.EnrollmentId, out var current))
            {
                if (current.Status == AttendanceRecordStatus.Justified)
                    throw new InvalidOperationException("A justified attendance record cannot be overwritten by bulk loading.");
                current.Status = record.Status;
                current.Notes = record.Notes;
                current.UpdatedAt = record.UpdatedAt;
                current.UpdatedByUserId = record.UpdatedByUserId;
            }
            else
            {
                db.AttendanceRecords.Add(record);
            }
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveSessionAsync(AttendanceSession session, CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
    }

    public async Task<AttendanceRecord?> FindRecordForUpdateAsync(long recordId, CancellationToken ct = default)
    {
        var record = await db.AttendanceRecords
            .FromSqlInterpolated($"SELECT * FROM \"AttendanceRecords\" WHERE id = {recordId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (record is not null)
            await db.Entry(record).Reference(item => item.AttendanceSession).LoadAsync(ct);
        return record;
    }

    public async Task SaveJustificationAsync(
        AttendanceRecord record,
        AttendanceJustification justification,
        CancellationToken ct = default)
    {
        var current = await db.AttendanceJustifications
            .Where(item => item.AttendanceRecordId == record.Id && item.IsCurrent)
            .ToArrayAsync(ct);
        foreach (var item in current) item.IsCurrent = false;
        record.Status = AttendanceRecordStatus.Justified;
        record.UpdatedAt = justification.CreatedAt;
        record.UpdatedByUserId = justification.CreatedByUserId;
        db.AttendanceJustifications.Add(justification);
        await db.SaveChangesAsync(ct);
    }

    public Task<long?> GetPositionTeacherIdAsync(int teachingPositionId, CancellationToken ct = default)
        => db.CourseSections.AsNoTracking()
            .Where(section => section.Id == teachingPositionId)
            .Select(section => section.TeacherId)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<TeacherLatenessRule>> GetLatenessRulesAsync(
        IReadOnlyCollection<long> teacherIds, CancellationToken ct = default)
        => teacherIds.Count == 0
            ? []
            : await db.TeacherLatenessRules.AsNoTracking()
                .Where(rule => teacherIds.Contains(rule.TeacherId))
                .OrderBy(rule => rule.EffectiveFrom)
                .ToArrayAsync(ct);

    public async Task SaveLatenessRuleAsync(TeacherLatenessRule rule, CancellationToken ct = default)
    {
        var sameDay = await db.TeacherLatenessRules
            .FirstOrDefaultAsync(item => item.TeacherId == rule.TeacherId && item.EffectiveFrom == rule.EffectiveFrom, ct);
        if (sameDay is null) db.TeacherLatenessRules.Add(rule);
        else
        {
            sameDay.LatesPerAbsence = rule.LatesPerAbsence;
            sameDay.CreatedAt = rule.CreatedAt;
            sameDay.CreatedByUserId = rule.CreatedByUserId;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CourseSectionSchedule>> GetSchedulesAsync(
        int? academicYear, long? teacherUserId, CancellationToken ct = default)
    {
        var query = db.CourseSectionSchedules.AsNoTracking().Include(schedule => schedule.Blocks).AsQueryable();
        if (academicYear.HasValue) query = query.Where(schedule => schedule.CourseSection.AcademicYear == academicYear);
        if (teacherUserId.HasValue)
            query = query.Where(schedule => db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == teacherUserId && assignment.CourseSectionId == schedule.CourseSectionId));
        return await query.OrderBy(schedule => schedule.CourseSectionId).ToArrayAsync(ct);
    }

    public Task<CourseSectionSchedule?> FindScheduleAsync(int courseSectionId, CancellationToken ct = default)
        => db.CourseSectionSchedules.AsNoTracking().Include(schedule => schedule.Blocks)
            .SingleOrDefaultAsync(schedule => schedule.CourseSectionId == courseSectionId, ct);

    public async Task SaveScheduleAsync(CourseSectionSchedule schedule, CancellationToken ct = default)
    {
        var current = await db.CourseSectionSchedules.Include(item => item.Blocks)
            .SingleOrDefaultAsync(item => item.CourseSectionId == schedule.CourseSectionId, ct);
        if (current is null) db.CourseSectionSchedules.Add(schedule);
        else
        {
            current.StartsOn = schedule.StartsOn;
            current.EndsOn = schedule.EndsOn;
            current.UpdatedAt = schedule.UpdatedAt;
            current.UpdatedByUserId = schedule.UpdatedByUserId;
            db.RemoveRange(current.Blocks);
            db.AddRange(schedule.Blocks);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteScheduleAsync(int courseSectionId, CancellationToken ct = default)
    {
        var current = await db.CourseSectionSchedules.Include(item => item.Blocks)
            .SingleOrDefaultAsync(item => item.CourseSectionId == courseSectionId, ct);
        if (current is null) return;
        db.CourseSectionSchedules.Remove(current);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AttendanceRecord>> GetStudentRecordsAsync(
        long studentId,
        int? courseId,
        int? commissionId,
        long? teacherUserId,
        CancellationToken ct = default)
    {
        var query = db.AttendanceRecords.AsNoTracking()
            .Include(record => record.AttendanceSession).ThenInclude(session => session.CourseSection).ThenInclude(cs => cs.Course)
            .Include(record => record.AttendanceSession).ThenInclude(session => session.CourseSection).ThenInclude(cs => cs.Division)
            .Include(record => record.Enrollment).ThenInclude(enrollment => enrollment.StudyPlanCourse)!.ThenInclude(course => course!.ApprovalRule)
            .Include(record => record.Justifications.Where(justification => justification.IsCurrent))
            .Where(record => record.StudentId == studentId
                && record.AttendanceSession.Status == AttendanceSessionStatus.Closed);
        if (courseId.HasValue) query = query.Where(record => record.AttendanceSession.CourseSection.CourseId == courseId);
        if (commissionId.HasValue) query = query.Where(record => record.AttendanceSession.CourseSection.DivisionId == commissionId);
        if (teacherUserId.HasValue)
            query = query.Where(record => db.TeacherAssignments.Any(assignment =>
                assignment.Teacher.UserId == teacherUserId
                && assignment.CourseSectionId == record.AttendanceSession.CourseSectionId
                && assignment.StartedOn <= record.AttendanceSession.SessionDate
                && (!assignment.EndedOn.HasValue || assignment.EndedOn.Value >= record.AttendanceSession.SessionDate)));
        return await query.OrderBy(record => record.AttendanceSession.SessionDate).ToArrayAsync(ct);
    }

    private IQueryable<AttendanceSession> Details()
        => db.AttendanceSessions.AsNoTracking()
            .Include(session => session.CourseSection).ThenInclude(cs => cs.Course)
            .Include(session => session.CourseSection).ThenInclude(cs => cs.Division)
            .Include(session => session.Records).ThenInclude(record => record.Student).ThenInclude(student => student.User)
            .Include(session => session.Records).ThenInclude(record => record.Enrollment)
            .Include(session => session.Records).ThenInclude(record => record.Justifications.Where(justification => justification.IsCurrent))
            .Include(session => session.Reopenings);
}
