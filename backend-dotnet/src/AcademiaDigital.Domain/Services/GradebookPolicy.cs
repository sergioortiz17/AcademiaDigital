using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Services;

/// <summary>
/// Nota de una evaluación para el cálculo de condición. Las instancias regulares (IsRecovery=false)
/// llevan peso; las recuperaciones (IsRecovery=true) no aportan peso propio: por valor reemplazan a
/// la instancia regular desaprobada más baja. HasScore=false = todavía sin nota cargada.
/// IsFinal marca la instancia final (IEFI); las demás instancias regulares son los parciales.
/// </summary>
public readonly record struct EvaluationScore(
    bool IsRecovery, bool HasScore, decimal Score, decimal MaximumScore, decimal WeightPercentage, bool IsFinal = false);

/// <summary>Motivo por el que un alumno no puede rendir la IEFI.</summary>
public enum FinalBlock
{
    /// <summary>Administración le asignó la condición Libre.</summary>
    AssignedFree,
    /// <summary>Libre: su asistencia no llega al mínimo de la materia.</summary>
    LowAttendance,
    /// <summary>Libre: desaprobó todos los parciales y no le quedan recuperatorios.</summary>
    AllPartialsFailed,
    /// <summary>Desaprobó todos los parciales y todavía puede recuperar alguno.</summary>
    AwaitingRecovery
}

/// <summary>
/// Resultado del cálculo. Pending=true cuando la condición todavía no se puede definir (falta una nota
/// regular o puede recuperar un parcial): Status es null. Average sale solo si todas las instancias
/// regulares tienen nota.
/// </summary>
public sealed record GradebookResult(decimal? Average, EnrollmentStatus? Status, bool Pending);

public sealed class GradebookPolicy
{
    // Una instancia regular se considera "aprobada" (no necesita recuperación) si su nota normalizada
    // a escala 0-10 es estrictamente mayor a este umbral. Es un umbral aparte del mínimo para
    // regularizar/promocionar; solo decide si esa instancia puntual requiere recuperación.
    public const decimal InstancePassThreshold = 4m;

    // Para Promocionado, TODAS las notas que efectivamente cuentan (instancias, con sus reemplazos por
    // recuperación) deben superar este umbral. No se toca: es sobre el umbral, no sobre cuáles cuentan.
    public const decimal PromotionPerInstanceThreshold = 7m;

    /// <summary>Mínimo de instancias regulares: 4 si la materia es anual y 2 si es cuatrimestral.</summary>
    public const int MinimumAnnualInstances = 4;
    public const int MinimumSemesterInstances = 2;

    public void EnsureCanCreate(CourseSection position, IReadOnlyCollection<GradebookEvaluation> evaluations)
    {
        if (!position.IsActive || !position.DivisionId.HasValue)
            throw new InvalidOperationException("El cargo docente debe estar activo y asignado a una comisión.");
        ValidateEvaluations(evaluations);
        EnsureMinimumInstances(position.IsAnnual, evaluations);
    }

    public static void EnsureMinimumInstances(bool isAnnual, IReadOnlyCollection<GradebookEvaluation> evaluations)
    {
        var minimum = isAnnual ? MinimumAnnualInstances : MinimumSemesterInstances;
        var regular = evaluations.Count(item => !item.IsRecovery);
        if (regular < minimum)
            throw new ArgumentException(
                $"Una materia {(isAnnual ? "anual" : "cuatrimestral")} necesita al menos {minimum} instancias de evaluación (sin contar recuperatorios); la planilla tiene {regular}.");
    }

