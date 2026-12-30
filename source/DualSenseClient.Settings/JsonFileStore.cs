using System.Text.Json;
using System.Text.Json.Serialization;
using DualSenseClient.Logging;

namespace DualSenseClient.Settings;

/// <summary>
/// Generic JSON file persistence for any object type.
/// Provides load, save, and lenient deserialization with a configurable file path.
/// </summary>
/// <typeparam name="T">The type of object to persist. Must have a parameterless constructor.</typeparam>
public class JsonFileStore<T> where T : class, new()
{
    /// <summary>
    /// Logger instance.
    /// </summary>
    private readonly DualSenseClientLogger _log = DualSenseClientLogger.For("JsonFileStore");

    /// <summary>
    /// The JSON serializer options used to read and write the file.
    /// </summary>
    private readonly JsonSerializerOptions _jsonOptions;

    /// <summary>
    /// Synchronizes access to settings load/save operations.
    /// </summary>
    private readonly Lock _lock = new Lock();

    /// <summary>
    /// Whether a <see cref="Load"/> is currently in progress.
    /// Checked by <see cref="Save"/> before taking <see cref="_lock"/> so a save
    /// overlapping a load is skipped instead of blocking and then overwriting
    /// freshly loaded data (or colliding on the file).
    /// </summary>
    private volatile bool _isLoading;

    /// <summary>
    /// Set when recovery could not preserve the main file, which must then be copied
    /// to <see cref="CorruptPath"/> before any save overwrites it.
    /// </summary>
    private bool _mustPreserveBeforeSave;

    /// <summary>
    /// Whether a <see cref="Load"/> is currently in progress.
    /// </summary>
    public bool IsLoading
    {
        get
        {
            return _isLoading;
        }
    }

    /// <summary>
    /// The file path this store reads from and writes to.
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// The file path used for backups. Defaults to <c>{FilePath}.backup</c>.
    /// </summary>
    public string BackupPath { get; }

    /// <summary>
    /// The file path a damaged file is copied to before recovery. Defaults to <c>{FilePath}.corrupt</c>.
    /// </summary>
    public string CorruptPath { get; }

    /// <summary>
    /// The current in-memory item.
    /// </summary>
    public T Item { get; set; } = new T();

    /// <summary>
    /// When <c>true</c>, <see cref="Load"/> writes defaults to disk if no file exists.
    /// Default is <c>false</c>.
    /// </summary>
    public bool WriteDefaultsWhenMissing { get; set; }

    /// <summary>
    /// When <c>true</c>, <see cref="Save"/> creates a backup of the existing file before writing.
    /// Default is <c>false</c>.
    /// </summary>
    public bool BackupBeforeSave { get; set; }

