// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Store.Manifests;

namespace ZeroInstall.Store.FileSystem;

/// <summary>
/// Reads the content of a directory to an <see cref="IBuilder"/>.
/// </summary>
public class ReadDirectory : ReadDirectoryBase
{
    private readonly IForwardOnlyBuilder _builder;
    private readonly Manifest? _manifest;

    /// <summary>
    /// Creates a new directory read task.
    /// </summary>
    /// <param name="path">The path of the directory to read.</param>
    /// <param name="builder">The builder to read to.</param>
    /// <param name="name">A name describing the task in human-readable form.</param>
    /// <param name="subDir">The relative path of a subdirectory within the <paramref name="path"/> to scope the read to. Use this if you still want <paramref name="path"/> to be the location to search for a <see cref="Manifest"/> file but only read a subdirectory within it.</param>
    public ReadDirectory(string path, IForwardOnlyBuilder builder, [Localizable(true)] string? name = null, string? subDir = null)
        : base(string.IsNullOrEmpty(subDir) ? path : Paths.Combine(path, Paths.ToNative(subDir)))
    {
        _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        Name = name ?? string.Format(Resources.ReadDirectory, path);

        if (ShouldReadManifest(path))
        {
            _manifest = Manifest.TryLoad(Paths.Combine(path, Manifest.ManifestFile))
                               ?.ScopedTo(Paths.ToUnix(subDir));
        }
    }

    private static bool ShouldReadManifest(string path)
    {
        try
        {
            // Symlinks and executable bits may be lost on non-Unix filesystems and can be reconstructed from a manifest file
            return !FileUtils.IsUnixFS(Paths.Combine(path, ".."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <inheritdoc/>
    public override string Name { get; }

    /// <inheritdoc/>
    protected override void HandleDirectory(DirectoryInfo entry)
    {
        string path = entry.RelativeTo(Source);
        if (entry.IsSymlink(out string? target))
            _builder.AddSymlink(path, Paths.ToUnix(target));
        else
            _builder.AddDirectory(path);
    }

    /// <inheritdoc/>
    protected override void HandleFile(FileInfo file, FileInfo? hardlinkTarget = null)
    {
        string path = file.RelativeTo(Source);
        if (Manifest.RejectPath(path)) return;

        _builder.AddFile(path, file,
            _manifest?.TryGetElement(file.RelativeTo(Source)),
            hardlinkTarget?.RelativeTo(Source));
    }
}
