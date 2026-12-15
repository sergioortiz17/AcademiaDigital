using AcademiaDigital.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AcademiaDigital.Infrastructure.Persistence.Configurations;

public class StudentPaymentReportConfiguration : IEntityTypeConfiguration<StudentPaymentReport>
{
    public void Configure(EntityTypeBuilder<StudentPaymentReport> builder)
    {
        builder.ToTable("StudentPaymentReports", table =>
        {
            table.HasCheckConstraint("ck_student_payment_reports_amount", "amount > 0");
            table.HasCheckConstraint("ck_student_payment_reports_concept", "concept_type BETWEEN 1 AND 5");
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(r => r.StudentId).HasColumnName("student_id").IsRequired();
        builder.Property(r => r.ConceptType).HasColumnName("concept_type").HasConversion<int>().IsRequired();
        builder.Property(r => r.Detail).HasColumnName("detail").HasMaxLength(StudentPaymentReport.MaximumDetailLength);
        builder.Property(r => r.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(r => r.PaidOn).HasColumnName("paid_on").IsRequired();
        builder.Property(r => r.Channel).HasColumnName("channel").HasConversion<int>().IsRequired();
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(r => r.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(r => r.ReceiptStorageKey).HasColumnName("receipt_storage_key").HasMaxLength(400);
        builder.Property(r => r.ReceiptContentType).HasColumnName("receipt_content_type").HasMaxLength(100);
        builder.Property(r => r.ReceiptFileName).HasColumnName("receipt_file_name").HasMaxLength(200);
        builder.Property(r => r.ReceiptUploadedAt).HasColumnName("receipt_uploaded_at");
        builder.Property(r => r.VerifiedAt).HasColumnName("verified_at");
        builder.Property(r => r.VerifiedByUserId).HasColumnName("verified_by_user_id");
        builder.Ignore(r => r.HasReceipt);
        builder.Ignore(r => r.IsVerified);
        builder.Ignore(r => r.RecordedByTreasury);

        builder.HasIndex(r => new { r.StudentId, r.CreatedAt });
        builder.HasIndex(r => r.CreatedAt);

        builder.HasOne(r => r.Student)
               .WithMany()
               .HasForeignKey(r => r.StudentId)
               .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.CreatedByUser)
               .WithMany()
               .HasForeignKey(r => r.CreatedByUserId)
               .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.VerifiedByUser)
               .WithMany()
               .HasForeignKey(r => r.VerifiedByUserId)
               .OnDelete(DeleteBehavior.Restrict);
    }
}
