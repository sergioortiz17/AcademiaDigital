using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Teachers;

public sealed record GetCourseSectionsQuery(
    int? AcademicYear,
    int? Semester,
    bool? IsVacant,
    bool IncludeInactive);

public sealed record GetCourseSectionByIdQuery(int CourseSectionId);

public sealed record CreateCourseSectionCommand(
    int CourseId,
    int DivisionId,
    int AcademicYear,
    int Semester,
    PositionType PositionType,
    int MaxStudents,
    bool IsAnnual = false);

public sealed record UpdateCourseSectionCommand(
    int CourseSectionId,
    int CourseId,
    int DivisionId,
    int AcademicYear,
    int Semester,
    PositionType PositionType,
    int MaxStudents);

public sealed record DeactivateCourseSectionCommand(
    int CourseSectionId,
    long ActorUserId,
    string Reason);

public sealed record CourseSectionDto(
    int Id,
    int CourseId,
    string CourseCode,
    string CourseName,
    int? DivisionId,
    string? DivisionCode,
    string? DivisionName,
    int AcademicYear,
    int Semester,
    string PositionType,
    int MaxStudents,
    bool IsVacant,
    bool IsActive,
    long? TeacherId,
    string? TeacherName,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeactivatedAt,
    long? DeactivatedByUserId,
    string? DeactivationReason,
    int? CareerId = null,
    int? YearNumber = null,
    string? Shift = null,
    bool IsAnnual = false,
    int EnrolledCount = 0);

public sealed class GetCourseSectionsQueryHandler(ICourseSectionRepository repository)
{
    public async Task<IReadOnlyList<CourseSectionDto>> Handle(
        GetCourseSectionsQuery query,
        CancellationToken ct = default)
    {
        var sections = await repository.GetAllAsync(
            query.AcademicYear, query.Semester, query.IsVacant, query.IncludeInactive, ct);
        // Inscriptos por comisión, para mostrar los cupos libres en el listado.
        var enrolled = await repository.CountEnrolledAsync(sections, ct);
        return sections
            .Select(section => CourseSectionMapper.Map(section) with
                { EnrolledCount = enrolled.TryGetValue(section.Id, out var count) ? count : 0 })
            .ToArray();
    }
}

public sealed class GetCourseSectionByIdQueryHandler(ICourseSectionRepository repository)
{
    public async Task<CourseSectionDto> Handle(
        GetCourseSectionByIdQuery query,
        CancellationToken ct = default)
        => CourseSectionMapper.Map(await repository.FindByIdAsync(query.CourseSectionId, ct)
            ?? throw new KeyNotFoundException("Cargo docente no encontrado."));
}

public sealed class CreateCourseSectionCommandHandler(
    ICourseSectionRepository repository,
    ICourseRepository courseRepository,
    IDivisionRepository commissionRepository,
    IEnrollmentRepository enrollmentRepository,
    IStudyPlanCourseRepository studyPlanCourseRepository,
    TeachingAssignmentPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<CourseSectionDto> Handle(
        CreateCourseSectionCommand command,
        CancellationToken ct = default)
    {
        var course = await courseRepository.FindByIdAsync(command.CourseId, ct)
            ?? throw new KeyNotFoundException("Materia no encontrada.");
        var commission = await commissionRepository.FindByIdAsync(command.DivisionId, ct)
            ?? throw new KeyNotFoundException("Comisión no encontrada.");
        policy.ValidatePositionDefinition(
            command.AcademicYear, command.Semester, command.MaxStudents, course, commission,
            DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // Manda el plan vigente: una materia anual no puede quedar con una comisión cuatrimestral.
        var isAnnual = await studyPlanCourseRepository.IsAnnualInActivePlanAsync(course.Id, ct) ?? command.IsAnnual;

        var created = await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var section = await repository.CreateAsync(new CourseSection
            {
                CourseId = command.CourseId,
                DivisionId = command.DivisionId,
                AcademicYear = command.AcademicYear,
                Semester = isAnnual ? 1 : command.Semester,
                IsAnnual = isAnnual,
                PositionType = command.PositionType,
                MaxStudents = command.MaxStudents,
                IsVacant = true,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now
            }, transactionCt);

            await ReattachUnmatchedEnrollmentsAsync(section, transactionCt);
            return section;
        }, ct);

        // No se asignan Course/Division sobre `created`: es una entidad rastreada y la materia y la
        // curso vienen sin rastreo; EF las adjuntaría como modificadas y el próximo SaveChanges del
        // mismo request (p. ej. la asignación masiva de materias) fallaría por concurrencia.
        return CourseSectionMapper.Map(created, course, commission);
    }

    /// <summary>
    /// Re-engancha inscripciones que quedaron sin sección (CourseSectionId null) porque el alumno
    /// se inscribió antes de que existiera esta sección para la materia. Misma regla de "coincidencia
    /// clara" que el auto-match de nivel 2 al inscribirse: solo se re-engancha si esta sección recién
    /// creada es la ÚNICA activa para esa materia/ciclo — si ya había otra, queda ambiguo y no se toca
    /// (lo resuelve un admin a mano).
    /// </summary>
    private async Task ReattachUnmatchedEnrollmentsAsync(CourseSection section, CancellationToken ct)
    {
        var matchingSections = await repository.FindActiveByCourseTermAsync(
            section.CourseId, section.AcademicYear, section.Semester, section.IsAnnual, ct);
        if (matchingSections.Count != 1) return;

        var unmatched = await enrollmentRepository.GetUnmatchedByCourseTermAsync(
            section.CourseId, section.AcademicYear, section.Semester, section.IsAnnual, ct);
        foreach (var enrollment in unmatched)
        {
            enrollment.CourseSectionId = section.Id;
            await enrollmentRepository.UpdateAsync(enrollment, ct);
        }
    }
}

