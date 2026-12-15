using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Attendance;

public sealed record GetAttendanceSessionsQuery(
    int? AcademicYear,
    int? CourseId,
    int? DivisionId,
    long ActorUserId,
    bool IsAdmin,
    int? CourseSectionId = null);
public sealed record GetAttendanceSessionQuery(long SessionId, long ActorUserId, bool IsAdmin);
public sealed record CreateAttendanceSessionCommand(
    string IdempotencyKey,
    int CourseSectionId,
    DateOnly SessionDate,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    AttendanceScope Scope,
    int Units,
    long ActorUserId,
    bool IsAdmin);
public sealed record AttendanceRecordInput(long EnrollmentId, AttendanceRecordStatus Status, string? Notes);
public sealed record SaveAttendanceRecordsCommand(
    long SessionId,
    IReadOnlyList<AttendanceRecordInput> Records,
    long ActorUserId,
    bool IsAdmin);
public sealed record CloseAttendanceSessionCommand(long SessionId, long ActorUserId, bool IsAdmin);
public sealed record ReopenAttendanceSessionCommand(long SessionId, string Reason, long ActorUserId);
public sealed record JustifyAttendanceRecordCommand(
    long RecordId,
    string Category,
    string Reason,
    string? EvidenceUrl,
    long ActorUserId,
    bool IsAdmin = true);
public sealed record GetStudentAttendanceSummaryQuery(
    long StudentId,
    int? CourseId,
    int? DivisionId,
    long ActorUserId,
    bool IsAdmin);
public sealed record GetMyAttendanceSummaryQuery(
    long UserId,
    int? CourseId,
    int? DivisionId);
public sealed record ExportAttendanceSessionQuery(
    long SessionId,
    string Format,
    long ActorUserId,
    bool IsAdmin);

public sealed record AttendanceJustificationDto(
    long Id,
    string Category,
    string Reason,
    string? EvidenceUrl,
    DateTime CreatedAt,
    long CreatedByUserId);

public sealed record AttendanceRecordDto(
    long? Id,
    long EnrollmentId,
    long StudentId,
    string StudentName,
    string LegajoNumber,
    string Dni,
    AttendanceRecordStatus? Status,
    string? Notes,
    DateTime? UpdatedAt,
    AttendanceJustificationDto? Justification);

public sealed record AttendanceSessionDto(
    long Id,
    string IdempotencyKey,
    int CourseSectionId,
    int CourseId,
    string CourseCode,
    string CourseName,
    int DivisionId,
    string DivisionCode,
    string DivisionName,
    int AcademicYear,
    int Semester,
    DateOnly SessionDate,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    AttendanceScope Scope,
    int Units,
    AttendanceSessionStatus Status,
    DateTime EditDeadlineUtc,
    bool IsAdministrativelyReopened,
    int RecordCount,
    int ReopeningCount,
    DateTime CreatedAt,
    long CreatedByUserId,
    DateTime? ClosedAt,
    long? ClosedByUserId);

public sealed record AttendanceSessionDetailDto(
    AttendanceSessionDto Session,
    IReadOnlyList<AttendanceRecordDto> Records);

public sealed record AttendanceSummaryItemDto(
    int CourseId,
    string CourseCode,
    string CourseName,
    int DivisionId,
    string DivisionCode,
    string DivisionName,
    int AcademicYear,
    int Semester,
    decimal? MinimumAttendancePercentage,
    decimal EarnedUnits,
    decimal PossibleUnits,
    decimal? AttendancePercentage,
    bool IsAtRisk,
    int PresentCount,
    int LateCount,
    int AbsentCount,
    int JustifiedCount);

public sealed record StudentAttendanceSummaryDto(
    long StudentId,
    string StudentName,
    string LegajoNumber,
    IReadOnlyList<AttendanceSummaryItemDto> Items);

public sealed class GetAttendanceSessionsQueryHandler(IAttendanceRepository repository)
{
    public async Task<IReadOnlyList<AttendanceSessionDto>> Handle(GetAttendanceSessionsQuery query, CancellationToken ct = default)
        => (await repository.GetSessionsAsync(
                query.AcademicYear,
                query.CourseId,
                query.DivisionId,
                query.IsAdmin ? null : query.ActorUserId,
                ct,
                query.CourseSectionId))
            .Select(AttendanceMapper.MapSession)
            .ToArray();
}

