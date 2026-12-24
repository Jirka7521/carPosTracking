using CarPosAPI.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarPosAPI.Data.Configurations;

/// <summary>EF mapping for <see cref="BluetoothSearch"/>. Explicit snake_case names.</summary>
public sealed class BluetoothSearchConfiguration : IEntityTypeConfiguration<BluetoothSearch>
{
    /// <summary>Longest trigger word ("accelerometer"), with room to spare.</summary>
    private const int TriggerMaxLength = 16;

    /// <summary>Configures the bluetooth_searches table.</summary>
    /// <param name="builder">Type builder supplied by EF Core.</param>
    public void Configure(EntityTypeBuilder<BluetoothSearch> builder)
    {
        builder.ToTable("bluetooth_searches", table =>
            table.HasCheckConstraint(
                "ck_bluetooth_searches_trigger",
                "trigger IN ('accelerometer', 'interval')"));

        builder.HasKey(search => search.Id);

        builder.Property(search => search.Id)
            .HasColumnName("id");

        builder.Property(search => search.DeviceId)
            .HasColumnName("device_id")
            .IsRequired();

        builder.Property(search => search.EventId)
            .HasColumnName("event_id")
            .IsRequired();

        builder.Property(search => search.OccurredAt)
            .HasColumnName("occurred_at")
            .IsRequired();

        builder.Property(search => search.TimeKnown)
            .HasColumnName("time_known")
            .IsRequired();

        builder.Property(search => search.Trigger)
            .HasColumnName("trigger")
            .HasMaxLength(TriggerMaxLength)
            .IsRequired();

        builder.Property(search => search.FoundAny)
            .HasColumnName("found_any")
            .IsRequired();

        builder.HasOne(search => search.Device)
            .WithMany()
            .HasForeignKey(search => search.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        // Cascade, so both erasure paths - which delete device_events - take the searches
        // with the log entries that describe them.
        builder.HasOne(search => search.Event)
            .WithOne()
            .HasForeignKey<BluetoothSearch>(search => search.EventId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(search => search.EventId)
            .IsUnique()
            .HasDatabaseName("ux_bluetooth_searches_event_id");

        // Every read is "this tracker, in this window" or "this tracker's latest".
        builder.HasIndex(search => new { search.DeviceId, search.OccurredAt })
            .HasDatabaseName("ix_bluetooth_searches_device_id_occurred_at");
    }
}
