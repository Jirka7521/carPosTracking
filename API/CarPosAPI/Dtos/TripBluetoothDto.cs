namespace CarPosAPI.Dtos;

/// <summary>
/// Who was in the car on one trip, as far as the tracker's Bluetooth searches can say.
/// Computed on read like the trip's other figures, so searches that arrive late from the SD
/// card fall into place by themselves.
/// </summary>
/// <param name="Status">See <see cref="TripBluetoothStatusNames"/>.</param>
/// <param name="SearchCount">How many searches belong to the trip.</param>
/// <param name="EmptySearchCount">How many of those found no known device at all.</param>
/// <param name="Devices">The devices found, first seen first.</param>
public sealed record TripBluetoothDto(
    string Status,
    int SearchCount,
    int EmptySearchCount,
    IReadOnlyList<TripBluetoothDeviceDto> Devices);
