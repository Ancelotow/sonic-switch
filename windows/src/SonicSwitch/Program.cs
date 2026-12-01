using System.Runtime.InteropServices;

namespace SonicSwitch;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, @"Local\SonicSwitch", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SonicSwitch.Show");
        if (!first)
        {
            // Closing the window only hides it in the tray: launching again brings it back.
            AllowSetForegroundWindow(-1);
            show.Set();
            return;
        }
        ApplicationConfiguration.Initialize();
        var form = new MainForm();
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => form.BeginInvoke(form.ShowWindow), null, -1, false);
        Application.Run(form);
    }

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);
}
