namespace AcademiaDigital.Domain.Entities;

/// <summary>
/// Cuenta oficial de la institución para transferir (alias y/o CBU/CVU). La carga Administración y
/// el alumno la ve en Mis pagos para copiar los datos y luego informar el pago con su comprobante.
/// </summary>
public class InstitutionPaymentAccount
{
    public const int MaximumLabelLength = 100;
    public const int MaximumHolderLength = 150;
    public const int MaximumBankLength = 100;
    public const int MaximumAliasLength = 50;
    public const int MaximumNotesLength = 300;

    public long Id { get; set; }
    /// <summary>Para qué es (por ejemplo, «Cooperadora» o «Aranceles»).</summary>
    public string Label { get; set; } = string.Empty;
    public string Holder { get; set; } = string.Empty;
    public string? Bank { get; set; }
    public string? Alias { get; set; }
    /// <summary>CBU o CVU: 22 dígitos.</summary>
    public string? Cbu { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public static InstitutionPaymentAccount Create(
        string label, string holder, string? bank, string? alias, string? cbu, string? notes, DateTime nowUtc)
    {
        var account = new InstitutionPaymentAccount { CreatedAt = nowUtc };
        account.Update(label, holder, bank, alias, cbu, notes, true, nowUtc);
        return account;
    }

    public void Update(string label, string holder, string? bank, string? alias, string? cbu, string? notes, bool isActive, DateTime nowUtc)
    {
        var cleanLabel = Required(label, "Indique para qué es la cuenta (por ejemplo, Cooperadora).", MaximumLabelLength);
        var cleanHolder = Required(holder, "Indique el titular de la cuenta.", MaximumHolderLength);
        var cleanBank = Optional(bank, MaximumBankLength, "banco");
        var cleanAlias = Optional(alias, MaximumAliasLength, "alias");
        var cleanCbu = cbu is null ? null : new string(cbu.Where(ch => !char.IsWhiteSpace(ch) && ch != '-').ToArray());
        if (string.IsNullOrEmpty(cleanCbu)) cleanCbu = null;
        if (cleanAlias is null && cleanCbu is null)
            throw new ArgumentException("Cargue el alias o el CBU/CVU.");
        if (cleanAlias is not null && !cleanAlias.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '.' || ch == '-'))
            throw new ArgumentException("El alias solo admite letras, números, puntos y guiones.");
        if (cleanAlias is { Length: < 6 })
            throw new ArgumentException("El alias tiene que tener al menos 6 caracteres.");
        if (cleanCbu is not null && (cleanCbu.Length != 22 || !cleanCbu.All(char.IsAsciiDigit)))
            throw new ArgumentException("El CBU/CVU tiene que tener 22 números.");

        Label = cleanLabel;
        Holder = cleanHolder;
        Bank = cleanBank;
        Alias = cleanAlias;
        Cbu = cleanCbu;
        Notes = Optional(notes, MaximumNotesLength, "aclaración");
        IsActive = isActive;
        UpdatedAt = nowUtc;
    }

    private static string Required(string? value, string message, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(message);
        var clean = value.Trim();
        if (clean.Length > max) throw new ArgumentException($"El texto admite hasta {max} caracteres.");
        return clean;
    }

    private static string? Optional(string? value, int max, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = value.Trim();
        if (clean.Length > max) throw new ArgumentException($"El campo {field} admite hasta {max} caracteres.");
        return clean;
    }
}
