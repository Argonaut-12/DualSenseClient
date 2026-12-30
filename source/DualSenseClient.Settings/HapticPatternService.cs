using System.Text.Json;
using System.Text.Json.Serialization;
using DualSenseClient.Core.Utilities;
using DualSenseClient.Logging;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.Settings;

/// <summary>
/// The haptic patterns: the built-in ones and the user's, persisted as
/// <c>haptic_patterns.json</c>. Patterns are copied in and out, so callers on any thread can
/// keep and change what they get.
/// </summary>
public class HapticPatternService
{
    private readonly DualSenseClientLogger _log = DualSenseClientLogger.For("HapticPatterns");

    private readonly JsonFileStore<HapticPatternsSettings> _store;

    private readonly Lock _lock = new Lock();

    private bool _loaded;

    /// <summary>
    /// Initializes the service with the default file.
    /// </summary>
    public HapticPatternService() : this(null)
    {
    }

    /// <summary>
    /// Initializes the service.
    /// </summary>
    /// <param name="patternsPath">
    /// The file to use; <c>null</c> for <c>{PathResolver.BaseDirectory}/Config/haptic_patterns.json</c>.
    /// </param>
    public HapticPatternService(string? patternsPath)
    {
        string path = patternsPath ?? PathResolver.GetFullPath("Config", "haptic_patterns.json");
        _store = new JsonFileStore<HapticPatternsSettings>(path, new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters =
            {
                new JsonStringEnumConverter(),
                new HapticPatternListConverter()
            }
        })
        {
            BackupBeforeSave = true
        };
    }

    /// <summary>
    /// Copies of the built-in patterns followed by the user's.
    /// </summary>
    public IReadOnlyList<HapticPattern> GetAll()
    {
        lock (_lock)
        {
            return BuiltInHapticPatterns.All.Concat(User()).Select(pattern => pattern.Clone()).ToList();
        }
    }

    /// <summary>
    /// A copy of the pattern with the identifier, or null.
    /// </summary>
    /// <param name="id">The identifier.</param>
    public HapticPattern? Find(Guid id) => GetAll().FirstOrDefault(pattern => pattern.Id == id);

    /// <summary>
    /// Whether the identifier belongs to a built-in pattern.
    /// </summary>
    /// <param name="id">The identifier.</param>
    public static bool IsBuiltIn(Guid id) => BuiltInHapticPatterns.All.Any(pattern => pattern.Id == id);

    /// <summary>
    /// Stores a user pattern, replacing the one with its identifier, and saves. Built-in
    /// patterns are ignored.
    /// </summary>
    /// <param name="pattern">The pattern to store.</param>
    public void Put(HapticPattern pattern)
    {
        if (IsBuiltIn(pattern.Id))
        {
            return;
        }

        lock (_lock)
        {
            List<HapticPattern> user = User();
            int index = user.FindIndex(existing => existing.Id == pattern.Id);
            if (index < 0)
            {
                user.Add(pattern.Clone());
            }
            else
            {
                user[index] = pattern.Clone();
            }

            Save();
        }
    }

    /// <summary>
    /// Removes a user pattern and saves.
    /// </summary>
    /// <param name="id">The identifier.</param>
    public bool Delete(Guid id)
    {
        lock (_lock)
        {
            if (User().RemoveAll(pattern => pattern.Id == id) == 0)
            {
                return false;
            }

            Save();
        }

        return true;
    }

    private List<HapticPattern> User()
    {
        if (!_loaded)
        {
            _log.Info($"Loading haptic patterns from '{_store.FilePath}'");
            _store.Load();
            _loaded = true;
        }

        return _store.Item.Patterns;
    }

    private void Save()
    {
        _log.Debug($"Saving haptic patterns to '{_store.FilePath}'");
        _store.Save();
    }
}