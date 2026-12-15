using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Services;

/// <summary>Reglas del horario fijo de una comisión.</summary>
public static class CourseSchedulePolicy
{
    public const int MaxBlocks = 14;

    public static void EnsureValid(
        CourseSection section, DateOnly startsOn, DateOnly endsOn, IReadOnlyList<CourseSectionScheduleBlock> blocks)
    {
        if (!section.IsActive)
            throw new InvalidOperationException("La comisión está dada de baja: no se puede cambiar su horario.");
        if (endsOn < startsOn)
            throw new ArgumentException("La fecha hasta no puede ser anterior a la fecha desde.");
        if (startsOn.Year != section.AcademicYear || endsOn.Year != section.AcademicYear)
            throw new ArgumentException($"Las fechas del horario tienen que ser del ciclo {section.AcademicYear}.");
        if (blocks.Count is 0 or > MaxBlocks)
            throw new ArgumentException($"El horario tiene que tener entre 1 y {MaxBlocks} franjas.");
        foreach (var block in blocks)
        {
            if (!Enum.IsDefined(block.DayOfWeek)) throw new ArgumentException("Día de la semana no válido.");
            if (block.EndTime <= block.StartTime)
                throw new ArgumentException("En cada franja, la hora de fin tiene que ser posterior a la de inicio.");
            if (block.Units is < 1 or > 12)
                throw new ArgumentException("Las unidades de asistencia deben estar entre 1 y 12.");
        }
        foreach (var day in blocks.GroupBy(block => block.DayOfWeek))
        {
            var ordered = day.OrderBy(block => block.StartTime).ToArray();
            if (ordered.Zip(ordered.Skip(1)).Any(pair => pair.Second.StartTime < pair.First.EndTime))
                throw new ArgumentException("Dos franjas del mismo día se superponen.");
        }
    }
}
