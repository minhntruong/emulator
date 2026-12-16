namespace FluentAssembler;

public sealed class Assembler
{
    public Assembler(ushort origin = 0x8000)
    {
        _origin = origin;
        _at = origin;
    }

    private readonly ushort _origin;
    private ushort _at;
    private readonly List<byte> _image = new();
    private readonly Dictionary<string, ushort> _labels16 = new();
    private readonly Dictionary<string, byte> _labels8 = new();

    private readonly List<(int at, Operand16 operand)> _fixups16 = new();

    private readonly List<(int at, Operand8 operand)> _fixups8 = new();

    // Relative branches: the operand byte at "at" encodes target - nextInstructionAddress,
    // computed once the label is known (possibly only at Build() time).
    private readonly List<(int at, Operand16 target, ushort nextInstructionAddress)> _relativeFixups = new();

    public Assembler Define(string name, ushort value)
    {
        if (_labels16.ContainsKey(name))
        {
            throw new InvalidOperationException($"Label '{name}' already defined");
        }
        _labels16[name] = value;
        return this;
    }

    public Assembler Define(string name, byte value) => Define(name, (ushort)value);

    public Assembler Label(string name)
    {
        if (_labels16.ContainsKey(name))
        {
            throw new InvalidOperationException($"Label '{name}' already defined");
        }
        _labels16[name] = _at;
        return this;
    }

    /// <summary>
    /// Moves the write cursor to <paramref name="address"/>, like a <c>.org</c> directive.
    /// Moving forward leaves a gap of zero bytes; moving backward (but still at or after
    /// the assembler's starting origin) lets you go back and patch/overwrite bytes already
    /// emitted, e.g. to lay down the reset/IRQ/NMI vectors at the end of a fixed-size ROM.
    /// </summary>
    public Assembler Org(ushort address)
    {
        if (address < _origin)
        {
            throw new InvalidOperationException(
                $"Cannot .org to ${address:X4}, which is before the assembler's starting origin ${_origin:X4}");
        }

        _at = address;
        return this;
    }

    /// <summary>Writes a single raw data byte (not an instruction), like a <c>.byte</c>/<c>.db</c> directive.</summary>
    public Assembler Byte(byte value)
    {
        WriteByte(value);
        return this;
    }

    /// <summary>
    /// Writes a raw little-endian 16-bit value (not an instruction), like a <c>.word</c>/<c>.dw</c>
    /// directive. Used for data tables and, notably, the reset/IRQ/NMI vectors at $FFFA-$FFFF,
    /// which are just an address, not a <c>JMP</c> instruction.
    /// </summary>
    public Assembler Word(Operand16 value)
    {
        if (value.IsResolvable(_labels16, out ushort resolved))
        {
            WriteByte((byte)(resolved & 0xFF));
            WriteByte((byte)(resolved >> 8));
        }
        else
        {
            // Address not known yet: reserve the two bytes and patch them in Build().
            _fixups16.Add((_at - _origin, value));
            WriteByte(0);
            WriteByte(0);
        }

        return this;
    }

    /// <summary>
    /// Writes the NMI ($FFFA), reset ($FFFC) and IRQ ($FFFE) vectors, in the order the 6502
    /// reads them, leaving the cursor at the end of memory. Vectors left out are written as $0000.
    /// </summary>
    public Assembler Vectors(Operand16 reset, Operand16? irq = null, Operand16? nmi = null)
    {
        Org(0xFFFA);
        Word(nmi ?? (ushort)0);
        Word(reset);
        Word(irq ?? (ushort)0);
        return this;
    }

    /// <summary>Writes a string as raw ASCII bytes followed by a 0 terminator, like a C-style <c>.asciiz</c> directive.</summary>
    public Assembler Asciiz(string text)
    {
        foreach (char c in text)
        {
            WriteByte((byte)c);
        }

        WriteByte(0);
        return this;
    }

    public Assembler Nop() { Emit(0xEA); return this; }
    public Assembler Brk() { Emit(0x00); return this; }

    public Assembler Clc() { Emit(0x18); return this; }
    public Assembler Sec() { Emit(0x38); return this; }
    public Assembler Cli() { Emit(0x58); return this; }
    public Assembler Sei() { Emit(0x78); return this; }
    public Assembler Cld() { Emit(0xD8); return this; }
    public Assembler Sed() { Emit(0xF8); return this; }
    public Assembler Clv() { Emit(0xB8); return this; }

    public Assembler Tax() { Emit(0xAA); return this; }
    public Assembler Tay() { Emit(0xA8); return this; }
    public Assembler Txa() { Emit(0x8A); return this; }
    public Assembler Tya() { Emit(0x98); return this; }
    public Assembler Tsx() { Emit(0xBA); return this; }
    public Assembler Txs() { Emit(0x9A); return this; }

