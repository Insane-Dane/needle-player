using System.Runtime.InteropServices;

namespace Needle;

static class Program
{
    internal const string AppName = "Needle";

    /// <summary>Broadcast by a second launch so the running instance brings its window back.</summary>
    internal static readonly uint ShowMessage = Native.RegisterWindowMessage("Needle.Show");

    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "Needle.SingleInstance", out bool first);
        if (!first)
        {
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            Native.PostMessage(Native.HWND_BROADCAST, ShowMessage, 0, 0);
            return;
        }

        ApplicationConfiguration.Initialize();

        // "--diag <file>" loads the player, writes what it found (engine, page, DRM module) and exits.
        int flag = Array.IndexOf(args, "--diag");
        string? diagPath = flag >= 0 && flag + 1 < args.Length ? args[flag + 1] : null;

        Application.Run(new PlayerWindow(diagPath));
    }
}

static class Native
{
    internal const nint HWND_BROADCAST = 0xFFFF;
    internal const int ASFW_ANY = -1;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    internal static extern bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    internal static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    internal static void UseDarkTitleBar(nint hwnd, bool dark)
    {
        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }
}
