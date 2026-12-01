using SonicSwitch.Core;

namespace SonicSwitch;

/// <summary>Edits a profile. The password box stays empty: empty means keep the saved one.</summary>
sealed class ProfileEditor : Form
{
    readonly TextBox name = new(), server = new(), username = new(), domain = new(), password = new() { UseSystemPasswordChar = true };
    readonly CheckBox favorite = new() { Text = "Favori", AutoSize = true };
    readonly CheckBox forget = new() { Text = "Oublier le mot de passe enregistré", AutoSize = true };
    readonly VpnProfile original;

    public VpnProfile Profile { get; private set; }
    public string Password => password.Text;
    public bool ForgetPassword => forget.Checked;

    public ProfileEditor(VpnProfile profile, bool hasPassword)
    {
        original = Profile = profile;
        Text = "Profil VPN";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        name.Text = profile.Name; server.Text = profile.Server; username.Text = profile.Username;
        domain.Text = profile.Domain.Length > 0 ? profile.Domain : VpnProfile.DefaultDomain;
        favorite.Checked = profile.Favorite;
        password.PlaceholderText = hasPassword ? "Laisser vide pour conserver" : "";
        forget.Enabled = hasPassword;
        forget.CheckedChanged += (_, _) => password.Enabled = !forget.Checked;

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c)
        {
            c.Width = 280;
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) });
            grid.Controls.Add(c);
        }
        Row("Nom", name);
        Row("Serveur (ex. vpn.exemple.fr:4433)", server);
        Row("Utilisateur", username);
        Row("Domaine", domain);
        Row("Mot de passe", password);
        grid.Controls.Add(new Label());
        grid.Controls.Add(favorite);
        grid.Controls.Add(new Label());
        grid.Controls.Add(forget);

        var save = new Button { Text = "Enregistrer", AutoSize = true };
        var cancel = new Button { Text = "Annuler", AutoSize = true, DialogResult = DialogResult.Cancel };
        save.Click += (_, _) => Submit();
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom };
        buttons.Controls.AddRange([cancel, save]);
        AcceptButton = save; CancelButton = cancel;
        Controls.Add(grid);
        Controls.Add(buttons);
    }

    void Submit()
    {
        try
        {
            Profile = (original with
            {
                Name = name.Text, Server = server.Text, Username = username.Text,
                Domain = domain.Text, Favorite = favorite.Checked,
            }).Validated();
            DialogResult = DialogResult.OK;
        }
        catch (VpnException e) { MessageBox.Show(this, e.Message, "Profil invalide", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}

/// <summary>Asks for an MFA/OTP code requested by NetExtender. Returns null when cancelled.</summary>
sealed class CodePrompt : Form
{
    readonly TextBox code = new() { Width = 260 };

    CodePrompt(string profileName, string prompt)
    {
        Text = "Vérification — " + profileName;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        var ok = new Button { Text = "Valider", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Annuler", DialogResult = DialogResult.Cancel, AutoSize = true };
        AcceptButton = ok; CancelButton = cancel;
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([ok, cancel]);
        layout.Controls.AddRange([new Label { Text = "NetExtender demande : " + prompt, AutoSize = true, MaximumSize = new Size(360, 0) }, code, buttons]);
        Controls.Add(layout);
    }

    public static string? Ask(IWin32Window? owner, string profileName, string prompt)
    {
        using var form = new CodePrompt(profileName, prompt);
        return form.ShowDialog(owner) == DialogResult.OK ? form.code.Text : null;
    }
}
