namespace SonicSwitch;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, @"Local\SonicSwitch", out var first);
        if (!first)
        {
            MessageBox.Show("SonicSwitch est déjà ouvert. Utilise son icône dans la zone de notification.", "SonicSwitch");
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
