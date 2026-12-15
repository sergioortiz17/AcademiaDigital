using System.Globalization;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Grades;

/// <summary>Asistencia de una inscripción frente al mínimo de su materia.</summary>
internal sealed record AttendanceStanding(decimal? Percentage, decimal? Minimum, bool IsBelowMinimum)
{
    public static readonly AttendanceStanding Unknown = new(null, null, false);
}

internal static class GradebookAttendance
{
    private static readonly AttendancePolicy Policy = new();
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-AR");

    /// <summary>Solo aparecen las inscripciones con asistencia cargada.</summary>
    public static async Task<IReadOnlyDictionary<long, AttendanceStanding>> LoadAsync(
        IGradebookRepository repository, IReadOnlyCollection<long> enrollmentIds, CancellationToken ct)
        => (await repository.GetAttendanceAsync(enrollmentIds, ct))
            .GroupBy(row => row.EnrollmentId)
            .ToDictionary(group => group.Key, group =>
            {
                var minimum = group.First().MinimumPercentage;
                var measure = Policy.Calculate(group.Select(row => (row.Status, row.Units)), minimum);
                return new AttendanceStanding(measure.Percentage, minimum, measure.IsAtRisk);
            });

    public static string Describe(FinalBlock block, AttendanceStanding standing) => block switch
    {
        FinalBlock.LowAttendance => string.Format(Spanish,
            "Libre por asistencia: {0:0.##} % (mínimo {1:0.##} %).", standing.Percentage, standing.Minimum),
        FinalBlock.AllPartialsFailed => "Libre: desaprobó todos los parciales.",
        FinalBlock.AwaitingRecovery => "Desaprobó todos los parciales: primero tiene que aprobar un recuperatorio.",
        _ => "Administración le asignó la condición Libre."
    };
}
