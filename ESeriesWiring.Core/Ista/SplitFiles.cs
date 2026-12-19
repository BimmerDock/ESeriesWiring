using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ESeriesWiring.Core.Ista;

/// <summary>
/// Lets SQLite read the large databases of ISTA where they are. They come in pieces of 2 GB ("x.sqlite",
/// "x.sqlite_xzw_1", "x.sqlite_xzw_2"…) that are nothing but the one file cut up: this file system for SQLite (a "VFS")
/// shows them as one. It can only read; nothing is ever written into the ISTA folder.
/// </summary>
static unsafe class SplitFiles
{
    /// <summary>The name of the file system to open a database with: the one below, with decryption on top.</summary>
    public const string Name = "multipleciphers-" + Plain;

    const string Plain = "split", Library = "sqlite3mc";
    const int Ok = 0, ReadOnly = 8, IoError = 10, NotFound = 12, CannotOpen = 14, ShortRead = 522;
    const int OpenedReadOnly = 1, MainDatabase = 0x100, Immutable = 0x2000;

    static readonly Lock Gate = new();
    static FileSystem* standard;
    static Methods* methods;

    [DllImport(Library)]
    static extern nint sqlite3_vfs_find(nint name);

    [DllImport(Library)]
    static extern int sqlite3_vfs_register(FileSystem* system, int isDefault);

    [DllImport(Library)]
    static extern int sqlite3mc_vfs_create(nint name, int isDefault);

    // sqlite3_vfs, sqlite3_io_methods and our sqlite3_file
    [StructLayout(LayoutKind.Sequential)]
    struct FileSystem
    {
        public int Version, FileSize, MaxPath;
        public nint Next, Name, Data, Open, Delete, Access, FullPath, DlOpen, DlError, DlSym, DlClose, Random, Sleep, Time, LastError, Time64, SetCall, GetCall, NextCall;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Methods
    {
        public int Version;
        public nint Close, Read, Write, Truncate, Sync, Size, Lock, Unlock, CheckLock, Control, Sector, Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct OpenFile
    {
        public Methods* Methods;
        public nint Pieces;
    }

    sealed class Pieces : IDisposable
    {
        readonly List<SafeFileHandle> files = [];
        readonly List<long> starts = [];

        public Pieces(string path)
        {
            try
            {
                string piece = path;
                for (int i = 1; File.Exists(piece); i++)
                {
                    files.Add(File.OpenHandle(piece, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                    starts.Add(Length);
                    Length += RandomAccess.GetLength(files[^1]);
                    piece = $"{path}_xzw_{i}";
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public long Length { get; private set; }

        public bool IsEmpty => files.Count == 0;

        /// <returns>Fewer bytes than wanted only at the end.</returns>
        public int Read(Span<byte> target, long offset)
        {
            int done = 0;
            while (done < target.Length && offset + done < Length)
            {
                long at = offset + done;
                int i = starts.BinarySearch(at);
                if (i < 0)
                    i = ~i - 1;
                int read = RandomAccess.Read(files[i], target[done..], at - starts[i]);
                if (read <= 0)
                    break;
                done += read;
            }
            return done;
        }

        public void Dispose() => files.ForEach(f => f.Dispose());
    }

    /// <summary>Makes the file system known to SQLite, once.</summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (standard != null)
                return;
            SQLitePCL.Batteries_V2.Init();
            var found = (FileSystem*)sqlite3_vfs_find(0);
            // Everything but opening a database stays as in the standard one
            var created = (FileSystem*)NativeMemory.AllocZeroed((nuint)sizeof(FileSystem));
            *created = *found;
            created->Next = 0;
            created->Name = Marshal.StringToCoTaskMemUTF8(Plain);
            created->FileSize = Math.Max(found->FileSize, sizeof(OpenFile));
            created->Open = (nint)(delegate* unmanaged[Cdecl]<FileSystem*, byte*, OpenFile*, int, int*, int>)&Open;
            methods = (Methods*)NativeMemory.AllocZeroed((nuint)sizeof(Methods));
            methods->Version = 1;
            methods->Close = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, int>)&Close;
            methods->Read = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, byte*, int, long, int>)&Read;
            methods->Write = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, byte*, int, long, int>)&Write;
            methods->Truncate = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, long, int>)&Truncate;
            methods->Sync = methods->Lock = methods->Unlock = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, int, int>)&Nothing;
            methods->Size = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, long*, int>)&Size;
            methods->CheckLock = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, int*, int>)&CheckLock;
            methods->Control = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, int, void*, int>)&Control;
            methods->Sector = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, int>)&Sector;
            methods->Device = (nint)(delegate* unmanaged[Cdecl]<OpenFile*, int>)&Device;
            standard = found;
            int result = sqlite3_vfs_register(created, 0);
            if (result == Ok)
                result = sqlite3mc_vfs_create(created->Name, 0);
            if (result != Ok)
                throw new InvalidOperationException($"SQLite does not accept the file system ({result})");
        }
    }

    static Pieces PiecesOf(OpenFile* file) => (Pieces)GCHandle.FromIntPtr(file->Pieces).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Open(FileSystem* self, byte* name, OpenFile* file, int flags, int* result)
    {
        // Temporary files of a query are ordinary ones, and belong into the temp folder
        if (name == null || (flags & MainDatabase) == 0)
            return ((delegate* unmanaged[Cdecl]<FileSystem*, byte*, OpenFile*, int, int*, int>)standard->Open)(standard, name, file, flags, result);
        file->Methods = null;
        try
        {
            var pieces = new Pieces(Marshal.PtrToStringUTF8((nint)name)!);
            if (pieces.IsEmpty)
                return CannotOpen;
            file->Pieces = GCHandle.ToIntPtr(GCHandle.Alloc(pieces));
            file->Methods = methods;
            if (result != null)
                *result = OpenedReadOnly;
            return Ok;
        }
        catch (Exception)
        {
            // An exception must not leave through native code
            return CannotOpen;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Close(OpenFile* file)
    {
        PiecesOf(file).Dispose();
        GCHandle.FromIntPtr(file->Pieces).Free();
        file->Methods = null;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Read(OpenFile* file, byte* target, int count, long offset)
    {
        try
        {
            var span = new Span<byte>(target, count);
            int read = PiecesOf(file).Read(span, offset);
            if (read == count)
                return Ok;
            span[read..].Clear();
            return ShortRead;
        }
        catch (Exception)
        {
            return IoError;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Write(OpenFile* file, byte* data, int count, long offset) => ReadOnly;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Truncate(OpenFile* file, long size) => ReadOnly;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Nothing(OpenFile* file, int level) => Ok;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Size(OpenFile* file, long* size)
    {
        *size = PiecesOf(file).Length;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int CheckLock(OpenFile* file, int* locked)
    {
        *locked = 0;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Control(OpenFile* file, int operation, void* argument) => NotFound;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Sector(OpenFile* file) => 4096;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int Device(OpenFile* file) => Immutable;
}