    public Assembler Pha() { Emit(0x48); return this; }
    public Assembler Pla() { Emit(0x68); return this; }
    public Assembler Php() { Emit(0x08); return this; }
    public Assembler Plp() { Emit(0x28); return this; }

    public Assembler Inx() { Emit(0xE8); return this; }
    public Assembler Dex() { Emit(0xCA); return this; }
    public Assembler Iny() { Emit(0xC8); return this; }
    public Assembler Dey() { Emit(0x88); return this; }
    public Assembler Inc(Operand16 address) { EmitZpOrAbs(0xE6, 0xEE, address); return this; }
    public Assembler IncX(Operand16 address) { EmitZpOrAbs(0xF6, 0xFE, address); return this; }
    public Assembler Dec(Operand16 address) { EmitZpOrAbs(0xC6, 0xCE, address); return this; }
    public Assembler DecX(Operand16 address) { EmitZpOrAbs(0xD6, 0xDE, address); return this; }

    public Assembler AdcImm(byte value) { Emit(0x69, value); return this; }
    public Assembler Adc(Operand16 address) { EmitZpOrAbs(0x65, 0x6D, address); return this; }
    public Assembler AdcX(Operand16 address) { EmitZpOrAbs(0x75, 0x7D, address); return this; }
    public Assembler AdcY(Operand16 address) { Emit(0x79, address); return this; }
    public Assembler AdcIndX(Operand8 address) { Emit(0x61, address); return this; }
    public Assembler AdcIndY(Operand8 address) { Emit(0x71, address); return this; }

    public Assembler SbcImm(byte value) { Emit(0xE9, value); return this; }
    public Assembler Sbc(Operand16 address) { EmitZpOrAbs(0xE5, 0xED, address); return this; }
    public Assembler SbcX(Operand16 address) { EmitZpOrAbs(0xF5, 0xFD, address); return this; }
    public Assembler SbcY(Operand16 address) { Emit(0xF9, address); return this; }
    public Assembler SbcIndX(Operand8 address) { Emit(0xE1, address); return this; }
    public Assembler SbcIndY(Operand8 address) { Emit(0xF1, address); return this; }

    public Assembler AndImm(byte value) { Emit(0x29, value); return this; }
    public Assembler And(Operand16 address) { EmitZpOrAbs(0x25, 0x2D, address); return this; }
    public Assembler AndX(Operand16 address) { EmitZpOrAbs(0x35, 0x3D, address); return this; }
    public Assembler AndY(Operand16 address) { Emit(0x39, address); return this; }
    public Assembler AndIndX(Operand8 address) { Emit(0x21, address); return this; }
    public Assembler AndIndY(Operand8 address) { Emit(0x31, address); return this; }

    public Assembler OraImm(byte value) { Emit(0x09, value); return this; }
    public Assembler Ora(Operand16 address) { EmitZpOrAbs(0x05, 0x0D, address); return this; }
    public Assembler OraX(Operand16 address) { EmitZpOrAbs(0x15, 0x1D, address); return this; }
    public Assembler OraY(Operand16 address) { Emit(0x19, address); return this; }
    public Assembler OraIndX(Operand8 address) { Emit(0x01, address); return this; }
    public Assembler OraIndY(Operand8 address) { Emit(0x11, address); return this; }

    public Assembler EorImm(byte value) { Emit(0x49, value); return this; }
    public Assembler Eor(Operand16 address) { EmitZpOrAbs(0x45, 0x4D, address); return this; }
    public Assembler EorX(Operand16 address) { EmitZpOrAbs(0x55, 0x5D, address); return this; }
    public Assembler EorY(Operand16 address) { Emit(0x59, address); return this; }
    public Assembler EorIndX(Operand8 address) { Emit(0x41, address); return this; }
    public Assembler EorIndY(Operand8 address) { Emit(0x51, address); return this; }

    public Assembler Bit(Operand16 address) { EmitZpOrAbs(0x24, 0x2C, address); return this; }

    public Assembler Asl() { Emit(0x0A); return this; }
    public Assembler Asl(Operand16 address) { EmitZpOrAbs(0x06, 0x0E, address); return this; }
    public Assembler AslX(Operand16 address) { EmitZpOrAbs(0x16, 0x1E, address); return this; }

    public Assembler Lsr() { Emit(0x4A); return this; }
    public Assembler Lsr(Operand16 address) { EmitZpOrAbs(0x46, 0x4E, address); return this; }
    public Assembler LsrX(Operand16 address) { EmitZpOrAbs(0x56, 0x5E, address); return this; }

