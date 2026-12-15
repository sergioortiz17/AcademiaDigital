using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Grades;

public sealed record GradebookEvaluationInput(string Name, decimal WeightPercentage, decimal MaximumScore = 10m, bool IsRecovery = false);
/// <summary>Una nota a guardar. Con <c>Clear</c> se borra la nota actual (queda en el historial).</summary>
public sealed record GradeEntryInput(long EvaluationId, long EnrollmentId, decimal Score, string? Notes, bool IsAbsent = false, bool Clear = false);
/// <summary>Instancia de la planilla al editar su formato: sin Id es nueva; las que faltan se eliminan.</summary>
public sealed record GradebookEvaluationLayoutInput(long? Id, string Name, decimal MaximumScore, bool IsRecovery, DateOnly? EvaluationDate);
public sealed record UpdateGradebookEvaluationsCommand(
    long GradebookId, IReadOnlyList<GradebookEvaluationLayoutInput> Evaluations, long ActorUserId, bool IsAdmin);
public sealed record GetGradebooksQuery(int? AcademicYear, int? CourseId, int? DivisionId, long ActorUserId, bool IsAdmin);
public sealed record GetGradebookQuery(long GradebookId, long ActorUserId, bool IsAdmin);
public sealed record CreateGradebookCommand(
    string IdempotencyKey,
    int CourseSectionId,
    IReadOnlyList<GradebookEvaluationInput> Evaluations,
    long ActorUserId,
    bool IsAdmin);
public sealed record SaveGradeEntriesCommand(long GradebookId, IReadOnlyList<GradeEntryInput> Grades, long ActorUserId, bool IsAdmin);
public sealed record SubmitGradebookCommand(long GradebookId, long ActorUserId, bool IsAdmin);
public sealed record ApproveGradebookCommand(long GradebookId, long ActorUserId);
public sealed record PublishGradebookCommand(long GradebookId, long ActorUserId);
public sealed record CloseGradebookCommand(long GradebookId, long ActorUserId);
public sealed record ReopenGradebookCommand(long GradebookId, string Reason, long ActorUserId);
/// <summary>Condición asignada por Administración. Status null = quitarla y volver a la calculada.</summary>
public sealed record SetConditionOverrideCommand(long GradebookId, long EnrollmentId, string? Status, string Reason, long ActorUserId);
public sealed record GetMyGradesQuery(long UserId, int? CourseId);
public sealed record GetSectionStudentsQuery(int CourseSectionId, long ActorUserId, bool IsAdmin);
public sealed record SectionStudentDto(long EnrollmentId, long StudentId, string StudentName, string LegajoNumber, string Dni);

public sealed record GradebookEvaluationDto(long Id, string Name, decimal WeightPercentage, decimal MaximumScore, int DisplayOrder, bool IsRecovery, DateOnly? EvaluationDate = null);
public sealed record GradeEntryDto(long? RevisionId, long EvaluationId, decimal? Score, int? Version, string? Notes, DateTime? UpdatedAt, bool IsAbsent = false);
public sealed record GradebookStudentDto(
    long EnrollmentId,
    long StudentId,
    string StudentName,
    string LegajoNumber,
    string Dni,
    IReadOnlyList<GradeEntryDto> Grades,
    decimal? Average,
    string? ResultStatus,
    GradebookExamDto? LatestExam,
    // Condición que sale del cálculo de las notas; ResultStatus es la vigente (la asignada si hay una).
    string? CalculatedStatus = null,
    GradebookConditionOverrideDto? ConditionOverride = null,
    IReadOnlyList<GradebookConditionOverrideDto>? ConditionHistory = null);
/// <summary>Un cambio de condición hecho por Administración. Status null = se quitó la asignada.</summary>
public sealed record GradebookConditionOverrideDto(string? Status, string Reason, DateTime CreatedAt, string CreatedBy);
public sealed record GradebookExamDto(
    DateTime ExamDateUtc,
    int AttemptNumber,
    ExamTableStatus Status,
    decimal? Grade,
    ExamResultOutcome? Outcome);
public sealed record GradebookDto(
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
    GradebookStatus Status,
    int EvaluationCount,
    int CurrentGradeCount,
    int ReopeningCount,
    DateTime CreatedAt,
    DateTime? SubmittedAt,
    DateTime? ApprovedAt,
    DateTime? PublishedAt,
    DateTime? ClosedAt,
    bool IsAnnual = false);
public sealed record GradebookDetailDto(
    GradebookDto Gradebook,
    IReadOnlyList<GradebookEvaluationDto> Evaluations,
    IReadOnlyList<GradebookStudentDto> Students);
