namespace CarPosAPI.Dtos;

/// <summary>One known device seen during a trip.</summary>
/// <param name="Id">Its id. The device may have been removed since.</param>
/// <param name="Name">Its current name.</param>
/// <param name="Category">See <see cref="BluetoothCategoryNames"/>.</param>
/// <param name="Protection">See <see cref="BluetoothProtectionNames"/>.</param>
/// <param name="SeenCount">
/// How many of the trip's searches found it; equal to the trip's search count when it was
/// there the whole way.
/// </param>
/// <param name="Spans">When it was there, in order.</param>
public sealed record TripBluetoothDeviceDto(
    Guid Id,
    string Name,
    string Category,
    string Protection,
    int SeenCount,
    IReadOnlyList<TripBluetoothSpanDto> Spans);
