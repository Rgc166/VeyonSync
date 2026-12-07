using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VeyonSync.Desktop;
using VeyonSync.Shared;

// Uso: VeyonSync.UiShot <pasta de saída>
// Renderiza telas com dados de exemplo. Erros de XAML (recurso ausente, binding quebrado em estilo) aparecem aqui.
namespace VeyonSync.UiShot;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var outDir = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "shots");
        Directory.CreateDirectory(outDir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int fails = 0;

        void Shot(string name, Palette pal, Func<FrameworkElement> make, int w, int h)
        {
            try
            {
                app.Resources = new ResourceDictionary();
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VeyonSync.Desktop;component/Theme.xaml") });
                app.Resources["Vis"] = new BoolVisibilityConverter();
                app.Resources["Glyph"] = new StateGlyphConverter();
                app.Resources["Time"] = new LocalTimeConverter();
                app.Resources["Dash"] = new EmptyDashConverter();
                pal.Apply(app.Resources);
                var el = make();
                var host = new Border { Background = (Brush)app.Resources["Bg"], Child = el, Width = w, Height = h };
                TextElement(host, app);
                host.Measure(new Size(w, h));
                host.Arrange(new Rect(0, 0, w, h));
                host.UpdateLayout();
                // Deixa os bindings e os ItemsControl gerarem os itens.
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                host.UpdateLayout();
                var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(host);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                var file = Path.Combine(outDir, name + ".png");
                using (var fs = File.Create(file)) enc.Save(fs);
                Console.WriteLine("OK   " + file);
            }
            catch (Exception e)
            {
                fails++;
                Console.WriteLine($"ERRO {name}: {e.GetBaseException().Message}");
            }
        }

        var link = new LinkPreview { Lab = "B", LabName = "Laboratório de Informática B", TeacherName = "PROF-LABB", Url = "https://192.168.0.10:5443", CertNames = { "PROF-LABB" }, CertSha256 = "A1B2…", CertNotAfter = DateTimeOffset.Now.AddYears(4) };
        Shot("thc-credenciamento-aberto", Palette.Thc, () => new TeacherApp.Views.EnrollView { DataContext = new EnrollDemo(true, link) }, 1180, 640);
        Shot("thc-credenciamento-parado", Palette.Thc, () => new TeacherApp.Views.EnrollView { DataContext = new EnrollDemo(false, link) }, 1180, 640);
        Shot("std-credenciamento", Palette.Std, () => new StudentApp.Views.PairingView { DataContext = new PairDemo() }, 860, 640);

        // Extensões (VeyonSync ToolKit) na aba Atualizações: cartão de nova extensão e aba Extensões.
        FrameworkElement Updates(int tab)
        {
            var ext = new TeacherApp.ExtensionsVm(() => "Rgc166/VeyonSync", () => false);
            ext.Preview(ExtensionManager.BuiltInToolKit);
            var v = new TeacherApp.Views.UpdatesView { DataContext = new UpdatesDemo { Ext = ext } };
            static IEnumerable<object> All(object o) { yield return o; if (o is DependencyObject d) foreach (var c in LogicalTreeHelper.GetChildren(d)) foreach (var x in All(c)) yield return x; }
            if (All(v).OfType<System.Windows.Controls.TabControl>().FirstOrDefault() is { } tc) tc.SelectedIndex = tab;
            return v;
        }
        Shot("thc-atualizacoes-extensao-disponivel", Palette.Thc, () => Updates(0), 1180, 720);
        Shot("thc-atualizacoes-aba-extensoes", Palette.Thc, () => Updates(2), 1180, 820);

        // Quick Panel: janela de verdade, aberta fora da tela, uma imagem por aba.
        void PanelShot(string name, bool elevated, int tab)
        {
            try
            {
                app.Resources = new ResourceDictionary();
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VeyonSync.Desktop;component/Theme.xaml") });
                app.Resources["Vis"] = new BoolVisibilityConverter();
                Palette.Thc.Apply(app.Resources);
                var pvm = VeyonSync.Panel.PanelVm.Demo(elevated, tab);
                if (name.Contains("atualizacao")) pvm.ApplyUpdate("2.2.5", false, "");
                var win = new VeyonSync.Panel.PanelWindow(pvm) { ShowActivated = false };
                win.Left = -4000; win.Top = 0;
                win.Show();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                int w = (int)win.Width, h = (int)win.Height;
                var content = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                content.Render((Visual)win.Content);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x3A, 0x4F)), null, new Rect(0, 0, w, h)); // "papel de parede" para ver a transparência
                    dc.DrawImage(content, new Rect(0, 0, w, h));
                }
                var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dv);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                var file = Path.Combine(outDir, name + ".png");
                using (var fs = File.Create(file)) enc.Save(fs);
                win.Close();
                Console.WriteLine("OK   " + file);
            }
            catch (Exception e) { fails++; Console.WriteLine($"ERRO {name}: {e.GetBaseException().Message}"); }
        }
        PanelShot("painel-1-inicio", false, 0);
        PanelShot("painel-1-inicio-atualizacao", false, 0);
        PanelShot("painel-2-credenciamento", true, 1);
        PanelShot("painel-2-credenciamento-bloqueado", false, 1);
        PanelShot("painel-3-veyon", false, 2);
        PanelShot("painel-4-plugins", false, 3);
        PanelShot("painel-5-acoes", true, 4);
        PanelShot("painel-6-config", false, 5);

        // 2.2.4 — Toolkit: janela de verdade, uma imagem por categoria/estado.
        void ToolkitShot(string name, bool elevated, string category, string search = "")
        {
            try
            {
                app.Resources = new ResourceDictionary();
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VeyonSync.Desktop;component/Theme.xaml") });
                app.Resources["Vis"] = new BoolVisibilityConverter();
                Palette.Thc.Apply(app.Resources);
                var vm = new VeyonSync.Panel.ToolkitVm(VeyonSync.Panel.PanelVm.Demo(elevated, 3), category, demo: true);
                if (search != "") vm.SearchText = search;
                var win = new VeyonSync.Panel.ToolkitWindow(vm) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0 };
                win.Show();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                var root = (FrameworkElement)win.Content;
                int w = (int)root.ActualWidth, h = (int)root.ActualHeight;
                var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle((Brush)app.Resources["Bg"], null, new Rect(0, 0, w, h));
                    dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
                }
                bmp.Render(dv);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                var file = Path.Combine(outDir, name + ".png");
                using (var fs = File.Create(file)) enc.Save(fs);
                win.Close();
                Console.WriteLine("OK   " + file);
            }
            catch (Exception e) { fails++; Console.WriteLine($"ERRO {name}: {e.GetBaseException().Message}"); }
        }
        ToolkitShot("toolkit-1-controle-veyon", false, "veyon");
        ToolkitShot("toolkit-2-windows-sem-extensao", false, "windows");
        ToolkitShot("toolkit-3-diagnostico", false, "diagnostico");
        ToolkitShot("toolkit-4-central-de-modulos", true, ToolkitCatalog.ModuleCenter);
        ToolkitShot("toolkit-5-busca", false, "veyon", "histórico");
        return fails == 0 ? 0 : 1;
    }

    static void TextElement(Border host, Application app)
    {
        System.Windows.Documents.TextElement.SetForeground(host, (Brush)app.Resources["Text"]);
        System.Windows.Documents.TextElement.SetFontFamily(host, (FontFamily)app.Resources["UiFont"]);
        System.Windows.Documents.TextElement.SetFontSize(host, 14);
        TextOptions.SetTextFormattingMode(host, TextFormattingMode.Display);
        host.UseLayoutRounding = true;
    }
}