/// <summary>Notas propias del alumno. Average y ResultStatus son null mientras la cursada está pendiente.</summary>
public sealed record StudentGradebookDto(
    long GradebookId,
    int CourseId,
    string CourseCode,
    string CourseName,
    int AcademicYear,
    int Semester,
    GradebookStatus Status,
    IReadOnlyList<GradebookEvaluationDto> Evaluations,
    IReadOnlyList<GradeEntryDto> Grades,
    decimal? Average,
    string? ResultStatus,
    DateTime? PublishedAt,
    bool IsAnnual = false);

public sealed class GetGradebooksQueryHandler(IGradebookRepository repository)
{
    public async Task<IReadOnlyList<GradebookDto>> Handle(GetGradebooksQuery query, CancellationToken ct = default)
        => (await repository.GetGradebooksAsync(
                query.AcademicYear, query.CourseId, query.DivisionId,
                query.IsAdmin ? null : query.ActorUserId, ct))
            .Select(GradebookMapper.MapSummary)
            .ToArray();
}

public sealed class GetGradebookQueryHandler(IGradebookRepository repository, GradebookPolicy policy)
{
    public async Task<GradebookDetailDto> Handle(GetGradebookQuery query, CancellationToken ct = default)
    {
        await GradebookAuthorization.EnsureCanManage(repository, query.GradebookId, query.ActorUserId, query.IsAdmin, ct);
        return await GradebookMapper.LoadDetail(repository, policy, query.GradebookId, ct);
    }
}

/// <summary>
/// Alumnos de una comisión aunque todavía no tenga planilla de notas, para que el docente vea
/// el listado apenas se le asigna la materia.
/// </summary>
public sealed class GetSectionStudentsQueryHandler(
    ICourseSectionRepository positionRepository,
    IGradebookRepository gradebookRepository)
{
    public async Task<IReadOnlyList<SectionStudentDto>> Handle(GetSectionStudentsQuery query, CancellationToken ct = default)
    {
        var position = await positionRepository.FindByIdAsync(query.CourseSectionId, ct)
            ?? throw new KeyNotFoundException("Comisión no encontrada.");
        if (!query.IsAdmin && !await gradebookRepository.CanTeacherManagePositionAsync(
                query.ActorUserId, position.Id, ct))
            throw new ForbiddenException("El docente no está asignado a esta materia y comisión.");
        var roster = await gradebookRepository.GetSectionRosterAsync(position, ct);
        return roster.Select(row => new SectionStudentDto(
            row.EnrollmentId, row.StudentId, row.StudentName, row.LegajoNumber, row.Dni)).ToArray();
    }
}

public sealed class CreateGradebookCommandHandler(
    ICourseSectionRepository positionRepository,
    IGradebookRepository gradebookRepository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<GradebookDto> Handle(CreateGradebookCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Trim().Length > 100)
            throw new ArgumentException("Se requiere una clave de idempotencia válida de hasta 100 caracteres.");
        var position = await positionRepository.FindByIdAsync(command.CourseSectionId, ct)
            ?? throw new KeyNotFoundException("Cargo docente no encontrado.");
        if (!command.IsAdmin && !await gradebookRepository.CanTeacherManagePositionAsync(
                command.ActorUserId, position.Id, ct))
            throw new ForbiddenException("El docente no está asignado a esta materia y comisión.");
        var evaluations = command.Evaluations.Select((item, index) => new GradebookEvaluation
        {
            Name = item.Name.Trim(),
            WeightPercentage = item.WeightPercentage,
            MaximumScore = item.MaximumScore,
            DisplayOrder = index + 1,
            IsRecovery = item.IsRecovery
        }).ToArray();
        GradebookPolicy.DistributeEqualWeights(evaluations); // los pesos del navegador redondeaban a 100,02 %
        policy.EnsureCanCreate(position, evaluations);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        AcademicCycle.EnsureOpen(position.AcademicYear, DateOnly.FromDateTime(now));
        var result = await unitOfWork.ExecuteInSerializableTransactionAsync(
            transactionCt => gradebookRepository.CreateIdempotentAsync(new Gradebook
            {
                IdempotencyKey = command.IdempotencyKey.Trim(),
                CourseSectionId = position.Id,
                Status = GradebookStatus.Draft,
                CreatedAt = now,
                CreatedByUserId = command.ActorUserId,
                Evaluations = evaluations
            }, transactionCt), ct);
        return GradebookMapper.MapSummary(result.Gradebook);
    }
}