public sealed class GetAttendanceSessionQueryHandler(IAttendanceRepository repository)
{
    public async Task<AttendanceSessionDetailDto> Handle(GetAttendanceSessionQuery query, CancellationToken ct = default)
    {
        await AttendanceAuthorization.EnsureCanManageSession(repository, query.SessionId, query.ActorUserId, query.IsAdmin, ct);
        return await AttendanceMapper.LoadDetail(repository, query.SessionId, ct);
    }
}

public sealed class CreateAttendanceSessionCommandHandler(
    ICourseSectionRepository positionRepository,
    IAttendanceRepository attendanceRepository,
    AttendancePolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<AttendanceSessionDto> Handle(CreateAttendanceSessionCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Trim().Length > 100)
            throw new ArgumentException("Se requiere una clave de idempotencia válida de hasta 100 caracteres.");
        var position = await positionRepository.FindByIdAsync(command.CourseSectionId, ct)
            ?? throw new KeyNotFoundException("Cargo docente no encontrado.");
        await AttendanceAuthorization.EnsureCanManagePosition(
            attendanceRepository, command.CourseSectionId, command.SessionDate,
            command.ActorUserId, command.IsAdmin, ct);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var editDeadline = policy.EnsureCanCreateSession(
            position, command.SessionDate, command.StartTime, command.EndTime,
            command.Scope, command.Units, now);
        var result = await unitOfWork.ExecuteInSerializableTransactionAsync(
            transactionCt => attendanceRepository.CreateIdempotentAsync(new AttendanceSession
            {
                IdempotencyKey = command.IdempotencyKey.Trim(),
                CourseSectionId = position.Id,
                SessionDate = command.SessionDate,
                StartTime = command.StartTime,
                EndTime = command.EndTime,
                Scope = command.Scope,
                Units = command.Units,
                Status = AttendanceSessionStatus.Open,
                EditDeadlineUtc = editDeadline,
                CreatedAt = now,
                CreatedByUserId = command.ActorUserId
            }, transactionCt), ct);
        return AttendanceMapper.MapSession(result.Session);
    }
}

public sealed class SaveAttendanceRecordsCommandHandler(
    IAttendanceRepository repository,
    AttendancePolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<AttendanceSessionDetailDto> Handle(SaveAttendanceRecordsCommand command, CancellationToken ct = default)
    {
        if (command.Records.Count == 0) throw new ArgumentException("Se requiere al menos un registro de asistencia.");
        if (command.Records.Select(record => record.EnrollmentId).Distinct().Count() != command.Records.Count)
            throw new ArgumentException("Una inscripción no puede aparecer más de una vez en una solicitud de asistencia masiva.");
        foreach (var record in command.Records) policy.EnsureRecordStatusCanBeLoaded(record.Status);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            await AttendanceAuthorization.EnsureCanManageSession(
                repository, command.SessionId, command.ActorUserId, command.IsAdmin, transactionCt);
            var session = await repository.FindSessionForUpdateAsync(command.SessionId, transactionCt)
                ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada.");
            policy.EnsureEditable(session, now, command.IsAdmin);
            var roster = await repository.GetRosterAsync(session, transactionCt);
            var rosterByEnrollment = roster.ToDictionary(row => row.EnrollmentId);
            if (command.Records.Any(record => !rosterByEnrollment.ContainsKey(record.EnrollmentId)))
                throw new ArgumentException("Todos los registros de asistencia deben pertenecer a la nómina de la sesión.");
            var records = command.Records.Select(input => new AttendanceRecord
            {
                AttendanceSessionId = session.Id,
                EnrollmentId = input.EnrollmentId,
                StudentId = rosterByEnrollment[input.EnrollmentId].StudentId,
                Status = input.Status,
                Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                UpdatedAt = now,
                UpdatedByUserId = command.ActorUserId
            }).ToArray();
            await repository.SaveRecordsAsync(session, records, transactionCt);
            return true;
        }, ct);
        return await AttendanceMapper.LoadDetail(repository, command.SessionId, ct);
    }
}

