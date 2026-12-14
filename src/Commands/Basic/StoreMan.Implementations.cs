// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.Common.Net;
using ZeroInstall.Archives.Builders;
using ZeroInstall.Archives.Extractors;
using ZeroInstall.Services.Fetchers;
using ZeroInstall.Store.FileSystem;
using ZeroInstall.Store.Implementations;

namespace ZeroInstall.Commands.Basic;

partial class StoreMan
{
    public class Add(ICommandHandler handler) : StoreSubCommand(handler)
    {
        public const string Name = "add";
        public override string Description => Resources.DescriptionStoreAdd;
        public override string Usage => "DIGEST (DIRECTORY | (ARCHIVE [EXTRACT [MIME-TYPE [...]]))";
        protected override int AdditionalArgsMin => 2;

        public override ExitCode Execute()
        {
            var manifestDigest = new ManifestDigest(AdditionalArgs[0]);
            if (Directory.Exists(AdditionalArgs[1]))
            {
                if (AdditionalArgs.Count > 2) throw new OptionException(Resources.TooManyArguments + Environment.NewLine + AdditionalArgs.Skip(2).JoinEscapeArguments(), null);
                return AddToStore(manifestDigest, FromDirectory);
            }
            return AddToStore(manifestDigest, FromArchives);
        }

        private void FromDirectory(IBuilder builder)
            => Handler.RunTask(new ReadDirectory(Paths.Absolute(AdditionalArgs[1]), builder));

        private void FromArchives(IBuilder builder)
        {
            for (int i = 0; i < (AdditionalArgs.Count + 1) / 3; i++)
            {
                string path = AdditionalArgs[i * 3 + 1];
                string mimeType = (AdditionalArgs.Count > i * 3 + 3)
                    ? AdditionalArgs[i * 3 + 3]
                    : Archive.GuessMimeType(AdditionalArgs[i * 3 + 1]);
                string? subDir = (AdditionalArgs.Count > i * 3 + 2) ? AdditionalArgs[i * 3 + 2] : null;

                void Callback(Stream stream)
                    => ArchiveExtractor.For(mimeType, Handler)
                                       .Extract(builder, stream, subDir);

                Handler.RunTask(
                    Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile
                        ? new DownloadFile(uri, Callback)
                        : new ReadFile(path, Callback));
            }
        }
    }

    public class Copy(ICommandHandler handler) : StoreSubCommand(handler)
    {
        public const string Name = "copy";
        public override string Description => Resources.DescriptionStoreCopy;
        public override string Usage => "(DIRECTORY | URI | discover:DIGEST) [CACHE]";
        protected override int AdditionalArgsMin => 1;
        protected override int AdditionalArgsMax => 2;

        public override ExitCode Execute()
        {
            SetStorePaths(AdditionalArgs.Skip(1).ToList());

            if (Uri.TryCreate(AdditionalArgs[0], UriKind.Absolute, out var uri) && !uri.IsFile)
            {
                var manifestDigest = new ManifestDigest(Path.GetFileNameWithoutExtension(uri.LocalPath));
                if (uri.Scheme == "discover") uri = DiscoverImplementation(manifestDigest);
                var extractor = ArchiveExtractor.For(Archive.GuessMimeType(uri.LocalPath), Handler);
                return AddToStore(manifestDigest, builder => Handler.RunTask(new DownloadFile(uri, stream => extractor.Extract(builder, stream))));
            }
            else
            {
                string path = Paths.Absolute(AdditionalArgs[0]).TrimEnd(Path.DirectorySeparatorChar);
                var manifestDigest = new ManifestDigest(Paths.FileName(path));
                return AddToStore(manifestDigest, builder => Handler.RunTask(new ReadDirectory(path, builder)));
            }
        }

        private Uri DiscoverImplementation(ManifestDigest manifestDigest)
            => Handler.RunTaskAndReturn(ResultTask.Create(Resources.DiscoveringImplementation, () =>
            {
                using var discovery = new ImplementationDiscovery();
                return discovery.GetImplementation(manifestDigest, Handler.CancellationToken);
            }));
    }

