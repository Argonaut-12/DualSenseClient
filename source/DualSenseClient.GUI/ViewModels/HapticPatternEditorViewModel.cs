using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DualSenseClient.GUI.Services;
using DualSenseClient.Settings;
using DualSenseClient.Settings.Sections;

namespace DualSenseClient.GUI.ViewModels;

/// <summary>
/// Edits a copy of one haptic pattern. A new instance is made for every selection, so the
/// controls of one pattern can never write into another.
/// </summary>
public sealed partial class HapticPatternEditorViewModel : ObservableObject
{
    private readonly Action _changed;

    /// <summary>
    /// Creates the editor.
    /// </summary>
    /// <param name="draft">A copy of the pattern, edited in place.</param>
    /// <param name="changed">Invoked after every edit.</param>
    public HapticPatternEditorViewModel(HapticPattern draft, Action changed)
    {
        Draft = draft;
        _changed = changed;
        IsReadOnly = HapticPatternService.IsBuiltIn(draft.Id);
        foreach (HapticStep step in draft.Steps)
        {
            Steps.Add(new HapticStepViewModel(this, step));
        }
    }

    /// <summary>
    /// The pattern as edited so far.
    /// </summary>
    public HapticPattern Draft { get; }

    /// <summary>
    /// Whether this is a built-in pattern.
    /// </summary>
    public bool IsReadOnly { get; }

    /// <summary>
    /// Whether the pattern can be edited.
    /// </summary>
    public bool CanEdit
    {
        get
        {
            return !IsReadOnly;
        }
    }

    /// <summary>
    /// The step editors in order.
    /// </summary>
    public ObservableCollection<HapticStepViewModel> Steps { get; } = [];

    /// <summary>
    /// Counts edits, so the drawing knows to repaint.
    /// </summary>
    public int Revision { get; private set; }

    /// <summary>
    /// The name; a built-in's is localized.
    /// </summary>
    public string Name
    {
        get
        {
            return HapticPatternOption.DisplayName(Draft);
        }
        set
        {
            if (IsReadOnly || string.IsNullOrWhiteSpace(value) || value == Draft.Name)
            {
                return;
            }

            Draft.Name = value;
            OnPropertyChanged();
            Edited();
        }
    }

    /// <summary>
    /// How often the steps play, limited so that the pattern stays within its total.
    /// </summary>
    public int Repeat
    {
        get
        {
            return Draft.Repeat;
        }
        set
        {
            int limit = Math.Max(Draft.Repeat, HapticPattern.MaxTotalMs / Math.Max(1, Draft.Steps.Sum(step => step.DurationMs)));
            int clamped = Math.Clamp(value, 1, Math.Min(HapticPattern.MaxRepeat, limit));
            bool changed = !IsReadOnly && clamped != Draft.Repeat;
            if (changed)
            {
                Draft.Repeat = clamped;
            }

            if (changed || clamped != value)
            {
                OnPropertyChanged();
            }

            if (changed)
            {
                Edited();
            }
        }
    }

    /// <summary>
    /// "Total: 1.25 s of 10 s".
    /// </summary>
    public string TotalText
    {
        get
        {
            return string.Format(CultureInfo.CurrentCulture, LocalizationService.GetText("CustomizationPage.Haptics.Total"),
                Draft.TotalMs / 1000.0, HapticPattern.MaxTotalMs / 1000);
        }
    }

    /// <summary>
    /// The longest a step may become without the pattern exceeding its total.
    /// </summary>
    /// <param name="step">The step.</param>
    public int LongestFor(HapticStep step) =>
        HapticPattern.MaxTotalMs / Draft.Repeat - (Draft.Steps.Sum(other => other.DurationMs) - step.DurationMs);

    /// <summary>
    /// Whether a step of the given length still fits.
    /// </summary>
    /// <param name="durationMs">The length of the new step.</param>
    public bool CanInsert(int durationMs) =>
        !IsReadOnly && Draft.Steps.Count < HapticPattern.MaxSteps
                    && (Draft.Steps.Sum(step => step.DurationMs) + durationMs) * Draft.Repeat <= HapticPattern.MaxTotalMs;

    /// <summary>
    /// Inserts a step, if it fits.
    /// </summary>
    /// <param name="index">The position.</param>
    /// <param name="step">The step.</param>
    public void Insert(int index, HapticStep step)
    {
        if (!CanInsert(step.DurationMs))
        {
            return;
        }

        Draft.Steps.Insert(index, step);
        Steps.Insert(index, new HapticStepViewModel(this, step));
        Edited();
    }

    /// <summary>
    /// Moves a step up or down.
    /// </summary>
    /// <param name="step">The step editor.</param>
    /// <param name="offset">-1 or 1.</param>
    public void Move(HapticStepViewModel step, int offset)
    {
        int from = Steps.IndexOf(step);
        int to = from + offset;
        if (IsReadOnly || from < 0 || to < 0 || to >= Steps.Count)
        {
            return;
        }

        Draft.Steps.RemoveAt(from);
        Draft.Steps.Insert(to, step.Step);
        Steps.Move(from, to);
        Edited();
    }

    /// <summary>
    /// Removes a step; the last one stays.
    /// </summary>
    /// <param name="step">The step editor.</param>
    public void Remove(HapticStepViewModel step)
    {
        int index = Steps.IndexOf(step);
        if (IsReadOnly || index < 0 || Steps.Count == 1)
        {
            return;
        }

        Draft.Steps.RemoveAt(index);
        Steps.RemoveAt(index);
        Edited();
    }

    /// <summary>
    /// Refreshes everything derived from the steps and reports the change.
    /// </summary>
    public void Edited()
    {
        Revision++;
        OnPropertyChanged(nameof(Revision));
        OnPropertyChanged(nameof(TotalText));
        AddStepCommand.NotifyCanExecuteChanged();
        foreach (HapticStepViewModel step in Steps)
        {
            step.Refresh();
        }

        _changed();
    }

    [RelayCommand(CanExecute = nameof(CanAddStep))]
    private void AddStep() => Insert(Draft.Steps.Count, new HapticStep());

    private bool CanAddStep() => CanInsert(new HapticStep().DurationMs);
}