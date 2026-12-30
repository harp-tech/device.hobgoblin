using System.Runtime.Versioning;
using BFC.WebSerial;
using Bonsai.Harp;

namespace Harp.Hobgoblin.App.Devices;

public readonly record struct TimelinePoint(double Time, string Kind, int A, long B = 0, int C = 0);

[SupportedOSPlatform("browser")]
public sealed class HobgoblinSession
{
    static readonly WebSerialOptions ProtocolOptions = new()
    {
        BaudRate = 1_000_000,
        FlowControl = WebSerialFlowControl.None,
        BufferSize = 1_048_576
    };

    static readonly DigitalOutputs HardwareOutputs = DigitalOutputs.GP18 | DigitalOutputs.GP20 | DigitalOutputs.GP22;
    static readonly Dictionary<int, PulseRegister> PulseByAddress = PulseRegisters.All.ToDictionary(register => register.Read.Address);
    const int PendingLimit = 8_192;
    readonly Dictionary<DigitalOutputs, (double Time, PulseSettings Settings)> trains = [];
    readonly List<TimelinePoint> pending = [];
    WebSerialPort? port;
    HarpConnection? connection;
    (PulseRegister Register, PulseSettings Settings)? pulseWrite;
    DigitalOutputs toggledLine;
    bool timelineEnabled;
    bool outputRefreshPending;
    double lastAnalogTime = double.NegativeInfinity;
    double lastInputTime = double.NegativeInfinity;

    public event Action? Changed;
    public bool Supported { get; private set; }
    public bool Connected { get; private set; }
    public bool Busy { get; private set; }
    public string? Error { get; private set; }
    public DigitalInputs? Inputs { get; private set; }
    public DigitalOutputs? Outputs { get; private set; }
    public DigitalOutputs? Reporting { get; private set; }
    public AnalogDataPayload? Analog { get; private set; }
    public int TimelineVersion { get; private set; }
    public int DroppedPoints { get; private set; }
    public PulseSettings? Train(DigitalOutputs line) => trains.TryGetValue(line, out var train) ? train.Settings : null;

    public async Task InitializeAsync()
    {
        await SerialPorts.InitializeAsync();
        Supported = SerialPorts.IsSupported;
    }

