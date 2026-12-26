// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using System.Runtime.Versioning;
using System.Text;
using IniParser;
using IniParser.Exceptions;
using IniParser.Model;
using Microsoft.Win32;
using NanoByte.Common.Native;

namespace ZeroInstall.Store.Configuration;

partial class Config
{
    private const string AppName = "0install.net", GlobalSection = "global", Base64Suffix = "_base64";
    private static readonly string[] Resource = ["injector", "global"];

    /// <summary>
    /// Aggregates options from all applicable config files and registry locations.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while reading the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Read access to the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">A problem occurred while deserializing the config data.</exception>
    public static Config Load()
    {
        var config = new Config();
        config.ReadFromFiles();
        config.ReadFromGroupPolicy();
        return config;
    }

    /// <summary>
    /// Tries to aggregates options from all applicable config files and registry locations. Automatically falls back to default values on errors.
    /// </summary>
    /// <returns>The loaded <see cref="Config"/> or default <see cref="Config"/> if there was a problem.</returns>
    public static Config LoadSafe()
    {
        try
        {
            return Load();
        }
        #region Error handling
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("There was a problem loading a configuration file, using default values instead", ex);
            return new();
        }
        #endregion
    }

    /// <summary>
    /// Reads options from config files in default locations and merges them into the config instance.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while reading the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Read access to the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">The file contains invalid config values.</exception>
    public void ReadFromFiles()
    {
        foreach (string path in Locations.GetLoadConfigPaths(AppName, isFile: true, Resource).Reverse()) // Revers order for precedence
            ReadFromFile(path);

        // Do not use machine-wide files as a template for the user-specific file
        if (!HasUserFile()) _lastIniFromFile = null;
    }

    private static bool HasUserFile()
        => Locations.IsPortable
        || File.Exists(Paths.Combine([Locations.UserConfigDir, AppName, ..Resource]));

    /// <summary>
    /// Reads options from config files in machine-wide locations.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while reading the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Read access to the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">The file contains invalid config values.</exception>
    public void ReadFromFilesMachineWideOnly()
    {
        string path = Locations.GetSaveSystemConfigPath(AppName, isFile: true, Resource);
        if (File.Exists(path)) ReadFromFile(path);
    }

    /// <summary>
    /// Reads options from the config file in the user-specific location.
    /// </summary>
    /// <exception cref="IOException">A problem occurred while reading the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Read access to the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">The file contains invalid config values.</exception>
    public void ReadFromFilesUserOnly()
    {
        string path = Locations.GetSaveConfigPath(AppName, isFile: true, Resource);
        if (File.Exists(path)) ReadFromFile(path);
    }

    /// <summary>
    /// Stores the last INI data loaded by <see cref="ReadFromFile"/>, so that unknown and unchanged values can be preserved on re-saving.
    /// </summary>
    [NonSerialized]
    private IniData? _lastIniFromFile;

    /// <summary>
    /// The default values of options or the values they had when they were loaded from a config file or group policy. Used to only write options that were changed since then.
    /// Does not contain options that were explicitly set via <see cref="SetOption"/> or <see cref="ReadFrom"/> and should therefore always be written.
    /// </summary>
    [NonSerialized]
    private Dictionary<string, string> _loadedValues;

    private void SetLoadedValue(string key, string value)
    {
        var property = _metaData[key];
        property.Value = value;
        _loadedValues[key] = property.Value; // Normalized representation
    }

    private void SetExplicitValue(string key, string value)
    {
        _metaData[key].Value = value;
        _loadedValues.Remove(key);
    }

    private bool IsChanged(string key)
        => !_loadedValues.TryGetValue(key, out string? loadedValue)
        || _metaData[key].Value != loadedValue;

    /// <summary>
    /// Reads options from a config file and merges them into the config instance.
    /// </summary>
    /// <remarks>If multiple files are read, options from all but the last one are only written by <see cref="Save(string)"/> if they are changed.</remarks>
    /// <param name="path">The path of the file to read.</param>
    /// <exception cref="IOException">A problem occurred while reading the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Read access to the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">The file contains invalid config values.</exception>
    public void ReadFromFile(string path)
    {
        #region Sanity checks
        if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
        #endregion

        IniData iniData;
        using (new AtomicRead(path))
        using (var stream = File.OpenRead(path))
        {
            try
            {
                iniData = new StreamIniDataParser().ReadData(new(stream, Encoding.UTF8));
            }
            #region Error handling
            catch (Exception ex) when (ex is ParsingException or InvalidOperationException)
            {
                // Wrap exception to add context information
                throw new InvalidDataException(string.Format(Resources.ProblemLoadingConfigFile, path), ex);
            }
            #endregion
        }

        ApplyIniData(iniData, path, SetLoadedValue);
        _lastIniFromFile = iniData;
    }

    /// <summary>
    /// Reads options from a config file stream and merges them into the config instance.
    /// </summary>
    /// <remarks>The options are always written by <see cref="Save(string)"/>, even if they are not changed.</remarks>
    /// <param name="iniData">The parsed file.</param>
    /// <param name="path">The path of the file <paramref name="iniData"/> was read from. Used for logging.</param>
    /// <exception cref="InvalidDataException">The file contains invalid config values.</exception>
    public void ReadFrom(IniData iniData, string path = "embedded")
    {
        #region Sanity checks
        if (iniData == null) throw new ArgumentNullException(nameof(iniData));
        #endregion

        ApplyIniData(iniData, path, SetExplicitValue);
    }

    private void ApplyIniData(IniData iniData, string path, Action<string, string> setValue)
    {
        Log.Debug($"Reading config from file: {path}");

        if (!iniData.Sections.ContainsSection(GlobalSection)) return;
        var global = iniData[GlobalSection];
        foreach ((string key, var property) in _metaData)
        {
            string effectiveKey = property.NeedsEncoding
                ? key + Base64Suffix
                : key;

            if (global.ContainsKey(effectiveKey))
            {
                try
                {
                    setValue(key, property.NeedsEncoding
                        ? global[effectiveKey].Base64Utf8Decode()
                        : global[effectiveKey]);
                }
                #region Error handling
                catch (FormatException ex)
                {
                    // Wrap exception to add context information
                    throw new InvalidDataException(string.Format(Resources.ProblemLoadingConfigValue, key, path), ex);
                }
                #endregion
            }
        }
    }

    private const string RegistryPolicyPath = @"SOFTWARE\Policies\Zero Install";

    /// <summary>
    /// Reads options from group policies (in the Windows registry) and merges them into the config instance.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">Read access to the registry key is not permitted.</exception>
    /// <exception cref="InvalidDataException">The registry key contains invalid config values.</exception>
    public void ReadFromGroupPolicy()
    {
        if (!WindowsUtils.IsWindows) return;

        // Machine policies supersede user policies
        ReadFromGroupPolicy(Registry.CurrentUser);
        ReadFromGroupPolicy(Registry.LocalMachine);
    }

    [SupportedOSPlatform("windows")]
    private void ReadFromGroupPolicy(RegistryKey root)
    {
        try
        {
            using var registryKey = root.TryOpenSubKey(RegistryPolicyPath, writable: false);
            if (registryKey == null) return;

            Log.Debug($"Reading config from registry: {registryKey}");
            foreach (string key in _metaData.Keys)
            {
                if (registryKey.GetValue(key)?.ToString() is {} value)
                {
                    try
                    {
                        SetLoadedValue(key, value);
                    }
                    #region Error handling
                    catch (FormatException ex)
                    {
                        Log.Warn(string.Format(Resources.ProblemLoadingConfigValue, key, registryKey), ex);
                    }
                    #endregion
                }
            }
        }
        #region Error handling
        catch (Exception ex)
        {
            Log.Warn("Failed to read config from registry", ex);
        }
        #endregion
    }

    /// <summary>
    /// Determines whether an option is locked by a group policy (in the Windows registry).
    /// </summary>
    /// <param name="key">The key of the option to check.</param>
    public static bool IsOptionLocked(string key)
        => WindowsUtils.IsWindows
        && (HasGroupPolicy(Registry.CurrentUser, key)
         || HasGroupPolicy(Registry.LocalMachine, key));

    [SupportedOSPlatform("windows")]
    private static bool HasGroupPolicy(RegistryKey root, string key)
    {
        try
        {
            using var registryKey = root.TryOpenSubKey(RegistryPolicyPath, writable: false);
            return registryKey?.GetValue(key) != null;
        }
        #region Error handling
        catch (Exception ex)
        {
            Log.Warn("Failed to read config from registry", ex);
            return false;
        }
        #endregion
    }

    /// <summary>
    /// Saves the options to a config file in a default location.
    /// </summary>
    /// <param name="machineWide"><c>true</c> to save in a machine-wide location; <c>false</c> to save in the user profile.</param>
    /// <remarks>This method performs an atomic write operation when possible.</remarks>
    /// <exception cref="IOException">A problem occurred while writing the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the file is not permitted.</exception>
    public void Save(bool machineWide = false)
        => Save(machineWide
            ? Locations.GetSaveSystemConfigPath(AppName, isFile: true, Resource)
            : Locations.GetSaveConfigPath(AppName, isFile: true, Resource));

    /// <summary>
    /// Saves the options to a config file.
    /// </summary>
    /// <remarks>This method performs an atomic write operation when possible.</remarks>
    /// <exception cref="IOException">A problem occurred while writing the file.</exception>
    /// <exception cref="UnauthorizedAccessException">Write access to the file is not permitted.</exception>
    public void Save(string path)
    {
        var iniData = ToIniData();

        Log.Debug($"Saving config to file: {path}");
        using var atomic = new AtomicWrite(path);
        using (var writer = new StreamWriter(atomic.WritePath, append: false, EncodingUtils.Utf8))
            new StreamIniDataParser().WriteData(writer, iniData);
        atomic.Commit();
    }

    /// <summary>
    /// Converts the options into an in-memory representation of an INI file.
    /// </summary>
    public IniData ToIniData()
    {
        var iniData = new IniData(_lastIniFromFile ?? new());
        iniData.Sections.RemoveSection("__global__section__"); // Throw away section-less data

        if (!iniData.Sections.ContainsSection(GlobalSection)) iniData.Sections.AddSection(GlobalSection);
        var global = iniData[GlobalSection];

        foreach ((string key, var property) in _metaData)
        {
            if (!IsChanged(key)) continue; // Keep as is in file or keep inheriting

            string effectiveKey = property.NeedsEncoding
                ? key + Base64Suffix
                : key;

            global[effectiveKey] = property.NeedsEncoding
                ? property.Value.Base64Utf8Encode()
                : property.Value;
        }

        return iniData;
    }
}
