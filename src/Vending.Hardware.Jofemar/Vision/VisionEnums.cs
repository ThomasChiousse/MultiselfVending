namespace Vending.Hardware.Jofemar.Vision;

/// <summary>Op. 204 data 2.</summary>
public enum DispenseState
{
    Received = 0,
    InProgress = 1,
    WaitingForCollection = 2,
    Collected = 3,
    NotPerformed = 4,
    TokenNotFound = 5,
    QueueFull = 6,
    ChannelNotConnected = 7,
    SelectionNotConfigured = 8,
    Failed = 9,
    CollectionTimeout = 10,
    InElevatorNotBlocking = 11,
    RemovedFromQueue = 12,
    Expired = 13,
}

/// <summary>Op. 204 data 4 (extended data, enable with op. 116).</summary>
public enum DispenseDetail
{
    None = 0,
    DoorOpen = 1,
    MachineNotAvailable = 2,
    ProductSensorError = 3,
    MotorConsumptionError = 4,
    SoldOut = 5,
    SensorTestDeviceError = 6,
    MarkedSoldOutAfterAttempt = 7,
    ElevatorCannotReachTray = 8,
    TrayStandbyNotFound = 9,
    MachineResetDuringDispense = 10,
    CommunicationProblem = 11,
    CommunicationLostDuringDispense = 12,
    SelectionNotVision = 13,
    PerishableExpired = 14,
    ElevatorPassedStandbyNotCollection = 20,
}

/// <summary>Op. 201 data 5.</summary>
public enum MachineAvailability
{
    Free = 0,
    Busy = 1,
    Dispensing = 2,
    ProductDetectorBlocked = 3,
    ElevatorInCollectionPosition = 4,
}

/// <summary>Op. 202 data 4.</summary>
public enum ChannelState
{
    NotConnected = 0,
    InServiceWithProduct = 1,
    SoldOut = 2,
    Faulty = 3,
}

public static class DispenseStateExtensions
{
    /// <summary>The token is finished: nothing more will happen for it.</summary>
    public static bool IsFinal(this DispenseState s) => s is not (DispenseState.Received or DispenseState.InProgress
        or DispenseState.WaitingForCollection or DispenseState.InElevatorNotBlocking);

    /// <summary>The product physically left the channel (collected or not).</summary>
    public static bool ProductLeftChannel(this DispenseState s) => s is DispenseState.WaitingForCollection
        or DispenseState.Collected or DispenseState.CollectionTimeout or DispenseState.InElevatorNotBlocking;
}
