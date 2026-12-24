using CarPosAPI.Dtos;
using CarPosAPI.Services.Bluetooth;
using CarPosAPI.Services.Ingest;

namespace CarPosAPI.Tests;

/// <summary>
/// The life of a pairing session: one per tracker, only forward, and gone on time - what a
/// scan found belongs to strangers and must not linger.
/// </summary>
public sealed class BluetoothPairingStoreTests
{
    private const int Owner = 7;

    private static readonly Guid s_device = Guid.NewGuid();
    private static readonly DateTime s_start = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private static readonly BluetoothCandidateDto s_phone =
        new BluetoothCandidateDto(3, "Galaxy S24", BluetoothCategoryNames.Phone, -50, true);

    private static BluetoothPairingSession Scanning(BluetoothPairingStore store, BluetoothPairingSession session)
    {
        return store.Advance(
            s_device,
            session.Id,
            s_start,
            current => BluetoothTrackerSync.NextStep(
                current,
                new ValidatedBluetoothPairing(session.Id, BluetoothPairingStateNames.Scanning, [s_phone])))!;
    }

    [Fact]
    public void OnlyOneSessionRunsPerTracker()
    {
        BluetoothPairingStore store = new BluetoothPairingStore();

        Assert.NotNull(store.TryStart(s_device, Owner, s_start));
        Assert.Null(store.TryStart(s_device, 8, s_start));
        Assert.NotNull(store.TryStart(Guid.NewGuid(), 8, s_start));
    }

    [Fact]
    public void ASleepingTrackerIsWaitedForThenGivenUpOn()
    {
        BluetoothPairingStore store = new BluetoothPairingStore();
        store.TryStart(s_device, Owner, s_start);

        DateTime expiry = s_start + BluetoothPairingStore.WaitingLifetime;
        Assert.True(store.Get(s_device, expiry.AddSeconds(-1))!.IsActive);

        BluetoothPairingSession expired = store.Get(s_device, expiry)!;
        Assert.Equal(BluetoothPairingStateNames.Failed, expired.State);
        Assert.Equal(BluetoothPairingFailureNames.TrackerSilent, expired.Failure);

        Assert.Null(store.Get(s_device, expiry + BluetoothPairingStore.OutcomeLifetime));
    }

    [Fact]
    public void WhatAScanFoundIsDroppedWhenTheSessionEnds()
    {
        BluetoothPairingStore store = new BluetoothPairingStore();
        BluetoothPairingSession session = Scanning(store, store.TryStart(s_device, Owner, s_start)!);
        Assert.Single(session.Candidates);

        BluetoothPairingSession expired = store.Get(s_device, s_start + BluetoothPairingStore.ActiveLifetime)!;

        Assert.Equal(BluetoothPairingFailureNames.Timeout, expired.Failure);
        Assert.Empty(expired.Candidates);
        // And a new one may start at once, without waiting for the outcome to be forgotten.
        Assert.NotNull(store.TryStart(s_device, 8, s_start + BluetoothPairingStore.ActiveLifetime));
    }

    [Fact]
    public void AReportForAnotherSessionChangesNothing()
    {
        BluetoothPairingStore store = new BluetoothPairingStore();
        store.TryStart(s_device, Owner, s_start);

        Assert.Null(store.Advance(s_device, Guid.NewGuid(), s_start, current => current.Fail("error")));
        Assert.True(store.Get(s_device, s_start)!.IsActive);
    }

    [Fact]
    public void AScanReportThatCrossesAChoiceDoesNotUndoIt()
    {
        BluetoothPairingSession chosen = new BluetoothPairingSession(Guid.NewGuid(), s_device, Owner, s_start, s_start)
        {
            State = BluetoothPairingStateNames.Pairing,
            Reference = Guid.NewGuid(),
        };

        Assert.Null(BluetoothTrackerSync.NextStep(
            chosen,
            new ValidatedBluetoothPairing(chosen.Id, BluetoothPairingStateNames.Scanning, [s_phone])));
    }

    [Fact]
    public void ACodeIsShownOnlyForTheDeviceThatWasChosen()
    {
        BluetoothPairingSession chosen = new BluetoothPairingSession(Guid.NewGuid(), s_device, Owner, s_start, s_start)
        {
            State = BluetoothPairingStateNames.Pairing,
            Reference = Guid.NewGuid(),
        };

        Assert.Null(BluetoothTrackerSync.NextStep(
            chosen,
            new ValidatedBluetoothPairing(
                chosen.Id, BluetoothPairingStateNames.Confirm, Code: "123456", Reference: Guid.NewGuid())));

        BluetoothPairingSession confirming = BluetoothTrackerSync.NextStep(
            chosen,
            new ValidatedBluetoothPairing(
                chosen.Id, BluetoothPairingStateNames.Confirm, Code: "123456", Reference: chosen.Reference))!;
        Assert.Equal(BluetoothPairingStateNames.Confirm, confirming.State);
        Assert.Equal("123456", confirming.Code);
    }

    [Fact]
    public void OnlyWhoStartedItSeesWhatWasFound()
    {
        BluetoothPairingSession session = new BluetoothPairingSession(Guid.NewGuid(), s_device, Owner, s_start, s_start)
        {
            State = BluetoothPairingStateNames.Confirm,
            Candidates = [s_phone],
            SelectedCandidate = 3,
            Code = "123456",
        };

        BluetoothPairingDto own = BluetoothPairingService.ToDto(session, Owner);
        BluetoothPairingDto other = BluetoothPairingService.ToDto(session, Owner + 1);

        Assert.True(own.StartedByYou);
        Assert.Equal("123456", own.Code);
        Assert.Single(own.Candidates);

        Assert.False(other.StartedByYou);
        Assert.Equal(BluetoothPairingStateNames.Confirm, other.State);
        Assert.Null(other.Code);
        Assert.Null(other.SelectedCandidate);
        Assert.Empty(other.Candidates);
    }

    [Fact]
    public void NoSessionReadsAsIdle()
    {
        Assert.Equal(BluetoothPairingStateNames.Idle, BluetoothPairingService.ToDto(null, Owner).State);
    }
}
