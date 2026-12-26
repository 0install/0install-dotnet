// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Publish.EntryPoints;

/// <summary>
/// Contains test methods for <see cref="PosixBinary"/>.
/// </summary>
public class PosixBinaryTest : CandidateTest
{
    public static readonly PosixBinary Reference32 = new() {RelativePath = "elf32", Name = "elf32", Architecture = new(OS.Linux, Cpu.I386)};
    public static readonly PosixBinary Reference64 = new() {RelativePath = "elf64", Name = "elf64", Architecture = new(OS.Linux, Cpu.X64)};

    [Fact]
    public void Elf32() => TestAnalyze(Reference32, executable: true);

    [Fact]
    public void Elf64() => TestAnalyze(Reference64, executable: true);

    [Fact]
    public void ElfArm64()
    {
        var file = Deploy(Reference64, xbit: true);
        Patch(file, offset: ElfMachineOffset, value: ElfMachineAArch64);

        var candidate = new PosixBinary();
        candidate.Analyze(baseDirectory: Directory, file).Should().BeTrue();
        candidate.Architecture.Should().Be(new Architecture(OS.Linux, Cpu.AArch64));
    }

    [Fact]
    public void PositionIndependentExecutable()
    {
        var file = Deploy(Reference64, xbit: true);
        Patch(file, offset: ElfTypeOffset, value: ElfTypeDyn);

        var candidate = new PosixBinary();
        candidate.Analyze(baseDirectory: Directory, file).Should().BeTrue();
        candidate.Should().Be(Reference64);
    }

    [Fact]
    public void SharedLibrary()
    {
        var file = Deploy(Reference64, xbit: true);
        Patch(file, offset: ElfTypeOffset, value: ElfTypeDyn);
        Patch(file, offset: InterpreterHeaderOffset, value: 0); // Turn PT_INTERP into PT_NULL

        new PosixBinary().Analyze(baseDirectory: Directory, file).Should().BeFalse();
    }

    private const int ElfTypeOffset = 16;
    private const byte ElfTypeDyn = 3;
    private const int ElfMachineOffset = 18;
    private const byte ElfMachineAArch64 = 183;
    private const int InterpreterHeaderOffset = 64 + 56; // Second program header in elf64

    private static void Patch(FileInfo file, int offset, byte value)
    {
        using var stream = file.OpenWrite();
        stream.Position = offset;
        stream.WriteByte(value);
    }

    [Fact]
    public void NotExecutable()
        => new PosixBinary().Analyze(baseDirectory: Directory, file: Deploy(Reference32, xbit: false))
                            .Should().BeFalse();

    [Fact]
    public void NotElf()
        => new PosixBinary().Analyze(baseDirectory: Directory, file: Deploy(PosixScriptTest.Reference, xbit: true))
                            .Should().BeFalse();
}
