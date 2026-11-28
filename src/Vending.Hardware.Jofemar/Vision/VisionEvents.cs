using Vending.Domain.Stock;

namespace Vending.Hardware.Jofemar.Vision;

/// <summary>Something the JSD reported (an answer or an unsolicited notification).</summary>
public abstract record VisionEvent(ushort Opcode);

public sealed record MachineStatusReport(int Machine, int Communication, bool InService, bool DoorClosed,
    MachineAvailability Availability, bool LightOn, decimal? Temperature) : VisionEvent(201)
{
    public bool IsConnected => Communication == 1;
}

public sealed record ChannelStatusReport(int Machine, int Tray, int Channel, ChannelState State) : VisionEvent(202);

public sealed record SelectionStatusReport(int Selection, int Status) : VisionEvent(203);

public sealed record DispenseStatusReport(string Token, DispenseState State, ChannelAddress? Channel, DispenseDetail? Detail)
    : VisionEvent(204);

public sealed record MachineIdentificationReport(int Machine, string Model, string SerialNumber, string Firmware) : VisionEvent(207);

public sealed record MachineTemperatureReport(int Machine, decimal? Setpoint, decimal? Product, decimal? Air, bool? CoolUnitOn)
    : VisionEvent(208);

/// <summary>Op. 209. Event numbers 1–8 are the documented faults (product detector, motors, channel, temperature, elevator...).</summary>
public sealed record MachineEventReport(int Machine, int EventNumber, bool Active) : VisionEvent(209);

public sealed record FaultStatusReport(int Machine, int Mode, int FaultNumber, int? Occurrences, int? PartialOccurrences,
    int? ActiveMinutes, string? LastActivation) : VisionEvent(215);

public sealed record DispenseQueueReport(int Free, int InProgress, int Pending) : VisionEvent(216);

public sealed record ActiveFaultsReport(int Machine, IReadOnlyList<int> Faults) : VisionEvent(219);

/// <summary>Op. 220: 0 = JSD has restarted, 1 = reset about to happen.</summary>
public sealed record JsdResetReport(int Status) : VisionEvent(220);

/// <summary>Op. 200: the JSD rejected the format of a command we sent.</summary>
public sealed record FormatWarning(IReadOnlyList<string> Fields) : VisionEvent(200);

/// <summary>Op. 300/301/302: licence blocked/inactive, or direct dispensing forbidden.</summary>
public sealed record LicenseError(ushort Code, IReadOnlyList<string> Fields) : VisionEvent(Code);

/// <summary>Answers we do not model with a dedicated type yet (205, 206, 210–214, 217, 218, 221, 222).</summary>
public sealed record OtherVisionAnswer(ushort Code, IReadOnlyList<string> Fields) : VisionEvent(Code);
