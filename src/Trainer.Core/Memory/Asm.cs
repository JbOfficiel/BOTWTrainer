namespace Trainer.Core.Memory;

/// <summary>Minimal x64 assembler for trainer stubs: raw bytes, labels, rel32 branches/calls and RIP-relative operands.
/// The code is assembled for a fixed base address (a cave allocated near the game module).</summary>
public sealed class Asm
{
    readonly List<byte> _b = new();
    readonly Dictionary<string, int> _labels = new();
    readonly List<(int pos, int end, string? label, ulong abs)> _fix = new();   // rel32 at pos, relative to end
    public ulong Base { get; }
    public Asm(ulong baseAddr) { Base = baseAddr; }

    public int Pos => _b.Count;
    public ulong Here => Base + (ulong)_b.Count;
    public ulong AddrOf(string label) => Base + (ulong)_labels[label];

    public Asm B(params byte[] bytes) { _b.AddRange(bytes); return this; }
    public Asm Label(string name) { _labels[name] = _b.Count; return this; }
    public Asm Align(int n) { while (_b.Count % n != 0) _b.Add(0xCC); return this; }
    public Asm Q(ulong v) { _b.AddRange(BitConverter.GetBytes(v)); return this; }
    public Asm D(uint v) { _b.AddRange(BitConverter.GetBytes(v)); return this; }
    public Asm F(float v) { _b.AddRange(BitConverter.GetBytes(v)); return this; }

    Asm Rel(byte[] op, string? label, ulong abs, int trailing = 0)
    {
        _b.AddRange(op);
        int pos = _b.Count; _b.AddRange(new byte[4]); for (int i = 0; i < trailing; i++) _b.Add(0);
        _fix.Add((pos, _b.Count, label, abs));
        return this;
    }

    public Asm Jmp(string label) => Rel(new byte[] { 0xE9 }, label, 0);
    public Asm Jmp(ulong abs) => Rel(new byte[] { 0xE9 }, null, abs);
    public Asm Call(ulong abs) => Rel(new byte[] { 0xE8 }, null, abs);
    public Asm Call(string label) => Rel(new byte[] { 0xE8 }, label, 0);
    /// <summary>Conditional jump; cc = low nibble of the 0F 8x opcode (4 = je, 5 = jne, 0xC = jl, 0xD = jge, 0xE = jle, 0xF = jg).</summary>
    public Asm Jcc(byte cc, string label) => Rel(new byte[] { 0x0F, (byte)(0x80 | cc) }, label, 0);

    /// <summary>Instruction with a RIP-relative operand: <paramref name="op"/> is everything up to (and including) the ModRM byte,
    /// then disp32, then <paramref name="imm"/> immediate bytes.</summary>
    public Asm RipLabel(byte[] op, string label, params byte[] imm)
    {
        Rel(op, label, 0, imm.Length);
        for (int i = 0; i < imm.Length; i++) _b[_b.Count - imm.Length + i] = imm[i];
        return this;
    }
    public Asm RipAbs(byte[] op, ulong abs, params byte[] imm)
    {
        Rel(op, null, abs, imm.Length);
        for (int i = 0; i < imm.Length; i++) _b[_b.Count - imm.Length + i] = imm[i];
        return this;
    }

    /// <summary>mov rax, imm64</summary>
    public Asm MovRaxImm(ulong v) { _b.Add(0x48); _b.Add(0xB8); return Q(v); }

    public byte[] Build()
    {
        var o = _b.ToArray();
        foreach (var (pos, end, label, abs) in _fix)
        {
            ulong target = label != null ? Base + (ulong)_labels[label] : abs;
            long rel = (long)target - (long)(Base + (ulong)end);
            if (rel is < int.MinValue or > int.MaxValue) throw new InvalidOperationException("Cible hors de portée rel32.");
            BitConverter.TryWriteBytes(o.AsSpan(pos), (int)rel);
        }
        return o;
    }
}
