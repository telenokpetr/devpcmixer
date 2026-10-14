using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DeckPanel.Core.Pairing;
using DeckPanel.Core.State;

namespace DeckPanel.Agent.Tray;

/// <summary>Иконка в трее: открыть панель, показать PIN и адрес для планшета, выход.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly AgentState _state;
    private readonly PairingService _pairing;
    private readonly ILogger _log;
    private readonly Func<Task> _shutdown;
    private readonly string[] _args;

    public TrayApp(AgentState state, PairingService pairing, ILogger log, Func<Task> shutdown, string[] args)
    {
        _args = args;
        _state = state;
        _pairing = pairing;
        _log = log;
        _shutdown = shutdown;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть панель", null, (_, _) => OpenPanel());
        menu.Items.Add("Подключить планшет (PIN)…", null, (_, _) => ShowPairing());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Открыть папку конфига", null, (_, _) => OpenConfigFolder());
        if (Elevation.IsAdministrator())
            menu.Items.Add(new ToolStripMenuItem("Запущен от администратора") { Enabled = false, Checked = true });
        else
            menu.Items.Add("Перезапустить от администратора", null, (_, _) => RestartElevated());

        var autoStartItem = new ToolStripMenuItem("Запускать при старте Windows")
        {
            Checked = DeckPanel.Agent.WinSystem.AutoStartManager.IsEnabled()
        };
        autoStartItem.Click += (_, _) =>
        {
            var next = !autoStartItem.Checked;
            if (DeckPanel.Agent.WinSystem.AutoStartManager.SetEnabled(next))
            {
                autoStartItem.Checked = next;
            }
        };
        menu.Items.Add(autoStartItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Exit());

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = $"DeckPanel Agent {_state.Version}",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenPanel();
        _icon.ShowBalloonTip(3000, "DeckPanel Agent", $"Запущен. Панель: http://localhost:{_state.Config.Port}/", ToolTipIcon.Info);
    }

    private void OpenPanel()
    {
        var url = $"http://localhost:{_state.Config.Port}/";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _log.LogWarning("Не удалось открыть браузер: {Message}", ex.Message); }
    }

    private void ShowPairing()
    {
        var pin = _pairing.CurrentPin ?? _pairing.IssuePin();
        var addresses = string.Join("\n", LocalAddresses().Select(a => $"  http://{a}:{_state.Config.Port}/"));
        var text =
            $"PIN для сопряжения: {pin}\n" +
            $"Действует до {_pairing.PinExpires.ToLocalTime():HH:mm}.\n\n" +
            $"Откройте на планшете один из адресов:\n{addresses}\n\n" +
            "Планшет и ПК должны быть в одной сети.";
        _log.LogInformation("Выдан PIN {Pin}", pin);
        MessageBox.Show(text, "Подключить планшет", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenConfigFolder()
    {
        var dir = Path.GetDirectoryName(_state.ConfigPath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private void RestartElevated()
    {
        // Новый экземпляр сам дождётся выхода этого, поэтому выходим только если UAC принят.
        if (Elevation.TryRestartElevated(_args, waitForThisProcess: true))
            Exit();
        else
            _icon.ShowBalloonTip(3000, "DeckPanel Agent", "Перезапуск от администратора отменён", ToolTipIcon.Warning);
    }

    private void Exit()
    {
        _icon.Visible = false;
        _ = _shutdown();
        ExitThread();
    }

    private static IEnumerable<IPAddress> LocalAddresses()
    {
        try
        {
            return Dns.GetHostAddresses(Dns.GetHostName())
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .OrderBy(a => a.ToString());
        }
        catch { return Array.Empty<IPAddress>(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _icon.Dispose();
        base.Dispose(disposing);
    }
}
