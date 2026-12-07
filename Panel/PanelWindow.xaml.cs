using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using VeyonSync.Desktop;

namespace VeyonSync.Panel;

/// <summary>Mostra o conteúdo de uma aba: Visible quando o número da aba é o do parâmetro.</summary>
public sealed class TabVisConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int i && int.TryParse(parameter as string, out var n) && i == n ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public partial class PanelWindow : Window
{
    readonly PanelVm vm;
    bool dialogOpen;
    DateTime hiddenAt = DateTime.MinValue;

    public PanelWindow(PanelVm vm)
    {
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        vm.PrefsChanged += ApplyPrefs;
        vm.DialogHost = RunDialog;
        ApplyPrefs();
        Deactivated += (_, _) => { if (!vm.Pinned && !dialogOpen && IsVisible) HidePanel(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HidePanel(); };
    }

    /// <summary>Tamanho, transparência (só do fundo: o texto continua nítido) e canto da tela.</summary>
    public void ApplyPrefs()
    {
        Width = vm.Compact ? 420 : 484;
        Height = vm.Compact ? 588 : 676;
        if (TryFindResource("Surface") is SolidColorBrush s)
        {
            var c = s.Color; c.A = (byte)Math.Round(255 * vm.Prefs.Opacity);
            Root.Background = new SolidColorBrush(c);
        }
        var p = Native.Place(vm.Prefs.Position, Width, Height, SystemParameters.WorkArea, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        Left = p.X; Top = p.Y;
    }

    public void ShowPanel()
    {
        ApplyPrefs();
        Show();
        Activate();
        Motion.FadeIn(Root, 140);
        _ = vm.RefreshAsync();
    }

    void HidePanel() { hiddenAt = DateTime.UtcNow; Hide(); }

    /// <summary>2.2.4: ao abrir o Toolkit o painel sai da frente, a menos que o usuário tenha fixado o painel.</summary>
    public void HidePanelIfLoose() { if (!vm.Pinned && IsVisible) HidePanel(); }

    /// <summary>Clique no ícone da bandeja: abre, ou fecha se já estava aberto.</summary>
    public void Toggle()
    {
        // O clique no ícone tira o foco do painel e ele se esconde sozinho um instante antes: não reabrir nesse caso.
        if (IsVisible) HidePanel();
        else if ((DateTime.UtcNow - hiddenAt).TotalMilliseconds > 250) ShowPanel();
    }

    /// <summary>Confirmações e seletor de arquivo: o painel sai da frente e volta depois.</summary>
    bool RunDialog(Func<bool> dialog)
    {
        dialogOpen = true;
        var wasVisible = IsVisible;
        Hide();
        try { return dialog(); }
        finally { dialogOpen = false; if (wasVisible) ShowPanel(); }
    }

    void OnHide(object sender, RoutedEventArgs e) => HidePanel();
    void OnShortcutEdited(object sender, KeyboardFocusChangedEventArgs e) => vm.SaveShortcutsCmd.Execute(null);
}
