using System;

namespace FluentAssembler;

public static class Extensions
{
    public static Assembler Label(this string label, Assembler a) => a.Label(label);
}