public sealed class UpdateCourseSectionCommandHandler(
    ICourseSectionRepository repository,
    ITeacherAssignmentRepository assignmentRepository,
    ICourseRepository courseRepository,
    IDivisionRepository commissionRepository,
    IStudyPlanCourseRepository studyPlanCourseRepository,
    TeachingAssignmentPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public Task<CourseSectionDto> Handle(
        UpdateCourseSectionCommand command,
        CancellationToken ct = default)
        => unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var position = await repository.FindByIdAsync(command.CourseSectionId, transactionCt)
                ?? throw new KeyNotFoundException("Cargo docente no encontrado.");
            var course = await courseRepository.FindByIdAsync(command.CourseId, transactionCt)
                ?? throw new KeyNotFoundException("Materia no encontrada.");
            var commission = await commissionRepository.FindByIdAsync(command.DivisionId, transactionCt)
                ?? throw new KeyNotFoundException("Comisión no encontrada.");
            // Al editar solo se controla el año si cambia: una comisión vieja se puede corregir igual.
            policy.ValidatePositionDefinition(
                command.AcademicYear, command.Semester, command.MaxStudents, course, commission,
                position.AcademicYear == command.AcademicYear ? null : DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime));
            policy.EnsurePositionCanChange(position,
                await assignmentRepository.HasHistoryForPositionAsync(position.Id, transactionCt));

            position.CourseId = command.CourseId;
            position.Course = course;
            position.DivisionId = command.DivisionId;
            position.Division = commission;
            position.AcademicYear = command.AcademicYear;
            position.IsAnnual = await studyPlanCourseRepository.IsAnnualInActivePlanAsync(course.Id, transactionCt)
                ?? position.IsAnnual;
            position.Semester = position.IsAnnual ? 1 : command.Semester;
            position.PositionType = command.PositionType;
            position.MaxStudents = command.MaxStudents;
            position.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
            return CourseSectionMapper.Map(await repository.UpdateAsync(position, transactionCt));
        }, ct);
}

public sealed class DeactivateCourseSectionCommandHandler(
    ICourseSectionRepository repository,
    TeachingAssignmentPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public Task Handle(DeactivateCourseSectionCommand command, CancellationToken ct = default)
        => unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var position = await repository.FindByIdAsync(command.CourseSectionId, transactionCt)
                ?? throw new KeyNotFoundException("Cargo docente no encontrado.");
            policy.EnsureCanDeactivate(position);
            if (!position.IsActive) return true;
            if (string.IsNullOrWhiteSpace(command.Reason))
                throw new ArgumentException("Se requiere un motivo de desactivación.");
            var now = timeProvider.GetUtcNow().UtcDateTime;
            position.IsActive = false;
            position.DeactivatedAt = now;
            position.DeactivatedByUserId = command.ActorUserId;
            position.DeactivationReason = command.Reason.Trim();
            position.UpdatedAt = now;
            await repository.DeactivateAsync(position, transactionCt);
            return true;
        }, ct);
}

internal static class CourseSectionMapper
{
    public static CourseSectionDto Map(CourseSection position)
        => Map(position, position.Course, position.Division);

    public static CourseSectionDto Map(CourseSection position, Course course, Division? division) => new(
        position.Id,
        position.CourseId,
        course.Code,
        course.Name,
        position.DivisionId,
        division?.Code,
        division?.Name,
        position.AcademicYear,
        position.Semester,
        position.PositionType.ToString(),
        position.MaxStudents,
        position.IsVacant,
        position.IsActive,
        position.TeacherId,
        position.Teacher is null ? null : $"{position.Teacher.User.Username} {position.Teacher.User.LastName}".Trim(),
        position.CreatedAt,
        position.UpdatedAt,
        position.DeactivatedAt,
        position.DeactivatedByUserId,
        position.DeactivationReason,
        division?.CareerId,
        division?.YearNumber,
        division?.Shift,
        position.IsAnnual);
}