    public void ValidateEvaluations(IReadOnlyCollection<GradebookEvaluation> evaluations)
    {
        if (evaluations.Count == 0 || evaluations.Count > 20)
            throw new ArgumentException("Una planilla requiere entre una y veinte evaluaciones.");
        if (evaluations.Any(item => string.IsNullOrWhiteSpace(item.Name) || item.Name.Trim().Length > 150))
            throw new ArgumentException("Cada evaluación requiere un nombre de hasta 150 caracteres.");
        if (evaluations.Select(item => item.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != evaluations.Count)
            throw new ArgumentException("Los nombres de las evaluaciones deben ser únicos dentro de la planilla.");
        if (evaluations.Any(item => item.MaximumScore <= 0m || item.MaximumScore > 100m))
            throw new ArgumentException("Los puntajes máximos de las evaluaciones deben ser mayores que cero y no mayores que cien.");

        // Instancias regulares: peso individual en (0, 100]. Recuperaciones: sin peso propio (0),
        // porque por valor heredan el de la instancia que reemplazan.
        if (evaluations.Any(item => !item.IsRecovery && (item.WeightPercentage <= 0m || item.WeightPercentage > 100m)))
            throw new ArgumentException("Los pesos de las instancias regulares deben ser mayores que cero y no mayores que cien.");
        if (evaluations.Any(item => item.IsRecovery && item.WeightPercentage != 0m))
            throw new ArgumentException("Las recuperaciones no llevan peso propio (deben tener peso cero).");

        // Solo las instancias regulares deben sumar 100%: las recuperaciones no llevan peso propio.
        // Si no hay recuperaciones, esto equivale al 100% clásico sobre todas.
        var regular = evaluations.Where(item => !item.IsRecovery).ToArray();
        if (regular.Length == 0)
            throw new ArgumentException("La planilla requiere al menos una instancia regular (no recuperación).");
        if (regular.Sum(item => item.WeightPercentage) != 100m)
            throw new ArgumentException("Los pesos de las instancias regulares deben sumar exactamente cien por ciento.");
    }

    /// <summary>
    /// Reparte el 100% en partes iguales entre las instancias regulares (dos decimales); los
    /// centésimos que sobran van a las primeras para que la suma dé 100 exacto. Las recuperaciones quedan en 0.
    /// </summary>
    public static void DistributeEqualWeights(IEnumerable<GradebookEvaluation> evaluations)
    {
        var ordered = evaluations.OrderBy(item => item.DisplayOrder).ToArray();
        var regular = ordered.Where(item => !item.IsRecovery).ToArray();
        foreach (var recovery in ordered.Where(item => item.IsRecovery)) recovery.WeightPercentage = 0m;
        if (regular.Length == 0) return;
        const int totalCents = 10000;
        var baseCents = totalCents / regular.Length;
        var remainder = totalCents - baseCents * regular.Length;
        for (var i = 0; i < regular.Length; i++)
            regular[i].WeightPercentage = (baseCents + (i < remainder ? 1 : 0)) / 100m;
    }

    /// <summary>
    /// El docente carga notas durante todo el ciclo (enviada, aprobada o publicada): la planilla
    /// conserva su estado y cada cambio queda en el historial de revisiones. Solo una planilla
    /// cerrada, cuya condición final ya se aplicó, no se edita (Secretaría puede reabrirla).
    /// </summary>
    public void EnsureEditable(Gradebook gradebook)
    {
        if (gradebook.Status == GradebookStatus.Closed)
            throw new InvalidOperationException("La planilla está cerrada. Secretaría debe reabrirla para modificarla.");
    }

    public void EnsureScoreIsValid(GradebookEvaluation evaluation, decimal score)
    {
        if (score < 0m || score > evaluation.MaximumScore)
            throw new ArgumentException($"El puntaje de '{evaluation.Name}' debe estar entre 0 y {evaluation.MaximumScore:0.##}.");
    }

    /// <summary>
    /// El envío puede ser parcial: el docente avisa a Secretaría a medida que carga instancias y
    /// puede reenviar. Las notas completas se exigen recién al cerrar (<see cref="EnsureCanClose"/>).
    /// </summary>
    public void EnsureCanSubmit(Gradebook gradebook, int rosterCount)
    {
        EnsureEditable(gradebook);
        if (rosterCount == 0)
            throw new InvalidOperationException("Una planilla sin estudiantes inscriptos no puede enviarse.");
        if (!gradebook.Evaluations.Any(e => !e.IsRecovery))
            throw new InvalidOperationException("La planilla no tiene instancias regulares configuradas.");
    }

    /// <summary>
    /// Para cerrar, cada alumno necesita nota (o ausente) en todas las instancias regulares: al
    /// cerrar se aplica la condición final. Las recuperaciones siguen siendo opcionales y quien no
    /// puede rendir la IEFI (<paramref name="withoutFinal"/>, por inscripción) no la necesita.
    /// </summary>
    public void EnsureGradesComplete(Gradebook gradebook, int rosterCount, IReadOnlySet<long>? withoutFinal = null)
    {
        var regular = gradebook.Evaluations.Where(e => !e.IsRecovery).ToArray();
        if (regular.Length == 0)
            throw new InvalidOperationException("La planilla no tiene instancias regulares configuradas.");
        var regularEvaluationIds = regular.Select(e => e.Id).ToHashSet();
        var finalIds = regular.Where(e => IsFinalInstance(e.Name)).Select(e => e.Id).ToHashSet();
        var exempt = withoutFinal ?? new HashSet<long>();
        var currentRegular = gradebook.GradeRevisions
            .Where(item => item.IsCurrent && regularEvaluationIds.Contains(item.EvaluationId)
                && !(finalIds.Contains(item.EvaluationId) && exempt.Contains(item.EnrollmentId)))
            .Select(item => (item.EvaluationId, item.EnrollmentId))
            .Distinct()
            .Count();
        if (currentRegular != rosterCount * regularEvaluationIds.Count - exempt.Count * finalIds.Count)
            throw new InvalidOperationException(
                "Para cerrar la planilla, cada estudiante necesita nota (o ausente) en todas las instancias regulares.");
    }

    /// <summary>
    /// Fechas de las instancias coherentes con la cursada: dentro del ciclo lectivo (del 1 de enero
    /// al 31 de marzo del año siguiente, por las mesas de febrero y marzo), ningún recuperatorio antes
    /// de la primera instancia regular y el IEFI, que cierra la materia, después de las demás.
    /// Las instancias sin fecha no se controlan. Se exige al guardar el formato, al enviar, al aprobar
    /// y al publicar, y el mensaje dice qué instancia corregir.
    /// </summary>
    public static void EnsureEvaluationDatesConsistent(Gradebook gradebook, int academicYear)
    {
        var dated = gradebook.Evaluations.Where(e => e.EvaluationDate.HasValue).OrderBy(e => e.DisplayOrder).ToArray();
        if (dated.Length == 0) return;
        var problems = new List<string>();
        var from = new DateOnly(academicYear, 1, 1);
        var to = new DateOnly(academicYear + 1, 3, 31);
        foreach (var e in dated.Where(e => e.EvaluationDate < from || e.EvaluationDate > to))
            problems.Add($"«{e.Name}» ({Format(e.EvaluationDate!.Value)}) está fuera del ciclo {academicYear} (del 01/01/{academicYear} al 31/03/{academicYear + 1}).");
        var firstRegular = dated.Where(e => !e.IsRecovery).Select(e => e.EvaluationDate!.Value).DefaultIfEmpty().Min();
        if (firstRegular != default)
            foreach (var e in dated.Where(e => e.IsRecovery && e.EvaluationDate < firstRegular))
                problems.Add($"«{e.Name}» ({Format(e.EvaluationDate!.Value)}) es anterior a la primera instancia regular ({Format(firstRegular)}).");
        foreach (var iefi in dated.Where(IsIefi))
        {
            var later = dated.Where(e => e != iefi && !IsIefi(e) && e.EvaluationDate > iefi.EvaluationDate).Select(e => e.Name).ToArray();
            if (later.Length > 0)
                problems.Add($"«{iefi.Name}» ({Format(iefi.EvaluationDate!.Value)}) es la instancia final y no puede ser anterior a {string.Join(", ", later.Select(n => $"«{n}»"))}.");
        }
        if (problems.Count > 0)
            throw new InvalidOperationException("Revise las fechas de la planilla: " + string.Join(" ", problems));
    }

    /// <summary>La IEFI es la instancia final de la cursada; se la reconoce por su nombre.</summary>
    public static bool IsFinalInstance(string name) => name.Contains("IEFI", StringComparison.OrdinalIgnoreCase);

    private static bool IsIefi(GradebookEvaluation evaluation) => IsFinalInstance(evaluation.Name);

    private static string Format(DateOnly date) => date.ToString("dd/MM/yyyy");

    /// <summary>
    /// Un recuperatorio corresponde solo a quien desaprobó o faltó: el N.º recuperatorio exige al menos
    /// N instancias regulares desaprobadas (nota ≤ 4 sobre 10) o ausentes. Recibe, por instancia regular,
    /// la nota vigente del alumno (después de aplicar lo que se está guardando).
    /// </summary>
    public static bool IsRecoveryAllowed(int recoveryPosition, IEnumerable<(bool HasScore, bool IsAbsent, decimal Score, decimal MaximumScore)> regularGrades)
    {
        var failed = regularGrades.Count(g => g.IsAbsent || (g.HasScore && g.MaximumScore > 0 && g.Score / g.MaximumScore * 10m <= InstancePassThreshold));
        return failed >= recoveryPosition;
    }

    public void EnsureCanApprove(Gradebook gradebook)
    {
        if (gradebook.Status != GradebookStatus.Submitted)
            throw new InvalidOperationException("Solo se puede aprobar una planilla enviada.");
    }

    public void EnsureCanPublish(Gradebook gradebook)
    {
        if (gradebook.Status != GradebookStatus.Approved)
            throw new InvalidOperationException("Solo se puede publicar una planilla aprobada.");
    }

    public void EnsureCanClose(Gradebook gradebook)
    {
        if (gradebook.Status != GradebookStatus.Published)
            throw new InvalidOperationException("Solo se puede cerrar una planilla publicada.");
    }

    public void EnsureCanReopen(Gradebook gradebook, string reason)
    {
        if (gradebook.Status == GradebookStatus.Draft)
            throw new InvalidOperationException("Una planilla en borrador no requiere reapertura.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3 || reason.Trim().Length > 1000)
            throw new ArgumentException("Se requiere un motivo de reapertura de entre 3 y 1000 caracteres.");
    }

    /// <summary>
    /// null = el alumno puede rendir la IEFI. No puede si quedó Libre (por asistencia, por haber
    /// desaprobado todos los parciales o porque Administración lo asignó) o si todavía le falta aprobar un
    /// recuperatorio. Una condición Regular o Promocionado asignada por Administración lo habilita.
    /// </summary>
    public static FinalBlock? GetFinalBlock(
        IReadOnlyCollection<EvaluationScore> evaluations, bool lowAttendance, EnrollmentStatus? assigned = null)
    {
        if (assigned is EnrollmentStatus.Regularized or EnrollmentStatus.Promoted) return null;
        if (assigned == EnrollmentStatus.Failed) return FinalBlock.AssignedFree;
        return lowAttendance ? FinalBlock.LowAttendance : CheckPartials(evaluations);
    }

    // Solo aplica a planillas con IEFI: un parcial sin nota todavía no cuenta como desaprobado, y aprobar
    // cualquier recuperatorio ya significa que no desaprobó todos.
    private static FinalBlock? CheckPartials(IReadOnlyCollection<EvaluationScore> evaluations)
    {
        if (!evaluations.Any(e => e.IsFinal)) return null;
        var partials = evaluations.Where(e => !e.IsRecovery && !e.IsFinal).ToArray();
        if (partials.Length == 0 || partials.Any(e => !e.HasScore || !IsFailed(e))) return null;
        var recoveries = evaluations.Where(e => e.IsRecovery).ToArray();
        if (recoveries.Any(e => e.HasScore && !IsFailed(e))) return null;
        return recoveries.Count(e => e.HasScore) < Math.Min(partials.Length, recoveries.Length)
            ? FinalBlock.AwaitingRecovery
            : FinalBlock.AllPartialsFailed;
    }

    private static bool IsFailed(EvaluationScore e) => e.Score / e.MaximumScore * 10m <= InstancePassThreshold;

    /// <summary>
    /// Calcula promedio y condición a partir de las notas de las evaluaciones de un alumno,
    /// aplicando recuperaciones por valor: cada recuperación cargada reemplaza la nota de la
    /// instancia regular desaprobada más baja (las ausentes/ sin nota se priorizan como las peores).
    /// El promedio sale de las instancias regulares (con sus reemplazos), con sus pesos originales.
    /// Si tras aplicar recuperaciones queda alguna instancia regular sin nota, devuelve Pending.
    /// Con asistencia bajo el mínimo, o con todos los parciales desaprobados sin más recuperatorios,
    /// la condición es Libre aunque falte la IEFI.
    /// </summary>
    public GradebookResult CalculateResult(
        IReadOnlyCollection<EvaluationScore> evaluations, CourseApprovalRule? rule, bool lowAttendance = false)
    {
        var instances = evaluations.Where(e => !e.IsRecovery).ToList();
        if (instances.Count == 0 || instances.Sum(e => e.WeightPercentage) != 100m)
            throw new InvalidOperationException("Las instancias regulares deben tener pesos que sumen cien por ciento.");

        // Nota normalizada 0-10 de cada instancia (null si todavía no tiene nota cargada).
        var slots = instances
            .Select(e => new InstanceSlot(
                Normalized: e.HasScore ? e.Score / e.MaximumScore * 10m : (decimal?)null,
                WeightPercentage: e.WeightPercentage,
                IsFinal: e.IsFinal))
            .ToList();

        // Recuperaciones cargadas, como notas normalizadas 0-10 disponibles para cubrir instancias.
        var recoveryScores = evaluations
            .Where(e => e.IsRecovery && e.HasScore)
            .Select(e => e.Score / e.MaximumScore * 10m)
            .OrderByDescending(v => v) // usar la mejor recuperación para la peor instancia
            .ToList();

        // Instancias que necesitan recuperación: parciales sin nota (los peores) o instancias
        // desaprobadas (<= umbral). Primero los parciales, de peor a mejor; una IEFI sin rendir no se
        // cubre con un recuperatorio.
        var needy = slots
            .Select((slot, idx) => (slot, idx))
            .Where(x => x.slot.Normalized is null ? !x.slot.IsFinal : x.slot.Normalized.Value <= InstancePassThreshold)
            .OrderBy(x => x.slot.IsFinal)
            .ThenBy(x => x.slot.Normalized ?? decimal.MinValue) // sin nota = lo más bajo
            .ToList();

        var recoveryIndex = 0;
        foreach (var (_, idx) in needy)
        {
            if (recoveryIndex >= recoveryScores.Count) break;
            slots[idx] = slots[idx] with { Normalized = recoveryScores[recoveryIndex] };
            recoveryIndex++;
        }

        decimal? average = slots.Any(s => s.Normalized is null)
            ? null
            : decimal.Round(
                slots.Sum(s => s.Normalized!.Value * s.WeightPercentage / 100m), 2, MidpointRounding.AwayFromZero);

        var partialsBlock = CheckPartials(evaluations);
        if (lowAttendance || partialsBlock == FinalBlock.AllPartialsFailed)
            return new GradebookResult(average, EnrollmentStatus.Failed, Pending: false);
        // Puede recuperar, o falta una nota: la condición queda pendiente.
        if (partialsBlock == FinalBlock.AwaitingRecovery || average is null)
            return new GradebookResult(average, null, Pending: true);

        var minimumRegular = rule?.MinimumRegularGrade ?? 6m;

        // Para promocionar: además del flag y del mínimo de promoción, TODAS las notas que cuentan
        // (instancias, ya con reemplazos por recuperación) deben superar el umbral de promoción.
        var allCountAbovePromotion = slots.All(s => s.Normalized!.Value > PromotionPerInstanceThreshold);

        var promotion = rule?.AllowsPromotion == true
            && rule.MinimumPromotionGrade.HasValue
            && average >= rule.MinimumPromotionGrade.Value
            && allCountAbovePromotion;

        var status = promotion ? EnrollmentStatus.Promoted
            : average >= minimumRegular ? EnrollmentStatus.Regularized
            : EnrollmentStatus.Failed;
        return new GradebookResult(average, status, Pending: false);
    }

    private readonly record struct InstanceSlot(decimal? Normalized, decimal WeightPercentage, bool IsFinal);
}