    public class Export(ICommandHandler handler) : StoreSubCommand(handler)
    {
        public const string Name = "export";
        public override string Description => Resources.DescriptionStoreExport;
        public override string Usage => "DIGEST OUTPUT-ARCHIVE [MIME-TYPE]";
        protected override int AdditionalArgsMin => 2;
        protected override int AdditionalArgsMax => 3;

        public override ExitCode Execute()
        {
            var digest = new ManifestDigest(AdditionalArgs[0]);
            ArchiveBuilder.RunForDirectory(
                sourcePath: ImplementationStore.GetPath(digest) ?? throw new ImplementationNotFoundException(digest),
                archivePath: AdditionalArgs[1],
                mimeType: AdditionalArgs.Count == 3 ? AdditionalArgs[3] : Archive.GuessMimeType(AdditionalArgs[1]),
                Handler);

            return ExitCode.OK;
        }
    }

    public class Find(ICommandHandler handler) : StoreSubCommand(handler)
    {
        public const string Name = "find";
        public override string Description => Resources.DescriptionStoreFind;
        public override string Usage => "DIGEST";
        protected override int AdditionalArgsMin => 1;
        protected override int AdditionalArgsMax => 1;

        public override ExitCode Execute()
        {
            var digest = new ManifestDigest(AdditionalArgs[0]);

            string path = ImplementationStore.GetPath(digest) ?? throw new ImplementationNotFoundException(digest);
            Handler.Output(string.Format(Resources.LocalPathOf, AdditionalArgs[0]), path);
            return ExitCode.OK;
        }
    }

    public class Remove(ICommandHandler handler) : StoreSubCommand(handler)
    {
        public const string Name = "remove";
        public override string Description => Resources.DescriptionStoreRemove;
        public override string Usage => "DIGEST+";
        protected override int AdditionalArgsMin => 1;

        public override ExitCode Execute()
        {
            bool removed = false;
            foreach (var digest in AdditionalArgs.Select(x => new ManifestDigest(x)))
                removed |= ImplementationStore.Remove(digest);
            return removed ? ExitCode.OK : ExitCode.NoChanges;
        }
    }

    public class Verify(ICommandHandler handler) : StoreSubCommand(handler)
    {
        public const string Name = "verify";
        public override string Description => Resources.DescriptionStoreVerify;
        public override string Usage => "(DIRECTORY DIGEST | DIGEST+)";
        protected override int AdditionalArgsMin => 1;

        public override ExitCode Execute()
        {
            if (AdditionalArgs is [var directory, var digest] && (!IsDigest(directory) || IsPath(directory)))
            {
                // Verify an arbitrary directory
                return Run(() => ImplementationStoreUtils.Verify(directory, new ManifestDigest(digest), Handler));
            }

            // Verify directories inside the store
            var exitCode = ExitCode.OK;
            foreach (var manifestDigest in AdditionalArgs.Select(x => new ManifestDigest(x)).ToList())
            {
                var result = Run(() => ImplementationStore.Verify(manifestDigest));
                if (result != ExitCode.OK && exitCode != ExitCode.DigestMismatch)
                    exitCode = result;
            }
            return exitCode;
        }

        private ExitCode Run(Action verify)
        {
            try
            {
                verify();
                return ExitCode.OK;
            }
            catch (DigestMismatchException ex)
            {
                Handler.Output(Resources.VerifyImplementation, ex.LongMessage);
                return ExitCode.DigestMismatch;
            }
            catch (ImplementationNotFoundException ex) when (AdditionalArgs.Count > 1)
            {
                // Report and continue with the remaining digests
                Handler.Error(ex);
                return ExitCode.IOError;
            }
        }

        private static bool IsDigest(string value)
        {
            var digest = new ManifestDigest();
            digest.TryParse(value);
            return digest.AvailableDigests.Any();
        }

        /// <summary>
        /// Indicates whether <paramref name="value"/> is explicitly a path rather than a bare name.
        /// Store directories are named after their digest, so a bare name matching a directory in the working directory must still be treated as a digest.
        /// </summary>
        private static bool IsPath(string value)
            => Path.IsPathRooted(value)
            || value.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0;
    }
}
