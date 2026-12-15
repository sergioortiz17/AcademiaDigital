using AcademiaDigital.Application.Interfaces;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AcademiaDigital.Infrastructure.Persistence;

public class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    /// <summary>Intentos totales ante un conflicto de concurrencia de PostgreSQL (1 + 2 reintentos).</summary>
    internal const int MaxAttempts = 3;

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        => await ExecuteAsync(operation, null, ct);

    public async Task<T> ExecuteInSerializableTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken ct = default)
        => await ExecuteAsync(operation, IsolationLevel.Serializable, ct);

    private async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        IsolationLevel? isolationLevel,
        CancellationToken ct)
    {
        // Transacción anidada: la externa decide commit, rollback y reintento.
        if (db.Database.CurrentTransaction is not null)
            return await operation(ct);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ExecuteOnceAsync(operation, isolationLevel, ct);
            }
            // PostgreSQL aborta una de dos transacciones concurrentes que chocan (40001 / 40P01):
            // la operación se vuelve a ejecutar completa, releyendo los datos, como indica su documentación.
            catch (Exception ex) when (attempt < MaxAttempts && IsConcurrencyConflict(ex) && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempt + Random.Shared.Next(0, 50)), ct);
            }
        }
    }

    private async Task<T> ExecuteOnceAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        IsolationLevel? isolationLevel,
        CancellationToken ct)
    {
        await using var transaction = isolationLevel.HasValue
            ? await db.Database.BeginTransactionAsync(isolationLevel.Value, ct)
            : await db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await operation(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch
        {
            // Si el commit ya falló, la transacción está terminada y el rollback lanza
            // "This NpgsqlTransaction has completed", que tapaba el error real.
            try { await transaction.RollbackAsync(CancellationToken.None); }
            catch (InvalidOperationException) { }
            db.ChangeTracker.Clear();
            throw;
        }
    }

    internal static bool IsConcurrencyConflict(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
                return true;
        }
        return false;
    }
}
