using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
    {
        public void Configure(EntityTypeBuilder<StockTransfer> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });
            builder.Property<uint>("xmin").IsRowVersion();

            builder.HasIndex(t => new { t.CompanyId, t.ReversalOfTransferId })
                .IsUnique()
                .HasFilter("\"ReversalOfTransferId\" IS NOT NULL");

            builder.HasOne(t => t.ReversalOfTransfer)
                .WithMany()
                .HasForeignKey(t => new { t.ReversalOfTransferId, t.CompanyId })
                .HasPrincipalKey(t => new { t.Id, t.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(t => t.FinancialYear)
                .WithMany()
                .HasForeignKey(t => new { t.FinancialYearId, t.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.ToTable(tb =>
            {
                tb.HasCheckConstraint(
                    "CK_StockTransfer_Reversal",
                    "(\"TransferType\" = 'Normal' AND \"ReversalOfTransferId\" IS NULL) OR (\"TransferType\" = 'Reversal' AND \"ReversalOfTransferId\" IS NOT NULL)");
                tb.HasCheckConstraint(
                    "CK_StockTransfer_SelfRef",
                    "\"Id\" != \"ReversalOfTransferId\"");
            });
        }
    }
}
