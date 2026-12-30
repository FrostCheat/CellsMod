using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CellToSingularityLauncher;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Process? _game;
    private string? _gameVersion;
    private string? _gameExePath;
    private UpdateManifest? _manifest;
    private bool _busy;
    private bool _checking;
    private string _versionError = "";
    private bool _updateRequired;
    private bool _updateAvailable;
    private bool _compatibilityChecked;

    public MainWindow()
    {
        InitializeComponent();
        LauncherVersionText.Text = "Launcher " + UpdateSettings.LauncherVersion;
        _timer.Tick += (_, _) => RefreshGame();
        Loaded += async (_, _) =>
        {
            CheckFiles();
            RefreshGame();
            _timer.Start();
            await CheckForUpdatesAsync();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private static bool ModFilesPresent() =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "NativeBootstrap.dll")) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "CellToSingularityMod.dll"));

    private void CheckFiles()
    {
        bool ok = ModFilesPresent();
        ModStatusText.Text = ok ? "Encontrados" : "Faltan DLL junto al launcher";
        AddLog(ok ? "Archivos del mod detectados." : "Faltan NativeBootstrap.dll o CellToSingularityMod.dll.");
    }

    private void RefreshGame()
    {
        Process[] processes = Process.GetProcessesByName(UpdateSettings.ProcessName);
        Process? found = processes.FirstOrDefault();
        foreach (Process extra in processes.Skip(1)) extra.Dispose();

        if (found?.Id != _game?.Id)
        {
            _gameVersion = null;
            _gameExePath = null;
            _versionError = "";
        }
        _game?.Dispose();
        _game = found;

        if (found == null)
        {
            GameStatusText.Text = "No detectado (abre el juego desde Steam)";
            ProcessDetailsText.Text = "-";
            GameVersionText.Text = "-";
        }
        else
        {
            _gameExePath ??= GetProcessPath(found.Id);
            if (_gameVersion == null)
            {
                string error = "Windows no permitió obtener la ruta del juego. Prueba a ejecutar el launcher como administrador.";
                if (_gameExePath != null) _gameVersion = GameVersionReader.TryRead(_gameExePath, out error);
                if (_gameVersion != null) AddLog("Versión del juego: " + _gameVersion);
                else if (error != _versionError) AddLog(error);
                _versionError = error;
            }
            GameStatusText.Text = $"En ejecución (PID {found.Id})";
            ProcessDetailsText.Text = _gameExePath ?? "No disponible";
            GameVersionText.Text = _gameVersion ?? "No detectada (ver registro)";
        }

        ProcessDetailsText.ToolTip = _gameExePath;
        UpdateCompatibilityDisplay();
        UpdateButtonState();
    }

    private static string? GetProcessPath(int pid)
    {
        IntPtr handle = OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            int size = buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally { CloseHandle(handle); }
    }

    private void UpdateButtonState()
    {
        InjectButton.IsEnabled = !_busy && _game != null && ModFilesPresent() &&
                                 _compatibilityChecked && !_updateRequired &&
                                 _manifest != null && _gameVersion != null &&
                                 UpdateService.IsGameCompatible(_gameVersion, _manifest);
        UpdateButton.IsEnabled = !_busy && !_checking;
        UpdateButton.Content = _updateAvailable ? "Actualizar" : "Comprobar";
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_checking || _busy) return;
        _checking = true;
        _compatibilityChecked = false;
        UpdateInfoText.Text = "Buscando...";
        UpdateCompatibilityDisplay();
        UpdateButtonState();
        try
        {
            _manifest = await UpdateService.GetManifestAsync();
            bool newer = UpdateService.IsNewer(_manifest.LauncherVersion, UpdateSettings.LauncherVersion);
            bool belowMinimum = !UpdateService.IsAtLeast(UpdateSettings.LauncherVersion, _manifest.MinimumLauncherVersion);
            _updateAvailable = newer || belowMinimum;
            _updateRequired = _updateAvailable &&
                (_manifest.UpdateType.Equals("required", StringComparison.OrdinalIgnoreCase) || belowMinimum);

            UpdateInfoText.Text = !_updateAvailable ? "Al día" :
                $"Versión {_manifest.LauncherVersion} disponible ({(_updateRequired ? "obligatoria" : "opcional")})";
            if (_updateAvailable) AddLog(UpdateInfoText.Text);

            _compatibilityChecked = true;
            UpdateCompatibilityDisplay();
        }
        catch (Exception ex)
        {
            _manifest = null;
            _updateAvailable = false;
            _updateRequired = false;
            _compatibilityChecked = false;
            UpdateInfoText.Text = "No se pudo consultar GitHub";
            AddLog("Error consultando GitHub: " + ex.Message);
        }
        _checking = false;
        UpdateCompatibilityDisplay();
        UpdateButtonState();
    }

    private void UpdateCompatibilityDisplay()
    {
        CompatibilityText.ClearValue(TextBlock.ForegroundProperty);
        if (_manifest == null || !_compatibilityChecked)
        {
            CompatibilityText.Text = _checking ? "Consultando..." : "Sin verificar";
            return;
        }

        string range = _manifest.GameMinVersion == _manifest.GameMaxVersion
            ? _manifest.GameMaxVersion
            : _manifest.GameMinVersion + " a " + _manifest.GameMaxVersion;
        bool compatible = _gameVersion != null && UpdateService.IsGameCompatible(_gameVersion, _manifest);

        CompatibilityText.Text =
            _game == null ? "Versiones admitidas: " + range :
            _gameVersion == null ? "Bloqueado: versión desconocida" :
            !compatible ? $"No compatible (admitidas: {range})" :
            _updateRequired ? "Actualiza CellsMod para continuar" :
            $"Compatible (admitidas: {range})";

        if (_game != null && (!compatible || _updateRequired))
            CompatibilityText.Foreground = Brushes.Firebrick;
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _checking) return;
        if (_manifest == null || !_updateAvailable)
        {
            await CheckForUpdatesAsync();
            return;
        }
        _busy = true;
        UpdateButtonState();
        UpdateButton.Content = "Descargando...";
        try
        {
            AddLog("Descargando actualización " + _manifest.LauncherVersion + "...");
            await UpdateService.DownloadAndInstallAsync(_manifest);
            AddLog("Actualización descargada. El launcher se cerrará para instalarla.");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            AddLog("No se pudo actualizar: " + ex.Message);
            MessageBox.Show(this, ex.Message, "CellsMod: actualización", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            UpdateButtonState();
        }
    }

    private async void InjectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _game == null) return;

        if (!_compatibilityChecked || _manifest == null)
        {
            MessageBox.Show(this, "No se ha podido verificar la compatibilidad con GitHub. Busca actualizaciones antes de inyectar.",
                "CellsMod", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_updateRequired)
        {
            MessageBox.Show(this, "Esta versión del launcher requiere una actualización obligatoria.",
                "CellsMod", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_gameVersion == null || !UpdateService.IsGameCompatible(_gameVersion, _manifest))
        {
            MessageBox.Show(this, "La versión del juego no se detectó o no es compatible. No se realizará la inyección.",
                "CellsMod: versión incompatible", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Process game;
        try { game = Process.GetProcessById(_game.Id); }
        catch (ArgumentException) { RefreshGame(); return; }
        _busy = true;
        UpdateButtonState();
        InjectButton.Content = "Inyectando...";

        try
        {
            string baseDir = AppContext.BaseDirectory;
            string dll = Path.Combine(baseDir, "NativeBootstrap.dll");
            string logPath = Path.Combine(baseDir, "NativeBootstrap.log");
            int targetPid = game.Id;

            if (game.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Equals("NativeBootstrap.dll", StringComparison.OrdinalIgnoreCase)))
            {
                AddLog("El bootstrap ya está cargado en el juego.");
                MessageBox.Show(this, "El mod ya se cargó en esta sesión. Pulsa F6 en el juego; si no aparece, reinicia el juego e inyecta de nuevo.",
                    "CellsMod", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try { if (File.Exists(logPath)) File.Delete(logPath); }
            catch (Exception ex) { AddLog("No se pudo limpiar el registro anterior: " + ex.Message); }

            AddLog($"Solicitando carga en PID {targetPid}...");
            var injection = await Task.Run(() =>
            {
                bool loaded = RemoteLoadLibrary.Inject(targetPid, dll, out string error);
                return (loaded, error);
            });

            if (!injection.loaded)
            {
                AddLog("No se pudo cargar el bootstrap: " + injection.error);
                MessageBox.Show(this, injection.error, "CellsMod", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string result = await WaitForBootstrapResultAsync(logPath, TimeSpan.FromSeconds(35));
            if (result != "SUCCESS")
            {
                string message = string.IsNullOrWhiteSpace(result)
                    ? "Windows cargó el bootstrap, pero Mono no confirmó la inicialización del mod."
                    : result;
                AddLog(message);
                MessageBox.Show(this, message, "CellsMod: no se confirmó la inyección", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            AddLog("Mod inicializado correctamente.");
            BringGameToFront(game);
            ShowSuccessToast();
        }
        catch (Exception ex)
        {
            AddLog("Error: " + ex.Message);
            MessageBox.Show(this, ex.Message, "CellsMod", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            game.Dispose();
            _busy = false;
            InjectButton.Content = "Inyectar";
            UpdateButtonState();
        }
    }

    private static readonly string[] BootstrapErrors =
    {
        "No se encontró el módulo Mono de Unity.",
        "Faltan exports Mono requeridos.",
        "Mono no pudo abrir CellToSingularityMod.dll.",
        "No se encontró CellToSingularityMod.ModEntry.Initialize().",
        "Mono informó una excepción al inicializar el mod."
    };

    private static async Task<string> WaitForBootstrapResultAsync(string logPath, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            string content = "";
            try
            {
                if (File.Exists(logPath))
                {
                    using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    content = await reader.ReadToEndAsync();
                }
            }
            catch { }

            if (content.Contains("ModEntry.Initialize ejecutado.", StringComparison.Ordinal))
                return "SUCCESS";

            foreach (string error in BootstrapErrors)
                if (content.Contains(error, StringComparison.Ordinal)) return error;

            await Task.Delay(250);
        }
        return "";
    }

    private static void BringGameToFront(Process? game)
    {
        if (game == null) return;
        try
        {
            game.Refresh();
            if (game.HasExited) return;
            IntPtr handle = game.MainWindowHandle;
            if (handle == IntPtr.Zero) return;
            ShowWindowAsync(handle, 9);
            SetForegroundWindow(handle);
        }
        catch { }
    }

    private static void ShowSuccessToast()
    {
        var toast = new Window
        {
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Background = SystemColors.InfoBrush,
            Content = new Border
            {
                BorderBrush = SystemColors.ActiveBorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 10, 14, 10),
                Child = new TextBlock
                {
                    Text = "Mod inyectado. Pulsa F6 para abrir el menú.",
                    Foreground = SystemColors.InfoTextBrush
                }
            }
        };
        toast.Loaded += (_, _) =>
        {
            toast.Left = SystemParameters.WorkArea.Right - toast.ActualWidth - 12;
            toast.Top = SystemParameters.WorkArea.Bottom - toast.ActualHeight - 12;
        };
        toast.Show();
        var closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        closeTimer.Tick += (_, _) => { closeTimer.Stop(); toast.Close(); };
        closeTimer.Start();
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int size);

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshGame();
    private async void CheckMenu_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync();
    private void ExitMenu_Click(object sender, RoutedEventArgs e) => Close();

    private void AboutMenu_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, "CellsMod " + UpdateSettings.LauncherVersion + "\nLauncher para Cell to Singularity",
            "Acerca de CellsMod", MessageBoxButton.OK, MessageBoxImage.Information);

    private void AddLog(string message)
    {
        LogText.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogText.ScrollToEnd();
    }
}

internal static class RemoteLoadLibrary
{
    private const uint PROCESS_CREATE_THREAD = 0x0002;
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint PROCESS_VM_WRITE = 0x0020;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint PAGE_READWRITE = 0x04;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr attrs, UIntPtr stack, IntPtr start, IntPtr parameter, uint flags, out uint threadId);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeThread(IntPtr thread, out uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);

    public static bool Inject(int pid, string dllPath, out string error)
    {
        error = "";
        if (!Environment.Is64BitProcess) { error = "El launcher debe ejecutarse en x64."; return false; }
        IntPtr process = OpenProcess(PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ, false, pid);
        if (process == IntPtr.Zero) { error = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message; return false; }
        IntPtr remote = IntPtr.Zero, thread = IntPtr.Zero;
        try
        {
            byte[] path = Encoding.Unicode.GetBytes(Path.GetFullPath(dllPath) + "\0");
            remote = VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)path.Length, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (remote == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if (!WriteProcessMemory(process, remote, path, (UIntPtr)path.Length, out UIntPtr written) || written.ToUInt64() != (ulong)path.Length)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            IntPtr kernel = GetModuleHandle("kernel32.dll");
            IntPtr loadLibrary = GetProcAddress(kernel, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            thread = CreateRemoteThread(process, IntPtr.Zero, UIntPtr.Zero, loadLibrary, remote, 0, out _);
            if (thread == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if (WaitForSingleObject(thread, 15000) != 0) throw new TimeoutException("Tiempo de espera agotado al cargar el bootstrap.");
            if (!GetExitCodeThread(thread, out uint code) || code == 0) throw new InvalidOperationException("Windows no confirmó la carga de la DLL.");
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
        finally
        {
            if (thread != IntPtr.Zero) CloseHandle(thread);
            if (remote != IntPtr.Zero) VirtualFreeEx(process, remote, UIntPtr.Zero, 0x8000);
            CloseHandle(process);
        }
    }
}
