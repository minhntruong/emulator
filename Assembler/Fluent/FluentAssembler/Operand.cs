namespace FluentAssembler;

public readonly struct Operand16
{
    private readonly ushort _address;
    private readonly string? _label;

    private Operand16(ushort address, string? label)
    {
        _address = address;
        _label = label;
    }

    public static implicit operator Operand16(ushort address) => new(address, null);
    public static implicit operator Operand16(string label) => new(0, label);

    /// <summary>Resolves this operand to a concrete address, looking up the label if needed.</summary>
    public bool IsResolvable(IReadOnlyDictionary<string, ushort> labels, out ushort value)
    {
        if (_label is null)
        {
            value = _address;
            return true;
        }

        var resolves = labels.TryGetValue(_label, out value);

        return resolves;
    }
}

public readonly struct Operand8
{
    private readonly byte _address;
    private readonly string? _label;

    private Operand8(byte address, string? label)
    {
        _address = address;
        _label = label;
    }

    public static implicit operator Operand8(byte address) => new(address, null);
    public static implicit operator Operand8(string label) => new(0, label);

    public bool IsResolvable(IReadOnlyDictionary<string, byte> labels, out byte value)
    {
        if (_label is null)
        {
            value = _address;
            return true;
        }

        var resolves = labels.TryGetValue(_label, out value);

        return resolves;
    }
}