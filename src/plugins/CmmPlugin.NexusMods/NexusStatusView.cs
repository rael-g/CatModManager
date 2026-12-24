using System;
using System.Diagnostics;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CatModManager.Theme;

namespace CmmPlugin.NexusMods;

/// <summary>The API key and the registration of nxm://.</summary>
internal sealed class NexusStatusView : UserControl
{
    private readonly NexusApiService _api;
    private Button? _nxmBtn;

    private static readonly IBrush MutedBrush = CmmPalette.Brushes.TextSubtle;
    private static readonly IBrush GreenBrush = CmmPalette.Brushes.StatusActive;
    private static readonly IBrush RedBrush   = CmmPalette.Brushes.StatusDanger;
    private static readonly IBrush WhiteBrush = CmmPalette.Brushes.TextOnAccent;

    public NexusStatusView(NexusApiService api)
    {
        _api = api;

        bool isRegistered = NxmProtocolService.IsRegistered();
        _nxmBtn = new Button
        {
            Content         = isRegistered ? "✓ nxm" : "nxm",
            Padding         = new Thickness(8, 3),
            Background      = Brushes.Transparent,
            Foreground      = isRegistered ? GreenBrush : RedBrush,
            BorderBrush     = isRegistered ? GreenBrush : RedBrush,
            BorderThickness = new Thickness(1),
            FontSize        = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_nxmBtn, isRegistered
            ? "nxm:// registered: Mod Manager Download links work"
            : "nxm:// not registered: click to register");
        _nxmBtn.Click += (_, _) =>
        {
            try
            {
                var exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                NxmProtocolService.Register(exePath);
                SetNxmBtnRegistered(true);
            }
            catch { }
        };

        AttachedToVisualTree += async (_, _) =>
        {
            if (NxmProtocolService.IsRegistered() || _api.NxmDontAskAgain) return;
            var parentWindow = TopLevel.GetTopLevel(this) as Avalonia.Controls.Window;
            if (parentWindow == null) return;
            var (register, dontAsk) = await ShowNxmPromptAsync(parentWindow);
            if (dontAsk) _api.NxmDontAskAgain = true;
            if (register)
            {
                var exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                NxmProtocolService.Register(exePath);
                SetNxmBtnRegistered(true);
            }
        };

        var nexusLinkBtn = new Button
        {
            Content         = "↗",
            Padding         = new Thickness(8, 3),
            Background      = Brushes.Transparent,
            Foreground      = MutedBrush,
            BorderBrush     = MutedBrush,
            BorderThickness = new Thickness(1),
            FontSize        = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(nexusLinkBtn, "Open Nexus Mods in your browser");
        nexusLinkBtn.Click += (_, _) =>
        {
            DesktopOpen.Try("https://www.nexusmods.com");
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing     = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        buttons.Children.Add(_nxmBtn);
        buttons.Children.Add(nexusLinkBtn);
        buttons.Children.Add(BuildAuthIndicator());

        Content = new Border { Padding = new Thickness(12, 8), Child = buttons };
    }

    private Control BuildAuthIndicator()
    {
        bool connected = _api.HasApiKey;

        var dot = new Button
        {
            Content           = connected ? "✓ Nexus" : "Nexus",
            FontSize          = 10,
            Padding           = new Thickness(8, 3),
            Background        = Brushes.Transparent,
            BorderThickness   = new Thickness(1),
            BorderBrush       = connected ? GreenBrush : RedBrush,
            Foreground        = connected ? GreenBrush : RedBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(dot, connected ? "Connected to Nexus: click to change key" : "Not connected to Nexus: click to add API key");

        Action<bool> showValidity = valid =>
            Dispatcher.UIThread.InvokeAsync(() =>
            {
                dot.Content    = valid ? "✓ Nexus" : "Nexus";
                dot.Foreground = valid ? GreenBrush : RedBrush;
                dot.BorderBrush = valid ? GreenBrush : RedBrush;
                ToolTip.SetTip(dot, valid ? "Connected to Nexus: click to change key" : "Not connected to Nexus: click to add API key");
            });
        AttachedToVisualTree   += (_, _) => _api.ApiKeyValidityChanged += showValidity;
        DetachedFromVisualTree += (_, _) => _api.ApiKeyValidityChanged -= showValidity;

        var keyBox = new TextBox
        {
            PlaceholderText       = "Paste your Nexus API key here",
            Width           = 300,
            FontSize        = 11,
            Background      = CmmPalette.Brushes.AppBackground,
            Foreground      = WhiteBrush,
            BorderBrush     = MutedBrush,
            BorderThickness = new Thickness(1),
            CornerRadius    = new CornerRadius(3),
            Padding         = new Thickness(8, 5)
        };

        var getLinkBtn = new Button
        {
            Content         = "Get API key ↗  nexusmods.com/settings/api-keys",
            Padding         = new Thickness(0, 2),
            Background      = Brushes.Transparent,
            Foreground      = MutedBrush,
            BorderThickness = new Thickness(0),
            FontSize        = 10,
            Cursor          = new Cursor(StandardCursorType.Hand)
        };
        getLinkBtn.Click += (_, _) =>
        {
            DesktopOpen.Try("https://www.nexusmods.com/settings/api-keys");
        };

        var saveBtn = new Button
        {
            Content         = "Save",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding         = new Thickness(16, 5),
            Background      = CmmPalette.Brushes.StatusActive,
            Foreground      = WhiteBrush,
            BorderThickness = new Thickness(0),
            CornerRadius    = new CornerRadius(3),
            FontSize        = 11
        };

        var popupStack = new StackPanel { Spacing = 8 };
        popupStack.Children.Add(new TextBlock { Text = "Nexus API Key", FontWeight = FontWeight.Bold, FontSize = 11, Foreground = WhiteBrush });
        popupStack.Children.Add(keyBox);
        popupStack.Children.Add(getLinkBtn);
        popupStack.Children.Add(saveBtn);

        var popupBorder = new Border
        {
            Background      = CmmPalette.Brushes.SidebarBg,
            BorderBrush     = CmmPalette.Brushes.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius    = new CornerRadius(6),
            Padding         = new Thickness(14),
            Child           = popupStack
        };

        var popup = new Popup
        {
            Child                = popupBorder,
            Placement            = PlacementMode.Bottom,
            PlacementTarget      = dot,
            IsLightDismissEnabled = true
        };

        saveBtn.Click += (_, _) =>
        {
            var key = keyBox.Text?.Trim() ?? string.Empty;
            _api.ApiKey = key;
            bool has = !string.IsNullOrEmpty(key);
            dot.Foreground = has ? GreenBrush : RedBrush;
            ToolTip.SetTip(dot, has ? "Connected to Nexus: click to change key" : "Not connected to Nexus: click to add API key");
            popup.IsOpen = false;
            keyBox.Text = string.Empty;
        };

        dot.Click += (_, _) => popup.IsOpen = !popup.IsOpen;

        var container = new Panel();
        container.Children.Add(dot);
        container.Children.Add(popup);
        return container;
    }

    private void SetNxmBtnRegistered(bool registered)
    {
        if (_nxmBtn == null) return;
        _nxmBtn.Content    = registered ? "✓ nxm" : "nxm";
        _nxmBtn.Foreground = registered ? GreenBrush : RedBrush;
        _nxmBtn.BorderBrush = registered ? GreenBrush : RedBrush;
        ToolTip.SetTip(_nxmBtn, registered
            ? "nxm:// registered: Mod Manager Download links work"
            : "nxm:// not registered: click to register");
    }

    private static async Task<(bool register, bool dontAsk)> ShowNxmPromptAsync(Avalonia.Controls.Window parent)
    {
        var dontAskCheck = new CheckBox
        {
            Content    = "Don't ask again",
            FontSize   = 11,
            Foreground = CmmPalette.Brushes.TextPrimary
        };

        var body = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                new TextBlock
                {
                    Text         = "Register CatModManager as the handler for nxm:// links so that \"Mod Manager Download\" buttons on Nexus Mods open directly in this app.",
                    FontSize     = 12,
                    Foreground   = CmmPalette.Brushes.TextPrimary,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                dontAskCheck,
            }
        };

        bool register = await new CmmDialog<bool>("Register nxm:// protocol", body)
            .Choice("Not now", false)
            .Primary("Yes, register", true)
            .ShowAsync(parent) == true;

        return (register, dontAskCheck.IsChecked == true);
    }
}
