namespace Minh6502;

public interface IBus
{
    public byte Data { get; set; }

    public ushort Address { get; set; }

    public bool IsWrite { get; set; }

    public void Tick();
}
