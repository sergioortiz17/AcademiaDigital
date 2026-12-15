namespace AcademiaDigital.Domain.Entities;

/// <summary>
/// Horario fijo de cursada de una comisión: las franjas semanales y entre qué fechas rige. Sirve para
/// completar los días de clase; cambiarlo no modifica las clases ya creadas.
/// </summary>
public sealed class CourseSectionSchedule
{
    public int CourseSectionId { get; set; }
    public CourseSection CourseSection { get; set; } = null!;
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public DateTime UpdatedAt { get; set; }
    public long UpdatedByUserId { get; set; }
    public User UpdatedByUser { get; set; } = null!;
    public ICollection<CourseSectionScheduleBlock> Blocks { get; set; } = [];
}

/// <summary>Una franja semanal, por ejemplo lunes de 18:00 a 19:20 (2 unidades).</summary>
public sealed class CourseSectionScheduleBlock
{
    public long Id { get; set; }
    public int CourseSectionId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int Units { get; set; } = 1;
}