    public async Task ConnectAsync()
    {
        if (Busy || !Supported) return;
        Busy = true;
        Error = null;
        Changed?.Invoke();
        try
        {
            port = await SerialPorts.RequestPortAsync();
            if (port is null) return;
            await port.OpenAsync(ProtocolOptions);
            await port.SetSignalsAsync(dataTerminalReady: true);
            using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var link = new HarpConnection(port.BaseStream);
            connection = link;
            link.MessageReceived += OnMessage;
            link.Closed += OnClosed;

            var identity = await link.CommandAsync(HarpCommand.Read(WhoAmI.Address, WhoAmI.RegisterType), startup.Token);
            if (WhoAmI.GetPayload(identity) != Device.WhoAmI)
                throw new InvalidDataException("The selected device is not a Harp Hobgoblin.");

            var operation = OperationControl.GetPayload(await link.CommandAsync(
                HarpCommand.Read(OperationControl.Address, OperationControl.RegisterType), startup.Token));
            var active = new OperationControlPayload(
                OperationMode.Active, false, false, operation.VisualIndicators, operation.OperationLed, operation.Heartbeat);
            ResetTimeline();
            timelineEnabled = true;
            await link.CommandAsync(OperationControl.FromPayload(MessageType.Write, active), startup.Token);
            await RefreshSnapshotAsync(link, startup.Token);
            if (link.Completion.IsCompleted) throw new IOException("The device disconnected during startup.");
            Connected = true;
        }
        catch (Exception ex)
        {
            Error = ex is OperationCanceledException ? "Timed out while starting the device." : ex.Message;
            await CloseAsync();
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    public async Task DisconnectAsync()
    {
        if (Busy) return;
        Busy = true;
        Changed?.Invoke();
        try { await CloseAsync(); }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    async Task CloseAsync()
    {
        Connected = false;
        timelineEnabled = false;
        outputRefreshPending = false;
        var link = connection;
        var serial = port;
        connection = null;
        port = null;
        if (link is not null)
        {
            link.Closed -= OnClosed;
            link.MessageReceived -= OnMessage;
            await link.DisposeAsync();
        }
        if (serial is not null)
        {
            try { await serial.CloseAsync(); }
            catch (Exception ex) { Error ??= ex.Message; }
        }
        Inputs = null;
        Outputs = null;
        Analog = null;
        Reporting = null;
        trains.Clear();
        lastAnalogTime = double.NegativeInfinity;
        lastInputTime = double.NegativeInfinity;
    }

    async void OnClosed(Exception? error)
    {
        var closedLink = connection;
        // Let the reader finish before disposing it. The active command owns
        // cleanup when the link closes during a command.
        await Task.Yield();
        if (connection is null || connection != closedLink) return;
        Connected = false;
        Error = error?.Message ?? "The device disconnected.";
        if (!Busy) await DisconnectAsync();
        Changed?.Invoke();
    }

    void OnMessage(HarpMessage message)
    {
        if (!timelineEnabled || message.Error) return;
        if (message.MessageType == MessageType.Event)
        {
            ApplySample(message, live: true);
        }
        else if (message.MessageType == MessageType.Write && message.TryGetTimestamp(out var time))
        {
            // Apply known settings in stream order so a pulse following the reply uses the new width.
            if (pulseWrite is { } write && message.Address == write.Register.Read.Address)
            {
                trains[write.Register.Line] = (time, write.Settings);
                AddPoint(new(time, "cut", (byte)write.Register.Line));
            }
            else if (message.Address == DigitalOutputToggle.Address && toggledLine != 0)
            {
                AddPoint(new(time, "cut", (byte)toggledLine));
            }
        }
    }

    void ApplySample(HarpMessage message, bool live)
    {
        switch (message.Address)
        {
            case DigitalInputState.Address:
                var input = DigitalInputState.GetTimestampedPayload(message);
                if (live || Inputs is null)
                    AddPoint(new(input.Seconds, "inputs", (byte)input.Value));
                if (input.Seconds >= lastInputTime)
                {
                    Inputs = input.Value;
                    lastInputTime = input.Seconds;
                }
                break;
            case AnalogData.Address:
                var analog = AnalogData.GetTimestampedPayload(message);
                if (live)
                {
                    // ADC events are sampled in order. A jump backward indicates a new clock epoch.
                    if (analog.Seconds < lastAnalogTime - 1)
                    {
                        ResetTimeline();
                        var shift = analog.Seconds - lastAnalogTime;
                        foreach (var (line, trainState) in trains.ToArray())
                            trains[line] = (trainState.Time + shift, trainState.Settings);
                        lastAnalogTime = double.NegativeInfinity;
                        lastInputTime = double.NegativeInfinity;
                        Inputs = null;
                        outputRefreshPending = true;
                    }
                    AddPoint(new(analog.Seconds, "analog", analog.Value.AnalogInput0, analog.Value.AnalogInput1, analog.Value.AnalogInput2));
                }
                if (analog.Seconds >= lastAnalogTime)
                {
                    Analog = analog.Value;
                    lastAnalogTime = analog.Seconds;
                }
                break;
            case DigitalOutputSet.Address when live:
                var pulse = DigitalOutputSet.GetTimestampedPayload(message);
                foreach (var (line, state) in trains)
                {
                    if (pulse.Value.HasFlag(line) && state.Settings.Running)
                        AddPoint(new(pulse.Seconds, "pulse", (byte)line, state.Settings.Width));
                }
                break;
            default:
                if (!PulseByAddress.TryGetValue(message.Address, out var register)) break;
                var train = register.Decode(message);
                if (!trains.TryGetValue(register.Line, out var oldTrain) || train.Time >= oldTrain.Time)
                {
                    trains[register.Line] = train;
                    if (live && !train.Settings.Running)
                    {
                        AddPoint(new(train.Time, "cut", (byte)register.Line));
                        outputRefreshPending = true;
                    }
                }
                break;
        }
    }

    void AddPoint(TimelinePoint point)
    {
        if (pending.Count < PendingLimit) pending.Add(point);
        else DroppedPoints++;
    }

    void ResetTimeline()
    {
        pending.Clear();
        TimelineVersion++;
        DroppedPoints = 0;
    }

    public TimelinePoint[] DrainTimeline()
    {
        var batch = pending.ToArray();
        pending.Clear();
        if (batch.Length > 0) Changed?.Invoke();
        return batch;
    }

    async Task RefreshSnapshotAsync(HarpConnection link, CancellationToken cancellationToken = default)
    {
        ApplySample(await link.CommandAsync(HarpCommand.Read(DigitalInputState.Address, DigitalInputState.RegisterType), cancellationToken), live: false);
        ApplySample(await link.CommandAsync(HarpCommand.Read(AnalogData.Address, AnalogData.RegisterType), cancellationToken), live: false);
        Reporting = PulseEventEnable.GetPayload(await link.CommandAsync(
            HarpCommand.Read(PulseEventEnable.Address, PulseEventEnable.RegisterType), cancellationToken));
        foreach (var register in PulseRegisters.All)
            ApplySample(await link.CommandAsync(register.Read, cancellationToken), live: false);
        await ReadOutputsAsync(link, cancellationToken);
    }

    async Task ReadOutputsAsync(HarpConnection link, CancellationToken cancellationToken = default)
    {
        outputRefreshPending = false;
        var sample = DigitalOutputState.GetTimestampedPayload(await link.CommandAsync(
            HarpCommand.Read(DigitalOutputState.Address, DigitalOutputState.RegisterType), cancellationToken));
        Outputs = sample.Value;
        DigitalOutputs staticLines = 0;
        foreach (var (line, train) in trains)
        {
            if (!train.Settings.Running) staticLines |= line;
        }
        var knownLines = staticLines | Reporting.GetValueOrDefault();
        AddPoint(new(sample.Seconds, "outputs", (byte)(sample.Value & staticLines), (byte)knownLines));
    }

    public Task RefreshOutputsAfterStopAsync() => outputRefreshPending ? RunAsync(link => ReadOutputsAsync(link)) : Task.CompletedTask;

    async Task ReadTrainsAsync(HarpConnection link, DigitalOutputs lines)
    {
        foreach (var register in PulseRegisters.All.Where(register => lines.HasFlag(register.Line)))
            ApplySample(await link.CommandAsync(register.Read), live: false);
    }

    public Task ToggleOutputAsync(DigitalOutputs line) => RunAsync(async link =>
    {
        toggledLine = line;
        try { await link.CommandAsync(DigitalOutputToggle.FromPayload(MessageType.Write, line)); }
        finally { toggledLine = 0; }
        await ReadTrainsAsync(link, line);
        await ReadOutputsAsync(link);
    });

    public Task SetReportingAsync(DigitalOutputs next) => RunAsync(async link =>
    {
        foreach (var (line, train) in trains)
        {
            if (next.HasFlag(line) && train.Settings is { Running: true, Period: < 500 })
                throw new InvalidOperationException($"Stop the fast pulse train on {line} before enabling its start events.");
        }
        ValidateRate(next);
        await link.CommandAsync(PulseEventEnable.FromPayload(MessageType.Write, next));
        Reporting = PulseEventEnable.GetPayload(await link.CommandAsync(
            HarpCommand.Read(PulseEventEnable.Address, PulseEventEnable.RegisterType)));
        await ReadOutputsAsync(link);
    });

    public Task StartAsync(DigitalOutputs line, PulseSettings settings) => RunAsync(async link =>
    {
        var mask = Reporting ?? throw new InvalidOperationException("Refresh the reporting settings first.");
        bool fast = HardwareOutputs.HasFlag(line) && !mask.HasFlag(line) && settings.Count == 0;
        uint minimum = fast ? 10u : 500u;
        if (settings.Width == 0 || settings.Width > settings.Period || settings.Period < minimum)
            throw new InvalidOperationException($"Use a positive width no greater than the period and a period of at least {minimum} µs.");
        ValidateRate(mask, line, settings);
        await WriteTrainAsync(link, line, settings);
    });

    public Task StopAsync(DigitalOutputs line) => RunAsync(link =>
    {
        var settings = Train(line) ?? throw new InvalidOperationException("Refresh the pulse settings first.");
        return WriteTrainAsync(link, line, settings with { Width = 0 });
    });

    async Task WriteTrainAsync(HarpConnection link, DigitalOutputs line, PulseSettings settings)
    {
        var register = PulseRegisters.All.Single(register => register.Line == line);
        pulseWrite = (register, settings);
        try { await link.CommandAsync(register.Write(settings)); }
        finally { pulseWrite = null; }
        await ReadTrainsAsync(link, line);
        await ReadOutputsAsync(link);
    }

    void ValidateRate(DigitalOutputs mask, DigitalOutputs changed = default, PulseSettings settings = default)
    {
        uint rate = 0;
        foreach (var register in PulseRegisters.All.Where(register => mask.HasFlag(register.Line)))
        {
            var train = register.Line == changed ? settings : Train(register.Line);
            if (train is { Running: true, Period: > 0 })
                rate += 1_000_000u / train.Value.Period;
        }
        if (rate > 4_000)
            throw new InvalidOperationException("The selected trains would report more than 4,000 pulse starts per second.");
    }

    async Task RunAsync(Func<HarpConnection, Task> command)
    {
        if (!Connected || Busy || connection is not { } link) return;
        Busy = true;
        Error = null;
        Changed?.Invoke();
        try { await command(link); }
        catch (TimeoutException ex)
        {
            Error = $"{ex.Message} The command may have taken effect. Reconnect to refresh device state.";
            await CloseAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        finally
        {
            if (!Connected && connection is not null) await CloseAsync();
            Busy = false;
            Changed?.Invoke();
        }
    }
}
