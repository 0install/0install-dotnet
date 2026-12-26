// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Model.Preferences;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services.Solvers;
using ZeroInstall.Store.Feeds;
using ZeroInstall.Store.Trust;

namespace ZeroInstall.Commands;

/// <summary>
/// Marks specific implementation versions as preferred for future runs.
/// </summary>
internal static class PinUtils
{
    /// <summary>
    /// Pins a specific implementation for future runs.
    /// </summary>
    public static void Pin(ImplementationSelection implementation)
        => FeedPreferences.UpdateFor(
            implementation.FromFeed ?? implementation.InterfaceUri,
            preferences => preferences[implementation.ID].UserStability = Stability.Preferred);

    /// <summary>
    /// Unpins all previously pinned implementations.
    /// </summary>
    public static void Unpin(FeedUri interfaceUri)
    {
        foreach (var feedUri in GetFeedUris(interfaceUri))
        {
            var preferences = FeedPreferences.LoadFor(feedUri);
            var pinned = preferences.Implementations.Where(x => x.UserStability == Stability.Preferred).ToList();
            if (pinned.Count == 0) continue;

            foreach (var implementation in pinned)
                implementation.UserStability = Stability.Unset;
            preferences.SaveFor(feedUri);
        }
    }

    /// <summary>
    /// Returns the URIs of all feeds that may provide implementations for an interface.
    /// </summary>
    private static IEnumerable<FeedUri> GetFeedUris(FeedUri interfaceUri)
    {
        var feedCache = FeedCaches.Default(OpenPgp.Verifying());
        var feedUris = new HashSet<FeedUri>();

        void Add(FeedUri? feedUri)
        {
            if (feedUri == null || !feedUris.Add(feedUri)) return; // Source may be missing in malformed feeds
            try
            {
                foreach (var reference in feedCache.GetFeed(feedUri)?.Feeds ?? [])
                    Add(reference.Source); // Architecture and language may have been different when pinning, so do not filter
            }
            #region Error handling
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Info($"Unable to load {feedUri.ToStringRfc()} to look for sub-feeds", ex);
            }
            #endregion
        }

        Add(interfaceUri);
        foreach (string path in SelectionCandidateProvider.GetNativeFeedPaths(interfaceUri).Concat(SelectionCandidateProvider.GetSitePackagePaths(interfaceUri)))
            Add(new(path));
        foreach (var reference in InterfacePreferences.LoadFor(interfaceUri).Feeds)
            Add(reference.Source);

        return feedUris;
    }
}
