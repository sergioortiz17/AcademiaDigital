using AcademiaDigital.Application.Dtos;
using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.StudyPlans;

// Archivo propio del plan de estudios (imagen o PDF). Todos lo consultan; solo Administración
// lo sube, reemplaza o quita (el permiso se controla en el controller). Sin archivo, el frontend
// dibuja el plan a partir de sus materias y correlativas.

public sealed record UploadStudyPlanDiagramCommand(
    int CareerId, int StudyPlanId, string FileName, byte[] Content, long ActorUserId);

public sealed record RemoveStudyPlanDiagramCommand(int CareerId, int StudyPlanId, long ActorUserId);

public sealed record GetStudyPlanDiagramFileQuery(int CareerId, int StudyPlanId);

public sealed class UploadStudyPlanDiagramCommandHandler(
    IStudyPlanRepository studyPlans,
    IFileStorage storage,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<StudyPlanDto> Handle(UploadStudyPlanDiagramCommand command, CancellationToken ct = default)
    {
        // El tipo sale del contenido, no de la extensión: PDF, JPG o PNG de hasta 5 MB.
        var contentType = UploadedDocumentPolicy.Validate(command.FileName, command.Content);
        var plan = await StudyPlanDiagramAccess.FindAsync(studyPlans, command.CareerId, command.StudyPlanId, ct);

        // Clave nueva en cada subida: reemplazar no pisa el archivo anterior (queda como historial).
        var safeName = UploadedDocumentPolicy.SafeFileName(command.FileName);
        var key = await storage.SaveAsync(
            $"study-plans/{plan.Id}/diagram/{Guid.NewGuid():N}-{safeName}",
            command.Content, contentType, safeName, ct);

        plan.SetDiagramFile(key, contentType, command.FileName.Trim(), command.ActorUserId, timeProvider.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(ct);
        return GetCareerStudyPlansQueryHandler.Map(plan);
    }
}

public sealed class RemoveStudyPlanDiagramCommandHandler(
    IStudyPlanRepository studyPlans,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<StudyPlanDto> Handle(RemoveStudyPlanDiagramCommand command, CancellationToken ct = default)
    {
        var plan = await StudyPlanDiagramAccess.FindAsync(studyPlans, command.CareerId, command.StudyPlanId, ct);
        if (plan.HasDiagramFile)
        {
            plan.ClearDiagramFile(command.ActorUserId, timeProvider.GetUtcNow().UtcDateTime);
            await unitOfWork.SaveChangesAsync(ct);
        }
        return GetCareerStudyPlansQueryHandler.Map(plan);
    }
}

public sealed class GetStudyPlanDiagramFileQueryHandler(IStudyPlanRepository studyPlans, IFileStorage storage)
{
    public async Task<StoredFile> Handle(GetStudyPlanDiagramFileQuery query, CancellationToken ct = default)
    {
        var plan = await studyPlans.GetByIdAsync(query.StudyPlanId, ct);
        if (plan is null || plan.CareerId != query.CareerId)
            throw new KeyNotFoundException("Plan de estudios no encontrado en esta carrera.");
        if (!plan.HasDiagramFile)
            throw new KeyNotFoundException("El plan de estudios no tiene un archivo cargado.");

        return await storage.ReadAsync(plan.DiagramStorageKey!, plan.DiagramContentType!, plan.DiagramFileName!, ct)
            ?? throw new KeyNotFoundException("No se encontró el archivo del plan de estudios.");
    }
}

internal static class StudyPlanDiagramAccess
{
    public static async Task<StudyPlan> FindAsync(IStudyPlanRepository studyPlans, int careerId, int studyPlanId, CancellationToken ct)
    {
        var plan = await studyPlans.FindForUpdateAsync(studyPlanId, ct);
        if (plan is null || plan.CareerId != careerId)
            throw new KeyNotFoundException("Plan de estudios no encontrado en esta carrera.");
        return plan;
    }
}
