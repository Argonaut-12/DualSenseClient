using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DualSenseClient.Controllers.Devices;
using DualSenseClient.Controllers.DualSense.Audio;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// The haptic pattern section: pick, create, edit and preview.
/// </summary>
public sealed partial class HapticPatternsViewModel : ObservableObject
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    private readonly HapticPatternService _service;

    private readonly Func<DualSenseDevice, IHapticPatternPlayer> _playerFactory;

    private readonly DispatcherTimer _saveTimer;

    private DualSenseDevice? _device;

    private IHapticPatternPlayer? _player;

    private bool _dirty;

    private HapticPatternOption? _selected;

    /// <summary>
    /// Creates the view model.
    /// </summary>
    /// <param name="service">The patterns.</param>
    /// <param name="playerFactory">Creates the preview player of a controller.</param>
    public HapticPatternsViewModel(HapticPatternService service, Func<DualSenseDevice, IHapticPatternPlayer> playerFactory)
    {
        _service = service;
        _playerFactory = playerFactory;
        _saveTimer = new DispatcherTimer
        {
            Interval = SaveDelay
        };
        _saveTimer.Tick += (_, _) => Flush();
        foreach (HapticPattern pattern in service.GetAll())
        {
            Options.Add(new HapticPatternOption(pattern));
        }

        SelectedOption = Options[0];
    }

    /// <summary>
    /// Raised after the stored patterns changed, so other pickers can reload.
    /// </summary>
    public event EventHandler? Saved;

    /// <summary>
    /// The built-in patterns followed by the user's.
    /// </summary>
    public ObservableCollection<HapticPatternOption> Options { get; } = [];

    /// <summary>
    /// The picked pattern. Picking another saves the pending edits first.
    /// </summary>
    public HapticPatternOption? SelectedOption
    {
        get
        {
            return _selected;
        }
        set
        {
            if (value is null || ReferenceEquals(value, _selected) || _service.Find(value.Id) is not { } pattern)
            {
                return;
            }

            Flush();
            _selected = value;
            Editor = new HapticPatternEditorViewModel(pattern, OnEdited);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Editor));
            PlayCommand.NotifyCanExecuteChanged();
            DeleteCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// The editor of the picked pattern.
    /// </summary>
    public HapticPatternEditorViewModel Editor { get; private set; } = null!;

    /// <summary>
    /// Whether the preview is playing.
    /// </summary>
    public bool IsPlaying
    {
        get
        {
            return _player?.IsPlaying == true;
        }
    }

    /// <summary>
    /// Follows the selected controller; a running preview is stopped.
    /// </summary>
    /// <param name="device">The controller, or null when none is selected.</param>
    public void Attach(DualSenseDevice? device)
    {
        DisposePlayer();
        _device = device;
        NotifyPlayback();
    }

    /// <summary>
    /// Stops the preview and saves pending edits, for when the page is left.
    /// </summary>
    public void Leave()
    {
        Stop();
        Flush();
    }

    /// <summary>
    /// Saves pending edits now.
    /// </summary>
    public void Flush()
    {
        _saveTimer.Stop();
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        _service.Put(Editor.Draft);
        Saved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private void Play()
    {
        if (_device is null)
        {
            return;
        }

        if (_player is null)
        {
            _player = _playerFactory(_device);
            _player.Finished += OnFinished;
        }

        // The preview plays the edits as they are now.
        _player.Play(Editor.Draft.Clone(), 100);
        NotifyPlayback();
    }

    private bool CanPlay() => _device is not null;

    [RelayCommand(CanExecute = nameof(IsPlaying))]
    private void Stop()
    {
        _player?.Stop();
        NotifyPlayback();
    }

    [RelayCommand]
    private void New() => Add(new HapticPattern
    {
        Name = UniqueName(LocalizationService.GetText("CustomizationPage.Haptics.NewName")),
        Steps = [new HapticStep()]
    });

    [RelayCommand]
    private void Duplicate()
    {
        HapticPattern copy = Editor.Draft.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = UniqueName(HapticPatternOption.DisplayName(Editor.Draft));
        Add(copy);
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (_selected is not { } option || !CanDelete())
        {
            return;
        }

        _saveTimer.Stop();
        _dirty = false;
        _service.Delete(option.Id);
        int index = Options.IndexOf(option);
        SelectedOption = Options[index - 1];
        Options.Remove(option);
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private bool CanDelete() => _selected is not null && !HapticPatternService.IsBuiltIn(_selected.Id);

    private void Add(HapticPattern pattern)
    {
        Flush();
        _service.Put(pattern);
        HapticPatternOption option = new HapticPatternOption(pattern);
        Options.Add(option);
        SelectedOption = option;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private string UniqueName(string name)
    {
        string unique = name;
        for (int number = 2; Options.Any(option => string.Equals(option.Name, unique, StringComparison.CurrentCultureIgnoreCase)); number++)
        {
            unique = $"{name} {number}";
        }

        return unique;
    }

    private void OnEdited()
    {
        _dirty = true;
        _selected!.Name = HapticPatternOption.DisplayName(Editor.Draft);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnFinished(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            NotifyPlayback();
        }
        else
        {
            Dispatcher.UIThread.Post(NotifyPlayback);
        }
    }

    private void NotifyPlayback()
    {
        OnPropertyChanged(nameof(IsPlaying));
        PlayCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    private void DisposePlayer()
    {
        if (_player is null)
        {
            return;
        }

        _player.Finished -= OnFinished;
        _player.Dispose();
        _player = null;
    }
}