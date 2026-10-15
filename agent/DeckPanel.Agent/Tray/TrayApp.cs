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
    private readonly Action? _releaseScreen;
    private readonly Action? _toggleWidget;

    public TrayApp(AgentState state, PairingService pairing, ILogger log, Func<Task> shutdown, string[] args, Action? releaseScreen = null, Action? toggleWidget = null)
    {
        _releaseScreen = releaseScreen;
        _toggleWidget = toggleWidget;
        _args = args;
        _state = state;
        _pairing = pairing;
        _log = log;
        _shutdown = shutdown;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть панель", null, (_, _) => OpenPanel());
        menu.Items.Add("Мини-микшер на рабочем столе", null, (_, _) => _toggleWidget?.Invoke());
        menu.Items.Add("Справка (руководство)", null, (_, _) => OpenPanel("help.html"));
        menu.Items.Add("Подключить планшет (PIN)…", null, (_, _) => ShowPairing());
        var firewallItem = new ToolStripMenuItem("Разрешить доступ из сети (брандмауэр)…");
        firewallItem.Click += (_, _) => AllowNetworkAccess();
        menu.Items.Add(firewallItem);
        // Состояние правила проверяем при каждом открытии меню: netsh отвечает за доли секунды
        menu.Opening += (_, _) =>
        {
            var open = DeckPanel.Agent.WinSystem.FirewallRules.IsOpen(_state.Config.Port);
            firewallItem.Checked = open;
            firewallItem.Text = open ? "Доступ из сети разрешён (брандмауэр)" : "Разрешить доступ из сети (брандмауэр)…";
        };
        menu.Items.Add("Снять затемнение и замок мыши", null, (_, _) => _releaseScreen?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Открыть папку конфига", null, (_, _) => OpenConfigFolder());
        menu.Items.Add("Открыть папку журнала", null, (_, _) => OpenLogFolder());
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
            Icon = LoadIcon(),
            Text = $"DeckPanel Agent {_state.Version}",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenPanel();
        _icon.ShowBalloonTip(3000, "DeckPanel Agent", $"Запущен. Панель: http://localhost:{_state.Config.Port}/", ToolTipIcon.Info);
    }

    /// <summary>Значок микшера из ресурса exe нужного для экрана размера; без него обычный значок приложения.</summary>
    private static Icon LoadIcon()
    {
        try
        {
            using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream("deckpanel.ico");
            if (stream is not null) return new Icon(stream, SystemInformation.SmallIconSize);
        }
        catch (Exception) { /* значок не критичен */ }
        return SystemIcons.Application;
    }

    private void OpenPanel(string page = "")
    {
        var url = $"http://localhost:{_state.Config.Port}/{page}";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _log.LogWarning("Не удалось открыть браузер: {Message}", ex.Message); }
    }

    private void AllowNetworkAccess()
    {
        var port = _state.Config.Port;
        if (DeckPanel.Agent.WinSystem.FirewallRules.IsOpen(port))
        {
            MessageBox.Show($"Доступ уже разрешён: порт {port} открыт для частных сетей.", "Брандмауэр", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var ask = MessageBox.Show(
            $"Чтобы телефон или планшет в вашей сети Wi-Fi могли подключиться, Windows нужно разрешить входящие подключения на порты {port} (панель) и {_state.Config.DiscoveryPort} (поиск ПК).\n\n" +
            "Правило действует только в частных сетях (дом), в общественных порт останется закрытым. Сейчас Windows запросит права администратора.\n\nПродолжить?",
            "Брандмауэр", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (ask != DialogResult.OK) return;

        var error = DeckPanel.Agent.WinSystem.FirewallRules.TryOpen(port, _state.Config.DiscoveryPort);
        if (error is null)
        {
            _log.LogInformation("Правила брандмауэра для портов {Port} и {Discovery} созданы", port, _state.Config.DiscoveryPort);
            MessageBox.Show("Готово. Теперь можно подключаться с телефона или планшета по адресу из окна «Подключить планшет».", "Брандмауэр", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            _log.LogWarning("Не удалось создать правила брандмауэра: {Error}", error);
            MessageBox.Show($"Не удалось разрешить доступ: {error}.", "Брандмауэр", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ShowPairing()
    {
        var pin = _pairing.CurrentPin ?? _pairing.IssuePin();
        var addresses = string.Join("\n", DeckPanel.Agent.Server.LocalNetwork.Addresses().Select(a => $"  http://{a}:{_state.Config.Port}/"));
        var text =
            $"PIN для подключения: {pin}\n" +
            $"Действует до {_pairing.PinExpires.ToLocalTime():HH:mm}.\n\n" +
            $"Откройте на планшете один из адресов:\n{addresses}\n\n" +
            "Планшет и ПК должны быть в одной сети." +
            (DeckPanel.Agent.WinSystem.FirewallRules.IsOpen(_state.Config.Port)
                ? ""
                : "\n\nБрандмауэр Windows, скорее всего, блокирует подключение. Закройте это окно и выберите в меню трея «Разрешить доступ из сети».");
        _log.LogInformation("Выдан PIN для подключения");
        MessageBox.Show(text, "Подключить планшет", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenLogFolder()
    {
        var dir = Path.Combine(Path.GetDirectoryName(_state.ConfigPath) ?? "", "logs");
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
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

    protected override void Dispose(bool disposing)
    {
        if (disposing) _icon.Dispose();
        base.Dispose(disposing);
    }
}
