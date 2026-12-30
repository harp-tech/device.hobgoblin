using Bonsai.Harp;

namespace Harp.Hobgoblin.App.Devices;

public readonly record struct PulseSettings(uint Width, uint Period, uint Count)
{
    public bool Running => Width > 0;
}

internal sealed record PulseRegister(
    DigitalOutputs Line,
    HarpMessage Read,
    Func<PulseSettings, HarpMessage> Write,
    Func<HarpMessage, (double Time, PulseSettings Settings)> Decode);

internal static class PulseRegisters
{
    public static readonly IReadOnlyList<PulseRegister> All =
    [
        new(DigitalOutputs.GP15, HarpCommand.Read(PulseTrainGP15.Address, PulseTrainGP15.RegisterType),
            value => PulseTrainGP15.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP15.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP16, HarpCommand.Read(PulseTrainGP16.Address, PulseTrainGP16.RegisterType),
            value => PulseTrainGP16.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP16.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP17, HarpCommand.Read(PulseTrainGP17.Address, PulseTrainGP17.RegisterType),
            value => PulseTrainGP17.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP17.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP18, HarpCommand.Read(PulseTrainGP18.Address, PulseTrainGP18.RegisterType),
            value => PulseTrainGP18.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP18.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP19, HarpCommand.Read(PulseTrainGP19.Address, PulseTrainGP19.RegisterType),
            value => PulseTrainGP19.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP19.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP20, HarpCommand.Read(PulseTrainGP20.Address, PulseTrainGP20.RegisterType),
            value => PulseTrainGP20.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP20.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP21, HarpCommand.Read(PulseTrainGP21.Address, PulseTrainGP21.RegisterType),
            value => PulseTrainGP21.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP21.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
        new(DigitalOutputs.GP22, HarpCommand.Read(PulseTrainGP22.Address, PulseTrainGP22.RegisterType),
            value => PulseTrainGP22.FromPayload(MessageType.Write, new(value.Width, value.Period, value.Count)),
            message => Decode(PulseTrainGP22.GetTimestampedPayload(message),
                value => new(value.PulseWidth, value.PulsePeriod, value.PulseCount))),
    ];

    static (double Time, PulseSettings Settings) Decode<T>(Timestamped<T> payload, Func<T, PulseSettings> select)
        => (payload.Seconds, select(payload.Value));
}