public sealed class SaveGradeEntriesCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<GradebookDetailDto> Handle(SaveGradeEntriesCommand command, CancellationToken ct = default)
    {
        if (command.Grades.Count == 0) throw new ArgumentException("Se requiere al menos una nota.");
        if (command.Grades.Select(item => (item.EvaluationId, item.EnrollmentId)).Distinct().Count() != command.Grades.Count)
            throw new ArgumentException("Un par de evaluación e inscripción no puede aparecer más de una vez.");
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            await GradebookAuthorization.EnsureCanManage(repository, command.GradebookId, command.ActorUserId, command.IsAdmin, transactionCt);
            var gradebook = await repository.FindForUpdateAsync(command.GradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            policy.EnsureEditable(gradebook);
            AcademicCycle.EnsureOpen(gradebook.CourseSection.AcademicYear, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime));
            var roster = await repository.GetRosterAsync(gradebook, transactionCt);
            var rosterByEnrollment = roster.ToDictionary(item => item.EnrollmentId);
            var evaluations = gradebook.Evaluations.ToDictionary(item => item.Id);
            if (command.Grades.Any(item => !rosterByEnrollment.ContainsKey(item.EnrollmentId)))
                throw new ArgumentException("Todas las notas deben pertenecer a la nómina de la planilla.");
            if (command.Grades.Any(item => !evaluations.ContainsKey(item.EvaluationId)))
                throw new ArgumentException("Todas las notas deben pertenecer a una evaluación configurada.");
            // Ausente se guarda como 0: así cuenta como instancia desaprobada al calcular la condición.
            foreach (var input in command.Grades.Where(item => !item.IsAbsent && !item.Clear))
                policy.EnsureScoreIsValid(evaluations[input.EvaluationId], input.Score);
            EnsureRecoveriesAllowed(gradebook, command.Grades, roster.ToDictionary(r => r.EnrollmentId, r => r.StudentName));
            var cleared = command.Grades.Where(item => item.Clear)
                .Select(item => (item.EvaluationId, item.EnrollmentId)).ToArray();
            if (cleared.Length > 0)
                await repository.ClearCurrentGradesAsync(gradebook.Id, cleared, transactionCt);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var toSave = command.Grades.Where(item => !item.Clear).ToArray();
            if (toSave.Length > 0)
            await repository.SaveGradeRevisionsAsync(toSave.Select(input => new GradeEntryRevision
            {
                GradebookId = gradebook.Id,
                EvaluationId = input.EvaluationId,
                EnrollmentId = input.EnrollmentId,
                StudentId = rosterByEnrollment[input.EnrollmentId].StudentId,
                IsCurrent = true,
                Score = input.IsAbsent ? 0m : input.Score,
                IsAbsent = input.IsAbsent,
                Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                CreatedAt = now,
                CreatedByUserId = command.ActorUserId
            }).ToArray(), transactionCt);
            return true;
        }, ct);
        return await GradebookMapper.LoadDetail(repository, policy, command.GradebookId, ct);
    }

    /// <summary>Rechaza notas de recuperatorio para alumnos que no desaprobaron ni faltaron lo suficiente.</summary>
    private static void EnsureRecoveriesAllowed(Gradebook gradebook, IReadOnlyCollection<GradeEntryInput> grades, IReadOnlyDictionary<long, string> names)
    {
        var ordered = gradebook.Evaluations.OrderBy(e => e.DisplayOrder).ToArray();
        var recoveries = ordered.Where(e => e.IsRecovery).ToArray();
        var regular = ordered.Where(e => !e.IsRecovery).ToArray();
        foreach (var input in grades.Where(g => !g.Clear))
        {
            var position = Array.FindIndex(recoveries, e => e.Id == input.EvaluationId) + 1;
            if (position == 0) continue; // no es recuperatorio
            var current = regular.Select(e =>
            {
                var incoming = grades.FirstOrDefault(g => g.EvaluationId == e.Id && g.EnrollmentId == input.EnrollmentId);
                if (incoming is not null)
                    return incoming.Clear ? (false, false, 0m, e.MaximumScore) : (true, incoming.IsAbsent, incoming.IsAbsent ? 0m : incoming.Score, e.MaximumScore);
                var saved = gradebook.GradeRevisions.FirstOrDefault(r => r.IsCurrent && r.EvaluationId == e.Id && r.EnrollmentId == input.EnrollmentId);
                return saved is null ? (false, false, 0m, e.MaximumScore) : (true, saved.IsAbsent, saved.Score, e.MaximumScore);
            });
            if (!GradebookPolicy.IsRecoveryAllowed(position, current))
            {
                var name = names.TryGetValue(input.EnrollmentId, out var n) ? n : "El alumno";
                var evaluation = recoveries[position - 1].Name;
                throw new InvalidOperationException(
                    $"{name}: «{evaluation}» no corresponde porque no tiene {position} instancia(s) regular(es) desaprobada(s) o ausente(s). Quite esa nota para guardar.");
            }
        }
    }
}

