using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace AcademiaDigital.API.Validation;

/// <summary>
/// Respuesta de validación en español. ASP.NET devuelve por defecto mensajes en inglés y, cuando el
/// JSON no se puede leer, detalles internos ("The JSON value could not be converted to
/// AcademiaDigital.API.Controllers..."). Acá se traducen y se ocultan esos detalles.
/// </summary>
public static partial class SpanishValidationResponse
{
    private static readonly Dictionary<string, string> FieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["from"] = "Desde", ["to"] = "Hasta", ["date"] = "Fecha", ["birthDate"] = "Fecha de nacimiento",
        ["email"] = "Correo electrónico", ["password"] = "Contraseña", ["name"] = "Nombre", ["reason"] = "Motivo"
    };

    public static IActionResult Create(ActionContext context)
    {
        var hasJsonError = context.ModelState.Values.SelectMany(v => v.Errors)
            .Any(e => e.Exception is not null || IsJsonError(e.ErrorMessage));
        var errors = new Dictionary<string, string[]>();
        foreach (var (key, entry) in context.ModelState)
        {
            if (entry.Errors.Count == 0) continue;
            var messages = entry.Errors
                .Select(e => Translate(key, e.ErrorMessage, e.Exception is not null, hasJsonError))
                .Where(m => m is not null).Select(m => m!).Distinct().ToArray();
            if (messages.Length > 0) errors[key] = messages;
        }
        if (errors.Count == 0) errors[""] = ["Faltan datos o tienen un formato inválido."];
        var problem = new ValidationProblemDetails(errors)
        {
            Title = "Revise los datos enviados.",
            Status = StatusCodes.Status400BadRequest
        };
        return new BadRequestObjectResult(problem);
    }

    internal static string? Translate(string key, string message, bool fromException, bool requestHasJsonError)
    {
        var field = FieldLabel(key);
        if (fromException || IsJsonError(message))
            return string.IsNullOrEmpty(field) ? "Hay un dato con formato inválido." : $"El valor de «{field}» no es válido.";
        var m = RequiredRegex().Match(message);
        if (m.Success)
        {
            var name = m.Groups[1].Value;
            // "The request field is required" acompaña a un error de JSON: no aporta nada.
            if (name.Equals("request", StringComparison.OrdinalIgnoreCase)) return requestHasJsonError ? null : "Faltan datos obligatorios.";
            return $"El campo «{FieldLabel(name)}» es obligatorio.";
        }
        m = RangeRegex().Match(message);
        if (m.Success) return $"«{FieldLabel(m.Groups[1].Value)}» debe estar entre {m.Groups[2].Value} y {m.Groups[3].Value}.";
        m = MaxLengthRegex().Match(message);
        if (m.Success) return $"«{FieldLabel(m.Groups[1].Value)}» admite hasta {m.Groups[2].Value} caracteres.";
        m = MinLengthRegex().Match(message);
        if (m.Success) return $"«{FieldLabel(m.Groups[1].Value)}» debe tener al menos {m.Groups[2].Value} caracteres.";
        m = EmailRegex().Match(message);
        if (m.Success) return $"«{FieldLabel(m.Groups[1].Value)}» no es un correo electrónico válido.";
        return message; // los mensajes propios del sistema ya están en español
    }

    private static bool IsJsonError(string message) =>
        message.Contains("could not be converted", StringComparison.OrdinalIgnoreCase)
        || message.Contains("JSON", StringComparison.Ordinal)
        || message.Contains("is invalid after a value", StringComparison.OrdinalIgnoreCase);

    private static string FieldLabel(string key)
    {
        var last = key.Replace("$.", "").Split('.').LastOrDefault() ?? key;
        last = BracketRegex().Replace(last, "");
        return FieldNames.TryGetValue(last, out var label) ? label : last;
    }

    [GeneratedRegex(@"^The (.+?) field is required\.$")] private static partial Regex RequiredRegex();
    [GeneratedRegex(@"^The field (.+?) must be between (.+?) and (.+?)\.$")] private static partial Regex RangeRegex();
    [GeneratedRegex(@"^The field (.+?) must be a string or array type with a maximum length of '(\d+)'\.$")] private static partial Regex MaxLengthRegex();
    [GeneratedRegex(@"^The field (.+?) must be a string or array type with a minimum length of '(\d+)'\.$")] private static partial Regex MinLengthRegex();
    [GeneratedRegex(@"^The (.+?) field is not a valid e-mail address\.$")] private static partial Regex EmailRegex();
    [GeneratedRegex(@"\[\d+\]")] private static partial Regex BracketRegex();
}
