using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Attendance;

/// <summary>Franja semanal. DayOfWeek va de 0 (domingo) a 6 (sábado).</summary>
public sealed record ScheduleBlockDto(int DayOfWeek, TimeOnly StartTime, TimeOnly EndTime, int Units);

/// <summary>Horario fijo de una comisión; sin horario cargado, las fechas son null y no hay franjas.</summary>
public sealed record CourseScheduleDto(
    int CourseSectionId, DateOnly? StartsOn, DateOnly? EndsOn, IReadOnlyList<ScheduleBlockDto> Blocks);

public sealed record GetCourseSchedulesQuery(int? AcademicYear, long ActorUserId, bool IsAdmin);
public sealed record GetCourseScheduleQuery(int CourseSectionId, long ActorUserId, bool IsAdmin);
public sealed record SetCourseScheduleCommand(
    int CourseSectionId, DateOnly StartsOn, DateOnly EndsOn, IReadOnlyList<ScheduleBlockDto> Blocks, long ActorUserId, bool IsAdmin);
public sealed record DeleteCourseScheduleCommand(int CourseSectionId, long ActorUserId, bool IsAdmin);

internal static class CourseScheduleMapper
{
    public static CourseScheduleDto Map(CourseSectionSchedule schedule) => new(
        schedule.CourseSectionId, schedule.StartsOn, schedule.EndsOn,
        schedule.Blocks
            .OrderBy(block => ((int)block.DayOfWeek + 6) % 7) // la semana empieza el lunes
            .ThenBy(block => block.StartTime)
            .Select(block => new ScheduleBlockDto((int)block.DayOfWeek, block.StartTime, block.EndTime, block.Units))
            .ToArray());

    public static CourseScheduleDto Empty(int courseSectionId) => new(courseSectionId, null, null, []);
}

/// <summary>Horarios de todas las comisiones (personal) o de las que tiene o tuvo el docente.</summary>
public sealed class GetCourseSchedulesQueryHandler(IAttendanceRepository repository)
{
    public async Task<IReadOnlyList<CourseScheduleDto>> Handle(GetCourseSchedulesQuery query, CancellationToken ct = default)
        => (await repository.GetSchedulesAsync(query.AcademicYear, query.IsAdmin ? null : query.ActorUserId, ct))
            .Select(CourseScheduleMapper.Map).ToArray();
}

public sealed class GetCourseScheduleQueryHandler(IAttendanceRepository repository)
{
    public async Task<CourseScheduleDto> Handle(GetCourseScheduleQuery query, CancellationToken ct = default)
    {
        await LatenessRuleAccess.EnsureCanAccessAsync(repository, query.CourseSectionId, query.ActorUserId, query.IsAdmin, ct);
        var schedule = await repository.FindScheduleAsync(query.CourseSectionId, ct);
        return schedule is null ? CourseScheduleMapper.Empty(query.CourseSectionId) : CourseScheduleMapper.Map(schedule);
    }
}

/// <summary>
/// Fija o reemplaza el horario (Administración o el docente que tiene hoy la comisión). No toca las
/// clases ya creadas.
/// </summary>
public sealed class SetCourseScheduleCommandHandler(
    ICourseSectionRepository sections, IAttendanceRepository repository, TimeProvider timeProvider)
{
    public async Task<CourseScheduleDto> Handle(SetCourseScheduleCommand command, CancellationToken ct = default)
    {
        var section = await sections.FindByIdAsync(command.CourseSectionId, ct)
            ?? throw new KeyNotFoundException("Comisión no encontrada.");
        var now = timeProvider.GetUtcNow();
        await CourseScheduleAccess.EnsureCanEditAsync(repository, command.CourseSectionId, command.ActorUserId, command.IsAdmin, now, ct);
        var blocks = command.Blocks.Select(block => new CourseSectionScheduleBlock
        {
            CourseSectionId = command.CourseSectionId,
            DayOfWeek = (DayOfWeek)block.DayOfWeek,
            StartTime = block.StartTime,
            EndTime = block.EndTime,
            Units = block.Units
        }).ToArray();
        CourseSchedulePolicy.EnsureValid(section, command.StartsOn, command.EndsOn, blocks);
        var schedule = new CourseSectionSchedule
        {
            CourseSectionId = command.CourseSectionId,
            StartsOn = command.StartsOn,
            EndsOn = command.EndsOn,
            UpdatedAt = now.UtcDateTime,
            UpdatedByUserId = command.ActorUserId,
            Blocks = blocks
        };
        await repository.SaveScheduleAsync(schedule, ct);
        return CourseScheduleMapper.Map(schedule);
    }
}

public sealed class DeleteCourseScheduleCommandHandler(IAttendanceRepository repository, TimeProvider timeProvider)
{
    public async Task Handle(DeleteCourseScheduleCommand command, CancellationToken ct = default)
    {
        await CourseScheduleAccess.EnsureCanEditAsync(
            repository, command.CourseSectionId, command.ActorUserId, command.IsAdmin, timeProvider.GetUtcNow(), ct);
        await repository.DeleteScheduleAsync(command.CourseSectionId, ct);
    }
}

internal static class CourseScheduleAccess
{
    public static async Task EnsureCanEditAsync(
        IAttendanceRepository repository, int courseSectionId, long actorUserId, bool isAdmin, DateTimeOffset now, CancellationToken ct)
    {
        if (!isAdmin && !await repository.CanTeacherManagePositionAsync(
                actorUserId, courseSectionId, GradebookPolicy.InstitutionToday(now), ct))
            throw new ForbiddenException("Solo el docente que tiene hoy la comisión, o Administración, puede cambiar su horario.");
    }
}
