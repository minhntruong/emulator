namespace Minh6502_Core;

public interface ICpu
{
    IPins Pins { get; }

    void Reset();

    void Tick();
}

public interface IPins
{
    ushort Address { get; set; }
 
    byte Data { get; }
}