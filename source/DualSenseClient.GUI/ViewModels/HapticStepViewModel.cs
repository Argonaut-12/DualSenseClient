using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// One step in the haptic pattern editor.
/// </summary>
public sealed partial class HapticStepViewModel : ObservableObject
{
    private readonly HapticPatternEditorViewModel _owner;

    private readonly HapticStep _step;

    /// <summary>
    /// Creates the editor of a step.
    /// </summary>
    /// <param name="owner">The pattern editor.</param>
    /// <param name="step">The step, edited in place.</param>
    public HapticStepViewModel(HapticPatternEditorViewModel owner, HapticStep step)
    {
        _owner = owner;
        _step = step;
    }

    /// <summary>
    /// The edited step.
    /// </summary>
    public HapticStep Step
    {
        get
        {
            return _step;
        }
    }

    /// <summary>
    /// Position in the pattern, from 1.
    /// </summary>
    public int Number
    {
        get
        {
            return _owner.Steps.IndexOf(this) + 1;
        }
    }

    /// <summary>
    /// "Step 2".
    /// </summary>
    public string Title
    {
        get
        {
            return Text("Title");
        }
    }

    /// <summary>
    /// Accessible name of the duration slider.
    /// </summary>
    public string DurationName
    {
        get
        {
            return Text("DurationName");
        }
    }

    /// <summary>
    /// Accessible name of the left strength slider.
    /// </summary>
    public string LeftName
    {
        get
        {
            return Text("LeftName");
        }
    }

    /// <summary>
    /// Accessible name of the right strength slider.
    /// </summary>
    public string RightName
    {
        get
        {
            return Text("RightName");
        }
    }

    /// <summary>
    /// Accessible name of the frequency slider.
    /// </summary>
    public string FrequencyName
    {
        get
        {
            return Text("FrequencyName");
        }
    }

    /// <summary>
    /// Accessible name of the shape picker.
    /// </summary>
    public string ShapeName
    {
        get
        {
            return Text("ShapeName");
        }
    }

    /// <summary>
    /// Accessible name of the move up button.
    /// </summary>
    public string MoveUpName
    {
        get
        {
            return Text("MoveUpName");
        }
    }

    /// <summary>
    /// Accessible name of the move down button.
    /// </summary>
    public string MoveDownName
    {
        get
        {
            return Text("MoveDownName");
        }
    }

    /// <summary>
    /// Accessible name of the duplicate button.
    /// </summary>
    public string DuplicateName
    {
        get
        {
            return Text("DuplicateName");
        }
    }

    /// <summary>
    /// Accessible name of the remove button.
    /// </summary>
    public string RemoveName
    {
        get
        {
            return Text("RemoveName");
        }
    }

    /// <summary>
    /// Duration in milliseconds, limited so that the pattern stays within its total.
    /// </summary>
    public int DurationMs
    {
        get
        {
            return _step.DurationMs;
        }
        set
        {
            // Shortening is always allowed, even in a hand-edited pattern that is already too long.
            int limit = Math.Max(_step.DurationMs, _owner.LongestFor(_step));
            int clamped = Math.Clamp(value, HapticStep.MinDurationMs, Math.Min(HapticStep.MaxDurationMs, limit));
            bool changed = !_owner.IsReadOnly && clamped != _step.DurationMs;
            if (changed)
            {
                _step.DurationMs = clamped;
            }

            if (changed || clamped != value)
            {
                OnPropertyChanged();
            }

            if (changed)
            {
                _owner.Edited();
            }
        }
    }

    /// <summary>
    /// Left strength in percent.
    /// </summary>
    public int Left
    {
        get
        {
            return _step.Left;
        }
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_owner.IsReadOnly || clamped == _step.Left)
            {
                return;
            }

            _step.Left = clamped;
            OnPropertyChanged();
            _owner.Edited();
        }
    }

    /// <summary>
    /// Right strength in percent.
    /// </summary>
    public int Right
    {
        get
        {
            return _step.Right;
        }
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_owner.IsReadOnly || clamped == _step.Right)
            {
                return;
            }

            _step.Right = clamped;
            OnPropertyChanged();
            _owner.Edited();
        }
    }

    /// <summary>
    /// Frequency in Hz.
    /// </summary>
    public int Frequency
    {
        get
        {
            return _step.Frequency;
        }
        set
        {
            int clamped = Math.Clamp(value, HapticStep.MinFrequency, HapticStep.MaxFrequency);
            if (_owner.IsReadOnly || clamped == _step.Frequency)
            {
                return;
            }

            _step.Frequency = clamped;
            OnPropertyChanged();
            _owner.Edited();
        }
    }

    /// <summary>
    /// Index of the shape picker.
    /// </summary>
    public int ShapeIndex
    {
        get
        {
            return (int)_step.Shape;
        }
        set
        {
            // A picker being torn down reports -1.
            if (_owner.IsReadOnly || value < 0 || value > (int)HapticShape.FadeOut || value == (int)_step.Shape)
            {
                return;
            }

            _step.Shape = (HapticShape)value;
            OnPropertyChanged();
            _owner.Edited();
        }
    }

    /// <summary>
    /// Raises the number, the names and the button states again after the list changed.
    /// </summary>
    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => _owner.Move(this, -1);

    private bool CanMoveUp() => !_owner.IsReadOnly && Number > 1;

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => _owner.Move(this, 1);

    private bool CanMoveDown() => !_owner.IsReadOnly && Number < _owner.Steps.Count;

    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private void Duplicate() => _owner.Insert(Number, _step.Clone());

    private bool CanDuplicate() => _owner.CanInsert(_step.DurationMs);

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove() => _owner.Remove(this);

    private bool CanRemove() => !_owner.IsReadOnly && _owner.Steps.Count > 1;

    private string Text(string key) => string.Format(LocalizationService.GetText($"CustomizationPage.Haptics.Step.{key}"), Number);
}