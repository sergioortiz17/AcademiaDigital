using System.ComponentModel.DataAnnotations;
using AcademiaDigital.Application.UseCases.Grades;
using AcademiaDigital.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace AcademiaDigital.API.Controllers;

[Route("api/v1/gradebooks")]
public sealed class GradebooksController(
    GetGradebooksQueryHandler listHandler,
    GetGradebookQueryHandler getHandler,
    CreateGradebookCommandHandler createHandler,
    SaveGradeEntriesCommandHandler gradesHandler,
    SubmitGradebookCommandHandler submitHandler,
    ApproveGradebookCommandHandler approveHandler,
    PublishGradebookCommandHandler publishHandler,
    CloseGradebookCommandHandler closeHandler,
    ReopenGradebookCommandHandler reopenHandler,
    GetMyGradesQueryHandler myGradesHandler,
    GetSectionStudentsQueryHandler sectionStudentsHandler,
    UpdateGradebookEvaluationsCommandHandler evaluationsHandler,
    SetConditionOverrideCommandHandler conditionHandler) : ApiControllerBase
{
    protected override Permission? Area => Permission.ManageGrades;

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int? academicYear,
        [FromQuery] int? courseId,
        [FromQuery] int? commissionId,
        CancellationToken ct = default)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        return Ok(await listHandler.Handle(new GetGradebooksQuery(
            academicYear, courseId, commissionId,
            CurrentUserId!.Value, IsStaff), ct));
    }

    /// <summary>Alumnos de una comisión, tenga o no planilla de notas.</summary>
    [HttpGet("sections/{sectionId:int}/students")]
    public async Task<IActionResult> GetSectionStudents(int sectionId, CancellationToken ct)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        return Ok(await sectionStudentsHandler.Handle(new GetSectionStudentsQuery(
            sectionId, CurrentUserId!.Value, IsStaff), ct));
    }

    [HttpGet("me")]
    public async Task<IActionResult> GetMyGrades([FromQuery] int? courseId, CancellationToken ct = default)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (CurrentUserRole != UserRole.Alumno) return StatusCode(StatusCodes.Status403Forbidden);
        return Ok(await myGradesHandler.Handle(new GetMyGradesQuery(CurrentUserId.Value, courseId), ct));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        return Ok(await getHandler.Handle(new GetGradebookQuery(
            id, CurrentUserId!.Value, IsStaff), ct));
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromHeader(Name = "Idempotency-Key"), Required, StringLength(100, MinimumLength = 8)] string idempotencyKey,
        [FromBody] CreateGradebookRequest request,
        CancellationToken ct)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        var created = await createHandler.Handle(new CreateGradebookCommand(
            idempotencyKey,
            request.CourseSectionId,
            request.Evaluations.Select(item => new GradebookEvaluationInput(
                item.Name, item.WeightPercentage, item.MaximumScore, item.IsRecovery)).ToArray(),
            CurrentUserId!.Value,
            IsStaff), ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("{id:long}/grades")]
    public async Task<IActionResult> SaveGrades(long id, [FromBody] SaveGradeEntriesRequest request, CancellationToken ct)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        return Ok(await gradesHandler.Handle(new SaveGradeEntriesCommand(
            id,
            request.Grades.Select(item => new GradeEntryInput(
                item.EvaluationId, item.EnrollmentId, item.Score, item.Notes, item.IsAbsent, item.Clear)).ToArray(),
            CurrentUserId!.Value,
            IsStaff), ct));
    }

    /// <summary>Edita las instancias de una planilla en borrador (formato de la planilla).</summary>
    [HttpPut("{id:long}/evaluations")]
    public async Task<IActionResult> UpdateEvaluations(long id, [FromBody] UpdateGradebookEvaluationsRequest request, CancellationToken ct)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        return Ok(await evaluationsHandler.Handle(new UpdateGradebookEvaluationsCommand(
            id,
            request.Evaluations.Select(item => new GradebookEvaluationLayoutInput(
                item.Id, item.Name, item.MaximumScore, item.IsRecovery, item.EvaluationDate)).ToArray(),
            CurrentUserId!.Value,
            IsStaff), ct));
    }

    [HttpPost("{id:long}/submit")]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
    {
        var guard = RequireAdminOrProfessor();
        if (guard is not null) return guard;
        return Ok(await submitHandler.Handle(new SubmitGradebookCommand(
            id, CurrentUserId!.Value, IsStaff), ct));
    }

    [HttpPost("{id:long}/approve")]
    public async Task<IActionResult> Approve(long id, CancellationToken ct)
    {
        var guard = RequireAdmin();
        if (guard is not null) return guard;
        return Ok(await approveHandler.Handle(new ApproveGradebookCommand(id, CurrentUserId!.Value), ct));
    }

    [HttpPost("{id:long}/publish")]
    public async Task<IActionResult> Publish(long id, CancellationToken ct)
    {
        var guard = RequireAdmin();
        if (guard is not null) return guard;
        return Ok(await publishHandler.Handle(new PublishGradebookCommand(id, CurrentUserId!.Value), ct));
    }

    [HttpPost("{id:long}/close")]
    public async Task<IActionResult> Close(long id, CancellationToken ct)
    {
        var guard = RequireAdmin();
        if (guard is not null) return guard;
        return Ok(await closeHandler.Handle(new CloseGradebookCommand(id, CurrentUserId!.Value), ct));
    }

    [HttpPost("{id:long}/reopen")]
    public async Task<IActionResult> Reopen(long id, [FromBody] ReopenGradebookRequest request, CancellationToken ct)
    {
        var guard = RequireAdmin();
        if (guard is not null) return guard;
        return Ok(await reopenHandler.Handle(new ReopenGradebookCommand(
            id, request.Reason, CurrentUserId!.Value), ct));
    }

    /// <summary>
    /// Condición asignada a mano (excepciones): solo el rol Administrador. Tiene prioridad sobre la
    /// calculada, que se conserva. Con status null se quita y vuelve a regir la calculada.
    /// </summary>
    [HttpPut("{id:long}/students/{enrollmentId:long}/condition")]
    public async Task<IActionResult> SetCondition(long id, long enrollmentId, [FromBody] SetConditionRequest request, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (CurrentUserRole != UserRole.Admin) return StatusCode(StatusCodes.Status403Forbidden);
        return Ok(await conditionHandler.Handle(new SetConditionOverrideCommand(
            id, enrollmentId, request.Status, request.Reason, CurrentUserId.Value), ct));
    }

    private IActionResult? RequireAdminOrProfessor()
    {
        if (CurrentUserId is null) return Unauthorized();
        return IsStaff || CurrentUserRole == UserRole.Profesor
            ? null
            : StatusCode(StatusCodes.Status403Forbidden);
    }

    private IActionResult? RequireAdmin()
    {
        if (CurrentUserId is null) return Unauthorized();
        return IsStaff
            ? null
            : StatusCode(StatusCodes.Status403Forbidden);
    }
}

