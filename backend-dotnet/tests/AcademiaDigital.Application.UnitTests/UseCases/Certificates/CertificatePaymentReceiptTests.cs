using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Application.UseCases.Certificates;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.Certificates;

public sealed class CertificatePaymentReceiptTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Pdf = "%PDF-1.4 comprobante"u8.ToArray();

    private static CertificateRequest Request(CertificateKind kind = CertificateKind.RegularStudent,
        CertificateStatus status = CertificateStatus.Pending, long userId = 10)
        => new() { Id = 5, UserId = userId, Kind = kind, Status = status, CertificateType = "Certificado de alumno regular" };

    [Fact]
    public void Attach_OnlyRegularStudentCertificatesAcceptReceipt()
    {
        var request = Request(kind: CertificateKind.Transcript);
        Assert.Throws<InvalidOperationException>(() => request.AttachPaymentReceipt("k", "application/pdf", "c.pdf", Now.UtcDateTime));
        Assert.False(request.HasPaymentReceipt);
    }

    [Fact]
    public void Attach_OnlyWhilePending()
    {
        var request = Request(status: CertificateStatus.Approved);
        Assert.Throws<InvalidOperationException>(() => request.AttachPaymentReceipt("k", "application/pdf", "c.pdf", Now.UtcDateTime));
    }

    [Fact]
    public async Task Handler_StoresReceiptOfOwnPendingRequest()
    {
        var request = Request();
        var repository = Substitute.For<ICertificateRequestRepository>();
        repository.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(request);
        repository.FindForUpdateAsync(5, Arg.Any<CancellationToken>()).Returns(request);
        var storage = Substitute.For<IFileStorage>();
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(0));
        var handler = new AttachCertificatePaymentReceiptCommandHandler(repository, storage, new InlineUnitOfWork(), new FixedTimeProvider(Now));

        var result = await handler.Handle(new AttachCertificatePaymentReceiptCommand(5, 10, "Comprobante pago.pdf", Pdf));

        Assert.True(result.HasPaymentReceipt);
        Assert.Equal("Comprobante pago.pdf", result.PaymentReceiptFileName);
        Assert.StartsWith("certificate-requests/5/payment-receipt/", request.PaymentReceiptStorageKey);
        Assert.Equal("application/pdf", request.PaymentReceiptContentType);
    }

    [Fact]
    public async Task Handler_RequestOfAnotherUser_IsNotFound_AndNothingIsStored()
    {
        var repository = Substitute.For<ICertificateRequestRepository>();
        repository.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Request(userId: 99));
        var storage = Substitute.For<IFileStorage>();
        var handler = new AttachCertificatePaymentReceiptCommandHandler(repository, storage, new InlineUnitOfWork(), new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            handler.Handle(new AttachCertificatePaymentReceiptCommand(5, 10, "c.pdf", Pdf)));
        await storage.DidNotReceiveWithAnyArgs().SaveAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Get_StaffCanReadReceiptOfAnyRequest_OthersCannot()
    {
        var request = Request(userId: 10);
        request.AttachPaymentReceipt("certificate-requests/5/payment-receipt/x.pdf", "application/pdf", "c.pdf", Now.UtcDateTime);
        var repository = Substitute.For<ICertificateRequestRepository>();
        repository.FindByIdAsync(5, Arg.Any<CancellationToken>()).Returns(request);
        var storage = Substitute.For<IFileStorage>();
        storage.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFile(Pdf, "application/pdf", "c.pdf"));
        var handler = new GetCertificatePaymentReceiptQueryHandler(repository, storage);

        var file = await handler.Handle(new GetCertificatePaymentReceiptQuery(5, ActorUserId: 1, IsStaff: true));
        Assert.Equal("application/pdf", file.ContentType);
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            handler.Handle(new GetCertificatePaymentReceiptQuery(5, ActorUserId: 77, IsStaff: false)));
    }

    private sealed class InlineUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);
        public Task<T> ExecuteInSerializableTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default) => operation(ct);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
