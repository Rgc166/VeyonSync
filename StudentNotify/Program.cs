using System.IO;
using System.Diagnostics;
using System.Media;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace VeyonSync.StudentNotify;

/// <summary>
/// 2.2.6 — Avisos do professor na tela do aluno. Uso (somente pelo serviço do STD):
///   --message BASE64  → janela grande; sai com 0 quando o aluno clica em "Entendi".
///   --file BASE64     → aviso no canto da tela; sai com 10 se o aluno abriu o arquivo ou a pasta.
/// O texto chega em base64 (JSON UTF-8) e é sempre exibido como texto puro.
/// </summary>
public static class Program
{
    static readonly Color Bg = C("#15120F"), Surface = C("#211B16"), Surface2 = C("#2B231C"), BorderC = C("#3A3027"),
        TextC = C("#F3ECE4"), Muted = C("#B5A797"), Primary = C("#F97316"), Accent = C("#FACC15"), OnPrimary = C("#1A0F05");

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static readonly FontFamily Ui = new("Segoe UI Variable Text, Segoe UI");
    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    static int exitCode = 3;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length < 2) return 1;
        JsonElement data;
        try
        {
            var b64 = args[1].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            data = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64))).RootElement;
        }
        catch (Exception) { return 1; }

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        Window w = args[0] switch
        {
            "--message" => MessageWindow(data),
            "--file" => FileToast(data),
            _ => throw new ArgumentException("modo desconhecido")
        };
        app.MainWindow = w;
        app.Run(w);
        return exitCode;
    }

    static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static Button Btn(string text, bool primary, string? glyph = null, double fontSize = 16)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null) content.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = fontSize - 1, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var normal = B(primary ? Primary : Surface2);
        var hover = B(primary ? C("#FB8A3C") : C("#362C23"));
        var tpl = new ControlTemplate(typeof(Button));
        var f = new FrameworkElementFactory(typeof(Border));
        f.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        f.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        f.SetValue(Border.PaddingProperty, new Thickness(22, 11, 22, 11));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        f.AppendChild(cp);
        tpl.VisualTree = f;
        var b = new Button
        {
            Content = content, Template = tpl, Background = normal, Foreground = B(primary ? OnPrimary : TextC), FontSize = fontSize,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, Cursor = Cursors.Hand, Margin = new Thickness(8, 0, 0, 0), FontFamily = Ui
        };
        b.MouseEnter += (_, _) => { if (b.IsEnabled) b.Background = hover; };
        b.MouseLeave += (_, _) => b.Background = normal;
        b.IsEnabledChanged += (_, _) => b.Opacity = b.IsEnabled ? 1 : 0.45;
        return b;
    }

    // ------------------------------------------------------------------ mensagem grande

    static Window MessageWindow(JsonElement d)
    {
        var text = Str(d, "text");
        var from = Str(d, "from");
        var lab = Str(d, "lab");
        var at = Str(d, "at");
        var ack = d.TryGetProperty("ack", out var a) && a.ValueKind == JsonValueKind.True;

        var w = new Window
        {
            Title = "Mensagem do professor", WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize,
            Background = B(Color.FromArgb(0xC8, 0x08, 0x06, 0x04)), Topmost = true, ShowInTaskbar = true, WindowState = WindowState.Maximized,
            FontFamily = Ui, Foreground = B(TextC)
        };

        var card = new Border
        {
            Background = B(Surface), BorderBrush = B(Primary), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(20),
            Padding = new Thickness(44, 36, 44, 32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        var screen = SystemParameters.WorkArea;
        card.Width = Math.Max(560, screen.Width * 0.7);
        card.MaxHeight = screen.Height * 0.85;

        var root = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var icon = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = B(Color.FromArgb(0x33, Primary.R, Primary.G, Primary.B)), Margin = new Thickness(0, 0, 20, 0),
            Child = new TextBlock { Text = "", FontFamily = Icons, FontSize = 30, Foreground = B(Primary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Mensagem do professor", FontSize = 30, FontWeight = FontWeights.Bold });
        var sub = string.Join("  ·  ", new[] { from, string.IsNullOrWhiteSpace(lab) ? "" : "Laboratório " + lab, at }.Where(x => !string.IsNullOrWhiteSpace(x)));
        titles.Children.Add(new TextBlock { Text = sub, FontSize = 17, Foreground = B(Muted), Margin = new Thickness(0, 4, 0, 0) });
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var ok = Btn("Entendi", true, "", 20);
        ok.MinWidth = 220;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 28, 0, 0) };
        var hint = new TextBlock { Foreground = B(Muted), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        buttons.Children.Add(hint);
        buttons.Children.Add(ok);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var body = new Border
        {
            Background = B(Surface2), CornerRadius = new CornerRadius(14), Padding = new Thickness(28, 24, 28, 24), BorderBrush = B(BorderC), BorderThickness = new Thickness(1),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBox
                {
                    Text = text, FontSize = 34, TextWrapping = TextWrapping.Wrap, IsReadOnly = true, BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent, Foreground = B(TextC), Focusable = true, Cursor = Cursors.IBeam
                }
            }
        };
        root.Children.Add(body);
        card.Child = root;
        w.Content = new Grid { Children = { card } };

        bool done = false;
        ok.Click += (_, _) => { done = true; exitCode = 0; Close(w, card); };
        // Só fecha pelo "Entendi" (Alt+F4 não descarta a mensagem sem confirmação).
        w.Closing += (_, e) => { if (!done) e.Cancel = true; };
        w.KeyDown += (_, e) => { if (e.Key == Key.Enter && ok.IsEnabled) { done = true; exitCode = 0; Close(w, card); } };

        if (ack)
        {
            ok.IsEnabled = false;
            int left = 3;
            hint.Text = $"Leia com atenção ({left})";
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += (_, _) =>
            {
                left--;
                if (left <= 0) { t.Stop(); ok.IsEnabled = true; hint.Text = "O professor pediu confirmação de leitura"; ok.Focus(); }
                else hint.Text = $"Leia com atenção ({left})";
            };
            t.Start();
        }

        w.Loaded += (_, _) =>
        {
            try { SystemSounds.Exclamation.Play(); } catch (Exception) { }
            var s = new ScaleTransform(0.92, 0.92);
            card.RenderTransform = s;
            card.Opacity = 0;
            card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = Ease });
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = Ease });
            s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = Ease });
            w.Activate();
            if (ok.IsEnabled) ok.Focus();
        };
        return w;
    }

    static void Close(Window w, UIElement card)
    {
        var fade = new DoubleAnimation(card.Opacity, 0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => w.Close();
        card.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    // ------------------------------------------------------------------ aviso de arquivo

    static Window FileToast(JsonElement d)
    {
        var from = Str(d, "from");
        var title = Str(d, "title");
        var path = Str(d, "path");
        var folder = Str(d, "folder");

        var w = new Window
        {
            Title = "Arquivo do professor", WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize,
            Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false, ShowActivated = false, Width = 440, SizeToContent = SizeToContent.Height,
            FontFamily = Ui, Foreground = B(TextC), WindowStartupLocation = WindowStartupLocation.Manual
        };
        var card = new Border
        {
            Background = B(Surface), BorderBrush = B(BorderC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(12),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 2, Opacity = 0.5, Color = Colors.Black }
        };
        var root = new DockPanel();
        var icon = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Background = B(Color.FromArgb(0x33, Accent.R, Accent.G, Accent.B)), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = "", FontFamily = Icons, FontSize = 22, Foreground = B(Accent), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        DockPanel.SetDock(icon, Dock.Left);
        root.Children.Add(icon);

        var close = new Button
        {
            Content = new TextBlock { Text = "", FontFamily = Icons, FontSize = 11, Foreground = B(Muted) }, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(6), ToolTip = "Fechar"
        };
        DockPanel.SetDock(close, Dock.Right);
        root.Children.Add(close);

        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "Chegou um arquivo do professor", FontSize = 16, FontWeight = FontWeights.SemiBold });
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        sp.Children.Add(new TextBlock { Text = (string.IsNullOrWhiteSpace(from) ? "" : from + " · ") + "salvo em Área de Trabalho \\ Arquivos do Professor", FontSize = 12, Foreground = B(Muted), Margin = new Thickness(0, 2, 0, 12), TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 0, 0, 0) };
        var open = Btn("Abrir", true, "", 14);
        var openFolder = Btn("Abrir pasta", false, "", 14);
        buttons.Children.Add(open);
        buttons.Children.Add(openFolder);
        sp.Children.Add(buttons);
        root.Children.Add(sp);
        card.Child = root;
        w.Content = card;

        void Dismiss(int code)
        {
            exitCode = code;
            var t = (TranslateTransform)card.RenderTransform;
            var a = new DoubleAnimation(0, 470, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            a.Completed += (_, _) => w.Close();
            t.BeginAnimation(TranslateTransform.XProperty, a);
        }

        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception) { }
            Dismiss(10);
        };
        openFolder.Click += (_, _) =>
        {
            try
            {
                if (File.Exists(path) || (Directory.Exists(path) && !string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\""));
                else Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            }
            catch (Exception) { }
            Dismiss(10);
        };
        close.Click += (_, _) => Dismiss(0);

        // Fecha sozinho depois de 2,5 min (o arquivo continua na pasta).
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2.5) };
        timer.Tick += (_, _) => { timer.Stop(); Dismiss(0); };
        bool hovering = false;
        card.MouseEnter += (_, _) => { hovering = true; timer.Stop(); };
        card.MouseLeave += (_, _) => { if (hovering) timer.Start(); };

        w.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            w.Left = area.Right - w.ActualWidth - 8;
            w.Top = area.Bottom - w.ActualHeight - 8;
            try { SystemSounds.Asterisk.Play(); } catch (Exception) { }
            var t = new TranslateTransform(470, 0);
            card.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(470, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = Ease });
            timer.Start();
        };
        return w;
    }
}
