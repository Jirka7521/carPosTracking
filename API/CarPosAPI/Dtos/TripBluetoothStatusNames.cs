namespace CarPosAPI.Dtos;

/// <summary>The wire spellings of what the Bluetooth searches say about one trip.</summary>
public static class TripBluetoothStatusNames
{
    /// <summary>At least one known device was there at some point.</summary>
    public const string Known = "known";

    /// <summary>The tracker searched and never found one - the red alert.</summary>
    public const string None = "none";

    /// <summary>
    /// The tracker had known devices but no search belongs to this trip: the feature was
    /// off, or its messages have not arrived yet.
    /// </summary>
    public const string NoData = "noData";
}
