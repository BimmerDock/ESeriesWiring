using System.Buffers.Binary;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Core.Library;

/// <summary>A library file that can be taken over, e.g. from a USB stick.</summary>
public sealed record LibraryFileInfo(string Path, long Size, DateTime Written, IReadOnlyList<LibraryEdition> Editions);

/// <summary>Takes the library to another PC: it is one file, and what is copied is checked before it replaces anything.</summary>
public static class LibraryFile
{
    public const string Extension = ".wdslib";

    const string TemporarySuffix = ".copying";

    /// <summary>What is in the file.</summary>
    /// <exception cref="LibraryFormatException">It is not one of ours, or from a newer app.</exception>
    /// <exception cref="InvalidDataException">The end is missing: it was not copied completely.</exception>
    public static LibraryFileInfo Inspect(string path)
    {
        var file = new FileInfo(path);
        if (!IsComplete(path))
            throw new InvalidDataException();
        try
        {
            var library = WiringLibrary.Open(path);
            return new LibraryFileInfo(file.FullName, file.Length, file.LastWriteTime, library.Editions);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 26)
        {
            // "File is not a database"
            throw new LibraryFormatException(isNewer: false);
        }
        finally
        {
            // Else the stick cannot be removed
            WiringLibrary.ReleaseFiles();
        }
    }

    /// <summary>SQLite writes into its header how many pages there are. What is no SQLite file at all is not judged here.</summary>
    static bool IsComplete(string path)
    {
        Span<byte> header = stackalloc byte[32];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || !header.StartsWith("SQLite format 3\0"u8))
            return true;
        int size = BinaryPrimitives.ReadUInt16BigEndian(header[16..]);
        return file.Length >= (size == 1 ? 65536L : size) * BinaryPrimitives.ReadUInt32BigEndian(header[28..]);
    }

    /// <summary>The usable library files in the folders and one level below them, the newest first.</summary>
    public static IReadOnlyList<LibraryFileInfo> Find(IEnumerable<string> folders)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 1 };
        var found = new List<LibraryFileInfo>();
        foreach (string path in folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*" + Extension, options)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                found.Add(Inspect(path));
            }
            catch (Exception ex) when (ex is LibraryFormatException or SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Nothing to offer
            }
        }
        return found.OrderByDescending(f => f.Written).ToList();
    }

    /// <summary>Copies a library. The target is only replaced when the copy is complete and can be read; its stars and notes stay.</summary>
    /// <param name="progress">The bytes copied so far, and all of them.</param>
    public static void Copy(string source, string target, IProgress<(long Done, long Total)>? progress, CancellationToken cancel)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A library cannot be copied onto itself.", nameof(target));
        Inspect(source);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        string temporary = target + TemporarySuffix;
        try
        {
            using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1))
            using (var to = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1))
            {
                long total = from.Length;
                var buffer = new byte[4 << 20];
                for (int read; (read = from.Read(buffer)) > 0;)
                {
                    cancel.ThrowIfCancellationRequested();
                    to.Write(buffer, 0, read);
                    progress?.Report((to.Position, total));
                }
                // A stick that is pulled out right afterwards has to have it all
                to.Flush(flushToDisk: true);
            }
            cancel.ThrowIfCancellationRequested();
            // Also lets go of the target, when that is the one in use
            Inspect(temporary);
            // The stars and notes of the one that is replaced go on in the new one
            MarkStore.Merge(temporary, MarkStore.TryRead(target));
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            // The stick may be gone
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
