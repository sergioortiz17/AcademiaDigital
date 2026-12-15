namespace AcademiaDigital.Domain.Entities;

/// <summary>
/// Regla de tardanzas de un docente: cada <see cref="LatesPerAbsence"/> tardanzas completas cuentan
/// como una inasistencia. Se guarda con historial: una regla vale desde <see cref="EffectiveFrom"/>
/// hasta la siguiente, así un cambio a mitad del cuatrimestre no altera las clases anteriores.
/// </summary>
public sealed class TeacherLatenessRule
{
    public long Id { get; set; }
    public long TeacherId { get; set; }
    public Teacher Teacher { get; set; } = null!;
    public int LatesPerAbsence { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateTime CreatedAt { get; set; }
    public long CreatedByUserId { get; set; }
    public User CreatedByUser { get; set; } = null!;
}
