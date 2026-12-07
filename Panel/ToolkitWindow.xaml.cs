using System.Windows;
using System.Windows.Input;

namespace VeyonSync.Panel;

/// <summary>
/// 2.2.4 — Janela do Toolkit: as 8 categorias, busca e a Central de Módulos. Vive no mesmo processo do Quick Panel
/// (mesma permissão: só leitura até desbloquear). Fechar a janela não fecha o painel.
/// </summary>
public partial class ToolkitWindow : Window
{
    public ToolkitVm Vm { get; }

    public ToolkitWindow(ToolkitVm vm)
    {
        InitializeComponent();
        Vm = vm;
        DataContext = vm;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Search.Focus(); Search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.Escape && Vm.Searching) { Vm.SearchText = ""; e.Handled = true; }
            else if (e.Key == Key.F5) { Vm.ReloadCmd.Execute(null); e.Handled = true; }
        };
        Activated += (_, _) => Vm.Reload();
    }
}