/// <summary>
/// Edita el formato de una planilla en borrador: nombre, nota máxima, recuperación y fecha de cada
/// instancia; agrega y quita instancias (solo las que no tienen notas). Los pesos se reparten en partes iguales.
/// </summary>
public sealed class UpdateGradebookEvaluationsCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider? timeProvider = null)
{
    public async Task<GradebookDetailDto> Handle(UpdateGradebookEvaluationsCommand command, CancellationToken ct = default)
    {
        if (command.Evaluations.Count == 0) throw new ArgumentException("La planilla necesita al menos una instancia.");
        var requestedIds = command.Evaluations.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToArray();
        if (requestedIds.Distinct().Count() != requestedIds.Length)
            throw new ArgumentException("Una instancia no puede aparecer dos veces.");

        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            await GradebookAuthorization.EnsureCanManage(repository, command.GradebookId, command.ActorUserId, command.IsAdmin, transactionCt);
            var gradebook = await repository.FindForUpdateAsync(command.GradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            policy.EnsureEditable(gradebook);
            var utcNow = (timeProvider ?? TimeProvider.System).GetUtcNow();
            AcademicCycle.EnsureOpen(gradebook.CourseSection.AcademicYear, DateOnly.FromDateTime(utcNow.UtcDateTime));
            var today = GradebookPolicy.InstitutionToday(utcNow);

            var existing = gradebook.Evaluations.ToDictionary(item => item.Id);
            if (requestedIds.Any(id => !existing.ContainsKey(id)))
                throw new ArgumentException("Una de las instancias no pertenece a esta planilla.");
            var removed = existing.Values.Where(item => !requestedIds.Contains(item.Id)).ToArray();
            var withGrades = removed.Where(item => gradebook.GradeRevisions.Any(revision => revision.EvaluationId == item.Id)).ToArray();
            if (withGrades.Length > 0)
                throw new InvalidOperationException(
                    $"No se puede quitar '{withGrades[0].Name}' porque ya tiene notas cargadas.");

            foreach (var input in command.Evaluations)
                GradebookPolicy.EnsureDateNotInPast(input.Name.Trim(),
                    input.Id.HasValue ? existing[input.Id.Value].EvaluationDate : null, input.EvaluationDate, today);

            // El orden se guarda en dos pasos: el índice único (planilla, orden) no admite intercambios en un solo paso.
            var offset = existing.Count + command.Evaluations.Count + 1;
            foreach (var item in existing.Values) item.DisplayOrder += offset;
            foreach (var item in removed) gradebook.Evaluations.Remove(item);
            await repository.SaveAsync(gradebook, transactionCt);

            var order = 1;
            foreach (var input in command.Evaluations)
            {
                var evaluation = input.Id.HasValue ? existing[input.Id.Value] : new GradebookEvaluation();
                evaluation.Name = input.Name.Trim();
                evaluation.MaximumScore = input.MaximumScore;
                evaluation.IsRecovery = input.IsRecovery;
                evaluation.EvaluationDate = input.EvaluationDate;
                evaluation.DisplayOrder = order++;
                if (!input.Id.HasValue) gradebook.Evaluations.Add(evaluation);
            }
            GradebookPolicy.DistributeEqualWeights(gradebook.Evaluations);
            policy.ValidateEvaluations(gradebook.Evaluations.ToArray());
            GradebookPolicy.EnsureMinimumInstances(gradebook.CourseSection.IsAnnual, gradebook.Evaluations.ToArray());
            GradebookPolicy.EnsureEvaluationDatesConsistent(gradebook, gradebook.CourseSection.AcademicYear);
            await repository.SaveAsync(gradebook, transactionCt);
            return true;
        }, ct);
        return await GradebookMapper.LoadDetail(repository, policy, command.GradebookId, ct);
    }
}

