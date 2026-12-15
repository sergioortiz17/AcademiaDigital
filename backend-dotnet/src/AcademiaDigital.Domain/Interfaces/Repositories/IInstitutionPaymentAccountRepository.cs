using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Interfaces.Repositories;

/// <summary>Cuentas oficiales de la institución para transferir.</summary>
public interface IInstitutionPaymentAccountRepository
{
    Task<List<InstitutionPaymentAccount>> GetAllAsync(bool onlyActive, CancellationToken ct = default);
    /// <summary>Con seguimiento, para modificarla.</summary>
    Task<InstitutionPaymentAccount?> FindByIdAsync(long id, CancellationToken ct = default);
    Task<InstitutionPaymentAccount> AddAsync(InstitutionPaymentAccount account, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}
