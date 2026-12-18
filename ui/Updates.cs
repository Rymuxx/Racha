using System.Net.Http;
using System.Text.Json;

namespace Racha;

public partial class MainWindow
{
    sealed record UpdatePrefs(bool Automatic = true);
    static string UpdatePrefsPath => Path.Combine(Paths.Root, "actualizaciones.json");
    static readonly Version Installed = new(typeof(MainWindow).Assembly.GetName().Version!.ToString(3));
    readonly DispatcherTimer updateTimer = new(DispatcherPriority.Background);
    readonly CancellationTokenSource updatesStop = new();
    UpdatePrefs updatePrefs = new();
    PortableRelease? offered;
    Window? updateDialog=null;
    bool checkingRelease, applyingRelease;
    string lastUpdateNote = "";

    bool CanUpdate => !exiting && !settingsOpen && !openingClip && !actionPending && state == Phase.Off && engine == null &&
        editorPath == null && trimming == null && (!viewReady || Library.Visibility == Visibility.Visible);

    void InitUpdates()
    {
        UpdateBadge();
#if !QA
        if (Paths.Probe != null) return;
        try
        {
            updatePrefs = JsonSerializer.Deserialize<UpdatePrefs>(File.ReadAllText(UpdatePrefsPath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        updateTimer.Tick += ScheduledUpdate;
        ScheduleUpdate(TimeSpan.FromSeconds(10));
#endif
    }

    void StopUpdates()
    {
        updateTimer.Stop();
        updatesStop.Cancel();
    }

    void SetUpdatePrefs(UpdatePrefs prefs)
    {
        string path = UpdatePrefsPath;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(prefs));
            File.Move(temp, path, true);
            updatePrefs = prefs;
        }
        finally { ReleaseClient.Discard(temp); }
        ScheduleUpdate(TimeSpan.FromHours(6));
    }

    void ScheduleUpdate(TimeSpan wait)
    {
        updateTimer.Stop();
        if (updatesStop.IsCancellationRequested || !updatePrefs.Automatic) return;
        updateTimer.Interval = wait;
        updateTimer.Start();
    }

    void UpdateBadge()
    {
        if(!viewReady)return;
        UpdateLabel.Text = offered == null ? "v" + Installed : $"Actualizar a v{offered.Version}";
        UpdateLabel.Foreground = FindResource(offered == null ? "Pale" : "Accent") as Brush;
        UpdatesButton.ToolTip = offered == null ? "Versión y actualizaciones" : $"Racha v{offered.Version} disponible";
    }

    static string UpdateMessage(Exception ex) => ex switch {
        UpdateProblem known => known.Message,
        OperationCanceledException => "La comprobación se interrumpió o tardó demasiado. Inténtalo más tarde.",
        HttpRequestException => "No se pudo conectar con GitHub. Puedes seguir utilizando Racha sin conexión.",
        UnauthorizedAccessException => "No se puede escribir en esta carpeta. Mueve Racha a una carpeta de tu usuario.",
        IOException => "Comprueba los permisos y el espacio disponible. La versión instalada sigue intacta.",
        _ => "No se pudo verificar la actualización. Puedes seguir usando la versión actual."
    };

    async void ScheduledUpdate(object? sender, EventArgs e)
    {
        updateTimer.Stop();
        if (checkingRelease || applyingRelease || updateDialog != null || !CanUpdate)
        {
            ScheduleUpdate(TimeSpan.FromMinutes(10));
            return;
        }
        checkingRelease = true;
        if(viewReady)UpdatesButton.IsEnabled = false;
        try
        {
            var result = await Task.Run(() => ReleaseClient.LatestAsync(Installed, updatesStop.Token));
            if (updatesStop.IsCancellationRequested) return;
            offered = result;
            lastUpdateNote = result == null ? "Tienes la versión estable más reciente." : "Al actualizar se verificará la descarga y se reiniciará Racha.";
            // Ninguna notificación del sistema, apertura de ventana ni cambio de foco.
            UpdateBadge();
        }
        catch (Exception ex) { lastUpdateNote = UpdateMessage(ex); }
        finally
        {
            checkingRelease = false;
            if(viewReady)UpdatesButton.IsEnabled = true;
            ScheduleUpdate(TimeSpan.FromHours(6));
        }
    }

    static string PortableTarget()
    {
        string? origin = Environment.GetEnvironmentVariable("RACHA_ORIGIN");
        string? path = !string.IsNullOrEmpty(origin) && Path.IsPathFullyQualified(origin) ? origin : Environment.ProcessPath;
        if (path == null || !Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new UpdateProblem("No se encontró el ejecutable portátil de Racha. Vuelve a abrirlo desde su carpeta.");
        return Path.GetFullPath(path);
    }

    void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (UpdatesDisabled || updateDialog != null || applyingRelease || checkingRelease || exiting) return;
        if (!CanUpdate)
        {
            if (IsActive) Notify("Termina la captura o el recorte y vuelve a la biblioteca para actualizar Racha.");
            return;
        }
        var window = CreateUpdatesWindow();
        updateDialog = window;
        try { window.ShowDialog(); }
        finally { updateDialog = null; }
    }

    static bool UpdatesDisabled
    {
        get
        {
#if QA
            return true;
#else
            return Paths.Probe != null;
#endif
        }
    }

    Window CreateUpdatesWindow()
    {
        var dialog = new Window {
            Owner = this, Title = "Actualizaciones de Racha", Style = (Style)FindResource("Frame"),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, SizeToContent = SizeToContent.Height,
            Width = Math.Min(534, SystemParameters.WorkArea.Width - 32),
            MaxHeight = SystemParameters.WorkArea.Height - 32
        };
        dialog.SourceInitialized += (_, _) => Native.Rounded(dialog);
        var body = new StackPanel { Margin = new Thickness(24, 21, 24, 22) };
        dialog.Content = new Border {
            BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body }
        };
        TextBlock Text(string text, int size = 14, string color = "Pale") => new() {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource(color),
            FontSize = size, Margin = new Thickness(0, 0, 0, 10)
        };
        Button ActionButton(string label, string style) => new() {
            Style = (Style)FindResource(style), Content = label, Height = 38,
            Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(13, 0, 13, 0)
        };
        var title = Text("Actualizaciones", 23, "Ink");
        title.FontWeight = FontWeights.SemiBold;
        title.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) dialog.DragMove(); };
        body.Children.Add(title);
        body.Children.Add(Text($"Racha v{Installed}    ·    Rymuxx/Racha en GitHub", 13));
        var headline = Text("", 18, "Accent");
        headline.FontWeight = FontWeights.SemiBold;
        var notes = Text("", 14, "Ink");
        var panel = new StackPanel();
        panel.Children.Add(headline);
        panel.Children.Add(new ScrollViewer { Content = notes, MaxHeight = 142, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var releaseBox = new Border { Background = (Brush)FindResource("Panel"), Padding = new Thickness(15, 13, 15, 4),
            Child = panel, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 6, 0, 14) };
        body.Children.Add(releaseBox);

        var automatic = new CheckBox { Content = "Buscar al iniciar y cada 6 horas", IsChecked = updatePrefs.Automatic,
            Margin = new Thickness(0, 8, 0, 8) };
        body.Children.Add(automatic);
        body.Children.Add(Text("La búsqueda solo consulta las versiones públicas de Racha en GitHub. Tú decides cuándo descargar y reiniciar.", 13));
        var status = Text(lastUpdateNote, 13);
        status.Margin = new Thickness(0, 4, 0, 12);
        body.Children.Add(status);
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(-6, 4, 0, 0) };
        body.Children.Add(footer);
        var postpone = ActionButton("Más tarde", "Plain");
        var check = ActionButton("Buscar", "Plain");
        var install = ActionButton("Actualizar", "Primary");
        foreach (var b in new[] { postpone, check, install }) footer.Children.Add(b);

        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(updatesStop.Token);
        bool busy = false, closed = false;
        var guard = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        void Display()
        {
            check.Style = (Style)FindResource(offered == null ? "Primary" : "Plain");
            postpone.Content = busy ? "Cancelar" : offered == null ? "Cerrar" : "Más tarde";
            install.Visibility = releaseBox.Visibility = offered == null ? Visibility.Collapsed : Visibility.Visible;
            if (offered != null)
            {
                headline.Text = $"Racha v{offered.Version} disponible  ·  {offered.Size / 1048576d:N1} MB";
                notes.Text = offered.Notes.Length == 0 ? "No se han publicado notas para esta versión." : offered.Notes;
            }
            check.IsEnabled = automatic.IsEnabled = install.IsEnabled =
                !busy && !lifetime.IsCancellationRequested;
            UpdateBadge();
        }
        void Begin(string message)
        {
            busy = true;
            status.Text = message;
            guard.Start();
            Display();
        }
        void End()
        {
            guard.Stop();
            busy = false;
            if (!closed) Display();
        }
        guard.Tick += (_, _) => {
            if (!CanUpdate)
            {
                guard.Stop();
                lifetime.Cancel();
                status.Text = "Actualización pausada. Vuelve a abrir esta ventana al terminar la partida.";
            }
        };
        dialog.Closed += (_, _) => {
            closed = true;
            guard.Stop();
            lifetime.Cancel();
            lifetime.Dispose();
        };
        postpone.Click += (_, _) => dialog.Close();
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); } };
        automatic.Click += (_, _) => {
            try { SetUpdatePrefs(updatePrefs with { Automatic = automatic.IsChecked == true }); }
            catch (Exception ex) { automatic.IsChecked = updatePrefs.Automatic; status.Text = UpdateMessage(ex); }
        };

        async Task Search()
        {
            if (busy || closed || !CanUpdate || lifetime.IsCancellationRequested) return;
            Begin("Buscando versiones estables…");
            var ct = lifetime.Token;
            try
            {
                var result = await Task.Run(() => ReleaseClient.LatestAsync(Installed, ct), ct);
                if (ct.IsCancellationRequested || !CanUpdate) return;
                offered = result;
                lastUpdateNote = status.Text = result == null ? "Tienes la versión estable más reciente." :
                    "Al actualizar se verificará la descarga y se reiniciará Racha.";
            }
            catch (Exception ex) { if (!ct.IsCancellationRequested) status.Text = UpdateMessage(ex); }
            finally { End(); }
        }
        check.Click += async (_, _) => await Search();
        install.Click += async (_, _) => {
            if (busy || closed || offered == null || !CanUpdate || lifetime.IsCancellationRequested) return;
            var release = offered;
            var ct = lifetime.Token;
            Begin("Preparando la descarga…");
            string? staged = null;
            try
            {
                string targetPath = PortableTarget();
                var percent = new Progress<int>(value => { if (!ct.IsCancellationRequested && busy) status.Text = $"Descargando Racha… {value} %"; });
                staged = await Task.Run(() => ReleaseClient.StageAsync(release, Installed, targetPath, percent, ct), ct);
                if (ct.IsCancellationRequested || !CanUpdate) return;
                applyingRelease = true;
                settingsOpen = true;
                scan.Stop();
                dialog.Close();
                await ApplyUpdateAsync(staged, targetPath, release.Hash);
                staged = null;
            }
            catch (Exception ex)
            {
                if (applyingRelease && !exiting) Notify(UpdateMessage(ex), true);
                else if (!ct.IsCancellationRequested) status.Text = UpdateMessage(ex);
            }
            finally
            {
                if (staged != null) ReleaseClient.Discard(staged);
                if (applyingRelease)
                {
                    applyingRelease = false;
                    settingsOpen = false;
                    if (!exiting) Schedule(true, 320);
                }
                End();
            }
        };
        Display();
        return dialog;
    }
}
