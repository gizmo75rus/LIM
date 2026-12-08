using LIM.ApplicationCore.Models;
using LIM.Infrastructure.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LIM.Infrastructure.Data.Configuration;

public class TestCatalogConfiguration : IEntityTypeConfiguration<TestCatalog>
{
    public void Configure(EntityTypeBuilder<TestCatalog> builder)
    {
        builder.HasKey(x => x.Id);

        builder.IsJournaled();

        builder.Property(x => x.Name)
            .IsString(250);

        builder.Property(x => x.LisTestId)
            .IsString(50);

        builder.Property(x => x.MisTestId)
            .IsString(50);

        builder.Property(x => x.Code)
            .IsString(10);

        builder.HasOne(x => x.Instrument)
            .WithMany(x => x.TestCatalogs)
            .HasForeignKey(x => x.InstrumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
