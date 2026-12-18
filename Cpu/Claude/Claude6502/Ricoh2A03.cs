namespace Claude6502;

/// <summary>
/// The processor inside the NES's 2A03: an NMOS 6502 whose decimal mode is disconnected. SED,
/// CLD and the D flag still work, but ADC and SBC ignore them. The chip's other parts are not
/// here: the APU can drive <see cref="CpuBase.IrqLine"/>, and sprite and DMC DMA can stop the
/// processor with <see cref="CpuBase.Ready"/>.
/// </summary>
public sealed class Ricoh2A03 : NmosCpu
{
    public Ricoh2A03(IBus bus) : base(bus) => LxaMagic = 0xFF; // here LXA #n simply loads n

    protected override bool HasDecimalMode => false;
}