public sealed class CloseAttendanceSessionCommandHandler(
    IAttendanceRepository repository,
    AttendancePolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<AttendanceSessionDto> Handle(CloseAttendanceSessionCommand command, CancellationToken ct = default)
    {
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            await AttendanceAuthorization.EnsureCanManageSession(repository, command.SessionId, command.ActorUserId, command.IsAdmin, transactionCt);
            var session = await repository.FindSessionForUpdateAsync(command.SessionId, transactionCt)
                ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada.");
            policy.EnsureCanClose(session);
            session.Status = AttendanceSessionStatus.Closed;
            session.IsAdministrativelyReopened = false;
            session.ClosedAt = timeProvider.GetUtcNow().UtcDateTime;
            session.ClosedByUserId = command.ActorUserId;
            await repository.SaveSessionAsync(session, transactionCt);
            return true;
        }, ct);
        return AttendanceMapper.MapSession(await repository.FindSessionAsync(command.SessionId, ct)
            ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada."));
    }
}

public sealed class ReopenAttendanceSessionCommandHandler(
    IAttendanceRepository repository,
    AttendancePolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<AttendanceSessionDto> Handle(ReopenAttendanceSessionCommand command, CancellationToken ct = default)
    {
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var session = await repository.FindSessionForUpdateAsync(command.SessionId, transactionCt)
                ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada.");
            policy.EnsureCanReopen(session, command.Reason);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            session.Status = AttendanceSessionStatus.Open;
            session.IsAdministrativelyReopened = true;
            session.ClosedAt = null;
            session.ClosedByUserId = null;
            session.Reopenings.Add(new AttendanceSessionReopening
            {
                Reason = command.Reason.Trim(),
                ReopenedAt = now,
                ReopenedByUserId = command.ActorUserId
            });
            await repository.SaveSessionAsync(session, transactionCt);
            return true;
        }, ct);
        return AttendanceMapper.MapSession(await repository.FindSessionAsync(command.SessionId, ct)
            ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada."));
    }
}

public sealed class JustifyAttendanceRecordCommandHandler(
    IAttendanceRepository repository,
    AttendancePolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<AttendanceJustificationDto> Handle(JustifyAttendanceRecordCommand command, CancellationToken ct = default)
    {
        var justification = await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var record = await repository.FindRecordForUpdateAsync(command.RecordId, transactionCt)
                ?? throw new KeyNotFoundException("Registro de asistencia no encontrado.");
            if (!command.IsAdmin)
            {
                // El docente justifica en sus comisiones y mientras el día sigue abierto.
                await AttendanceAuthorization.EnsureCanManageSession(
                    repository, record.AttendanceSessionId, command.ActorUserId, false, transactionCt);
                var session = await repository.FindSessionAsync(record.AttendanceSessionId, transactionCt)
                    ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada.");
                if (session.Status != AttendanceSessionStatus.Open)
                    throw new InvalidOperationException("El día está cerrado: pida a Administración que lo reabra para justificar.");
            }
            policy.EnsureCanJustify(record, command.Category, command.Reason, command.EvidenceUrl);
            var created = new AttendanceJustification
            {
                AttendanceRecordId = record.Id,
                PreviousStatus = record.Status,
                Category = command.Category.Trim(),
                Reason = command.Reason.Trim(),
                EvidenceUrl = string.IsNullOrWhiteSpace(command.EvidenceUrl) ? null : command.EvidenceUrl.Trim(),
                IsCurrent = true,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
                CreatedByUserId = command.ActorUserId
            };
            await repository.SaveJustificationAsync(record, created, transactionCt);
            return created;
        }, ct);
        return AttendanceMapper.MapJustification(justification);
    }
}

public sealed class GetStudentAttendanceSummaryQueryHandler(
    IStudentRepository studentRepository,
    IAttendanceRepository attendanceRepository,
    AttendancePolicy policy)
{
    public async Task<StudentAttendanceSummaryDto> Handle(GetStudentAttendanceSummaryQuery query, CancellationToken ct = default)
    {
        var student = await studentRepository.FindByIdAsync(query.StudentId, ct)
            ?? throw new KeyNotFoundException("Alumno no encontrado.");
        if (!query.IsAdmin && !await attendanceRepository.CanTeacherViewStudentAsync(
                query.ActorUserId, student.Id, query.CourseId, query.DivisionId, ct))
            throw new ForbiddenException("El docente no puede ver la asistencia de este alumno.");
        var records = await attendanceRepository.GetStudentRecordsAsync(
            student.Id, query.CourseId, query.DivisionId,
            query.IsAdmin ? null : query.ActorUserId, ct);
        return AttendanceMapper.MapSummary(student, records, policy,
            await AttendanceMapper.LoadLatenessRulesAsync(attendanceRepository, records, ct));
    }
}