/// <summary>Dados de exemplo com os mesmos nomes de propriedade do TeacherVm usados pela tela.</summary>
public sealed class EnrollDemo(bool active, LinkPreview link)
{
    public LinkPreview Link { get; } = link;
    public bool HasLinkWarnings => false;
    public string LinkWarnings => "";
    public string CertNamesText => "PROF-LABB";
    public bool PairingActive { get; } = active;
    public bool PairingPaused => !PairingActive;
    public string PairingStateText => PairingActive ? "CREDENCIAMENTO ABERTO" : "CREDENCIAMENTO PARADO";
    public string PairingHint => PairingActive
        ? "Digite este código no aluno. Quando ele for credenciado, um código novo aparece aqui sozinho."
        : "Nenhum computador novo consegue se credenciar agora. Os já credenciados continuam funcionando.";
    public string Code => PairingActive ? "48207315" : "";
    public bool HasCode => Code != "";
    public string CodeDisplay => HasCode ? "4820 7315" : "";
    public IReadOnlyList<string> CodeA => HasCode ? new[] { "4", "8", "2", "0" } : Array.Empty<string>();
    public IReadOnlyList<string> CodeB => HasCode ? new[] { "7", "3", "1", "5" } : Array.Empty<string>();
    public string CodeInfo => "vale por mais 12 min · uso único";
    public double CodeLeftPct => 80;
    public string PairingCountText => "7 computadores nesta sessão";
    public string PairingLast => "último: LAB-07 às 14:02";
}

public sealed class PairDemo
{
    public bool LinkLoaded => true;
    public string LinkTeacher => "PROF-LABB";
    public string LinkLab => "Laboratório de Informática B (B)";
    public string LinkUrl => "https://192.168.0.10:5443";
    public string Position { get; set; } = "PC08";
    public string Alias { get; set; } = "LAB-08";
    public string Code { get; set; } = "4820 7315";
    public bool Busy => false;
    public string PairMessage => "";
    public string PairKind => "info";
    public bool PairOk => false;
    public string TeacherText => "PROF-LABB";
    public object Status => new { LinkImported = true, LabName = "Laboratório de Informática B" };
}

/// <summary>Contexto mínimo da tela Atualizações para a captura do cartão de extensão.</summary>
public sealed class UpdatesDemo
{
    public TeacherApp.ExtensionsVm? Ext { get; init; }
}
