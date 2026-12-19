// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Model;

/// <summary>
/// Contains extension methods for <see cref="Architecture"/>, <see cref="OS"/> and <see cref="Cpu"/>.
/// </summary>
public static class ArchitectureExtensions
{
    extension(Architecture architecture)
    {
        /// <summary>
        /// Determines whether an implementation for <paramref name="architecture"/> can run on <paramref name="target"/>.
        /// </summary>
        public bool RunsOn(Architecture target)
            => architecture.OS.RunsOn(target.OS)
            && (architecture.Cpu.RunsOn(target.Cpu)
             || architecture.Cpu is >= Cpu.I386 and <= Cpu.X64 && target is {Cpu: Cpu.AArch64, OS: OS.Windows or OS.MacOSX}); // x86/64 emulation on ARM
    }

    extension(OS os)
    {
        /// <summary>
        /// Determines whether an implementation for <paramref name="os"/> can run on <paramref name="target"/>.
        /// </summary>
        public bool RunsOn(OS target)
            => os switch
            {
                OS.Unknown => false,

                // Exact match
                _ when os == target => true,

                // Platform-neutral implementation
                OS.All => true,
                _ when target == OS.All => true,

                // Compatible supersets
                OS.Windows when target == OS.Cygwin => true,
                OS.Darwin when target == OS.MacOSX => true,
                OS.Posix when target <= OS.Cygwin => true,

                _ => false
            };
    }

    extension(Cpu cpu)
    {
        /// <summary>
        /// Determines whether an implementation for <paramref name="cpu"/> can run on <paramref name="target"/>.
        /// </summary>
        public bool RunsOn(Cpu target)
            => cpu switch
            {
                Cpu.Unknown => false,

                // Exact match
                _ when cpu == target => true,

                // Platform-neutral implementation
                Cpu.All => true,
                _ when target == Cpu.All => true,

                // Compatible supersets
                >= Cpu.I386 and <= Cpu.X64 when target >= cpu && target <= Cpu.X64 => true,
                >= Cpu.Ppc and <= Cpu.Ppc64 when target >= cpu && target <= Cpu.Ppc64 => true,
                >= Cpu.ArmV6L and <= Cpu.AArch64 when target >= cpu && target <= Cpu.AArch64 => true,
                Cpu.Arm64EC when target == Cpu.AArch64 => true,

                _ => false
            };

        /// <summary>
        /// Gets the group of CPU architectures that this CPU architecture can be combined with, within a single process.
        /// </summary>
        public CpuGroup? GetGroup()
            => cpu switch
            {
                >= Cpu.I386 and <= Cpu.I686 => CpuGroup.X86,
                Cpu.X64 or Cpu.Arm64EC => CpuGroup.X64,
                Cpu.ArmV6L or Cpu.ArmV7L => CpuGroup.Arm32,
                Cpu.AArch64 => CpuGroup.Arm64,
                _ => null
            };
    }
}
