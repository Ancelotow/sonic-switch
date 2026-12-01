using SonicSwitch.Core;

namespace SonicSwitch;

sealed class MainForm : Form
{
    readonly ProfileStore store = new();
    readonly PasswordVault vault = new();
    readonly NecliTransport transport = new();
    readonly VpnConnector connector;
    readonly List<VpnProfile> profiles = [];
    readonly HashSet<Guid> savedPasswords = [];
    bool ready;

    readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly Label status = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
    readonly Label notice = new() { AutoSize = true, MaximumSize = new Size(380, 0) };
    readonly Label error = new() { AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = Color.Firebrick };
    readonly Button connect = new() { Text = "Connecter", AutoSize = true };
    readonly Button disconnect = new() { Text = "Déconnecter", AutoSize = true };
    readonly Button cancel = new() { Text = "Annuler et déconnecter", AutoSize = true, Visible = false };
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Shield, Text = "SonicSwitch", Visible = true };
    readonly System.Windows.Forms.Timer poll = new() { Interval = 5000 };
    CancellationTokenSource? operation;
    VpnState state = VpnState.Unknown;
    bool quitting, refreshing;

    VpnProfile? Selected => list.SelectedItem as VpnProfile;

    public MainForm()
    {
        connector = new VpnConnector(transport);
        Text = "SonicSwitch";
        Icon = SystemIcons.Shield;
        ClientSize = new Size(640, 400);
        MinimumSize = new Size(560, 320);
        list.Format += (_, e) =>
        {
            var p = (VpnProfile)e.ListItem!;
            var active = connector.ActiveProfile == p.Id && state == VpnState.Connected ? "  ● connecté" : "";
            e.Value = (p.Favorite ? "★ " : "") + p.Name + "  —  " + p.Server + active;
        };
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        list.DoubleClick += (_, _) => Edit(Selected);

        var add = new Button { Text = "Nouveau", AutoSize = true };
        var edit = new Button { Text = "Modifier", AutoSize = true };
        var remove = new Button { Text = "Supprimer", AutoSize = true };
        var import = new Button { Text = "Importer les profils NetExtender", AutoSize = true };
        add.Click += (_, _) => Edit(null);
        edit.Click += (_, _) => Edit(Selected);
        remove.Click += (_, _) => Delete(Selected);
        import.Click += async (_, _) => await ImportAsync(showResult: true);
        connect.Click += (_, _) => { if (Selected is { } p) _ = ConnectAsync(p); };
        disconnect.Click += (_, _) => _ = DisconnectAsync();
        cancel.Click += (_, _) => operation?.Cancel();

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var listButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        listButtons.Controls.AddRange([add, edit, remove, import]);
        left.Controls.Add(list);
        left.Controls.Add(listButtons);

        var right = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Right, Width = 260, Padding = new Padding(8), WrapContents = false };
        notice.MaximumSize = error.MaximumSize = new Size(240, 0);
        right.Controls.AddRange([status, connect, disconnect, cancel, notice, error]);

        Controls.Add(left);
        Controls.Add(right);

        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Opening += (_, _) => BuildTrayMenu();
        tray.DoubleClick += (_, _) => ShowWindow();
        poll.Tick += async (_, _) => await RefreshAsync();

        Load += async (_, _) =>
        {
            try
            {
                var firstRun = !File.Exists(store.FilePath);
                profiles.AddRange(store.Load());
                foreach (var p in profiles.Where(p => vault.Contains(p.Id))) savedPasswords.Add(p.Id);
                ready = true;
                if (firstRun) await ImportAsync(showResult: false);
            }
            catch (Exception e) { ShowError("Impossible de lire les profils. Les données existantes sont conservées. " + e.Message); }
            Reload(profiles.FirstOrDefault()?.Id);
            await RefreshAsync();
            poll.Start();
        };
    }

    // Closing the window keeps the tray menu. Quitting keeps the tunnel active.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        tray.Visible = false;
        base.OnFormClosing(e);
    }

    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    void BuildTrayMenu()
    {
        var menu = tray.ContextMenuStrip!;
        menu.Items.Clear();
        menu.Items.Add(new ToolStripLabel(StatusText()) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        foreach (var p in VpnProfile.Sorted(profiles))
        {
            var item = new ToolStripMenuItem((p.Favorite ? "★ " : "") + p.Name)
            {
                Checked = connector.ActiveProfile == p.Id && state == VpnState.Connected,
                Enabled = operation is null,
            };
            item.Click += (_, _) => { ShowWindow(); _ = ConnectAsync(p); };
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Déconnecter", null, (_, _) => _ = DisconnectAsync()).Enabled = operation is null && state != VpnState.Disconnected;
        menu.Items.Add("Ouvrir SonicSwitch", null, (_, _) => ShowWindow());
        menu.Items.Add("Quitter", null, (_, _) => { quitting = true; Close(); });
    }

    string StatusText()
    {
        var active = profiles.FirstOrDefault(p => p.Id == connector.ActiveProfile);
        return state switch
        {
            VpnState.Connected => "Connecté" + (active is null ? " (profil hors SonicSwitch)" : " à " + active.Name),
            VpnState.Disconnected => "Déconnecté",
            _ => "État inconnu",
        };
    }

    async Task RefreshAsync()
    {
        if (refreshing || operation is not null) return;
        refreshing = true;
        try { state = await transport.StatusAsync(CancellationToken.None); }
        catch (VpnException e) { state = VpnState.Unknown; ShowError(e.Message); }
        finally { refreshing = false; }
        connector.Observe(state);
        UpdateStatus();
    }

    void UpdateStatus()
    {
        status.Text = StatusText();
        tray.Text = "SonicSwitch — " + StatusText()[..Math.Min(StatusText().Length, 50)];
        list.Refresh();
        UpdateButtons();
    }

    void UpdateButtons()
    {
        var busy = operation is not null;
        var selectedActive = Selected is { } p && connector.ActiveProfile == p.Id && state == VpnState.Connected;
        connect.Enabled = !busy && ready && Selected is not null && !selectedActive;
        connect.Text = state == VpnState.Connected && !selectedActive ? "Basculer vers ce VPN" : "Connecter";
        disconnect.Enabled = !busy && state != VpnState.Disconnected;
        cancel.Visible = busy;
    }

    void ShowError(string? message) => error.Text = message ?? "";

    void Reload(Guid? select)
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var p in VpnProfile.Sorted(profiles)) list.Items.Add(p);
        list.EndUpdate();
        list.SelectedItem = list.Items.Cast<VpnProfile>().FirstOrDefault(p => p.Id == select) ?? list.Items.Cast<VpnProfile>().FirstOrDefault();
        UpdateButtons();
    }

    async Task ImportAsync(bool showResult)
    {
        if (!ready) return;
        try
        {
            var found = await transport.SavedProfilesAsync(CancellationToken.None);
            var added = found.Where(f => !profiles.Any(p => Same(p, f))).ToList();
            if (added.Count > 0)
            {
                store.Save(profiles.Concat(added));
                profiles.AddRange(added);
                Reload(Selected?.Id ?? added[0].Id);
            }
            if (showResult) notice.Text = added.Count == 0 ? "Aucun nouveau profil NetExtender." : $"{added.Count} profil(s) importé(s). Ajoute leur mot de passe avec Modifier.";
        }
        catch (VpnException e) { if (showResult) ShowError(e.Message); }

        static bool Same(VpnProfile a, VpnProfile b) =>
            string.Equals(a.Server, b.Server, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Username, b.Username, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Domain, b.Domain, StringComparison.OrdinalIgnoreCase);
    }

    void Edit(VpnProfile? profile)
    {
        if (!ready) return;
        profile ??= new VpnProfile();
        using var editor = new ProfileEditor(profile, savedPasswords.Contains(profile.Id));
        if (editor.ShowDialog(this) != DialogResult.OK) return;
        var updated = profiles.Where(p => p.Id != profile.Id).Append(editor.Profile).ToList();
        var previous = profiles.ToList();
        try
        {
            store.Save(updated);
            try
            {
                if (editor.ForgetPassword) vault.Delete(profile.Id);
                else if (editor.Password.Length > 0) vault.Save(editor.Password, profile.Id);
            }
            catch
            {
                store.Save(previous);
                throw;
            }
        }
        catch (Exception e) { ShowError(e.Message); return; }
        profiles.Clear();
        profiles.AddRange(updated);
        if (vault.Contains(profile.Id)) savedPasswords.Add(profile.Id); else savedPasswords.Remove(profile.Id);
        Reload(profile.Id);
    }

    void Delete(VpnProfile? profile)
    {
        if (profile is null) return;
        if (MessageBox.Show(this, $"Supprimer le profil « {profile.Name} » et son mot de passe enregistré ?\nLe profil NetExtender n’est pas modifié.",
                "Supprimer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        var previous = profiles.ToList();
        try
        {
            store.Save(profiles.Where(p => p.Id != profile.Id));
            try { vault.Delete(profile.Id); }
            catch { store.Save(previous); throw; }
        }
        catch (Exception e) { ShowError(e.Message); return; }
        profiles.RemoveAll(p => p.Id == profile.Id);
        savedPasswords.Remove(profile.Id);
        Reload(null);
    }

    async Task ConnectAsync(VpnProfile profile)
    {
        if (operation is not null || !ready) return;
        operation = new CancellationTokenSource();
        ShowError(null);
        notice.Text = "Lecture du mot de passe…";
        UpdateButtons();
        try
        {
            // Read before disconnecting, so a missing secret leaves the current VPN alone.
            var password = vault.Read(profile.Id);
            await connector.ConnectAsync(profile, password,
                prompt => Task.FromResult(Invoke(() => CodePrompt.Ask(Visible ? this : null, profile.Name, prompt))),
                stage => BeginInvoke(() => notice.Text = stage switch
                {
                    ConnectionStage.Disconnecting => "Déconnexion du VPN précédent…",
                    _ => $"NetExtender établit le tunnel vers {profile.Name}…",
                }),
                operation.Token);
            notice.Text = $"Connecté à {profile.Name}.";
            tray.ShowBalloonTip(3000, "SonicSwitch", notice.Text, ToolTipIcon.Info);
        }
        catch (OperationCanceledException) { notice.Text = "Tentative annulée."; }
        catch (VpnException e) { notice.Text = ""; ShowError(e.Message); }
        finally { operation.Dispose(); operation = null; }
        await RefreshAsync();
    }

    async Task DisconnectAsync()
    {
        if (operation is not null) return;
        operation = new CancellationTokenSource();
        ShowError(null);
        notice.Text = "Déconnexion…";
        UpdateButtons();
        try
        {
            await connector.DisconnectAsync(operation.Token);
            notice.Text = "VPN NetExtender déconnecté.";
        }
        catch (OperationCanceledException) { notice.Text = ""; }
        catch (VpnException e) { notice.Text = ""; ShowError(e.Message); }
        finally { operation.Dispose(); operation = null; }
        await RefreshAsync();
    }
}
