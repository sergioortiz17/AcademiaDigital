using System.Text.Json.Serialization;

namespace AcademiaDigital.Domain.Entities;

public sealed class Gradebook
{
    public long Id { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public int CourseSectionId { get; set; }
    public CourseSection CourseSection { get; set; } = null!;
    public GradebookStatus Status { get; set; } = GradebookStatus.Draft;
    public DateTime CreatedAt { get; set; }
    public long CreatedByUserId { get; set; }
    public User CreatedByUser { get; set; } = null!;
    public DateTime? SubmittedAt { get; set; }
    public long? SubmittedByUserId { get; set; }
    public User? SubmittedByUser { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public long? ApprovedByUserId { get; set; }
    public User? ApprovedByUser { get; set; }
    public DateTime? PublishedAt { get; set; }
    public long? PublishedByUserId { get; set; }
    public User? PublishedByUser { get; set; }
    public DateTime? ClosedAt { get; set; }
    public long? ClosedByUserId { get; set; }
    public User? ClosedByUser { get; set; }
    public ICollection<GradebookEvaluation> Evaluations { get; set; } = [];
    public ICollection<GradeEntryRevision> GradeRevisions { get; set; } = [];
    public ICollection<GradebookReopening> Reopenings { get; set; } = [];
    public ICollection<GradebookConditionOverride> ConditionOverrides { get; set; } = [];
}

public sealed class GradebookEvaluation
{
    public long Id { get; set; }
    public long GradebookId { get; set; }
    public Gradebook Gradebook { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public decimal WeightPercentage { get; set; }
    public decimal MaximumScore { get; set; } = 10m;
    public int DisplayOrder { get; set; }
    // Marca una evaluación como recuperación: no es una instancia regular. No lleva peso propio;
    // por valor reemplaza a la instancia regular desaprobada más baja al calcular la condición.
    public bool IsRecovery { get; set; }
    /// <summary>Fecha en que se tomó la instancia (la carga el docente; opcional).</summary>
    public DateOnly? EvaluationDate { get; set; }
    public ICollection<GradeEntryRevision> GradeRevisions { get; set; } = [];
}

public sealed class GradeEntryRevision
{
    public long Id { get; set; }
    public long GradebookId { get; set; }
    public Gradebook Gradebook { get; set; } = null!;
    public long EvaluationId { get; set; }
    public GradebookEvaluation Evaluation { get; set; } = null!;
    public long EnrollmentId { get; set; }
    public Enrollment Enrollment { get; set; } = null!;
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public int Version { get; set; }
    public bool IsCurrent { get; set; } = true;
    public decimal Score { get; set; }
    /// <summary>El alumno no se presentó: cuenta como nota 0 para calcular la condición.</summary>
    public bool IsAbsent { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public long CreatedByUserId { get; set; }
    public User CreatedByUser { get; set; } = null!;
}

public sealed class GradebookReopening
{
    public long Id { get; set; }
    public long GradebookId { get; set; }
    public Gradebook Gradebook { get; set; } = null!;
    public GradebookStatus PreviousStatus { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime ReopenedAt { get; set; }
    public long ReopenedByUserId { get; set; }
    public User ReopenedByUser { get; set; } = null!;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GradebookStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    Published = 3,
    Closed = 4
}

/// <summary>
/// Condición asignada a mano por Administración a un alumno de la planilla, para las excepciones
/// que el cálculo no contempla. Tiene prioridad sobre la condición calculada, que no se borra: se
/// sigue mostrando al lado. Cada cambio agrega un registro (historial); el vigente es el único con
/// IsCurrent. Status null = se quitó la condición asignada y vuelve a regir la calculada.
/// </summary>
public sealed class GradebookConditionOverride
{
    public long Id { get; set; }
    public long GradebookId { get; set; }
    public Gradebook Gradebook { get; set; } = null!;
    public long EnrollmentId { get; set; }
    public Enrollment Enrollment { get; set; } = null!;
    public EnrollmentStatus? Status { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool IsCurrent { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public long CreatedByUserId { get; set; }
    public User CreatedByUser { get; set; } = null!;
}