public sealed class SubmitGradebookCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<GradebookDto> Handle(SubmitGradebookCommand command, CancellationToken ct = default)
    {
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            await GradebookAuthorization.EnsureCanManage(repository, command.GradebookId, command.ActorUserId, command.IsAdmin, transactionCt);
            var gradebook = await repository.FindForUpdateAsync(command.GradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            var roster = await repository.GetRosterAsync(gradebook, transactionCt);
            policy.EnsureCanSubmit(gradebook, roster.Count);
            GradebookPolicy.EnsureEvaluationDatesConsistent(gradebook, gradebook.CourseSection.AcademicYear);
            // Reenviar no cambia el estado: una planilla aprobada o publicada sigue así y solo se
            // actualiza la fecha del último envío, para que Secretaría vea que hubo cambios.
            if (gradebook.Status == GradebookStatus.Draft)
                gradebook.Status = GradebookStatus.Submitted;
            gradebook.SubmittedAt = timeProvider.GetUtcNow().UtcDateTime;
            gradebook.SubmittedByUserId = command.ActorUserId;
            await repository.SaveAsync(gradebook, transactionCt);
            return true;
        }, ct);
        return GradebookMapper.MapSummary(await repository.FindAsync(command.GradebookId, ct)
            ?? throw new KeyNotFoundException("Planilla no encontrada."));
    }
}

public sealed class ApproveGradebookCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public Task<GradebookDto> Handle(ApproveGradebookCommand command, CancellationToken ct = default)
        => GradebookTransitions.Change(repository, unitOfWork, command.GradebookId, ct, gradebook =>
        {
            policy.EnsureCanApprove(gradebook);
            GradebookPolicy.EnsureEvaluationDatesConsistent(gradebook, gradebook.CourseSection.AcademicYear);
            gradebook.Status = GradebookStatus.Approved;
            gradebook.ApprovedAt = timeProvider.GetUtcNow().UtcDateTime;
            gradebook.ApprovedByUserId = command.ActorUserId;
        });
}

public sealed class PublishGradebookCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public Task<GradebookDto> Handle(PublishGradebookCommand command, CancellationToken ct = default)
        => GradebookTransitions.Change(repository, unitOfWork, command.GradebookId, ct, gradebook =>
        {
            policy.EnsureCanPublish(gradebook);
            GradebookPolicy.EnsureEvaluationDatesConsistent(gradebook, gradebook.CourseSection.AcademicYear);
            gradebook.Status = GradebookStatus.Published;
            gradebook.PublishedAt = timeProvider.GetUtcNow().UtcDateTime;
            gradebook.PublishedByUserId = command.ActorUserId;
        });
}

public sealed class CloseGradebookCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<GradebookDto> Handle(CloseGradebookCommand command, CancellationToken ct = default)
    {
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var gradebook = await repository.FindForUpdateAsync(command.GradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            policy.EnsureCanClose(gradebook);
            var roster = await repository.GetRosterAsync(gradebook, transactionCt);
            policy.EnsureGradesComplete(gradebook, roster.Count);
            var currentByEnrollment = gradebook.GradeRevisions.Where(item => item.IsCurrent)
                .GroupBy(item => item.EnrollmentId);
            var results = currentByEnrollment
                .Select(group =>
                {
                    var revisionsByEvaluation = group.ToDictionary(item => item.EvaluationId);
                    var scores = gradebook.Evaluations.Select(evaluation =>
                    {
                        var has = revisionsByEvaluation.TryGetValue(evaluation.Id, out var revision);
                        return new EvaluationScore(
                            evaluation.IsRecovery, has, has ? revision!.Score : 0m,
                            evaluation.MaximumScore, evaluation.WeightPercentage);
                    }).ToArray();
                    var result = policy.CalculateResult(scores, group.First().Enrollment.StudyPlanCourse?.ApprovalRule);
                    // EnsureGradesComplete ya garantizó nota en todas las instancias regulares, así
                    // que no debería haber pendientes; si lo hubiera, se cierra conservadoramente como Libre.
                    // La condición asignada por Administración tiene prioridad sobre la calculada.
                    var assigned = GradebookMapper.CurrentOverride(gradebook, group.Key)?.Status;
                    return new EnrollmentGradebookResult(
                        group.Key, result.Average ?? 0m, assigned ?? result.Status ?? EnrollmentStatus.Failed);
                }).ToArray();
            gradebook.Status = GradebookStatus.Closed;
            gradebook.ClosedAt = timeProvider.GetUtcNow().UtcDateTime;
            gradebook.ClosedByUserId = command.ActorUserId;
            await repository.ApplyFinalResultsAsync(gradebook, results, transactionCt);
            return true;
        }, ct);
        return GradebookMapper.MapSummary(await repository.FindAsync(command.GradebookId, ct)
            ?? throw new KeyNotFoundException("Planilla no encontrada."));
    }
}

