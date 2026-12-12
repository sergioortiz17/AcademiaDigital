using AcademiaDigital.Application.Services;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AcademiaDigital.Infrastructure.Services;

public sealed class BulkStudentActionsService(AppDbContext db) : IBulkStudentActionsService
{
    public const int MaxStudents = 500;

    public async Task<BulkGraduateResult> GraduateAsync(
        IReadOnlyCollection<long> studentIds, DateOnly graduatedOn, string reason, long actorUserId, CancellationToken ct = default)
    {
        var ids = studentIds.Distinct().ToArray();
        if (ids.Length == 0) throw new ArgumentException("Seleccione al menos un alumno.");
        if (ids.Length > MaxStudents) throw new ArgumentException($"Se pueden egresar hasta {MaxStudents} alumnos por vez.");
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Indique el motivo o acto administrativo.");
        if (graduatedOn > DateOnly.FromDateTime(DateTime.UtcNow)) throw new ArgumentException("La fecha de egreso no puede ser futura.");

        var students = await db.Students.Where(s => ids.Contains(s.Id)).ToListAsync(ct);
        var failed = ids.Where(id => students.All(s => s.Id != id)).Select(id => new BulkFailure(id, "Alumno no encontrado.")).ToList();
        var now = DateTime.UtcNow;
        var graduated = 0;
        foreach (var student in students)
        {
            if (student.Status == StudentStatus.Graduated) { failed.Add(new(student.Id, "Ya figura como egresado.")); continue; }
            if (student.Status == StudentStatus.Withdrawn) { failed.Add(new(student.Id, "Está dado de baja.")); continue; }
            db.StudentStatusHistory.Add(new StudentStatusHistory
            {
                StudentId = student.Id, PreviousStatus = student.Status, NewStatus = StudentStatus.Graduated,
                Reason = reason.Trim(), ChangedByUserId = actorUserId, ChangedAt = now
            });
            student.Status = StudentStatus.Graduated;
            student.GraduatedOn = graduatedOn;
            student.UpdatedAt = now;
            graduated++;
        }
        await db.SaveChangesAsync(ct);
        return new BulkGraduateResult(graduated, failed);
    }

    public async Task<BulkEnrollResult> EnrollDivisionAsync(int divisionId, int semester, CancellationToken ct = default)
    {
        if (semester is not (1 or 2)) throw new ArgumentException("El cuatrimestre debe ser 1 o 2.");
        var division = await db.Divisions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == divisionId, ct)
            ?? throw new KeyNotFoundException("Curso no encontrado.");

        var assignments = await db.StudentAcademicAssignments.AsNoTracking()
            .Where(a => a.DivisionId == divisionId && a.AcademicYear == division.AcademicYear && a.IsCurrent)
            .Select(a => new { a.StudentId, a.StudentCareerId, a.StudyPlanId })
            .ToListAsync(ct);
        if (assignments.Count == 0)
            throw new InvalidOperationException("El curso no tiene alumnos asignados para su año académico.");

        var planIds = assignments.Select(a => a.StudyPlanId).Distinct().ToArray();
        var planCourses = await db.StudyPlanCourses.AsNoTracking()
            .Where(c => planIds.Contains(c.StudyPlanId) && c.IsActive && c.YearNumber == division.YearNumber
                && (semester == 1 ? (c.IsAnnual || c.Semester == 1) : (!c.IsAnnual && c.Semester == 2)))
            .Select(c => new { c.Id, c.StudyPlanId, c.CourseId, c.IsAnnual, c.Semester, CourseName = c.Course.Name })
            .ToListAsync(ct);
        if (planCourses.Count == 0)
            throw new InvalidOperationException("El plan no tiene materias de ese año y cuatrimestre.");

        var courseIds = planCourses.Select(c => c.CourseId).Distinct().ToArray();
        var sections = await db.CourseSections.AsNoTracking()
            .Where(s => s.DivisionId == divisionId && s.AcademicYear == division.AcademicYear && s.IsActive && courseIds.Contains(s.CourseId))
            .Select(s => new { s.Id, s.CourseId, s.Semester })
            .ToListAsync(ct);
        var studentIds = assignments.Select(a => a.StudentId).ToArray();
        // Inscripciones que ya existen (con seguimiento: si apuntan a la comisión de otro curso, se
        // pasan a la de este curso; si no, el alumno seguía en las listas de su curso anterior).
        var existingRows = await db.Enrollments
            .Where(e => studentIds.Contains(e.StudentId) && e.AcademicYear == division.AcademicYear && courseIds.Contains(e.CourseId)
                && e.Status != EnrollmentStatus.Withdrawn)
            .ToListAsync(ct);
        var existing = existingRows.Select(e => (e.StudentId, e.CourseId, e.Semester)).ToHashSet();
        var people = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id))
            .Select(s => new { s.Id, Name = (s.User.LastName + ", " + s.User.Username).Trim(), s.LegajoNumber })
            .ToDictionaryAsync(s => s.Id, ct);
        var detail = studentIds.Distinct().ToDictionary(id => id, _ => (Created: new List<string>(), Already: new List<string>(), Moved: new List<string>()));

        var created = 0;
        var already = 0;
        var moved = 0;
        var now = DateTime.UtcNow;
        foreach (var assignment in assignments)
        {
            foreach (var course in planCourses.Where(c => c.StudyPlanId == assignment.StudyPlanId))
            {
                var enrollmentSemester = course.IsAnnual ? 1 : course.Semester;
                var sectionId = sections.FirstOrDefault(s => s.CourseId == course.CourseId && s.Semester == enrollmentSemester)?.Id;
                if (!existing.Add((assignment.StudentId, course.CourseId, enrollmentSemester)))
                {
                    var row = existingRows.FirstOrDefault(e => e.StudentId == assignment.StudentId && e.CourseId == course.CourseId && e.Semester == enrollmentSemester);
                    if (row is not null && sectionId is not null && row.CourseSectionId != sectionId && row.Status == EnrollmentStatus.Enrolled)
                    {
                        row.CourseSectionId = sectionId;
                        row.Shift = division.Shift;
                        moved++;
                        detail[assignment.StudentId].Moved.Add(course.CourseName);
                    }
                    else
                    {
                        already++;
                        detail[assignment.StudentId].Already.Add(course.CourseName);
                    }
                    continue;
                }
                detail[assignment.StudentId].Created.Add(course.CourseName);
                db.Enrollments.Add(new Enrollment
                {
                    AcademicYear = division.AcademicYear,
                    Semester = enrollmentSemester,
                    EnrollmentDate = now,
                    Status = EnrollmentStatus.Enrolled,
                    StudentId = assignment.StudentId,
                    StudentCareerId = assignment.StudentCareerId,
                    CourseId = course.CourseId,
                    StudyPlanCourseId = course.Id,
                    CourseSectionId = sectionId,
                    Shift = division.Shift
                });
                created++;
            }
        }
        await db.SaveChangesAsync(ct);
        var details = detail
            .Select(d => new BulkEnrollStudentDetail(d.Key,
                people.TryGetValue(d.Key, out var p) ? p.Name : $"Alumno {d.Key}",
                people.TryGetValue(d.Key, out var q) ? q.LegajoNumber : "",
                d.Value.Created, d.Value.Already, d.Value.Moved))
            .OrderBy(d => d.FullName).ToArray();
        return new BulkEnrollResult(assignments.Count, created, already,
            planCourses.Select(c => c.CourseName).Distinct().OrderBy(n => n).ToArray(), moved, details);
    }
}
