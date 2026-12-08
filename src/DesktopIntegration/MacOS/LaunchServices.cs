// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Runtime.InteropServices;
using NanoByte.Common.Native;

namespace ZeroInstall.DesktopIntegration.MacOS;

/// <summary>
/// Provides access to the macOS Launch Services and Uniform Type Identifier APIs.
/// </summary>
internal static class LaunchServices
{
    /// <summary>
    /// The path of the <c>lsregister</c> tool, used to register app bundles with Launch Services.
    /// </summary>
    public const string LsRegister = "/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister";

    /// <summary>
    /// Registers an app bundle with Launch Services.
    /// </summary>
    public static void Register(string bundlePath)
        => Unix.FreeDesktop.TryRun(LsRegister, ["-f", bundlePath]);

    /// <summary>
    /// Unregisters an app bundle from Launch Services.
    /// </summary>
    public static void Unregister(string bundlePath)
        => Unix.FreeDesktop.TryRun(LsRegister, ["-u", bundlePath]);

    /// <summary>
    /// Determines the Uniform Type Identifier the system uses for a file extension.
    /// </summary>
    /// <param name="extension">The file extension, with or without leading dot.</param>
    /// <returns>The UTI; <c>null</c> if the system does not know the extension or the information is not available.</returns>
    /// <param name="allowDynamic">Return a dynamic UTI (<c>dyn.*</c>) for extensions the system does not know instead of <c>null</c>.</param>
    public static string? GetTypeForExtension(string extension, bool allowDynamic = false)
        => GetTypeForTag(TagClassFilenameExtension, extension.TrimStart('.'), allowDynamic);

    /// <summary>
    /// Determines the Uniform Type Identifier the system uses for a MIME type.
    /// </summary>
    /// <param name="mimeType">The MIME type.</param>
    /// <returns>The UTI; <c>null</c> if the system does not know the MIME type or the information is not available.</returns>
    public static string? GetTypeForMimeType(string mimeType)
        => GetTypeForTag(TagClassMimeType, mimeType);