public sealed class SetConditionOverrideCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    private static readonly EnrollmentStatus[] Allowed =
        [EnrollmentStatus.Promoted, EnrollmentStatus.Regularized, EnrollmentStatus.Failed];

    public async Task<GradebookDetailDto> Handle(SetConditionOverrideCommand command, CancellationToken ct = default)
    {
        var reason = command.Reason?.Trim() ?? string.Empty;
        if (reason.Length < 5 || reason.Length > 1000)
            throw new ArgumentException("Indique el motivo del cambio de condición (entre 5 y 1000 caracteres).");
        EnrollmentStatus? status = null;
        if (!string.IsNullOrWhiteSpace(command.Status))
        {
            if (!Enum.TryParse<EnrollmentStatus>(command.Status, true, out var parsed) || !Allowed.Contains(parsed))
                throw new ArgumentException("La condición debe ser Promocionado, Regular o Libre.");
            status = parsed;
        }

        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var gradebook = await repository.FindForUpdateAsync(command.GradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            var roster = await repository.GetRosterAsync(gradebook, transactionCt);
            if (roster.All(item => item.EnrollmentId != command.EnrollmentId))
                throw new ArgumentException("El alumno no pertenece a esta planilla.");
            var current = gradebook.ConditionOverrides.FirstOrDefault(item => item.IsCurrent && item.EnrollmentId == command.EnrollmentId);
            if (status is null && current?.Status is null)
                throw new InvalidOperationException("El alumno no tiene una condición asignada para quitar.");

            // Dos pasos: el índice único (planilla, alumno) admite un solo registro vigente.
            if (current is not null)
            {
                current.IsCurrent = false;
                await repository.SaveAsync(gradebook, transactionCt);
            }
            gradebook.ConditionOverrides.Add(new GradebookConditionOverride
            {
                GradebookId = gradebook.Id,
                EnrollmentId = command.EnrollmentId,
                Status = status,
                Reason = reason,
                IsCurrent = true,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
                CreatedByUserId = command.ActorUserId
            });
            await repository.SaveAsync(gradebook, transactionCt);

            // Con la planilla cerrada la condición ya se pasó a la inscripción: se actualiza también.
            if (gradebook.Status == GradebookStatus.Closed)
            {
                var revisions = gradebook.GradeRevisions
                    .Where(item => item.IsCurrent && item.EnrollmentId == command.EnrollmentId)
                    .ToDictionary(item => item.EvaluationId);
                var scores = gradebook.Evaluations.Select(evaluation =>
                {
                    var has = revisions.TryGetValue(evaluation.Id, out var revision);
                    return new EvaluationScore(evaluation.IsRecovery, has, has ? revision!.Score : 0m,
                        evaluation.MaximumScore, evaluation.WeightPercentage);
                }).ToArray();
                var result = policy.CalculateResult(scores, revisions.Values.FirstOrDefault()?.Enrollment.StudyPlanCourse?.ApprovalRule);
                await repository.ApplyFinalResultsAsync(gradebook,
                    [new EnrollmentGradebookResult(command.EnrollmentId, result.Average ?? 0m,
                        status ?? result.Status ?? EnrollmentStatus.Failed)], transactionCt);
            }
            return true;
        }, ct);
        return await GradebookMapper.LoadDetail(repository, policy, command.GradebookId, ct);
    }
}

public sealed class ReopenGradebookCommandHandler(
    IGradebookRepository repository,
    GradebookPolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<GradebookDto> Handle(ReopenGradebookCommand command, CancellationToken ct = default)
    {
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var gradebook = await repository.FindForUpdateAsync(command.GradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            policy.EnsureCanReopen(gradebook, command.Reason);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            gradebook.Reopenings.Add(new GradebookReopening
            {
                PreviousStatus = gradebook.Status,
                Reason = command.Reason.Trim(),
                ReopenedAt = now,
                ReopenedByUserId = command.ActorUserId
            });
            gradebook.Status = GradebookStatus.Draft;
            gradebook.SubmittedAt = null;
            gradebook.SubmittedByUserId = null;
            gradebook.ApprovedAt = null;
            gradebook.ApprovedByUserId = null;
            gradebook.PublishedAt = null;
            gradebook.PublishedByUserId = null;
            gradebook.ClosedAt = null;
            gradebook.ClosedByUserId = null;
            await repository.SaveAsync(gradebook, transactionCt);
            return true;
        }, ct);
        return GradebookMapper.MapSummary(await repository.FindAsync(command.GradebookId, ct)
            ?? throw new KeyNotFoundException("Planilla no encontrada."));
    }
}

public sealed class GetMyGradesQueryHandler(
    IStudentRepository studentRepository,
    IGradebookRepository gradebookRepository,
    GradebookPolicy policy)
{
    public async Task<IReadOnlyList<StudentGradebookDto>> Handle(GetMyGradesQuery query, CancellationToken ct = default)
    {
        var student = await studentRepository.FindByUserIdAsync(query.UserId, ct)
            ?? throw new KeyNotFoundException("Perfil de alumno no encontrado.");
        return (await gradebookRepository.GetForStudentAsync(student.Id, query.CourseId, ct))
            .Select(item => GradebookMapper.MapStudent(item, student.Id, policy))
            .ToArray();
    }
}

