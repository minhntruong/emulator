using System.Reflection;
using System.Reflection.Emit;

namespace Minh6502.Tests;

// The rule of this project: the call tree is deep instead of wide.
[TestClass]
public sealed class CallTreeTests
{
    private const int MaxCalls = 3;

    private const BindingFlags Everything = BindingFlags.Instance | BindingFlags.Static |
                                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void NoMethodContainsMoreThanThreeCalls()
    {
        var calls = typeof(Cpu).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(Everything).Cast<MethodBase>().Concat(t.GetConstructors(Everything)))
            .ToDictionary(m => m, CallsIn);

        TestContext.WriteLine($"{calls.Count} methods; the deepest path from Tick has {Depth(typeof(Cpu).GetMethod("Tick")!, calls)} levels");
        var tooWide = calls.Where(c => c.Value.Count > MaxCalls)
            .Select(c => $"{c.Key.DeclaringType!.Name}.{c.Key.Name} has {c.Value.Count}: {string.Join(", ", c.Value.Select(m => m.Name))}");
        Assert.AreEqual("", string.Join('\n', tooWide));
    }

    private static int Depth(MethodBase method, Dictionary<MethodBase, List<MethodBase>> calls) =>
        1 + (calls.TryGetValue(method, out var inner) ? inner.Select(m => Depth(m, calls)).DefaultIfEmpty(0).Max() : 0);

    // Every call written in the method's body. Property accessors and constructors do not count.
    private static List<MethodBase> CallsIn(MethodBase method)
    {
        var calls = new List<MethodBase>();
        byte[] il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (int i = 0; i < il.Length;)
        {
            short value = il[i++];
            if (value == 0xFE) value = (short)(0xFE00 | il[i++]);
            OpCode code = OpCodesByValue[value];

            if (code.OperandType == OperandType.InlineMethod && code != OpCodes.Newobj)
            {
                MethodBase called = method.Module.ResolveMethod(BitConverter.ToInt32(il, i))!;
                if (!called.IsSpecialName) calls.Add(called);
            }

            i += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4,
            };
        }
        return calls;
    }
}
