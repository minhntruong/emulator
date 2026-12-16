namespace Arlet.Cpu6502;

/// <summary>
/// ALU.v: the ALU of Arlet Ottens' 6502 core.
///
/// The inputs are combinational. The results (OUT, CO, N, HC and the two sign
/// bits behind V) are registers: they are loaded on the clock edge, so the CPU
/// sees the answer of an operation one cycle after it sent the operands.
/// Z and V are not stored; they are worked out from the registers.
///
/// op[3:0]:
///   0011  AI + BI        0111  AI - BI        1011  AI + AI
///   1100  AI | BI        1101  AI &amp; BI        1110  AI ^ BI        1111  AI
/// </summary>
public sealed class Alu
{
    // The registers of the Verilog module.
    public byte Out { get; private set; }     // OUT
    public bool CO { get; private set; }      // carry out
    public bool N { get; private set; }       // negative
    public bool HC { get; private set; }      // half carry (BCD)
    private bool _ai7;                        // AI7: sign of AI, one cycle ago
    private bool _bi7;                        // BI7: sign of the second operand, one cycle ago

    public bool V => _ai7 ^ _bi7 ^ CO ^ N;    // assign V = AI7 ^ BI7 ^ CO ^ N
    public bool Z => Out == 0;                // assign Z = ~|OUT

    /// <summary>One rising edge of the clock.</summary>
    /// <param name="op">operation, 4 bits</param>
    /// <param name="right">shift/rotate right (replaces the logic result)</param>
    /// <param name="bcd">BCD style carry</param>
    public void Tick(byte op, bool right, byte ai, byte bi, bool ci, bool bcd, bool rdy)
    {
        int cin = ci ? 1 : 0;

        // calculate the logic operations (9 bits wide, like temp_logic)
        int tempLogic = (op & 3) switch
        {
            0 => ai | bi,
            1 => ai & bi,
            2 => ai ^ bi,
            _ => ai,
        };

        if (right)
            tempLogic = ((ai & 1) << 8) | (cin << 7) | (ai >> 1);   // { AI[0], CI, AI[7:1] }

        // the adder takes no carry in for a right shift or for the logic operations
        bool adderCi = !(right || ((op >> 2) & 3) == 3) && ci;

        // add the logic result to the second operand (temp_BI is 8 bits)
        int tempBi = ((op >> 2) & 3) switch
        {
            0 => bi,                        // A+B
            1 => (byte)~bi,                 // A-B
            2 => tempLogic & 0xFF,          // A+A
            _ => 0,                         // A+0
        };

        // two separate nibbles, to get at the half carry
        int tempL = (tempLogic & 0xF) + (tempBi & 0xF) + (adderCi ? 1 : 0);          // 5 bits
        bool hc9 = bcd && ((tempL >> 1) & 7) >= 5;                                    // BCD half carry
        bool tempHc = ((tempL >> 4) & 1) != 0 || hc9;
        int tempH = (((tempLogic >> 4) & 0x1F) + (tempBi >> 4) + (tempHc ? 1 : 0)) & 0x1F;   // 5 bits
        bool co9 = bcd && ((tempH >> 1) & 7) >= 5;                                    // BCD carry out

        int temp = (tempH << 4) | (tempL & 0xF);                                      // 9 bits

        // calculate the flags
        if (rdy)
        {
            _ai7 = (ai & 0x80) != 0;
            _bi7 = (tempBi & 0x80) != 0;
            Out = (byte)temp;
            CO = ((temp >> 8) & 1) != 0 || co9;
            N = (temp & 0x80) != 0;
            HC = tempHc;
        }
    }
}