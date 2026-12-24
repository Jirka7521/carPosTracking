using CarPosAPI.Dtos;
using CarPosAPI.Services.Bluetooth;

namespace CarPosAPI.Tests;

/// <summary>
/// Who was in the car on a trip. The two mistakes that matter are opposite ones: raising the
/// alert on somebody's own drive, and clearing it for a thief.
/// </summary>
public sealed class BluetoothPresenceCalculatorTests
{
    private static readonly DateTime s_departure = new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime s_end = s_departure.AddMinutes(45);

    private static readonly KnownBluetoothDevice s_phone = Known("Phone");
    private static readonly KnownBluetoothDevice s_watch = Known("Watch");

    private static KnownBluetoothDevice Known(string name, DateTime? removedAt = null)
    {
        return new KnownBluetoothDevice(
            Guid.NewGuid(),
            name,
            BluetoothCategoryNames.Phone,
            BluetoothProtectionNames.Secure,
            s_departure.AddDays(-30),
            removedAt);
    }

    private static SearchRecord Search(double minutes, string trigger, params KnownBluetoothDevice[] found)
    {
        return new SearchRecord(
            s_departure.AddMinutes(minutes),
            trigger,
            found.Select(device => device.Id).ToList());
    }

    private static TripBluetoothDto? Describe(DateTime? previousEnd, params SearchRecord[] searches)
    {
        return BluetoothPresenceCalculator.Describe(s_departure, s_end, previousEnd, searches, [s_phone, s_watch]);
    }

    [Fact]
    public void ADevicePresentThroughoutIsOneSpan()
    {
        TripBluetoothDto trip = Describe(
            null,
            Search(-1, BluetoothSearchTriggerNames.Accelerometer, s_phone),
            Search(10, BluetoothSearchTriggerNames.Interval, s_phone),
            Search(20, BluetoothSearchTriggerNames.Interval, s_phone, s_watch),
            Search(30, BluetoothSearchTriggerNames.Interval, s_phone))!;

        Assert.Equal(TripBluetoothStatusNames.Known, trip.Status);
        Assert.Equal(4, trip.SearchCount);
        Assert.Equal(0, trip.EmptySearchCount);
        Assert.Equal(["Phone", "Watch"], trip.Devices.Select(device => device.Name));

        TripBluetoothDeviceDto phone = trip.Devices[0];
        Assert.Equal(4, phone.SeenCount);
        // The search before the car left counts from the departure, not from before the trip.
        Assert.Equal([new TripBluetoothSpanDto(s_departure, s_departure.AddMinutes(30))], phone.Spans);
        Assert.Equal(
            [new TripBluetoothSpanDto(s_departure.AddMinutes(20), s_departure.AddMinutes(20))],
            trip.Devices[1].Spans);
    }

    [Fact]
    public void ADeviceThatGotOutAndBackInHasTwoSpans()
    {
        TripBluetoothDto trip = Describe(
            null,
            Search(1, BluetoothSearchTriggerNames.Interval, s_phone),
            Search(11, BluetoothSearchTriggerNames.Interval),
            Search(21, BluetoothSearchTriggerNames.Interval, s_phone),
            Search(31, BluetoothSearchTriggerNames.Interval, s_phone))!;

        Assert.Equal(1, trip.EmptySearchCount);
        Assert.Equal(
            [
                new TripBluetoothSpanDto(s_departure.AddMinutes(1), s_departure.AddMinutes(1)),
                new TripBluetoothSpanDto(s_departure.AddMinutes(21), s_departure.AddMinutes(31)),
            ],
            Assert.Single(trip.Devices).Spans);
    }

    [Fact]
    public void ATripWhereEverySearchCameUpEmptyIsTheAlert()
    {
        TripBluetoothDto trip = Describe(null, Search(0, BluetoothSearchTriggerNames.Accelerometer))!;

        Assert.Equal(TripBluetoothStatusNames.None, trip.Status);
        Assert.Empty(trip.Devices);
    }

    [Fact]
    public void ATripWithoutSearchesIsNotAnAlert()
    {
        Assert.Equal(TripBluetoothStatusNames.NoData, Describe(null)!.Status);
    }

    [Fact]
    public void ATripBeforeAnyDeviceWasKnownSaysNothing()
    {
        KnownBluetoothDevice later = s_phone with { AddedAt = s_end.AddMinutes(1) };
        KnownBluetoothDevice gone = s_phone with { RemovedAt = s_departure.AddMinutes(-1) };

        Assert.Null(BluetoothPresenceCalculator.Describe(s_departure, s_end, null, [], [later, gone]));
    }

    [Fact]
    public void OnlyMovementCountsBeforeTheDeparture()
    {
        // An interval search belongs to a car already moving - to the trip before.
        Assert.Equal(
            TripBluetoothStatusNames.NoData,
            Describe(null, Search(-3, BluetoothSearchTriggerNames.Interval, s_phone))!.Status);

        // And movement long before the departure was somebody loading the boot.
        Assert.Equal(
            TripBluetoothStatusNames.NoData,
            Describe(null, Search(-11, BluetoothSearchTriggerNames.Accelerometer, s_phone))!.Status);
    }

    [Fact]
    public void APhoneFromTheTripBeforeDoesNotVouchForThisOne()
    {
        // The owner drove for three minutes and got out; two minutes later somebody else
        // drove off. Both departures are within the lead of the second.
        TripBluetoothDto trip = Describe(
            s_departure.AddMinutes(-2),
            Search(-5, BluetoothSearchTriggerNames.Accelerometer, s_phone),
            Search(0, BluetoothSearchTriggerNames.Accelerometer))!;

        Assert.Equal(TripBluetoothStatusNames.None, trip.Status);
        Assert.Equal(1, trip.SearchCount);
    }

    [Fact]
    public void ASearchAfterTheEndBelongsToNobody()
    {
        Assert.Equal(
            TripBluetoothStatusNames.NoData,
            Describe(null, Search(46, BluetoothSearchTriggerNames.Interval, s_phone))!.Status);
    }

    [Fact]
    public void ADeviceRemovedSinceIsStillNamed()
    {
        KnownBluetoothDevice removed = Known("Old phone", s_end.AddDays(1));

        TripBluetoothDto trip = BluetoothPresenceCalculator.Describe(
            s_departure,
            s_end,
            null,
            [Search(5, BluetoothSearchTriggerNames.Interval, removed)],
            [removed])!;

        Assert.Equal("Old phone", Assert.Single(trip.Devices).Name);
    }
}