internal static class GradebookAuthorization
{
    public static async Task EnsureCanManage(
        IGradebookRepository repository,
        long gradebookId,
        long actorUserId,
        bool isAdmin,
        CancellationToken ct)
    {
        if (!isAdmin && !await repository.CanTeacherManageGradebookAsync(actorUserId, gradebookId, ct))
            throw new ForbiddenException("El docente no puede gestionar esta planilla.");
    }
}

internal static class GradebookTransitions
{
    public static async Task<GradebookDto> Change(
        IGradebookRepository repository,
        IUnitOfWork unitOfWork,
        long gradebookId,
        CancellationToken ct,
        Action<Gradebook> transition)
    {
        await unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var gradebook = await repository.FindForUpdateAsync(gradebookId, transactionCt)
                ?? throw new KeyNotFoundException("Planilla no encontrada.");
            transition(gradebook);
            await repository.SaveAsync(gradebook, transactionCt);
            return true;
        }, ct);
        return GradebookMapper.MapSummary(await repository.FindAsync(gradebookId, ct)
            ?? throw new KeyNotFoundException("Planilla no encontrada."));
    }
}

internal static class GradebookMapper
{
    public static GradebookDto MapSummary(Gradebook item) => new(
        item.Id, item.IdempotencyKey, item.CourseSectionId,
        item.CourseSection.CourseId, item.CourseSection.Course.Code, item.CourseSection.Course.Name,
        item.CourseSection.DivisionId!.Value, item.CourseSection.Division!.Code, item.CourseSection.Division.Name,
        item.CourseSection.AcademicYear, item.CourseSection.Semester, item.Status,
        item.Evaluations.Count, item.GradeRevisions.Count(revision => revision.IsCurrent), item.Reopenings.Count,
        item.CreatedAt, item.SubmittedAt, item.ApprovedAt, item.PublishedAt, item.ClosedAt,
        item.CourseSection.IsAnnual);

    public static async Task<GradebookDetailDto> LoadDetail(
        IGradebookRepository repository,
        GradebookPolicy policy,
        long gradebookId,
        CancellationToken ct)
    {
        var gradebook = await repository.FindAsync(gradebookId, ct)
            ?? throw new KeyNotFoundException("Planilla no encontrada.");
        var roster = await repository.GetRosterAsync(gradebook, ct);
        var latestExamResults = await repository.GetLatestExamResultsAsync(
            gradebook.CourseSection.CourseId,
            gradebook.CourseSection.AcademicYear,
            roster.Select(row => row.EnrollmentId).ToArray(),
            ct);
        var latestExamsByEnrollment = latestExamResults.ToDictionary(item => item.EnrollmentId);
        return new GradebookDetailDto(
            MapSummary(gradebook),
            gradebook.Evaluations.OrderBy(item => item.DisplayOrder).Select(MapEvaluation).ToArray(),
            roster.Select(row => MapStudentRow(
                gradebook,
                row,
                policy,
                latestExamsByEnrollment.GetValueOrDefault(row.EnrollmentId))).ToArray());
    }

    public static StudentGradebookDto MapStudent(Gradebook gradebook, long studentId, GradebookPolicy policy)
    {
        var revisions = gradebook.GradeRevisions.Where(item => item.StudentId == studentId && item.IsCurrent)
            .ToDictionary(item => item.EvaluationId);
        var enrollment = revisions.Values.FirstOrDefault()?.Enrollment;
        var result = policy.CalculateResult(
            BuildEvaluationScores(gradebook, revisions), enrollment?.StudyPlanCourse?.ApprovalRule);
        // Puede haber una condición asignada por Administración sin ninguna nota cargada.
        var enrollmentId = enrollment?.Id ?? gradebook.ConditionOverrides
            .FirstOrDefault(item => item.IsCurrent && item.Enrollment?.StudentId == studentId)?.EnrollmentId;
        var assigned = enrollmentId is long id ? CurrentOverride(gradebook, id)?.Status : null;
        return new StudentGradebookDto(
            gradebook.Id, gradebook.CourseSection.CourseId, gradebook.CourseSection.Course.Code, gradebook.CourseSection.Course.Name,
            gradebook.CourseSection.AcademicYear, gradebook.CourseSection.Semester, gradebook.Status,
            gradebook.Evaluations.OrderBy(item => item.DisplayOrder).Select(MapEvaluation).ToArray(),
            gradebook.Evaluations.OrderBy(item => item.DisplayOrder)
                .Select(evaluation => revisions.TryGetValue(evaluation.Id, out var revision)
                    ? MapGrade(revision)
                    : new GradeEntryDto(null, evaluation.Id, null, null, null, null))
                .ToArray(),
            result.Average,
            (assigned ?? result.Status)?.ToString(),
            gradebook.PublishedAt,
            gradebook.CourseSection.IsAnnual);
    }