public sealed record SetConditionRequest(
    [StringLength(20)] string? Status,
    [Required, StringLength(1000, MinimumLength = 5, ErrorMessage = "El motivo debe tener entre 5 y 1000 caracteres.")] string Reason);

public sealed record CreateGradebookRequest(
    [Range(1, int.MaxValue)] int CourseSectionId,
    [Required, MinLength(1), MaxLength(20)] IReadOnlyList<GradebookEvaluationRequest> Evaluations);
public sealed record GradebookEvaluationRequest(
    [Required, StringLength(150, MinimumLength = 1)] string Name,
    // 0 es válido para recuperaciones (no llevan peso propio); GradebookPolicy.ValidateEvaluations
    // exige > 0 para instancias regulares y exactamente 0 para recuperaciones.
    [Range(typeof(decimal), "0", "100")] decimal WeightPercentage,
    [Range(typeof(decimal), "0.01", "100")] decimal MaximumScore = 10m,
    bool IsRecovery = false);
public sealed record SaveGradeEntriesRequest(
    [Required, MinLength(1)] IReadOnlyList<SaveGradeEntryRequest> Grades);
public sealed record SaveGradeEntryRequest(
    [Range(1, long.MaxValue)] long EvaluationId,
    [Range(1, long.MaxValue)] long EnrollmentId,
    [Range(typeof(decimal), "0", "100")] decimal Score,
    [StringLength(500)] string? Notes,
    bool IsAbsent = false,
    bool Clear = false);
public sealed record UpdateGradebookEvaluationsRequest(
    [Required, MinLength(1), MaxLength(20)] IReadOnlyList<GradebookEvaluationLayoutRequest> Evaluations);
public sealed record GradebookEvaluationLayoutRequest(
    long? Id,
    [Required, StringLength(150, MinimumLength = 1)] string Name,
    [Range(typeof(decimal), "0.01", "100")] decimal MaximumScore,
    bool IsRecovery,
    DateOnly? EvaluationDate);
public sealed record ReopenGradebookRequest(
    [Required, StringLength(1000, MinimumLength = 3)] string Reason);
