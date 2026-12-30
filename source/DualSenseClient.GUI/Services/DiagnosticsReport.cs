using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DualSenseClient.Controllers;
using DualSenseClient.Logging;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// What the report says about one connected controller.
/// </summary>
internal sealed record ControllerDiagnostics(
    string Connection,
    string Firmware,
    int PollingRateHz,
    int? BatteryPercentage,
    ConnectionQuality? Quality);

/// <summary>
/// Everything the diagnostics report says.
/// </summary>
internal sealed record DiagnosticsSnapshot(
    DateTimeOffset Created,
    string Application,
    string OperatingSystem,
    string Runtime,
    IReadOnlyList<ControllerDiagnostics> Controllers,
    bool? HidHideAvailable,
    bool? UsbIpDriverPresent,
    IReadOnlyList<LogProblem> Problems);

/// <summary>
/// Writes the text of report.txt. The text is for maintainers, so it is not localized.
/// </summary>
internal static class DiagnosticsReport
{
    /// <summary>
    /// Builds the report. The caller scrubs it.
    /// </summary>
    /// <param name="snapshot">The collected values.</param>
    /// <returns>The report text.</returns>
    public static string Build(DiagnosticsSnapshot snapshot)
    {
        StringBuilder text = new StringBuilder();
        text.AppendLine("DualSense Client diagnostics");
        text.AppendLine($"Created: {snapshot.Created.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        text.AppendLine($"Application: {snapshot.Application}");
        text.AppendLine($"OS: {snapshot.OperatingSystem}");
        text.AppendLine($"Runtime: {snapshot.Runtime}");
        text.AppendLine($"HidHide available: {YesNo(snapshot.HidHideAvailable)}");
        text.AppendLine($"USB/IP driver present: {YesNo(snapshot.UsbIpDriverPresent)}");
        text.AppendLine();
        text.AppendLine($"Controllers: {snapshot.Controllers.Count}");
        foreach (ControllerDiagnostics controller in snapshot.Controllers)
        {
            string battery = controller.BatteryPercentage is { } percentage ? $"{percentage}%" : "unknown";
            string gap = controller.Quality is { } quality ? $"{quality.LongestGapMs} ms" : "unknown";
            string lost = controller.Quality?.LostReports?.ToString(CultureInfo.InvariantCulture) ?? "not counted";
            text.AppendLine(
                $"- {controller.Connection}; firmware {controller.Firmware}; {controller.PollingRateHz} Hz; battery {battery}; longest gap {gap}; lost reports {lost}");
        }

        text.AppendLine();
        text.AppendLine($"Recent problems: {snapshot.Problems.Count}");
        foreach (LogProblem problem in snapshot.Problems)
        {
            text.AppendLine(
                $"- {problem.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {problem.Level} {problem.Source}: {problem.Message}");
        }

        return text.ToString();
    }

    private static string YesNo(bool? value) => value is null ? "unknown" : value.Value ? "yes" : "no";
}