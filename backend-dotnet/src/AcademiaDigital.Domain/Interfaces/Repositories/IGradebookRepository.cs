using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Interfaces.Repositories;

public sealed record GradebookRosterRow(
    long EnrollmentId,
    long StudentId,
    string StudentName,
    string LegajoNumber,
    string Dni);

/// <summary>Average es null si el alumno quedó Libre sin todas las instancias regulares.</summary>
public sealed record EnrollmentGradebookResult(long EnrollmentId, decimal? Average, EnrollmentStatus Status);

/// <summary>Una asistencia cargada de la inscripción, con el mínimo que exige la materia (si lo define).</summary>
public sealed record EnrollmentAttendanceRow(
    long EnrollmentId, decimal? MinimumPercentage, AttendanceRecordStatus Status, int Units);

public sealed record GradebookExamResultRow(
    long EnrollmentId,
    DateTime ExamDateUtc,
    DateTime RegisteredAt,
    int AttemptNumber,
    ExamTableStatus Status,
    decimal? Grade,
    ExamResultOutcome? Outcome);

public interface IGradebookRepository
{
    Task<bool> CanTeacherManagePositionAsync(long userId, int teachingPositionId, CancellationToken ct = default);
    Task<bool> CanTeacherManageGradebookAsync(long userId, long gradebookId, CancellationToken ct = default);
    Task<IReadOnlyList<Gradebook>> GetGradebooksAsync(
        int? academicYear,
        int? courseId,
        int? commissionId,
        long? teacherUserId,
        CancellationToken ct = default);
    Task<Gradebook?> FindAsync(long gradebookId, CancellationToken ct = default);
    Task<Gradebook?> FindForUpdateAsync(long gradebookId, CancellationToken ct = default);
    Task<(Gradebook Gradebook, bool Created)> CreateIdempotentAsync(Gradebook gradebook, CancellationToken ct = default);
    Task<IReadOnlyList<GradebookRosterRow>> GetRosterAsync(Gradebook gradebook, CancellationToken ct = default);
    /// <summary>Alumnos de una comisión, exista o no su planilla de notas.</summary>
    Task<IReadOnlyList<GradebookRosterRow>> GetSectionRosterAsync(CourseSection section, CancellationToken ct = default);
    Task<IReadOnlyList<GradebookExamResultRow>> GetLatestExamResultsAsync(
        int courseId, int academicYear, IReadOnlyCollection<long> enrollmentIds, CancellationToken ct = default);
    /// <summary>Asistencias de clases abiertas y cerradas, tal como las ve el docente.</summary>
    Task<IReadOnlyList<EnrollmentAttendanceRow>> GetAttendanceAsync(
        IReadOnlyCollection<long> enrollmentIds, CancellationToken ct = default);
    Task SaveGradeRevisionsAsync(IReadOnlyList<GradeEntryRevision> revisions, CancellationToken ct = default);
    /// <summary>Borra la nota actual de cada par (evaluación, inscripción); las revisiones quedan en el historial.</summary>
    Task ClearCurrentGradesAsync(long gradebookId, IReadOnlyList<(long EvaluationId, long EnrollmentId)> grades, CancellationToken ct = default);
    Task SaveAsync(Gradebook gradebook, CancellationToken ct = default);
    Task ApplyFinalResultsAsync(Gradebook gradebook, IReadOnlyList<EnrollmentGradebookResult> results, CancellationToken ct = default);
    Task<IReadOnlyList<Gradebook>> GetForStudentAsync(long studentId, int? courseId, CancellationToken ct = default);
}
