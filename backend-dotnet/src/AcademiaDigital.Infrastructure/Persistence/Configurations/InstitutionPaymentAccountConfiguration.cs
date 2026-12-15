using AcademiaDigital.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AcademiaDigital.Infrastructure.Persistence.Configurations;

public class InstitutionPaymentAccountConfiguration : IEntityTypeConfiguration<InstitutionPaymentAccount>
{
    public void Configure(EntityTypeBuilder<InstitutionPaymentAccount> builder)
    {
        builder.ToTable("InstitutionPaymentAccounts", table =>
            table.HasCheckConstraint("ck_institution_payment_accounts_alias_or_cbu", "alias IS NOT NULL OR cbu IS NOT NULL"));

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(a => a.Label).HasColumnName("label").HasMaxLength(InstitutionPaymentAccount.MaximumLabelLength).IsRequired();
        builder.Property(a => a.Holder).HasColumnName("holder").HasMaxLength(InstitutionPaymentAccount.MaximumHolderLength).IsRequired();
        builder.Property(a => a.Bank).HasColumnName("bank").HasMaxLength(InstitutionPaymentAccount.MaximumBankLength);
        builder.Property(a => a.Alias).HasColumnName("alias").HasMaxLength(InstitutionPaymentAccount.MaximumAliasLength);
        builder.Property(a => a.Cbu).HasColumnName("cbu").HasMaxLength(22);
        builder.Property(a => a.Notes).HasColumnName("notes").HasMaxLength(InstitutionPaymentAccount.MaximumNotesLength);
        builder.Property(a => a.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at");
        builder.Property(a => a.UpdatedAt).HasColumnName("updated_at");
    }
}