    private static GradebookStudentDto MapStudentRow(
        Gradebook gradebook,
        GradebookRosterRow row,
        GradebookPolicy policy,
        GradebookExamResultRow? latestExam)
    {
        var revisions = gradebook.GradeRevisions.Where(item => item.EnrollmentId == row.EnrollmentId && item.IsCurrent)
            .ToDictionary(item => item.EvaluationId);
        var grades = gradebook.Evaluations.OrderBy(item => item.DisplayOrder)
            .Select(evaluation => revisions.TryGetValue(evaluation.Id, out var revision)
                ? MapGrade(revision)
                : new GradeEntryDto(null, evaluation.Id, null, null, null, null))
            .ToArray();

        // Calcular condición siempre que haya al menos una instancia regular con nota; la exclusión
        // de recuperaciones y el "pendiente" (instancia regular sin nota) los resuelve el policy.
        var enrollment = revisions.Values.FirstOrDefault()?.Enrollment;
        var result = policy.CalculateResult(
            BuildEvaluationScores(gradebook, revisions), enrollment?.StudyPlanCourse?.ApprovalRule);

        var assigned = CurrentOverride(gradebook, row.EnrollmentId);
        var history = gradebook.ConditionOverrides
            .Where(item => item.EnrollmentId == row.EnrollmentId)
            .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
            .Select(MapOverride).ToArray();

        return new GradebookStudentDto(
            row.EnrollmentId, row.StudentId, row.StudentName, row.LegajoNumber, row.Dni,
            grades,
            result.Average,
            (assigned?.Status ?? result.Status)?.ToString(),
            latestExam is null
                ? null
                : new GradebookExamDto(
                    latestExam.ExamDateUtc,
                    latestExam.AttemptNumber,
                    latestExam.Status,
                    latestExam.Status == ExamTableStatus.Published ? latestExam.Grade : null,
                    latestExam.Status == ExamTableStatus.Published ? latestExam.Outcome : null),
            result.Status?.ToString(),
            assigned is null ? null : MapOverride(assigned),
            history);
    }

    /// <summary>Condición asignada vigente del alumno en la planilla (null si rige la calculada).</summary>
    public static GradebookConditionOverride? CurrentOverride(Gradebook gradebook, long enrollmentId)
        => gradebook.ConditionOverrides.FirstOrDefault(item =>
            item.IsCurrent && item.EnrollmentId == enrollmentId && item.Status.HasValue);

    private static GradebookConditionOverrideDto MapOverride(GradebookConditionOverride item)
        => new(item.Status?.ToString(), item.Reason, item.CreatedAt,
            item.CreatedByUser is null ? string.Empty : $"{item.CreatedByUser.Username} {item.CreatedByUser.LastName}".Trim());

    // Arma una EvaluationScore por CADA evaluación de la planilla (no solo las que tienen nota),
    // marcando IsRecovery y HasScore, para que el policy pueda aplicar recuperaciones dinámicas.
    private static IReadOnlyCollection<EvaluationScore> BuildEvaluationScores(
        Gradebook gradebook, IReadOnlyDictionary<long, GradeEntryRevision> revisionsByEvaluation)
        => gradebook.Evaluations.Select(evaluation =>
        {
            var hasScore = revisionsByEvaluation.TryGetValue(evaluation.Id, out var revision);
            return new EvaluationScore(
                IsRecovery: evaluation.IsRecovery,
                HasScore: hasScore,
                Score: hasScore ? revision!.Score : 0m,
                MaximumScore: evaluation.MaximumScore,
                WeightPercentage: evaluation.WeightPercentage);
        }).ToArray();

    private static GradebookEvaluationDto MapEvaluation(GradebookEvaluation item)
        => new(item.Id, item.Name, item.WeightPercentage, item.MaximumScore, item.DisplayOrder, item.IsRecovery, item.EvaluationDate);

    private static GradeEntryDto MapGrade(GradeEntryRevision item)
        => new(item.Id, item.EvaluationId, item.Score, item.Version, item.Notes, item.CreatedAt, item.IsAbsent);
}
