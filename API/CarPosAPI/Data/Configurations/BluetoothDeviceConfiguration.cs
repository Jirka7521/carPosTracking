using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarPosAPI.Data.Configurations;

/// <summary>
/// EF mapping for <see cref="BluetoothDevice"/>. Explicit snake_case names, as everywhere
/// else in this schema; the CHECK constraints pin the two text vocabularies.
/// </summary>
public sealed class BluetoothDeviceConfiguration : IEntityTypeConfiguration<BluetoothDevice>
{
    /// <summary>Longest category or protection word ("computer", "copyable"), with room to spare.</summary>
    private const int WordMaxLength = 16;

    /// <summary>Configures the bluetooth_devices table.</summary>
    /// <param name="builder">Type builder supplied by EF Core.</param>
    public void Configure(EntityTypeBuilder<BluetoothDevice> builder)
    {
        builder.ToTable("bluetooth_devices", table =>
        {
            table.HasCheckConstraint(
                "ck_bluetooth_devices_category",
                "category IN ('phone', 'watch', 'audio', 'tag', 'computer', 'other')");
            table.HasCheckConstraint(
                "ck_bluetooth_devices_protection",
                "protection IN ('secure', 'weak', 'copyable')");
        });

        builder.HasKey(device => device.Id);

        // The API picks the id before it asks the tracker to pair, so the database never does.
        builder.Property(device => device.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(device => device.DeviceId)
            .HasColumnName("device_id")
            .IsRequired();

        builder.Property(device => device.Name)
            .HasColumnName("name")
            .HasMaxLength(BluetoothRules.MaxNameLength)
            .IsRequired();

        builder.Property(device => device.Category)
            .HasColumnName("category")
            .HasMaxLength(WordMaxLength)
            .IsRequired();

        builder.Property(device => device.Protection)
            .HasColumnName("protection")
            .HasMaxLength(WordMaxLength)
            .IsRequired();

        builder.Property(device => device.AddedByUserId)
            .HasColumnName("added_by_user_id");

        builder.Property(device => device.AddedAt)
            .HasColumnName("added_at")
            .IsRequired();

        builder.Property(device => device.RemovedByUserId)
            .HasColumnName("removed_by_user_id");

        builder.Property(device => device.RemovedAt)
            .HasColumnName("removed_at");

        builder.Property(device => device.ErasedOnTrackerAt)
            .HasColumnName("erased_on_tracker_at");

        builder.Property(device => device.MissingSince)
            .HasColumnName("missing_since");

        // Personal data, like positions: the account-erasure path deletes it explicitly
        // before the tracker, so nothing may cascade it away by accident.
        builder.HasOne(device => device.Device)
            .WithMany()
            .HasForeignKey(device => device.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        // Erasing an account must not take a shared tracker's devices with it: the device
        // stays, the link to the person goes.
        builder.HasOne(device => device.AddedBy)
            .WithMany()
            .HasForeignKey(device => device.AddedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(device => device.RemovedBy)
            .WithMany()
            .HasForeignKey(device => device.RemovedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(device => device.DeviceId)
            .HasDatabaseName("ix_bluetooth_devices_device_id");
    }
}
