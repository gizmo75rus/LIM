using LIM.ApplicationCore.Models;
using LIM.Infrastructure.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LIM.Infrastructure.Data.Configuration;

public class ResearchConfiguration : IEntityTypeConfiguration<Research>
{
    public void Configure(EntityTypeBuilder<Research> builder)
    {
        builder.HasKey(x => x.Id);

        builder.IsJournaled();
        
        builder.Property(x => x.Code)
            .IsString(10);
        
        builder.Property(x => x.LisTestId)
            .IsString(50);

        builder.Property(x => x.MisTestId)
            .IsString(50);

        builder.Property(x => x.Name)
            .IsString(250);

        // Composite unique key: (ConsumerInstrumentId, TestId)
        builder.HasIndex(x => new { x.ConsumerInstrumentId, x.TestId })
            .IsUnique();

        // Справочник прибора сохраняет ссылку на мастер-каталог и историю настройки.
        builder.HasOne(x => x.TestCatalog)
            .WithMany()
            .HasForeignKey(x => x.TestId)
            .OnDelete(DeleteBehavior.Restrict);

        // ConsumerInstrumentId обязателен; удаление прибора с настройками запрещено.
        builder.HasOne(x => x.ConsumerDevice)
            .WithMany(x => x.Researchs)
            .HasForeignKey(x => x.ConsumerInstrumentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
