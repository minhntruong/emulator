using FluentAssembler;

namespace BenEater;

// ROM images for Ben Eater's computer, put together in code so that they need
// no assembler. Each is 32,768 bytes, the first at $8000, like vasm's a.out.
public static class BenEaterRoms
{
    public const ushort PORTB = 0x6000, PORTA = 0x6001, DDRB = 0x6002, DDRA = 0x6003;
    public const ushort PCR = 0x600C, IFR = 0x600D, IER = 0x600E;
    public const byte E = 0b1000_0000, RW = 0b0100_0000, RS = 0b0010_0000;

    /// <summary>
    /// Ben's "Hello, world" as it ends up after the subroutine and busy-flag
    /// videos: lcd_instruction and print_char each call lcd_wait, which reads
    /// the busy flag until the LCD is ready. LCD wired in 8-bit mode.
    /// </summary>
    public static byte[] HelloWorld(string message = "Hello, world!")
    {
        var a = new Assembler();

        "reset".Label(a)

            .LdxImm(0xFF) 
            .Txs()
            
            .LdaImm(0b1111_1111)
            .Sta(DDRB)            // port B: all outputs
        
            .LdaImm(0b1110_0000)
            .Sta(DDRA)            // port A: top three pins outputs

            .LdaImm(0b0011_1000)
            .Jsr("lcd_instruction")   // 8-bit, 2 lines, 5x8 font

            .LdaImm(0b0000_1110)
            .Jsr("lcd_instruction")   // display on, cursor on, blink off

            .LdaImm(0b0000_0110)
            .Jsr("lcd_instruction")   // move right, no display shift
            
            .LdaImm(0b0000_0001)
            .Jsr("lcd_instruction")   // clear

            .LdxImm(0);

        "print".Label(a)

            .LdaX("message")
            .Beq("loop")
            .Jsr("print_char")
            .Inx()
            .Jmp("print");

        "loop".Label(a)
        
            .Jmp("loop");

        "message".Label(a).Asciiz(message);

        LcdRoutines(a);

        a.Vectors(reset: "reset");

        return a.Build();
    }

    /// <summary>
    /// Ben's interrupt video: the button on CA1 makes an IRQ, and the handler
    /// counts presses at $0200. The main loop shows nothing; tests read RAM.
    /// </summary>
    public static byte[] ButtonCounter()
    {
        const ushort counter = 0x0200;
        var a = new Assembler(0x8000);

        a.Label("reset");
        a.LdxImm(0xFF); a.Txs();
        a.Cli();
        a.LdaImm(0x82); a.Sta(IER);   // enable CA1
        a.LdaImm(0x00); a.Sta(PCR);   // CA1 on a falling edge
        a.LdaImm(0); a.Sta(counter);

        a.Label("loop");
        a.Jmp("loop");

        a.Label("irq");
        a.Inc(counter);
        a.Bit(PORTA);                 // reading port A clears the CA1 flag
        a.Rti();

        a.Label("nmi");
        a.Rti();

        a.Vectors(reset: "reset", irq: "irq", nmi: "nmi");
        return a.Build();
    }

    // lcd_wait, lcd_instruction and print_char, as in Ben's code.
    private static void LcdRoutines(Assembler a)
    {
        a.Label("lcd_wait");
        a.Pha();
        a.LdaImm(0b0000_0000); a.Sta(DDRB);     // port B: inputs
        a.Label("lcdbusy");
        a.LdaImm(RW); a.Sta(PORTA);
        a.LdaImm(RW | E); a.Sta(PORTA);
        a.Lda(PORTB);
        a.AndImm(0b1000_0000);
        a.Bne("lcdbusy");
        a.LdaImm(RW); a.Sta(PORTA);
        a.LdaImm(0b1111_1111); a.Sta(DDRB);     // port B: outputs again
        a.Pla();
        a.Rts();

        a.Label("lcd_instruction");
        a.Jsr("lcd_wait");
        a.Sta(PORTB);
        a.LdaImm(0); a.Sta(PORTA);              // RS, RW, E low
        a.LdaImm(E); a.Sta(PORTA);              // E up...
        a.LdaImm(0); a.Sta(PORTA);              // ...and down: the LCD takes it
        a.Rts();

        a.Label("print_char");
        a.Jsr("lcd_wait");
        a.Sta(PORTB);
        a.LdaImm(RS); a.Sta(PORTA);
        a.LdaImm(RS | E); a.Sta(PORTA);
        a.LdaImm(RS); a.Sta(PORTA);
        a.Rts();
    }