    public Assembler Rol() { Emit(0x2A); return this; }
    public Assembler Rol(Operand16 address) { EmitZpOrAbs(0x26, 0x2E, address); return this; }
    public Assembler RolX(Operand16 address) { EmitZpOrAbs(0x36, 0x3E, address); return this; }

    public Assembler Ror() { Emit(0x6A); return this; }
    public Assembler Ror(Operand16 address) { EmitZpOrAbs(0x66, 0x6E, address); return this; }
    public Assembler RorX(Operand16 address) { EmitZpOrAbs(0x76, 0x7E, address); return this; }

    public Assembler Jmp(Operand16 address) { Emit(0x4C, address); return this; }
    public Assembler JmpInd(Operand16 address) { Emit(0x6C, address); return this; }
    public Assembler Jsr(Operand16 address) { Emit(0x20, address); return this; }
    public Assembler Rts() { Emit(0x60); return this; }
    public Assembler Rti() { Emit(0x40); return this; }

    public Assembler CmpImm(byte value) { Emit(0xC9, value); return this; }
    public Assembler Cmp(Operand16 address) { EmitZpOrAbs(0xC5, 0xCD, address); return this; }
    public Assembler CmpX(Operand16 address) { EmitZpOrAbs(0xD5, 0xDD, address); return this; }
    public Assembler CmpY(Operand16 address) { Emit(0xD9, address); return this; }
    public Assembler CmpIndX(Operand8 address) { Emit(0xC1, address); return this; }
    public Assembler CmpIndY(Operand8 address) { Emit(0xD1, address); return this; }
    public Assembler CpxImm(byte value) { Emit(0xE0, value); return this; }
    public Assembler Cpx(Operand16 address) { EmitZpOrAbs(0xE4, 0xEC, address); return this; }
    public Assembler CpyImm(byte value) { Emit(0xC0, value); return this; }
    public Assembler Cpy(Operand16 address) { EmitZpOrAbs(0xC4, 0xCC, address); return this; }

    public Assembler Bcc(Operand16 target) { EmitRelative(0x90, target); return this; }
    public Assembler Bcs(Operand16 target) { EmitRelative(0xB0, target); return this; }
    public Assembler Beq(Operand16 target) { EmitRelative(0xF0, target); return this; }
    public Assembler Bne(Operand16 target) { EmitRelative(0xD0, target); return this; }
    public Assembler Bmi(Operand16 target) { EmitRelative(0x30, target); return this; }
    public Assembler Bpl(Operand16 target) { EmitRelative(0x10, target); return this; }
    public Assembler Bvc(Operand16 target) { EmitRelative(0x50, target); return this; }
    public Assembler Bvs(Operand16 target) { EmitRelative(0x70, target); return this; }

    public Assembler LdaImm(byte value) { Emit(0xA9, value); return this; }
    public Assembler Lda(Operand16 address) { EmitZpOrAbs(0xA5, 0xAD, address); return this; }
    public Assembler LdaX(Operand16 address) { EmitZpOrAbs(0xB5, 0xBD, address); return this; }
    public Assembler LdaY(Operand16 address) { Emit(0xB9, address); return this; }
    public Assembler LdaIndX(Operand8 address) { Emit(0xA1, address); return this; }
    public Assembler LdaIndY(Operand8 address) { Emit(0xB1, address); return this; }

    public Assembler LdxImm(byte value) { Emit(0xA2, value); return this; }
    public Assembler Ldx(Operand16 address) { EmitZpOrAbs(0xA6, 0xAE, address); return this; }
    public Assembler LdxY(Operand16 address) { EmitZpOrAbs(0xB6, 0xBE, address); return this; }

    public Assembler LdyImm(byte value) { Emit(0xA0, value); return this; }
    public Assembler Ldy(Operand16 address) { EmitZpOrAbs(0xA4, 0xAC, address); return this; }
    public Assembler LdyX(Operand16 address) { EmitZpOrAbs(0xB4, 0xBC, address); return this; }

    public Assembler Sta(Operand16 address) { EmitZpOrAbs(0x85, 0x8D, address); return this; }
    public Assembler StaX(Operand16 address) { EmitZpOrAbs(0x95, 0x9D, address); return this; }
    public Assembler StaY(Operand16 address) { Emit(0x99, address); return this; }
    public Assembler StaIndX(Operand8 address) { Emit(0x81, address); return this; }
    public Assembler StaIndY(Operand8 address) { Emit(0x91, address); return this; }

