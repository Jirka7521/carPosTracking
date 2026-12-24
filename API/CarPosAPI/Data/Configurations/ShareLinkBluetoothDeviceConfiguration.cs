using CarPosAPI.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarPosAPI.Data.Configurations;

/// <summary>EF mapping for <see cref="ShareLinkBluetoothDevice"/>. Explicit snake_case names.</summary>
public sealed class ShareLinkBluetoothDeviceConfiguration : IEntityTypeConfiguration<ShareLinkBluetoothDevice>
{
    /// <summary>Configures the share_link_bluetooth_devices table.</summary>
    /// <param name="builder">Type builder supplied by EF Core.</param>
    public void Configure(EntityTypeBuilder<ShareLinkBluetoothDevice> builder)
    {
        builder.ToTable("share_link_bluetooth_devices");

        builder.HasKey(choice => new { choice.ShareLinkId, choice.BluetoothDeviceId });

        builder.Property(choice => choice.ShareLinkId)
            .HasColumnName("share_link_id");

        builder.Property(choice => choice.BluetoothDeviceId)
            .HasColumnName("bluetooth_device_id");

        builder.HasOne(choice => choice.ShareLink)
            .WithMany(link => link.BluetoothDevices)
            .HasForeignKey(choice => choice.ShareLinkId)
            .OnDelete(DeleteBehavior.Cascade);

        // Cascade is safe because share_links.require_bluetooth outlives these rows: a link
        // that loses its last device shows nothing instead of everything.
        builder.HasOne(choice => choice.BluetoothDevice)
            .WithMany()
            .HasForeignKey(choice => choice.BluetoothDeviceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(choice => choice.BluetoothDeviceId)
            .HasDatabaseName("ix_share_link_bluetooth_devices_bluetooth_device_id");
    }
}
