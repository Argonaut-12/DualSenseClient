using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DualSenseClient.GUI.Services;

/// <summary>
/// Writes the diagnostics ZIP: the report and the newest log files, all scrubbed.
/// </summary>
internal static class DiagnosticsArchive
{
    private const int MaxLogFiles = 3;

    private const int MaxLogBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Writes the ZIP beside the destination and moves it into place, so a failure leaves nothing.
    /// </summary>
    /// <param name="destination">The ZIP to create or replace.</param>
    /// <param name="report">The unscrubbed report text.</param>
    /// <param name="logDirectory">Where the log files are.</param>
    /// <param name="scrubber">Applied to every entry.</param>
    public static void Write(string destination, string report, string logDirectory, DiagnosticsScrubber scrubber)
    {
        string temporary = destination + ".tmp";
        try
        {
            using (ZipArchive archive = new ZipArchive(File.Create(temporary), ZipArchiveMode.Create))
            {
                Add(archive, "report.txt", Encoding.UTF8.GetBytes(scrubber.Scrub(report)));

                int budget = MaxLogBytes;
                foreach (FileInfo log in NewestLogs(logDirectory))
                {
                    byte[] content = Tail(Encoding.UTF8.GetBytes(scrubber.Scrub(ReadTail(log.FullName, budget))), budget);
                    Add(archive, "logs/" + log.Name, content);
                    budget -= content.Length;
                    if (budget <= 0)
                    {
                        break;
                    }
                }
            }

            File.Move(temporary, destination, true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The original failure matters more.
            }

            throw;
        }
    }

    private static IEnumerable<FileInfo> NewestLogs(string directory)
    {
        DirectoryInfo folder = new DirectoryInfo(directory);
        return folder.Exists
            ? folder.GetFiles("DualSenseClient*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxLogFiles)
            : [];
    }

    /// <summary>
    /// Reads the last <paramref name="limit"/> bytes of a file that may still be written to.
    /// A cut first line is dropped, so half an address can not slip past the scrubber.
    /// </summary>
    private static string ReadTail(string path, int limit)
    {
        using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long start = Math.Max(0, stream.Length - limit);
        stream.Position = start;
        using MemoryStream buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        int offset = start > 0 ? Array.IndexOf(bytes, (byte)'\n') + 1 : 0;
        if (start > 0 && offset == 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
    }

    // Placeholders can be longer than what they replace.
    private static byte[] Tail(byte[] content, int limit)
    {
        if (content.Length <= limit)
        {
            return content;
        }

        int newline = Array.IndexOf(content, (byte)'\n', content.Length - limit);
        return newline < 0 ? [] : content[(newline + 1)..];
    }

    private static void Add(ZipArchive archive, string name, byte[] content)
    {
        using Stream entry = archive.CreateEntry(name).Open();
        entry.Write(content);
    }
}