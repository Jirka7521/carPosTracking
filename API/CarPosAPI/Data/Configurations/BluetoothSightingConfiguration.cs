using CarPosAPI.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarPosAPI.Data.Configurations;

/// <summary>EF mapping for <see cref="BluetoothSighting"/>. Explicit snake_case names.</summary>
public sealed class BluetoothSightingConfiguration : IEntityTypeConfiguration<BluetoothSighting>
{
    /// <summary>Configures the bluetooth_sightings table.</summary>
    /// <param name="builder">Type builder supplied by EF Core.</param>
    public void Configure(EntityTypeBuilder<BluetoothSighting> builder)
    {
        builder.ToTable("bluetooth_sightings");

        builder.HasKey(sighting => new { sighting.SearchId, sighting.BluetoothDeviceId });

        builder.Property(sighting => sighting.SearchId)
            .HasColumnName("search_id");

        builder.Property(sighting => sighting.BluetoothDeviceId)
            .HasColumnName("bluetooth_device_id");

        builder.HasOne(sighting => sighting.Search)
            .WithMany(search => search.Sightings)
            .HasForeignKey(sighting => sighting.SearchId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(sighting => sighting.BluetoothDevice)
            .WithMany()
            .HasForeignKey(sighting => sighting.BluetoothDeviceId)
            .OnDelete(DeleteBehavior.Cascade);

        // "When was this device last seen" - the known-device list.
        builder.HasIndex(sighting => sighting.BluetoothDeviceId)
            .HasDatabaseName("ix_bluetooth_sightings_bluetooth_device_id");
    }
}