    private static string? GetTypeForTag(string tagClass, string tag, bool allowDynamic = false)
    {
        if (!UnixUtils.IsMacOSX || string.IsNullOrEmpty(tag)) return null;

        try
        {
            using var tagClassString = new CFString(tagClass);
            using var tagString = new CFString(tag);
            var result = UTTypeCreatePreferredIdentifierForTag(tagClassString, tagString, IntPtr.Zero);
            if (result == IntPtr.Zero) return null;
            try
            {
                string? uti = CFString.ToManaged(result);
                return uti == null || (!allowDynamic && uti.StartsWithOrdinal("dyn.")) ? null : uti; // Dynamic UTIs indicate unknown types
            }
            finally
            {
                CFRelease(result);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Info("Unable to determine Uniform Type Identifier", ex);
            return null;
        }
    }

    /// <summary>
    /// Returns the bundle identifier of the default handler.
    /// </summary>
    /// <param name="key">A URL scheme or Uniform Type Identifier, prefixed with <c>scheme:</c> or <c>type:</c>.</param>
    /// <returns>The bundle identifier; <c>null</c> if there is none or the information is not available.</returns>
    public static string? GetDefaultHandler(string key)
    {
        if (!UnixUtils.IsMacOSX) return null;

        var (kind, value) = SplitKey(key);
        try
        {
            using var valueString = new CFString(value);
            var result = kind == "scheme"
                ? LSCopyDefaultHandlerForURLScheme(valueString)
                : LSCopyDefaultRoleHandlerForContentType(valueString, RolesAll);
            if (result == IntPtr.Zero) return null;
            try
            {
                return CFString.ToManaged(result);
            }
            finally
            {
                CFRelease(result);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Info($"Unable to determine default handler for {key}", ex);
            return null;
        }
    }

    /// <summary>
    /// Makes an application the default handler.
    /// </summary>
    /// <param name="key">A URL scheme or Uniform Type Identifier, prefixed with <c>scheme:</c> or <c>type:</c>.</param>
    /// <param name="bundleID">The bundle identifier of the application.</param>
    /// <remarks>macOS may ask the user to confirm the change.</remarks>
    public static void SetDefaultHandler(string key, string bundleID)
    {
        var (kind, value) = SplitKey(key);
        Call($"Setting default handler for {key}", () =>
        {
            using var valueString = new CFString(value);
            using var bundleIDString = new CFString(bundleID);
            return kind == "scheme"
                ? LSSetDefaultHandlerForURLScheme(valueString, bundleIDString)
                : LSSetDefaultRoleHandlerForContentType(valueString, RolesAll, bundleIDString);
        });
    }

    private static (string kind, string value) SplitKey(string key)
    {
        int index = key.IndexOf(':');
        return (key.Substring(0, index), key.Substring(index + 1));
    }
    private static void Call(string description, Func<int> call)
    {
        if (!UnixUtils.IsMacOSX) return;

        try
        {
            int status = call();
            if (status != 0) Log.Warn($"{description} failed with status {status}");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warn($"{description} failed", ex);
        }
    }

    /// <summary>
    /// Creates a Finder alias file.
    /// </summary>
    /// <param name="targetPath">The path of the file or directory the alias points to.</param>
    /// <param name="aliasPath">The path of the alias file to create.</param>
    /// <exception cref="IOException">The alias could not be created.</exception>
    public static void CreateAlias(string targetPath, string aliasPath)
    {
        try
        {
            using var targetPathString = new CFString(targetPath);
            using var aliasPathString = new CFString(aliasPath);
            var targetUrl = CFURLCreateWithFileSystemPath(IntPtr.Zero, targetPathString, PosixPathStyle, Directory.Exists(targetPath));
            var aliasUrl = CFURLCreateWithFileSystemPath(IntPtr.Zero, aliasPathString, PosixPathStyle, false);
            try
            {
                var bookmark = CFURLCreateBookmarkData(IntPtr.Zero, targetUrl, BookmarkSuitableForBookmarkFile, IntPtr.Zero, IntPtr.Zero, out var error);
                if (bookmark == IntPtr.Zero)
                {
                    if (error != IntPtr.Zero) CFRelease(error);
                    throw new IOException($"Failed to create bookmark data for {targetPath}");
                }
                try
                {
                    if (!CFURLWriteBookmarkDataToFile(bookmark, aliasUrl, IntPtr.Zero, out error))
                    {
                        if (error != IntPtr.Zero) CFRelease(error);
                        throw new IOException($"Failed to write alias {aliasPath}");
                    }
                }
                finally
                {
                    CFRelease(bookmark);
                }
            }
            finally
            {
                if (targetUrl != IntPtr.Zero) CFRelease(targetUrl);
                if (aliasUrl != IntPtr.Zero) CFRelease(aliasUrl);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new IOException($"Failed to create alias {aliasPath}", ex);
        }
    }

    #region Native
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreServices = "/System/Library/Frameworks/CoreServices.framework/CoreServices";

    private const string TagClassFilenameExtension = "public.filename-extension", TagClassMimeType = "public.mime-type";
    private const uint RolesAll = 0xFFFFFFFF;
    private const int PosixPathStyle = 0;
    private static readonly IntPtr BookmarkSuitableForBookmarkFile = new(1 << 10);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);

    [DllImport(CoreFoundation, CharSet = CharSet.Unicode)]
    private static extern IntPtr CFStringCreateWithCharacters(IntPtr alloc, string chars, IntPtr numChars);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringGetLength(IntPtr theString);

    [DllImport(CoreFoundation, CharSet = CharSet.Unicode)]
    private static extern void CFStringGetCharacters(IntPtr theString, CFRange range, [Out] char[] buffer);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateWithFileSystemPath(IntPtr allocator, CFString filePath, int pathStyle, [MarshalAs(UnmanagedType.I1)] bool isDirectory);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateBookmarkData(IntPtr allocator, IntPtr url, IntPtr options, IntPtr resourcePropertiesToInclude, IntPtr relativeToURL, out IntPtr error);

    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFURLWriteBookmarkDataToFile(IntPtr bookmarkRef, IntPtr fileURL, IntPtr options, out IntPtr errorRef);

    [DllImport(CoreServices)]
    private static extern IntPtr UTTypeCreatePreferredIdentifierForTag(CFString inTagClass, CFString inTag, IntPtr inConformingToUTI);

    [DllImport(CoreServices)]
    private static extern IntPtr LSCopyDefaultRoleHandlerForContentType(CFString inContentType, uint inRole);

    [DllImport(CoreServices)]
    private static extern IntPtr LSCopyDefaultHandlerForURLScheme(CFString inURLScheme);

    [DllImport(CoreServices)]
    private static extern int LSSetDefaultRoleHandlerForContentType(CFString inContentType, uint inRole, CFString inHandlerBundleID);

    [DllImport(CoreServices)]
    private static extern int LSSetDefaultHandlerForURLScheme(CFString inURLScheme, CFString inHandlerBundleID);

    [StructLayout(LayoutKind.Sequential)]
    private struct CFRange(IntPtr location, IntPtr length)
    {
        public IntPtr Location = location;
        public IntPtr Length = length;
    }

    /// <summary>
    /// An owned reference to a Core Foundation string.
    /// </summary>
    private sealed class CFString : SafeHandle
    {
        public CFString(string value) : base(IntPtr.Zero, ownsHandle: true)
        {
            SetHandle(CFStringCreateWithCharacters(IntPtr.Zero, value, new(value.Length)));
            if (IsInvalid) throw new IOException($"Failed to create CFString for '{value}'");
        }

        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle()
        {
            CFRelease(handle);
            return true;
        }

        public static string? ToManaged(IntPtr cfString)
        {
            if (cfString == IntPtr.Zero) return null;
            int length = CFStringGetLength(cfString).ToInt32();
            var buffer = new char[length];
            CFStringGetCharacters(cfString, new(IntPtr.Zero, new(length)), buffer);
            return new(buffer);
        }
    }
    #endregion
}
