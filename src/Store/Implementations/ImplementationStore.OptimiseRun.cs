// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Store.Manifests;

namespace ZeroInstall.Store.Implementations;

partial class ImplementationStore
{
    /// <summary>
    /// Manages state during a single <see cref="IImplementationStore.Optimise"/> run.
    /// </summary>
    [MustDisposeResource]
    private sealed record OptimiseRun(string StorePath) : IDisposable
    {
        [SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Local")]
        private sealed record DedupKey(long Size, long LastModified, bool Executable, ManifestFormat Format, string Digest);

        private sealed record StoreFile(string ImplementationPath, string RelativePath)
        {
            public static implicit operator string(StoreFile file) => Paths.Combine(file.ImplementationPath, file.RelativePath);
        }

        private readonly Dictionary<DedupKey, StoreFile> _fileHashes = [];
        private readonly HashSet<string> _unsealedImplementations = [];

        /// <summary>
        /// The number of bytes saved by deduplication.
        /// </summary>
        public long SavedBytes;

        /// <summary>
        /// Executes the work-step for a single implementation.
        /// </summary>
        public void Work(ManifestDigest manifestDigest)
        {
            if (manifestDigest.Best is not {} digestString) return;
            string implementationPath = Paths.Combine(StorePath, digestString);
            var manifest = Manifest.Load(Paths.Combine(implementationPath, Manifest.ManifestFile), ManifestFormat.FromPrefix(digestString));

            foreach ((string directoryPath, var directory) in manifest)
            {
                string currentDirectory = Paths.ToNative(directoryPath);
                foreach ((string elementName, var element) in directory)
                {
                    if (element is ManifestFile(var digest, var modifiedTime, var size) {Size: > 0})
                    {
                        var key = new DedupKey(size, modifiedTime, Executable: element is ManifestExecutableFile, manifest.Format, digest);
                        var file = new StoreFile(implementationPath, Paths.Combine(currentDirectory, elementName));

                        if (_fileHashes.TryGetValue(key, out var existingFile))
                        {
                            if (JoinWithHardlink(file, existingFile))
                                SavedBytes += size;
                        }
                        else _fileHashes.Add(key, file);
                    }
                }
            }
        }

        private bool JoinWithHardlink(StoreFile file1, StoreFile file2)
        {
            try
            {
                if (FileUtils.AreHardlinked(file1, file2)) return false;
            }
            catch (IOException)
            {
                // Do not touch file if hardlink status cannot be determined
                return false;
            }

            if (_unsealedImplementations.Add(file1.ImplementationPath))
                FileUtils.DisableWriteProtection(file1.ImplementationPath);
            if (_unsealedImplementations.Add(file2.ImplementationPath))
                FileUtils.DisableWriteProtection(file2.ImplementationPath);

            Log.Info($"Hard link: {file1} <=> {file2}");
            using var tempFile = new TemporaryFile("0install-optimise", StorePath);
            File.Delete(tempFile);
            FileUtils.CreateHardlink(tempFile, file2);
            FileUtils.Replace(tempFile, file1);
            return true;
        }

        public void Dispose()
        {
            foreach (string path in _unsealedImplementations)
            {
                try
                {
                    FileUtils.EnableWriteProtection(path);
                }
                #region Error handling
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Error(string.Format(Resources.UnableToWriteProtect, path), ex);
                }
                #endregion
            }
        }
    }
}