public sealed class GetMyAttendanceSummaryQueryHandler(
    IStudentRepository studentRepository,
    IAttendanceRepository attendanceRepository,
    AttendancePolicy policy)
{
    public async Task<StudentAttendanceSummaryDto> Handle(GetMyAttendanceSummaryQuery query, CancellationToken ct = default)
    {
        var student = await studentRepository.FindByUserIdAsync(query.UserId, ct)
            ?? throw new KeyNotFoundException("Perfil de alumno no encontrado.");
        var records = await attendanceRepository.GetStudentRecordsAsync(
            student.Id, query.CourseId, query.DivisionId, null, ct);
        return AttendanceMapper.MapSummary(student, records, policy,
            await AttendanceMapper.LoadLatenessRulesAsync(attendanceRepository, records, ct));
    }
}

public sealed class ExportAttendanceSessionQueryHandler(
    IAttendanceRepository repository,
    IAttendanceReportGenerator generator)
{
    public async Task<AttendanceReportFile> Handle(ExportAttendanceSessionQuery query, CancellationToken ct = default)
    {
        await AttendanceAuthorization.EnsureCanManageSession(repository, query.SessionId, query.ActorUserId, query.IsAdmin, ct);
        var detail = await AttendanceMapper.LoadDetail(repository, query.SessionId, ct);
        var session = detail.Session;
        return await generator.GenerateAsync(new AttendanceReportModel(
            session.Id,
            $"{session.CourseCode} - {session.CourseName}",
            $"{session.DivisionCode} - {session.DivisionName}",
            session.SessionDate,
            session.Scope.ToString(),
            session.Units,
            detail.Records.Select(record => new AttendanceReportRow(
                record.LegajoNumber,
                record.Dni,
                record.StudentName,
                record.Status?.ToString() ?? "NotRecorded",
                record.Notes ?? string.Empty,
                record.Justification is null
                    ? string.Empty
                    : $"{record.Justification.Category}: {record.Justification.Reason}"))
                .ToArray()), query.Format, ct);
    }
}

internal static class AttendanceAuthorization
{
    public static async Task EnsureCanManagePosition(
        IAttendanceRepository repository,
        int positionId,
        DateOnly onDate,
        long actorUserId,
        bool isAdmin,
        CancellationToken ct)
    {
        if (isAdmin || await repository.CanTeacherManagePositionAsync(actorUserId, positionId, onDate, ct))
            return;
        // Si el docente sí está asignado pero desde una fecha posterior, se lo dice con la fecha.
        var start = await repository.GetTeacherAssignmentStartAsync(actorUserId, positionId, ct);
        if (start.HasValue && onDate < start.Value)
            throw new ForbiddenException(
                $"Solo puede cargar asistencia desde el inicio de su asignación ({start.Value:dd/MM/yyyy}). " +
                "Si dictó clases antes, pida a Administración que corrija la fecha de inicio.");
        throw new ForbiddenException("El docente no está asignado a esta materia y comisión.");
    }

    public static async Task EnsureCanManageSession(
        IAttendanceRepository repository,
        long sessionId,
        long actorUserId,
        bool isAdmin,
        CancellationToken ct)
    {
        if (!isAdmin && !await repository.CanTeacherManageSessionAsync(actorUserId, sessionId, ct))
            throw new ForbiddenException("El docente no puede gestionar esta sesión de asistencia.");
    }
}

internal static class AttendanceMapper
{
    public static AttendanceSessionDto MapSession(AttendanceSession session) => new(
        session.Id,
        session.IdempotencyKey,
        session.CourseSectionId,
        session.CourseSection.CourseId,
        session.CourseSection.Course.Code,
        session.CourseSection.Course.Name,
        session.CourseSection.DivisionId!.Value,
        session.CourseSection.Division!.Code,
        session.CourseSection.Division.Name,
        session.CourseSection.AcademicYear,
        session.CourseSection.Semester,
        session.SessionDate,
        session.StartTime,
        session.EndTime,
        session.Scope,
        session.Units,
        session.Status,
        session.EditDeadlineUtc,
        session.IsAdministrativelyReopened,
        session.Records.Count,
        session.Reopenings.Count,
        session.CreatedAt,
        session.CreatedByUserId,
        session.ClosedAt,
        session.ClosedByUserId);