    /// <summary>
    /// Just enough of a 6502 assembler for the programs above: the instructions
    /// they use, labels that may come before or after their use, and vectors.
    /// For real programs, use vasm (or the Xa65 project) and load the a.out.
    /// </summary>
    public sealed class Assembler___
    {
        private readonly byte[] _image = Enumerable.Repeat((byte)0xEA, RomSize).ToArray();
        private readonly Dictionary<string, ushort> _labels = new();
        private readonly List<(int at, string label, bool relative)> _fixups = new();
        private int _at;

        private const int RomSize = 0x8000;

        public Assembler___(ushort origin = 0x8000) => _at = origin - 0x8000;

        public ushort Here => (ushort)(0x8000 + _at);

        public void Label(string name) => _labels.Add(name, Here);

        public void Byte(byte b) => _image[_at++] = b;
        public void Word(ushort w) { Byte((byte)w); Byte((byte)(w >> 8)); }
        public void Asciiz(string s) { foreach (char c in s) Byte((byte)c); Byte(0); }

        private void Absolute(byte opcode, string label) { Byte(opcode); _fixups.Add((_at, label, false)); _at += 2; }
        private void Relative(byte opcode, string label) { Byte(opcode); _fixups.Add((_at, label, true)); _at += 1; }

        public void LdaImm(byte v) { Byte(0xA9); Byte(v); }
        public void LdxImm(byte v) { Byte(0xA2); Byte(v); }
        public void AndImm(byte v) { Byte(0x29); Byte(v); }
        public void Lda(ushort a) { Byte(0xAD); Word(a); }
        public void LdaAbsX(string label) => Absolute(0xBD, label);
        public void Sta(ushort a) { Byte(0x8D); Word(a); }
        public void Inc(ushort a) { Byte(0xEE); Word(a); }
        public void Bit(ushort a) { Byte(0x2C); Word(a); }
        public void Jmp(string label) => Absolute(0x4C, label);
        public void Jsr(string label) => Absolute(0x20, label);
        public void Beq(string label) => Relative(0xF0, label);
        public void Bne(string label) => Relative(0xD0, label);
        public void Inx() => Byte(0xE8);
        public void Txs() => Byte(0x9A);
        public void Pha() => Byte(0x48);
        public void Pla() => Byte(0x68);
        public void Rts() => Byte(0x60);
        public void Rti() => Byte(0x40);
        public void Cli() => Byte(0x58);

        private readonly Dictionary<ushort, string> _vectors = new();

        /// <summary>NMI ($FFFA), reset ($FFFC) and IRQ ($FFFE) vectors, by label.</summary>
        public void Vectors(string reset, string? irq = null, string? nmi = null)
        {
            _vectors[0xFFFC] = reset;
            if (irq is not null) _vectors[0xFFFE] = irq;
            if (nmi is not null) _vectors[0xFFFA] = nmi;
        }

        /// <summary>Fills in the labels and returns the 32K image.</summary>
        public byte[] Build()
        {
            foreach (var (at, label, relative) in _fixups)
            {
                ushort target = Find(label);
                if (relative)
                {
                    int offset = target - (0x8000 + at + 1);
                    if (offset is < -128 or > 127)
                        throw new InvalidOperationException($"branch to {label} is too far ({offset})");
                    _image[at] = (byte)(sbyte)offset;
                }
                else
                {
                    _image[at] = (byte)target;
                    _image[at + 1] = (byte)(target >> 8);
                }
            }
            foreach (var (vector, label) in _vectors)
            {
                ushort target = Find(label);
                _image[vector - 0x8000] = (byte)target;
                _image[vector - 0x8000 + 1] = (byte)(target >> 8);
            }
            return (byte[])_image.Clone();
        }

        private ushort Find(string label) =>
            _labels.TryGetValue(label, out var a) ? a : throw new InvalidOperationException($"no label {label}");
    }
}
