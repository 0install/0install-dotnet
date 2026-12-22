// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.DesktopIntegration;

/// <summary>
/// Extension methods for <see cref="FeedTarget"/>.
/// </summary>
internal static class FeedTargetExtensions
{
    extension(FeedTarget target)
    {
        /// <summary>
        /// Returns the command to specify when launching the application, making the default explicit if required.
        /// </summary>
        /// <param name="command">The command within the application; <c>null</c> or empty for <see cref="Command.NameRun"/>.</param>
        /// <remarks>
        /// The <see cref="Requirements"/> of a named app may specify a different command to be used when none is specified on the command-line.
        /// Do not use this for <see cref="AccessPoints.AppAlias"/>es, since they are meant to use the command from the <see cref="Requirements"/>.
        /// </remarks>
        public string? GetExplicitCommand(string? command)
            => target.Uri.IsPetName && string.IsNullOrEmpty(command)
                ? Command.NameRun
                : command;
    }
}
