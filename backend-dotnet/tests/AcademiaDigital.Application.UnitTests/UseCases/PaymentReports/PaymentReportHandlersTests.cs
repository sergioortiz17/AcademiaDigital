using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Application.UseCases.PaymentReports;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using NSubstitute;
using Xunit;

namespace AcademiaDigital.Application.UnitTests.UseCases.PaymentReports;

public sealed class PaymentReportHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 15);
    private static readonly byte[] Pdf = "%PDF-1.4 comprobante"u8.ToArray();

    private static Student Student(long id = 7, long userId = 70, string name = "Ana", string last = "Pérez") => new()
    {
        Id = id, UserId = userId, User = new User { Id = userId, Username = name, LastName = last, Dni = "30111222" }
    };

    private static StudentPaymentReport Saved(Student student, long id = 1, PaymentConceptType concept = PaymentConceptType.Cooperadora)
    {
        var report = StudentPaymentReport.Create(student.Id, concept, null, 1500m, Today, Today, Now.UtcDateTime);
        report.Id = id;
        report.Student = student;
        return report;
    }

    [Fact]
    public async Task Student_reports_a_payment_with_receipt_stored_under_their_folder()
    {
        var students = Substitute.For<IStudentRepository>();
        students.FindByUserIdAsync(70, Arg.Any<CancellationToken>()).Returns(Student());
        var reports = Substitute.For<IStudentPaymentReportRepository>();
        reports.AddAsync(Arg.Any<StudentPaymentReport>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<StudentPaymentReport>());
        var storage = Substitute.For<IFileStorage>();
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(0));
        var handler = new ReportStudentPaymentCommandHandler(students, reports, storage, new FixedTimeProvider(Now));

        var dto = await handler.Handle(new ReportStudentPaymentCommand(
            70, PaymentConceptType.Cooperadora, null, 1500m, Today, "transferencia.pdf", Pdf));

        Assert.True(dto.HasReceipt);
        Assert.False(dto.IsVerified);
        Assert.Equal("Cooperadora", dto.ConceptLabel);
        await storage.Received(1).SaveAsync(Arg.Is<string>(k => k.StartsWith("payment-reports/7/")),
            Arg.Any<ReadOnlyMemory<byte>>(), "application/pdf", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Invalid_payment_does_not_store_the_file()
    {
        var students = Substitute.For<IStudentRepository>();
        students.FindByUserIdAsync(70, Arg.Any<CancellationToken>()).Returns(Student());
        var storage = Substitute.For<IFileStorage>();
        var handler = new ReportStudentPaymentCommandHandler(
            students, Substitute.For<IStudentPaymentReportRepository>(), storage, new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ArgumentException>(() => handler.Handle(new ReportStudentPaymentCommand(
            70, PaymentConceptType.Cooperadora, null, 0m, Today, "t.pdf", Pdf)));
        await storage.DidNotReceiveWithAnyArgs().SaveAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task Another_student_cannot_read_or_replace_the_receipt()
    {
        var owner = Student();
        var report = Saved(owner);
        report.AttachReceipt("payment-reports/7/a.pdf", "application/pdf", "a.pdf", Now.UtcDateTime);
        var students = Substitute.For<IStudentRepository>();
        students.FindByUserIdAsync(80, Arg.Any<CancellationToken>()).Returns(Student(id: 8, userId: 80));
        var reports = Substitute.For<IStudentPaymentReportRepository>();
        reports.FindByIdAsync(1, Arg.Any<CancellationToken>()).Returns(report);
        var storage = Substitute.For<IFileStorage>();
        storage.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new StoredFile(Pdf, "application/pdf", "a.pdf"));

        var read = new GetPaymentReportReceiptQueryHandler(students, reports, storage);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => read.Handle(new GetPaymentReportReceiptQuery(1, 80, IsStaff: false)));
        Assert.Equal("application/pdf", (await read.Handle(new GetPaymentReportReceiptQuery(1, 3, IsStaff: true))).ContentType);

        var attach = new AttachPaymentReportReceiptCommandHandler(students, reports, storage, new InlineUnitOfWork(), new FixedTimeProvider(Now));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => attach.Handle(new AttachPaymentReportReceiptCommand(1, 80, "b.pdf", Pdf)));
        await storage.DidNotReceiveWithAnyArgs().SaveAsync(default!, default, default!, default!, default);
    }

    [Fact]
    public async Task History_merges_reports_and_certificate_fees_newest_first_and_searches_without_accents()
    {
        var ana = Student();
        var old = Saved(ana, 1, PaymentConceptType.Enrollment);
        old.CreatedAt = Now.UtcDateTime.AddDays(-3);
        var recent = Saved(Student(8, 80, "Juan", "Gómez"), 2);
        recent.CreatedAt = Now.UtcDateTime.AddDays(-1);
        var certificate = new CertificateRequest
        {
            Id = 5, Kind = CertificateKind.RegularStudent, Status = CertificateStatus.Pending,
            CreatedAt = Now.UtcDateTime.AddDays(-2), User = ana.User
        };
        var reports = Substitute.For<IStudentPaymentReportRepository>();
        reports.GetAllAsync(Arg.Any<CancellationToken>()).Returns([old, recent]);
        var certificates = Substitute.For<ICertificateRequestRepository>();
        certificates.GetFeeRequestsAsync(Arg.Any<CancellationToken>()).Returns([certificate]);
        var handler = new GetPaymentHistoryQueryHandler(reports, certificates);

        var all = await handler.Handle(new GetPaymentHistoryQuery(null));
        Assert.Equal([2L, 5L, 1L], all.Select(i => i.Id));
        Assert.All(all, i => Assert.Equal(PaymentHistoryStates.MissingReceipt, i.State));

        var search = await handler.Handle(new GetPaymentHistoryQuery("perez inscripcion"));
        Assert.Equal(1L, Assert.Single(search).Id);
    }

    [Fact]
    public async Task Treasury_verifies_a_report_and_the_event_is_recorded()
    {
        var report = Saved(Student());
        var verifier = new User { Id = 3, Username = "Laura", LastName = "Tesorera" };
        var reports = Substitute.For<IStudentPaymentReportRepository>();
        reports.FindForUpdateAsync(1, Arg.Any<CancellationToken>()).Returns(report);
        reports.FindByIdAsync(1, Arg.Any<CancellationToken>()).Returns(_ => { report.VerifiedByUser = verifier; return report; });
        var handler = new SetPaymentVerificationCommandHandler(
            reports, Substitute.For<ICertificateRequestRepository>(), new InlineUnitOfWork(), new FixedTimeProvider(Now));

        var item = await handler.Handle(new SetPaymentVerificationCommand(PaymentHistorySources.Report, 1, true, 3));

        Assert.True(item.IsVerified);
        Assert.Equal(PaymentHistoryStates.Verified, item.State);
        Assert.Equal("Verificado por Laura Tesorera", item.Events[^1].Label);
    }

    [Fact]
    public async Task Treasury_records_a_cash_payment_that_the_student_then_sees_as_verified()
    {
        var student = Student();
        var students = Substitute.For<IStudentRepository>();
        students.FindByIdAsync(7, Arg.Any<CancellationToken>()).Returns(student);
        var reports = Substitute.For<IStudentPaymentReportRepository>();
        StudentPaymentReport? stored = null;
        reports.AddAsync(Arg.Any<StudentPaymentReport>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            stored = call.Arg<StudentPaymentReport>();
            stored.Id = 9;
            stored.Student = student;
            stored.CreatedByUser = stored.VerifiedByUser = new User { Id = 3, Username = "Laura", LastName = "Tesorera" };
            return stored;
        });
        reports.FindByIdAsync(9, Arg.Any<CancellationToken>()).Returns(_ => stored);
        var handler = new RecordTreasuryPaymentCommandHandler(students, reports, new FixedTimeProvider(Now));

        var item = await handler.Handle(new RecordTreasuryPaymentCommand(
            3, 7, PaymentConceptType.Cooperadora, null, 2000m, Today, PaymentChannel.Cash));

        Assert.Equal(PaymentHistoryStates.Verified, item.State);
        Assert.Equal("Efectivo", item.ChannelLabel);
        Assert.Equal("Laura Tesorera registró el cobro en efectivo", Assert.Single(item.Events).Label);
        Assert.True(PaymentReportMapping.ToDto(stored!).RecordedByTreasury);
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
