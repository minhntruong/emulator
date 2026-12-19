namespace NesRef.Core;

// The whole machine: wires the chips to the bus and runs it a frame at a time.
public sealed class NesConsole
{
    public Bus Bus { get; }
    public Cpu Cpu { get; }
    public Ppu Ppu { get; }
    public Apu Apu { get; }
    public Mapper Mapper { get; }
    public Cartridge Cartridge { get; }

    public NesConsole(Cartridge cartridge)
    {
        Cartridge = cartridge;
        Bus = new Bus();
        Mapper = MapperFactory.Create(cartridge);
        Mapper.Bus = Bus;
        Bus.Mapper = Mapper;
        Ppu = new Ppu(Bus);
        Bus.Ppu = Ppu;
        Apu = new Apu();
        Bus.Apu = Apu;
        Cpu = new Cpu(Bus);
        Bus.Cpu = Cpu;

        PowerOn();
    }

    public void PowerOn()
    {
        Array.Clear(Bus.Ram);
        Ppu.Reset();
        Apu.Reset(powerOn: true);
        Cpu.Reset(powerOn: true);
    }

    public void Reset()
    {
        Ppu.Reset();
        Apu.Reset(powerOn: false);
        Cpu.Reset(powerOn: false);
    }

    // Runs until the PPU enters vertical blank (one full frame of video).
    public void RunFrame()
    {
        Ppu.FrameComplete = false;
        while (!Ppu.FrameComplete)
            Cpu.Step();
    }

    // ---------------------------------------------------------------- battery-backed RAM

    public void LoadBattery(string path)
    {
        if (!Cartridge.HasBattery || !File.Exists(path))
            return;
        byte[] data = File.ReadAllBytes(path);
        data.AsSpan(0, Math.Min(data.Length, Mapper.PrgRam.Length)).CopyTo(Mapper.PrgRam);
    }

    public void SaveBattery(string path)
    {
        if (Cartridge.HasBattery)
            File.WriteAllBytes(path, Mapper.PrgRam);
    }
}
