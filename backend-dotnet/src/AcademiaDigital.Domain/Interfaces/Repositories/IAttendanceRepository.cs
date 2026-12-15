using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Interfaces.Repositories;

public sealed record AttendanceRosterRow(
    long EnrollmentId,
    long StudentId,
    string StudentName,
    string LegajoNumber,
    string Dni);

public interface IAttendanceRepository
{
    Task<bool> CanTeacherManagePositionAsync(long userId, int teachingPositionId, DateOnly onDate, CancellationToken ct = default);
    Task<bool> CanTeacherManageSessionAsync(long userId, long sessionId, CancellationToken ct = default);
    /// <summary>Fecha de inicio más temprana del docente en la comisión (null si nunca estuvo asignado).</summary>
    Task<DateOnly?> GetTeacherAssignmentStartAsync(long userId, int teachingPositionId, CancellationToken ct = default);
    Task<bool> CanTeacherViewStudentAsync(
        long userId,
        long studentId,
        int? courseId,
        int? commissionId,
        CancellationToken ct = default);
    Task<IReadOnlyList<AttendanceSession>> GetSessionsAsync(
        int? academicYear,
        int? courseId,
        int? commissionId,
        long? teacherUserId,
        CancellationToken ct = default,
        int? courseSectionId = null);
    Task<AttendanceSession?> FindSessionAsync(long sessionId, CancellationToken ct = default);
    Task<AttendanceSession?> FindSessionForUpdateAsync(long sessionId, CancellationToken ct = default);
    Task<(AttendanceSession Session, bool Created)> CreateIdempotentAsync(AttendanceSession session, CancellationToken ct = default);
    Task<IReadOnlyList<AttendanceRosterRow>> GetRosterAsync(AttendanceSession session, CancellationToken ct = default);
    Task SaveRecordsAsync(AttendanceSession session, IReadOnlyList<AttendanceRecord> records, CancellationToken ct = default);
    Task SaveSessionAsync(AttendanceSession session, CancellationToken ct = default);
    Task<AttendanceRecord?> FindRecordForUpdateAsync(long recordId, CancellationToken ct = default);
    Task SaveJustificationAsync(AttendanceRecord record, AttendanceJustification justification, CancellationToken ct = default);
    /// <summary>Docente titular de la comisión, o null si está vacante.</summary>
    Task<long?> GetPositionTeacherIdAsync(int teachingPositionId, CancellationToken ct = default);
    /// <summary>Historial de reglas de tardanzas de esos docentes, ordenado por fecha de inicio.</summary>
    Task<IReadOnlyList<TeacherLatenessRule>> GetLatenessRulesAsync(IReadOnlyCollection<long> teacherIds, CancellationToken ct = default);
    /// <summary>Guarda la regla; si el docente ya tenía una que empieza ese mismo día, la reemplaza.</summary>
    Task SaveLatenessRuleAsync(TeacherLatenessRule rule, CancellationToken ct = default);
    /// <summary>Horarios fijos; con teacherUserId, solo los de las comisiones que tiene o tuvo ese docente.</summary>
    Task<IReadOnlyList<CourseSectionSchedule>> GetSchedulesAsync(int? academicYear, long? teacherUserId, CancellationToken ct = default);
    Task<CourseSectionSchedule?> FindScheduleAsync(int courseSectionId, CancellationToken ct = default);
    /// <summary>Crea el horario de la comisión o reemplaza el que tenía, con todas sus franjas.</summary>
    Task SaveScheduleAsync(CourseSectionSchedule schedule, CancellationToken ct = default);
    Task DeleteScheduleAsync(int courseSectionId, CancellationToken ct = default);
    Task<IReadOnlyList<AttendanceRecord>> GetStudentRecordsAsync(
        long studentId,
        int? courseId,
        int? commissionId,
        long? teacherUserId,
        CancellationToken ct = default);
}
