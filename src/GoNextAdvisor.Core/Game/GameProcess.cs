using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GoNextAdvisor.Core.Game;

/// <summary>
/// The running game, opened with the rights to read and to query only. Windows refuses any write
/// through this handle, so the advisor can't change the game even by mistake.
/// </summary>
public sealed class GameProcess : IMemorySource, IDisposable
{
    private const string ProcessName = "Go Next";
    private const uint VmRead = 0x0010, QueryInformation = 0x0400;
    private const uint StillActive = 259;
    private static readonly TimeSpan StartupTime = TimeSpan.FromSeconds(15);

    private readonly object _lock = new();
    private nint _handle;

    public int Id { get; }
    public ulong GameAssembly { get; }
    public string Folder { get; }

    private GameProcess(int id, ulong gameAssembly, string folder)
    {
        (Id, GameAssembly, Folder) = (id, gameAssembly, folder);
        _handle = OpenProcess(VmRead | QueryInformation, false, id);
        if (_handle == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>Finds the running game, or says why it can't be read yet.</summary>
    public static GameProcess? Find(out string status)
    {
        var processes = Process.GetProcessesByName(ProcessName);
        try
        {
            if (processes.Length == 0) { status = "Waiting for Go Next! to start"; return null; }
            if (processes.Length > 1) { status = "Two copies of the game are running. Close one of them."; return null; }

            var game = processes[0];
            if (DateTime.Now - game.StartTime < StartupTime || game.MainWindowHandle == 0)
            {
                status = "Waiting for the game to finish loading";
                return null;
            }
            foreach (ProcessModule module in game.Modules)
            {
                if (!module.ModuleName.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase)) continue;
                status = "Connected";
                return new GameProcess(game.Id, (ulong)module.BaseAddress, Path.GetDirectoryName(module.FileName)!);
            }
            status = "Waiting for the game to load its code";
            return null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            status = $"Windows won't let the advisor read the game ({e.Message}). If the game runs as administrator, start it normally instead.";
            return null;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    public bool IsAlive
    {
        get { lock (_lock) return _handle != 0 && GetExitCodeProcess(_handle, out var code) && code == StillActive; }
    }

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        lock (_lock)
            return _handle != 0
                && ReadProcessMemory(_handle, address, ref MemoryMarshal.GetReference(buffer), (nuint)buffer.Length, out var read)
                && read == (nuint)buffer.Length;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_handle != 0) CloseHandle(_handle);
            _handle = 0;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(nint process, out uint code);

    [DllImport("kernel32.dll")]
    private static extern bool ReadProcessMemory(nint process, ulong address, ref byte buffer, nuint size, out nuint read);
}