    /// <summary>
    /// Initializes a new instance of <see cref="JsonFileStore{T}"/>.
    /// </summary>
    /// <param name="filePath">The full path to the JSON file.</param>
    /// <param name="jsonOptions">
    /// Custom JSON serialization options.
    /// If <c>null</c>, default options with <see cref="JsonStringEnumConverter"/> are used.
    /// </param>
    public JsonFileStore(string filePath, JsonSerializerOptions? jsonOptions = null)
    {
        FilePath = filePath;
        BackupPath = filePath + ".backup";
        CorruptPath = filePath + ".corrupt";
        _jsonOptions = jsonOptions ?? new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Converters =
            {
                new JsonStringEnumConverter()
            }
        };

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    /// <summary>
    /// Loads the item from disk using lenient deserialization.
    /// If the file does not exist, <see cref="Item"/> is reset to defaults. If it is unreadable or
    /// damaged, <see cref="Item"/> is restored from <see cref="BackupPath"/> when that is usable,
    /// and reset to defaults otherwise.
    /// When <see cref="WriteDefaultsWhenMissing"/> is <c>true</c> and the file does not exist,
    /// defaults are written to disk.
    /// </summary>
    public void Load()
    {
        _isLoading = true;
        try
        {
            lock (_lock)
            {
                _mustPreserveBeforeSave = false;

                try
                {
                    if (!File.Exists(FilePath))
                    {
                        Item = new T();

                        if (WriteDefaultsWhenMissing)
                        {
                            SaveUnsafe();
                        }

                        return;
                    }

                    string? json = null;
                    try
                    {
                        json = File.ReadAllText(FilePath);
                    }
                    catch (Exception ex)
                    {
                        _log.Error($"Failed to read '{FilePath}'", ex);
                    }

                    if (json != null && LenientJsonDeserializer.TryDeserialize(json, _jsonOptions, out T item))
                    {
                        Item = item;
                        return;
                    }

                    RecoverUnsafe(json != null);
                }
                catch (Exception ex)
                {
                    _log.Error($"Failed to load from '{FilePath}'; continuing with defaults", ex);
                    Item = new T();
                }
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>
    /// Asynchronously loads the item from disk.
    /// </summary>
    public async Task LoadAsync() => await Task.Run(Load);

    /// <summary>
    /// Saves the current <see cref="Item"/> to disk.
    /// When <see cref="BackupBeforeSave"/> is <c>true</c>, creates a backup of the existing file first.
    /// </summary>
    public void Save()
    {
        if (_isLoading)
        {
            _log.Warning($"Skipped save to '{FilePath}' while loading is in progress; that change was not persisted");
            return;
        }

        lock (_lock)
        {
            if (_isLoading)
            {
                _log.Warning($"Skipped save to '{FilePath}' while loading is in progress; that change was not persisted");
                return;
            }

            if (_mustPreserveBeforeSave)
            {
                if (File.Exists(FilePath) && !TryPreserveMainFile())
                {
                    _log.Error($"Not saving to '{FilePath}': its current content could not be preserved");
                    return;
                }

                _mustPreserveBeforeSave = false;
            }

            if (BackupBeforeSave)
            {
                CreateBackup();
            }

            SaveUnsafe();
        }
    }

    /// <summary>
    /// Asynchronously saves the current <see cref="Item"/> to disk.
    /// </summary>
    public async Task SaveAsync() => await Task.Run(Save);

    /// <summary>
    /// Restores <see cref="Item"/> from the backup after the main file turned out to be unreadable
    /// or damaged. The main file is only rewritten once its damaged content has been preserved.
    /// </summary>
    /// <param name="contentRead">Whether the main file could be read.</param>
    private void RecoverUnsafe(bool contentRead)
    {
        bool preserved = false;
        if (contentRead)
        {
            _log.Error($"'{FilePath}' is damaged");
            preserved = TryPreserveMainFile();
        }

        _mustPreserveBeforeSave = !preserved;

        if (TryReadUsable(BackupPath, out T restored))
        {
            Item = restored;
            _log.Warning($"Restored '{FilePath}' from backup '{BackupPath}'");

            if (preserved)
            {
                SaveUnsafe();
            }

            return;
        }

        Item = new T();
        _log.Error($"No usable backup for '{FilePath}'; continuing with defaults");
    }

    /// <summary>
    /// Copies the main file to <see cref="CorruptPath"/>.
    /// </summary>
    /// <returns><c>true</c> when the copy was written.</returns>
    private bool TryPreserveMainFile()
    {
        try
        {
            File.Copy(FilePath, CorruptPath, true);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning($"Failed to preserve '{FilePath}' at '{CorruptPath}'", ex);
            return false;
        }
    }

    /// <summary>
    /// Reads a file and reports whether it exists, is readable and holds a usable document.
    /// </summary>
    /// <param name="path">The file to read.</param>
    /// <param name="item">The deserialized item, or defaults on failure.</param>
    private bool TryReadUsable(string path, out T item)
    {
        try
        {
            if (File.Exists(path))
            {
                return LenientJsonDeserializer.TryDeserialize(File.ReadAllText(path), _jsonOptions, out item);
            }
        }
        catch (Exception ex)
        {
            _log.Warning($"Failed to read '{path}'", ex);
        }

        item = new T();
        return false;
    }

    private void SaveUnsafe()
    {
        string tempPath = FilePath + ".tmp";
        try
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(Item, _jsonOptions);

            // Write beside the target and swap, so a crash never leaves a truncated file behind.
            using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(json);
                stream.Flush(true);
            }

            File.Move(tempPath, FilePath, true);
        }
        catch (Exception ex)
        {
            _log.Error($"Failed to save to '{FilePath}'; changes were not persisted", ex);

            try
            {
                File.Delete(tempPath);
            }
            catch (Exception deleteException)
            {
                _log.Debug($"Failed to delete '{tempPath}': {deleteException.Message}");
            }
        }
    }

    private void CreateBackup()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return;
            }

            // A damaged file must never replace the last good backup.
            if (!TryReadUsable(FilePath, out _))
            {
                _log.Warning($"'{FilePath}' is unreadable or damaged; keeping the existing backup");
                return;
            }

            File.Copy(FilePath, BackupPath, true);
        }
        catch (Exception ex)
        {
            _log.Warning($"Failed to create backup at '{BackupPath}'; saving without a backup", ex);
        }
    }
}