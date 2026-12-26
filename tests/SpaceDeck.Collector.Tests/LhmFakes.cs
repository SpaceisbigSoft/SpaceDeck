using LibreHardwareMonitor.Hardware;

namespace SpaceDeck.Collector.Tests;

/// <summary>A sensor that takes its lowest value from what is written, as LibreHardwareMonitor's do.</summary>
internal sealed class FakeSensor(SensorType type, string name = "", int index = 0, params string[] identifier) : ISensor
{
    public void Write(float value)
    {
        Value = value;
        Min = Min < value ? Min : value;
    }

    public SensorType SensorType => type;

    public float? Value { get; private set; }

    public float? Min { get; private set; }

    public float? Max => null;

    public void ResetMin() => Min = null;

    public void ResetMax()
    {
    }

    public void ClearValues()
    {
    }

    public IControl Control => null!;

    public IHardware Hardware => null!;

    public Identifier Identifier { get; } = identifier.Length == 0 ? new("fake") : new([.. identifier, type.ToString().ToLowerInvariant(), index.ToString(System.Globalization.CultureInfo.InvariantCulture)]);

    public int Index => index;

    public bool IsDefaultHidden => false;

    public string Name { get; set; } = name;

    public IReadOnlyList<IParameter> Parameters => [];

    public IEnumerable<SensorValue> Values => [];

    public TimeSpan ValuesTimeWindow { get; set; }

    public void Accept(IVisitor visitor)
    {
    }

    public void Traverse(IVisitor visitor)
    {
    }
}

/// <summary>A device that does what a test says when it is read.</summary>
internal sealed class FakeHardware(string name, params string[] identifier) : IHardware
{
    public int Updates { get; private set; }

    public Exception? Failure { get; set; }

    public TimeSpan Delay { get; set; }

    public Action? OnUpdate { get; set; }

    public HardwareType HardwareType { get; init; } = HardwareType.Memory;

    public Identifier Identifier { get; } = new(identifier);

    public string Name { get; set; } = name;

    public IHardware Parent => null!;

    public ISensor[] Sensors { get; set; } = [];

    public IHardware[] SubHardware { get; init; } = [];

    public IDictionary<string, string> Properties => new Dictionary<string, string>();

    public event SensorEventHandler? SensorAdded;

    public event SensorEventHandler SensorRemoved { add { } remove { } }

    /// <summary>LibreHardwareMonitor adds a sensor once it has read a value for it.</summary>
    public void Add(ISensor sensor)
    {
        Sensors = [.. Sensors, sensor];
        SensorAdded?.Invoke(sensor);
    }

    public string GetReport() => "";

    public void Update()
    {
        Updates++;
        OnUpdate?.Invoke();
        if (Delay > TimeSpan.Zero)
        {
            Thread.Sleep(Delay);
        }

        if (Failure is not null)
        {
            throw Failure;
        }
    }

    public void Accept(IVisitor visitor)
    {
    }

    public void Traverse(IVisitor visitor)
    {
    }
}