    public static async Task<AttendanceSessionDetailDto> LoadDetail(
        IAttendanceRepository repository,
        long sessionId,
        CancellationToken ct)
    {
        var session = await repository.FindSessionAsync(sessionId, ct)
            ?? throw new KeyNotFoundException("Sesión de asistencia no encontrada.");
        var roster = await repository.GetRosterAsync(session, ct);
        var records = session.Records.ToDictionary(record => record.EnrollmentId);
        return new AttendanceSessionDetailDto(
            MapSession(session),
            roster.Select(row => records.TryGetValue(row.EnrollmentId, out var record)
                ? MapRecord(row, record)
                : new AttendanceRecordDto(
                    null, row.EnrollmentId, row.StudentId, row.StudentName,
                    row.LegajoNumber, row.Dni, null, null, null, null))
                .ToArray());
    }

    public static AttendanceJustificationDto MapJustification(AttendanceJustification justification) => new(
        justification.Id,
        justification.Category,
        justification.Reason,
        justification.EvidenceUrl,
        justification.CreatedAt,
        justification.CreatedByUserId);

    /// <summary>Reglas de tardanzas de los docentes de las comisiones de esos registros.</summary>
    public static async Task<IReadOnlyDictionary<long, (DateOnly EffectiveFrom, int LatesPerAbsence)[]>> LoadLatenessRulesAsync(
        IAttendanceRepository repository,
        IReadOnlyList<AttendanceRecord> records,
        CancellationToken ct)
    {
        var teacherIds = records.Select(record => record.AttendanceSession.CourseSection.TeacherId)
            .OfType<long>().Distinct().ToArray();
        var rules = await repository.GetLatenessRulesAsync(teacherIds, ct);
        return rules.GroupBy(rule => rule.TeacherId)
            .ToDictionary(group => group.Key, group => group.Select(rule => (rule.EffectiveFrom, rule.LatesPerAbsence)).ToArray());
    }

    public static StudentAttendanceSummaryDto MapSummary(
        Student student,
        IReadOnlyList<AttendanceRecord> records,
        AttendancePolicy policy,
        IReadOnlyDictionary<long, (DateOnly EffectiveFrom, int LatesPerAbsence)[]> rulesByTeacher)
    {
        var items = records
            .GroupBy(record => record.AttendanceSession.CourseSectionId)
            .Select(group =>
            {
                var first = group.First();
                var minimum = group.Select(record => record.Enrollment.StudyPlanCourse?.ApprovalRule?.MinimumAttendancePercentage)
                    .FirstOrDefault(value => value.HasValue);
                var teacherId = first.AttendanceSession.CourseSection.TeacherId;
                var rules = teacherId.HasValue && rulesByTeacher.TryGetValue(teacherId.Value, out var found) ? found : [];
                var measure = policy.Calculate(
                    group.Select(record => (record.Status, record.AttendanceSession.Units, record.AttendanceSession.SessionDate)),
                    rules, minimum);
                return new AttendanceSummaryItemDto(
                    first.AttendanceSession.CourseSection.CourseId,
                    first.AttendanceSession.CourseSection.Course.Code,
                    first.AttendanceSession.CourseSection.Course.Name,
                    first.AttendanceSession.CourseSection.DivisionId!.Value,
                    first.AttendanceSession.CourseSection.Division!.Code,
                    first.AttendanceSession.CourseSection.Division.Name,
                    first.AttendanceSession.CourseSection.AcademicYear,
                    first.AttendanceSession.CourseSection.Semester,
                    minimum,
                    measure.EarnedUnits,
                    measure.PossibleUnits,
                    measure.Percentage,
                    measure.IsAtRisk,
                    group.Count(record => record.Status == AttendanceRecordStatus.Present),
                    group.Count(record => record.Status == AttendanceRecordStatus.Late),
                    group.Count(record => record.Status == AttendanceRecordStatus.Absent),
                    group.Count(record => record.Status == AttendanceRecordStatus.Justified));
            })
            .OrderByDescending(item => item.AcademicYear)
            .ThenByDescending(item => item.Semester)
            .ThenBy(item => item.CourseName)
            .ToArray();
        return new StudentAttendanceSummaryDto(
            student.Id,
            $"{student.User.Username} {student.User.LastName}".Trim(),
            student.LegajoNumber,
            items);
    }

