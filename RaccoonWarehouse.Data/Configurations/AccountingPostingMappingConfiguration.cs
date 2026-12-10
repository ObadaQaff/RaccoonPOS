using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaccoonWarehouse.Domain.Accounting.Operations;

namespace RaccoonWarehouse.Data.Configurations;

public sealed class AccountingPostingMappingConfiguration : IEntityTypeConfiguration<AccountingPostingMapping>
{
    public void Configure(EntityTypeBuilder<AccountingPostingMapping> builder)
    {
        builder.ToTable("AccountingPostingMappings");
        builder.Property(x => x.OperationKey).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => new { x.FiscalYearId, x.OperationKey }).IsUnique();
        builder.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.FiscalYear).WithMany().HasForeignKey(x => x.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
    }
}