    public Assembler StxY(Operand8 address) { Emit(0x96, address); return this; }
    public Assembler Stx(Operand16 address) { EmitZpOrAbs(0x86, 0x8E, address); return this; }

    public Assembler StyX(Operand8 address) { Emit(0x94, address); return this; }
    public Assembler Sty(Operand16 address) { EmitZpOrAbs(0x84, 0x8C, address); return this; }

    //==================================================================================================================

    /// <summary>Writes one byte at the current write cursor (<see cref="_at"/>), extending the
    /// image with zero filler if the cursor is ahead of what's been written so far (e.g. after
    /// an <see cref="Org"/> jump), then advances the cursor.</summary>
    private void WriteByte(byte value)
    {
        int index = _at - _origin;
        if (index < 0)
        {
            throw new InvalidOperationException($"Address ${_at:X4} is before the assembler's origin ${_origin:X4}");
        }

        while (_image.Count <= index)
        {
            _image.Add(0);
        }

        _image[index] = value;
        _at++;
    }

    private void Emit(byte opcode)
    {
        WriteByte(opcode);
    }

    private void Emit(byte opcode, byte operand)
    {
        WriteByte(opcode);
        WriteByte(operand);
    }

    private void Emit(byte opCode, Operand8 operand)
    {
        WriteByte(opCode);

        var resolvable = operand.IsResolvable(_labels8, out byte value);
        if (resolvable)
        {
            WriteByte(value);
        }
        else
        {
            // Address not known yet: reserve the operand byte and patch it in Build().
            _fixups8.Add((_at - _origin, operand));
            WriteByte(0);
        }
    }

    private void Emit(byte opcode, Operand16 operand)
    {
        WriteByte(opcode);

        var resolvable = operand.IsResolvable(_labels16, out ushort value);
        if (resolvable)
        {
            WriteByte((byte)(value & 0xFF));
            WriteByte((byte)(value >> 8));
        }
        else
        {
            // Address not known yet: reserve the operand bytes and patch them in Build().
            _fixups16.Add((_at - _origin, operand));
            WriteByte(0);
            WriteByte(0);
        }
    }

    private void EmitZpOrAbs(byte zpOpcode, byte absOpcode, Operand16 operand)
    {
        if (operand.IsResolvable(_labels16, out ushort address) && address <= 0xFF)
        {
            Emit(zpOpcode, (byte)address);
        }
        else
        {
            // Known address above the zero page, or a forward label whose value isn't known yet:
            // the instruction size has to be fixed now, so use the absolute form (Emit queues a fixup if needed).
            Emit(absOpcode, operand);
        }
    }

    private void EmitRelative(byte opcode, Operand16 target)
    {
        WriteByte(opcode);
        int operandAt = _at - _origin;
        WriteByte(0); // placeholder, patched below or in Build()

        ushort nextInstructionAddress = _at;

        if (target.IsResolvable(_labels16, out ushort targetAddress))
        {
            _image[operandAt] = EncodeRelative(targetAddress, nextInstructionAddress);
        }
        else
        {
            // Target label not known yet: patch the real offset in Build().
            _relativeFixups.Add((operandAt, target, nextInstructionAddress));
        }
    }

    private static byte EncodeRelative(ushort targetAddress, ushort nextInstructionAddress)
    {
        int offset = targetAddress - nextInstructionAddress;
        if (offset is < -128 or > 127)
        {
            throw new InvalidOperationException($"Branch target out of range ({offset} bytes)");
        }

        return unchecked((byte)offset);
    }

    /// <summary>Patches in addresses for any operands that referenced a forward label, and returns the image.</summary>
    public byte[] Build(ushort size = 0)
    {
        foreach ((int at, Operand8 operand) in _fixups8)
        {
            if (!operand.IsResolvable(_labels8, out byte value))
            {
                throw new InvalidOperationException("Undefined label");
            }

            _image[at] = value;
        }

        foreach ((int at, Operand16 operand) in _fixups16)
        {
            if (!operand.IsResolvable(_labels16, out ushort value))
            {
                throw new InvalidOperationException("Undefined label");
            }

            _image[at] = (byte)(value & 0xFF);
            _image[at + 1] = (byte)(value >> 8);
        }

        foreach ((int at, Operand16 target, ushort nextInstructionAddress) in _relativeFixups)
        {
            if (!target.IsResolvable(_labels16, out ushort targetAddress))
            {
                throw new InvalidOperationException("Undefined label");
            }

            _image[at] = EncodeRelative(targetAddress, nextInstructionAddress);
        }

        if (size == 0 || size < _image.Count)
        {
            return _image.ToArray();
        }

        var result = new byte[size];
        _image.CopyTo(result, 0);
        return result;
    }
}