    private static AttendanceRecordDto MapRecord(AttendanceRosterRow row, AttendanceRecord record)
    {
        var currentJustification = record.Justifications.SingleOrDefault(justification => justification.IsCurrent);
        return new AttendanceRecordDto(
            record.Id,
            row.EnrollmentId,
            row.StudentId,
            row.StudentName,
            row.LegajoNumber,
            row.Dni,
            record.Status,
            record.Notes,
            record.UpdatedAt,
            currentJustification is null ? null : MapJustification(currentJustification));
    }
}

public sealed record LatenessRuleDto(DateOnly EffectiveFrom, int LatesPerAbsence);

/// <summary>Regla de tardanzas del docente de una comisión: la vigente y su historial.</summary>
public sealed record PositionLatenessRuleDto(
    long? TeacherId,
    int LatesPerAbsence,
    bool IsDefault,
    IReadOnlyList<LatenessRuleDto> History);

public sealed record GetPositionLatenessRuleQuery(int TeachingPositionId, long ActorUserId, bool IsAdmin);

public sealed record SetPositionLatenessRuleCommand(int TeachingPositionId, int LatesPerAbsence, long ActorUserId, bool IsAdmin);

internal static class LatenessRuleAccess
{
    /// <summary>Administración, o el docente que tiene o tuvo la comisión.</summary>
    public static async Task EnsureCanAccessAsync(IAttendanceRepository repository, int positionId, long actorUserId, bool isAdmin, CancellationToken ct)
    {
        if (isAdmin) return;
        if (await repository.GetTeacherAssignmentStartAsync(actorUserId, positionId, ct) is null)
            throw new ForbiddenException("El docente no está asignado a esta materia y comisión.");
    }

    public static async Task<PositionLatenessRuleDto> LoadAsync(IAttendanceRepository repository, int positionId, DateOnly today, CancellationToken ct)
    {
        var teacherId = await repository.GetPositionTeacherIdAsync(positionId, ct);
        var history = teacherId.HasValue
            ? (await repository.GetLatenessRulesAsync([teacherId.Value], ct))
                .Select(rule => new LatenessRuleDto(rule.EffectiveFrom, rule.LatesPerAbsence)).ToArray()
            : [];
        var current = history.LastOrDefault(rule => rule.EffectiveFrom <= today);
        return new PositionLatenessRuleDto(
            teacherId,
            current?.LatesPerAbsence ?? AttendancePolicy.DefaultLatesPerAbsence,
            current is null,
            history);
    }
}

public sealed class GetPositionLatenessRuleQueryHandler(IAttendanceRepository repository, TimeProvider timeProvider)
{
    public async Task<PositionLatenessRuleDto> Handle(GetPositionLatenessRuleQuery query, CancellationToken ct = default)
    {
        await LatenessRuleAccess.EnsureCanAccessAsync(repository, query.TeachingPositionId, query.ActorUserId, query.IsAdmin, ct);
        return await LatenessRuleAccess.LoadAsync(repository, query.TeachingPositionId,
            GradebookPolicy.InstitutionToday(timeProvider.GetUtcNow()), ct);
    }
}

/// <summary>
/// Cambia la regla de tardanzas del docente de la comisión desde hoy (vale para todas sus comisiones).
/// Las clases anteriores conservan la regla que tenían.
/// </summary>
public sealed class SetPositionLatenessRuleCommandHandler(IAttendanceRepository repository, TimeProvider timeProvider)
{
    public async Task<PositionLatenessRuleDto> Handle(SetPositionLatenessRuleCommand command, CancellationToken ct = default)
    {
        AttendancePolicy.EnsureValidLatesPerAbsence(command.LatesPerAbsence);
        await LatenessRuleAccess.EnsureCanAccessAsync(repository, command.TeachingPositionId, command.ActorUserId, command.IsAdmin, ct);
        var teacherId = await repository.GetPositionTeacherIdAsync(command.TeachingPositionId, ct)
            ?? throw new InvalidOperationException("La comisión no tiene docente: no hay a quién configurarle la regla de tardanzas.");
        var now = timeProvider.GetUtcNow();
        var today = GradebookPolicy.InstitutionToday(now);
        await repository.SaveLatenessRuleAsync(new TeacherLatenessRule
        {
            TeacherId = teacherId,
            LatesPerAbsence = command.LatesPerAbsence,
            EffectiveFrom = today,
            CreatedAt = now.UtcDateTime,
            CreatedByUserId = command.ActorUserId
        }, ct);
        return await LatenessRuleAccess.LoadAsync(repository, command.TeachingPositionId, today, ct);
    }
}
