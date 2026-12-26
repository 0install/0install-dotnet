// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ELFSharp.ELF;
using ELFSharp.ELF.Segments;
using NanoByte.Common.Streams;

namespace ZeroInstall.Publish.EntryPoints;

/// <summary>
/// An ELF (Executable and Linkable Format) binary for a POSIX-style operation system.
/// </summary>
public sealed class PosixBinary : PosixExecutable
{
    /// <inheritdoc/>
    internal override bool Analyze(DirectoryInfo baseDirectory, FileInfo file)
    {
        if (!base.Analyze(baseDirectory, file)) return false;
        if (!HasMagicBytes(file)) return false;

        Name = file.Name;
        Architecture = new(OS.Linux);

        IELF? elfData = null;
        try
        {
            if (ELFReader.TryLoad(file.FullName, out elfData))
            {
                if (elfData.Class == Class.NotELF || !HasExecutableType(elfData)) return false;

                Architecture = new(OS.Linux, GetCpu(elfData));
            }
        }
        catch (NullReferenceException)
        {}
        finally
        {
            elfData?.Dispose();
        }

        return true;
    }

    private static bool HasMagicBytes(FileInfo file)
    {
        using var stream = file.OpenRead();
        try
        {
            var magic = stream.Read(4);
            if (magic[0] != 0x7f || magic[1] != 0x45 || magic[2] != 0x4c || magic[3] != 0x46) return false;
        }
        catch (IOException)
        {
            return false;
        }

        return true;
    }

    private static bool HasExecutableType(IELF elfData)
        => elfData.Type switch
        {
            FileType.Executable => true,
            // Position-independent executables have the same type as shared libraries, but specify a program interpreter (dynamic linker)
            FileType.SharedObject => elfData.Segments.Any(x => x.Type == SegmentType.Interpreter),
            _ => false
        };

    private static Cpu GetCpu(IELF elfData)
        => elfData.Machine switch
        {
            Machine.Intel386 => Cpu.I386,
            Machine.Intel486 => Cpu.I486,
            Machine.AMD64 => Cpu.X64,
            Machine.AArch64 => Cpu.AArch64,
            Machine.PPC => Cpu.Ppc,
            Machine.PPC64 => Cpu.Ppc64,
            _ => Cpu.Unknown
        };
}
